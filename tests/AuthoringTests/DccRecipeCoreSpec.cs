using System.Globalization;
using System.IO.Compression;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccRecipeCoreSpec {
    private sealed class DoorEvaluator:IDccRecipeEvaluator {
        public string RecipeType=>"Door";

        public IReadOnlyList<DccElement> Generate(DccRecipeDocument Document,ref DccRandom Random){
            var Width=double.Parse(Document.Settings.GetValueOrDefault("Width","1.0"),CultureInfo.InvariantCulture);
            var HasHandle=string.Equals(Document.Settings.GetValueOrDefault("HasHandle","true"),"true",StringComparison.OrdinalIgnoreCase);
            var HandleName=Document.Settings.GetValueOrDefault("HandleName","Handle");
            var GrainNoise=Random.NextUnit()*0.01;
            var Panel=new DccElement{
                Id=DccElementId.FromName("Door","Panel"),
                Name="DoorPanel"
            };
            Panel.Values["Width"]=Width;
            Panel.Values["Height"]=2.0;
            Panel.Values["Grain"]=GrainNoise;
            Panel.Tags["Material"]="Cedar";
            var Result=new List<DccElement>{Panel};
            if(HasHandle){
                var Handle=new DccElement{
                    Id=DccElementId.FromName("Door","Handle"),
                    Name=HandleName
                };
                Handle.Values["OffsetY"]=0.95;
                Handle.Values["OffsetX"]=Width-0.1;
                Handle.Tags["Material"]="Iron";
                Result.Add(Handle);
            }
            return Result;
        }
    }

    private sealed class NonDeterministicEvaluator:IDccRecipeEvaluator {
        private int Calls;
        public string RecipeType=>"Flaky";

        public IReadOnlyList<DccElement> Generate(DccRecipeDocument Document,ref DccRandom Random){
            this.Calls++;
            var Item=new DccElement{
                Id=DccElementId.FromName("Flaky","Item"),
                Name="Item"
            };
            Item.Values["Counter"]=this.Calls;
            return [Item];
        }
    }

    private static DccRecipeDocument CreateDoorDocument(uint Seed=7u){
        var HandleId=DccElementId.FromName("Door","Handle");
        return new DccRecipeDocument{
            FormatVersion=1,
            AssetId="asset-door-001",
            Domain=DccDomain.Geometry3D,
            RecipeType="Door",
            Seed=Seed,
            ScriptPath="Recipes/Door.cs",
            Settings=new Dictionary<string,string>(StringComparer.Ordinal){
                ["Width"]="1.0",
                ["HasHandle"]="true",
                ["HandleName"]="LeftHandle"
            },
            Deltas=[
                new DccDeltaEntry{
                    DeltaId="delta-handle-offset",
                    TargetId=HandleId,
                    Operation="AddValue",
                    Key="OffsetY",
                    NumberValue=0.02
                },
                new DccDeltaEntry{
                    DeltaId="delta-handle-wear",
                    TargetId=HandleId,
                    Operation="SetTag",
                    Key="Wear",
                    TextValue="heavy"
                }
            ]
        };
    }

    [Fact,Trait("Category","Unit")]public void Evaluate_DeterminismAndSeed(){
        var Evaluator=new DoorEvaluator();
        {
            //同じレシピと種からは2回評価しても1バイトも違わない
            var Doc=CreateDoorDocument(Seed:42u);
            var First=DccRecipePipeline.Evaluate(Doc,Evaluator,VerifyDeterminism:true);
            var Second=DccRecipePipeline.Evaluate(Doc,Evaluator,VerifyDeterminism:true);
            Assert.NotEmpty(First.CanonicalBytes);
            Assert.Equal(64,First.ContentHash.Length);
            Assert.Equal(First.ContentHash,Second.ContentHash);
            Assert.True(First.CanonicalBytes.AsSpan().SequenceEqual(Second.CanonicalBytes));
        }
        {
            //種を変えると別の出力になる
            var SeedA=DccRecipePipeline.Evaluate(CreateDoorDocument(Seed:42u),Evaluator,VerifyDeterminism:true);
            var SeedB=DccRecipePipeline.Evaluate(CreateDoorDocument(Seed:99u),Evaluator,VerifyDeterminism:true);
            Assert.NotEqual(SeedA.ContentHash,SeedB.ContentHash);
            Assert.False(SeedA.CanonicalBytes.AsSpan().SequenceEqual(SeedB.CanonicalBytes));
        }
        {
            //決定論を破る評価器は2回検証で検出して例外にする
            var Flaky=new NonDeterministicEvaluator();
            var Doc=new DccRecipeDocument{
                AssetId="asset-flaky",
                Domain=DccDomain.Geometry3D,
                RecipeType="Flaky",
                Seed=1u
            };
            Assert.Throws<InvalidOperationException>(()=>DccRecipePipeline.Evaluate(Doc,Flaky,VerifyDeterminism:true));
        }
    }

    [Fact,Trait("Category","Unit")]public void Evaluate_PersistentIdPreservesDeltaAcrossRenameAndParamChange(){
        var Evaluator=new DoorEvaluator();
        var Doc=CreateDoorDocument(Seed:11u);
        var Initial=DccRecipePipeline.Evaluate(Doc,Evaluator,VerifyDeterminism:true);
        Assert.Empty(Initial.OrphanedDeltas);
        {
            //要素名を変更しレシピ寸法も変更しても、永続IDに紐づくデルタが維持される
            Doc.Settings["HandleName"]="OldIronHandle";
            Doc.Settings["Width"]="1.4";
            var Updated=DccRecipePipeline.Evaluate(Doc,Evaluator,VerifyDeterminism:true);
            Assert.Empty(Updated.OrphanedDeltas);
            var Panel=Assert.Single(Updated.Elements,static Item=>Item.Id==DccElementId.FromName("Door","Panel"));
            var Handle=Assert.Single(Updated.Elements,static Item=>Item.Id==DccElementId.FromName("Door","Handle"));
            Assert.Equal(1.4,Panel.Values["Width"],6);
            Assert.Equal("OldIronHandle",Handle.Name);
            Assert.Equal(1.3,Handle.Values["OffsetX"],6);
            Assert.Equal(0.97,Handle.Values["OffsetY"],6);
            Assert.Equal("heavy",Handle.Tags["Wear"]);
        }
    }

    [Fact,Trait("Category","Unit")]public void Evaluate_OrphanedDeltaIsQuarantinedAndRestored(){
        var Evaluator=new DoorEvaluator();
        var Doc=CreateDoorDocument(Seed:5u);
        {
            //対象要素が消えても出力は止まらず、行き先を失ったデルタが隔離される
            Doc.Settings["HasHandle"]="false";
            var WithoutHandle=DccRecipePipeline.Evaluate(Doc,Evaluator,VerifyDeterminism:true);
            var Panel=Assert.Single(WithoutHandle.Elements);
            Assert.Equal(DccElementId.FromName("Door","Panel"),Panel.Id);
            Assert.Equal(2,WithoutHandle.OrphanedDeltas.Count);
            Assert.Equal(2,Doc.Deltas.Count);
        }
        {
            //JSON往復後も永続IDとデルタが欠落せず、対象を戻すと自動で再適用される
            var Json=Doc.ToJson();
            var RestoredDoc=DccRecipeDocument.ReadJson(Json);
            Assert.Equal(Doc.AssetId,RestoredDoc.AssetId);
            Assert.Equal(Doc.Domain,RestoredDoc.Domain);
            Assert.Equal(Doc.Seed,RestoredDoc.Seed);
            Assert.Equal(2,RestoredDoc.Deltas.Count);
            RestoredDoc.Settings["HasHandle"]="true";
            var Restored=DccRecipePipeline.Evaluate(RestoredDoc,Evaluator,VerifyDeterminism:true);
            Assert.Empty(Restored.OrphanedDeltas);
            var Handle=Assert.Single(Restored.Elements,static Item=>Item.Id==DccElementId.FromName("Door","Handle"));
            Assert.Equal(0.97,Handle.Values["OffsetY"],6);
            Assert.Equal("heavy",Handle.Tags["Wear"]);
        }
    }

    [Fact,Trait("Category","Unit")]public void Archive_RoundtripRebuildsIdenticalOutputWithoutCache(){
        var Root=Path.Combine(Path.GetTempPath(),"dcc-recipe-roundtrip-"+Guid.NewGuid().ToString("N"));
        var ProjectDir=Path.Combine(Root,"SampleGame");
        var ExtractDir=Path.Combine(Root,"Extracted");
        try{
            Directory.CreateDirectory(Path.Combine(ProjectDir,"Assets"));
            Directory.CreateDirectory(Path.Combine(ProjectDir,"Assets","Baked"));
            Directory.CreateDirectory(Path.Combine(ProjectDir,".dcc-cache"));
            Directory.CreateDirectory(Path.Combine(ProjectDir,".dcc-local-media"));
            File.WriteAllText(Path.Combine(ProjectDir,"SampleGame.csproj"),"<Project Sdk=\"Microsoft.NET.Sdk\"/>");
            File.WriteAllText(Path.Combine(ProjectDir,"game.json"),"{\"name\":\"SampleGame\"}");
            var Doc=CreateDoorDocument(Seed:123u);
            File.WriteAllText(Path.Combine(ProjectDir,"Assets","Door.dccrecipe"),Doc.ToJson());
            File.WriteAllBytes(Path.Combine(ProjectDir,".dcc-cache","door.vg"),[1,2,3,4]);
            File.WriteAllBytes(Path.Combine(ProjectDir,"Assets","Baked","Door.glb"),[5,6,7,8]);
            File.WriteAllBytes(Path.Combine(ProjectDir,".dcc-local-media","actor.mp4"),[9,10,11,12]);

            var Evaluator=new DoorEvaluator();
            var Expected=DccRecipePipeline.Evaluate(Doc,Evaluator,VerifyDeterminism:true);

            using var ZipStream=new MemoryStream();
            GameArchive.Pack(ProjectDir,ZipStream);
            ZipStream.Position=0;
            Directory.CreateDirectory(ExtractDir);
            var ProjectName=GameArchive.Extract(ZipStream,ExtractDir,CancellationToken.None,null);
            Assert.Equal("SampleGame",ProjectName);

            var LoadedJson=File.ReadAllText(Path.Combine(ExtractDir,"Assets","Door.dccrecipe"));
            var LoadedDoc=DccRecipeDocument.ReadJson(LoadedJson);
            var Rebuilt=DccRecipePipeline.Evaluate(LoadedDoc,Evaluator,VerifyDeterminism:true);
            Assert.Equal(Expected.ContentHash,Rebuilt.ContentHash);
            Assert.True(Expected.CanonicalBytes.AsSpan().SequenceEqual(Rebuilt.CanonicalBytes));
        }finally{
            if(Directory.Exists(Root)){
                Directory.Delete(Root,recursive:true);
            }
        }
    }

    [Fact,Trait("Category","Unit")]public void Archive_ExcludesCachesAndRawLocalMedia(){
        var Root=Path.Combine(Path.GetTempPath(),"dcc-recipe-exclude-"+Guid.NewGuid().ToString("N"));
        var ProjectDir=Path.Combine(Root,"SampleGame");
        var ExtractDir=Path.Combine(Root,"Extracted");
        try{
            Directory.CreateDirectory(Path.Combine(ProjectDir,"Assets"));
            Directory.CreateDirectory(Path.Combine(ProjectDir,"Assets","Baked"));
            Directory.CreateDirectory(Path.Combine(ProjectDir,".dcc-cache"));
            Directory.CreateDirectory(Path.Combine(ProjectDir,".dcc-local-media"));
            Directory.CreateDirectory(Path.Combine(ProjectDir,".git"));
            Directory.CreateDirectory(Path.Combine(ProjectDir,"bin"));
            Directory.CreateDirectory(Path.Combine(ProjectDir,"obj"));
            File.WriteAllText(Path.Combine(ProjectDir,"SampleGame.csproj"),"<Project Sdk=\"Microsoft.NET.Sdk\"/>");
            File.WriteAllText(Path.Combine(ProjectDir,"game.json"),"{\"name\":\"SampleGame\"}");
            File.WriteAllText(Path.Combine(ProjectDir,"Assets","Door.dccrecipe"),CreateDoorDocument(Seed:1u).ToJson());
            File.WriteAllBytes(Path.Combine(ProjectDir,".dcc-cache","mesh.cache"),[1,2,3]);
            File.WriteAllBytes(Path.Combine(ProjectDir,".dcc-local-media","raw_video.mp4"),[4,5,6]);
            File.WriteAllBytes(Path.Combine(ProjectDir,".dcc-local-media","raw_photo.jpg"),[7,8,9]);
            File.WriteAllBytes(Path.Combine(ProjectDir,"Assets","Baked","Door.glb"),[10,11,12]);
            File.WriteAllText(Path.Combine(ProjectDir,".git","HEAD"),"ref: refs/heads/main");
            File.WriteAllText(Path.Combine(ProjectDir,"bin","dummy.dll"),"x");
            File.WriteAllText(Path.Combine(ProjectDir,"obj","dummy.txt"),"y");

            {
                //PackしたZIPにキャッシュと生メディアが1件も含まれない
                using var ZipStream=new MemoryStream();
                GameArchive.Pack(ProjectDir,ZipStream);
                ZipStream.Position=0;
                using var Archive=new ZipArchive(ZipStream,ZipArchiveMode.Read,leaveOpen:true);
                var EntryNames=Archive.Entries.Select(static Entry=>Entry.FullName).ToList();
                Assert.Contains("SampleGame/SampleGame.csproj",EntryNames);
                Assert.Contains("SampleGame/game.json",EntryNames);
                Assert.Contains("SampleGame/Assets/Door.dccrecipe",EntryNames);
                Assert.DoesNotContain(EntryNames,static Name=>Name.Contains(".dcc-cache",StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(EntryNames,static Name=>Name.Contains(".dcc-local-media",StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(EntryNames,static Name=>Name.Contains("Assets/Baked/",StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(EntryNames,static Name=>Name.Contains("/.git/",StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(EntryNames,static Name=>Name.Contains("/bin/",StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(EntryNames,static Name=>Name.Contains("/obj/",StringComparison.OrdinalIgnoreCase));
            }
            {
                //外部ZIPに.dcc-cacheや.dcc-local-mediaが混入していてもExtractで展開しない
                using var DirtyZip=new MemoryStream();
                using(var Archive=new ZipArchive(DirtyZip,ZipArchiveMode.Create,leaveOpen:true)){
                    void AddText(string Name,string Text){
                        var Entry=Archive.CreateEntry(Name);
                        using var Writer=new StreamWriter(Entry.Open());
                        Writer.Write(Text);
                    }
                    AddText("SampleGame/SampleGame.csproj","<Project Sdk=\"Microsoft.NET.Sdk\"/>");
                    AddText("SampleGame/game.json","{\"name\":\"SampleGame\"}");
                    AddText("SampleGame/.dcc-cache/stale.cache","bad");
                    AddText("SampleGame/.dcc-local-media/private.mp4","secret");
                }
                DirtyZip.Position=0;
                Directory.CreateDirectory(ExtractDir);
                GameArchive.Extract(DirtyZip,ExtractDir,CancellationToken.None,null);
                Assert.False(Directory.Exists(Path.Combine(ExtractDir,".dcc-cache")));
                Assert.False(Directory.Exists(Path.Combine(ExtractDir,".dcc-local-media")));
            }
        }finally{
            if(Directory.Exists(Root)){
                Directory.Delete(Root,recursive:true);
            }
        }
    }
}
