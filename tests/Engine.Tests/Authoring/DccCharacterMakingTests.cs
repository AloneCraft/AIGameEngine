using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Import.Gltf;
using AIGameEngine.Rendering;

namespace AuthoringTests;

public sealed class DccCharacterMakingTests{
    private const string BodyPath="Assets/Models/体.glb";

    [Fact]public void RigAddsBonesAndWeightsToEveryVertex(){
        WithGame(Dir=>{
            var Plain=DccCharacterModel.Load(Path.Combine(Dir,BodyPath));
            Assert.Null(Plain.Skeleton);
            {
                //保存した GLB を、エンジンの読み込みで読み直せる
                var (Saved,Result)=DccAssetBridge.SaveRigAsset(Dir,new(){Name="勇者",SourceModel=BodyPath,HeightMeters=2f});
                Assert.True(Result.Report.Passed,Result.Report.Summary);
                var Full=Path.Combine(Dir,Saved.SidecarRelativePaths[0]);
                Assert.True(GltfImporter.ImportScene(Full).Success);
                var Rigged=DccCharacterModel.Load(Full);
                Assert.Equal(Plain.VertexCount,Rigged.VertexCount);
                Assert.Equal(17,Rigged.Skeleton!.Names.Length);
                Assert.Equal(2f,Rigged.Height,3);
                Assert.Equal(Plain.MorphNames,Rigged.MorphNames);
                foreach(var Part in Rigged.Parts){
                    for(var Vertex=0;Vertex<Part.Positions.Length;Vertex++){Assert.Equal(1f,Part.Weights.AsSpan(Vertex*4,4).ToArray().Sum(),3);}
                }
                Assert.Equal("勇者",DccRigRecipe.ReadJson(File.ReadAllText(Saved.FullPath)).Name);
                Assert.Contains(Saved.SidecarRelativePaths[0],DccCharacterFiles.List(Dir,WithBones:true));
                Assert.Equal([BodyPath],DccCharacterFiles.List(Dir,WithBones:false));
            }
            {
                //もう骨があるモデルは断る
                Assert.Throws<InvalidDataException>(()=>DccAssetBridge.BuildRig(Dir,new(){Name="二度目",SourceModel="Assets/Characters/勇者.glb"}));
            }
            {
                //無いモデルと、ゲームの外のモデルは断る
                Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.BuildRig(Dir,new(){Name="無い",SourceModel="Assets/Models/無い.glb"}));
                Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.BuildRig(Dir,new(){Name="外",SourceModel="../外.glb"}));
            }
            {
                //人が置いた同じ名前の GLB は上書きしない
                File.WriteAllText(Path.Combine(Dir,"Assets/Characters/人の物.glb"),"人の物");
                Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveRigAsset(Dir,new(){Name="人の物",SourceModel=BodyPath}));
                Assert.Equal("人の物",File.ReadAllText(Path.Combine(Dir,"Assets/Characters/人の物.glb")));
            }
        });
    }

    [Fact]public void RigReportFailsWhenTheBonesDoNotFit(){
        //平らな板は人の形ではないので、「検証 OK」にしない。
        WithGame(Dir=>{
            var Flat=new DccMeshData{
                Positions=[new(-1,0,0),new(1,0,0),new(1,0.2f,0),new(-1,0.2f,0)],Normals=[Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ],
                Uvs=[Vector2.Zero,Vector2.UnitX,Vector2.One,Vector2.UnitY],Indices=[0,1,2,0,2,3]
            };
            DccAssetBridge.WriteGlbParts([new DccMeshPart("板",Flat,Vector3.One,0.5f)],Path.Combine(Dir,"Assets/Models/板.glb"));
            var Report=DccAssetBridge.BuildRig(Dir,new(){Name="板",SourceModel="Assets/Models/板.glb"}).Report;
            Assert.False(Report.Passed);
            Assert.NotEmpty(Report.EmptyBones);
            Assert.DoesNotContain("検証 OK",Report.Summary);
        });
    }

    [Fact]public void ModelsFromOutsideAreCopiedOnce(){
        WithGame(Dir=>{
            var Outside=Path.Combine(Dir,"..",Path.GetFileName(Dir)+"_外.glb");
            File.Copy(Path.Combine(Dir,BodyPath),Outside);
            try{
                var Brought=DccCharacterFiles.Bring(Dir,Outside);
                Assert.Equal("Assets/Models/"+Path.GetFileName(Outside),Brought);
                Assert.Equal(Brought,DccCharacterFiles.Bring(Dir,Outside));
                Assert.Equal(Brought,DccCharacterFiles.Bring(Dir,Path.Combine(Dir,Brought)));
                //中身の違う同じ名前の物は、上書きしない
                File.WriteAllText(Path.Combine(Dir,Brought),"人の物");
                Assert.Throws<InvalidOperationException>(()=>DccCharacterFiles.Bring(Dir,Outside));
                //GLB でない物は断る
                Assert.Throws<InvalidOperationException>(()=>DccCharacterFiles.Bring(Dir,Path.Combine(Dir,Brought)));
            }finally{File.Delete(Outside);}
        });
    }

    [Fact]public void LocomotionMovesTheLegsAndUsesEachTransitionTime(){
        var Graph=DccLocomotionGraph.CreateDefault("動き");
        {
            //歩くと、左右の足が交互に前へ出る
            var Poser=new DccCharacterPoser(DccAssetBridge.ReadCharacter(".","").Skeleton!);
            var Skeleton=DccAssetBridge.ReadCharacter(".","").Skeleton!;
            float Ahead(float Share){
                Poser.Solve(DccLocomotionPreviewSession.EvaluatePose(DccMotionStateKind.Walk,DccLocomotionPreviewSession.CycleSeconds(DccMotionStateKind.Walk)*Share));
                var Joints=Skeleton.ToModel(Poser.Translations,Poser.Rotations);
                return Joints[Skeleton.IndexOf("LeftFoot")].Translation.Z-Joints[Skeleton.IndexOf("RightFoot")].Translation.Z;
            }
            Assert.True(MathF.Abs(Ahead(0.02f))>0.15f);
            Assert.True(Ahead(0.02f)*Ahead(0.52f)<0f);
        }
        {
            //決めた秒だけかけて切り替わる
            Graph.SetBlendDuration(DccMotionStateKind.Idle,DccMotionStateKind.Run,0.5f);
            var Session=new DccLocomotionPreviewSession(Graph);
            Session.RequestState(DccMotionStateKind.Run);
            var Ticks=1;
            while(Session.StepTick(false).BlendAlpha<1f){Ticks++;}
            Assert.InRange(Ticks,29,31);
            Assert.Equal(0.16f,Graph.GetBlendDuration(DccMotionStateKind.Idle,DccMotionStateKind.Walk),3);
        }
        {
            //同じ動きへの切り替えは決められない
            Assert.Throws<ArgumentException>(()=>Graph.SetBlendDuration(DccMotionStateKind.Run,DccMotionStateKind.Run,0.2f));
        }
    }

    [Fact]public void SavedLocomotionHasFourMotionsAndIsPlacedOnce(){
        WithGame(Dir=>{
            var (Rig,_)=DccAssetBridge.SaveRigAsset(Dir,new(){Name="勇者",SourceModel=BodyPath});
            var Graph=DccLocomotionGraph.CreateDefault("勇者の動き");
            Graph.Model=Rig.SidecarRelativePaths[0];
            Graph.SetBlendDuration(DccMotionStateKind.Walk,DccMotionStateKind.Run,0.33f);
            var Saved=DccAssetBridge.SaveLocomotionAsset(Dir,Graph);
            Assert.Equal(Graph.ToJson(),DccLocomotionGraph.ReadJson(File.ReadAllText(Saved.FullPath)).ToJson());
            Assert.All(Saved.SidecarRelativePaths,Rel=>Assert.True(File.Exists(Path.Combine(Dir,Rel)),Rel));
            var Clips=GltfImporter.ImportAnimations(Path.Combine(Dir,Saved.SidecarRelativePaths[0]));
            Assert.True(Clips.Success);
            Assert.Equal(["Attack","Idle","Run","Walk"],Clips.Clips.Select(static Clip=>Clip.Name).Order(StringComparer.Ordinal));

            //置いた場所と、ゲームで使わない古い動きの部品
            var First=DccAiCommandService.PlaceMotion(EmptyScene(),Dir,Graph,Saved);
            var Again=DccAiCommandService.PlaceMotion(EmptyScene() with{Text=First.Text},Dir,Graph,Saved);
            Assert.Equal(First.Id,Again.Id);
            var Node=Assert.Single(Children(JsonNode.Parse(Again.Text)!["root"]!))!;
            Assert.Equal(Graph.Model,(string?)Members(Node,"SkeletalMesh")["AssetPath"]);
            Assert.Equal(0.33,(double)Members(Node,"CharacterActions")["WalkToRun"]!,3);
            Assert.Equal(Saved.SidecarRelativePaths[0],(string?)Members(Node,"CharacterActions")["Motions"]);

            //骨の無いモデルには付けない
            Graph.Model=BodyPath;
            Graph.Name="別";
            Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveLocomotionAsset(Dir,Graph));
            Assert.False(File.Exists(Path.Combine(Dir,"Assets/Motions/別.locomotion.json")));
        });
    }

    [Fact]public void LookChangesThePictureAndSwings(){
        var Figure=new DccCharacterFigure(DccAssetBridge.ReadCharacter(".",""));
        var Look=DccCharacterLookRecipe.CreateDefault();
        Look.AutoBlink=false;
        byte[] Draw(){
            var Canvas=new DccPreviewCanvas(120,160);
            Canvas.Clear();
            Canvas.Look(new(0f,0.9f,0f),20f,8f,2f);
            Figure.Draw(Canvas,ShowBones:false);
            return Canvas.Pixels;
        }
        void Dress()=>Figure.Dress(Look,static _=>throw new InvalidOperationException());
        Dress();
        var Plain=Draw();
        {
            //笑顔、衣装、マントは、どれも絵を変える
            Look.Expression.Joy=1f;
            var Smile=Draw();
            Assert.False(Plain.AsSpan().SequenceEqual(Smile));
            Look.ActiveOutfit="Mage";
            Dress();
            var Mage=Draw();
            Assert.False(Smile.AsSpan().SequenceEqual(Mage));
            Look.SpringChains.Single(static Chain=>Chain.ChainName=="Cape").Enabled=false;
            Dress();
            Assert.False(Mage.AsSpan().SequenceEqual(Draw()));
        }
        {
            //走ると、布が後ろへ流れる
            Look.SpringChains.Single(static Chain=>Chain.ChainName=="Cape").Enabled=true;
            Dress();
            var Pose=DccLocomotionPreviewSession.EvaluatePose(DccMotionStateKind.Idle,0f);
            for(var Tick=0;Tick<30;Tick++){Figure.Advance(Pose,1f/60f,0f);}
            var Still=Figure.SwingSum;
            for(var Tick=0;Tick<30;Tick++){Figure.Advance(Pose,1f/60f,4f);}
            Assert.True(Figure.SwingSum<Still,$"{Still} → {Figure.SwingSum}");
        }
    }

    [Fact]public void SavedLookIsPlacedOnceAndUnusedPartsAreRemoved(){
        WithGame(Dir=>{
            var (Rig,_)=DccAssetBridge.SaveRigAsset(Dir,new(){Name="勇者",SourceModel=BodyPath});
            var Look=DccCharacterLookRecipe.CreateDefault("勇者の姿");
            Look.Model=Rig.SidecarRelativePaths[0];
            Look.ClothesMaterial="Clothes";
            var Model=DccAssetBridge.ReadCharacter(Dir,Look.Model);
            var (Saved,Files)=DccAssetBridge.SaveCharacterLook(Dir,Look);
            Assert.Equal(Look.ToJson(),DccCharacterLookRecipe.ReadJson(File.ReadAllText(Saved.FullPath)).ToJson());
            {
                //髪と布の素材は、ゲームが読む形になっている
                var Hair=HairStrands.Parse(File.ReadAllBytes(Path.Combine(Dir,Files.Hair!)));
                Assert.Equal(DccHairShape.StrandCount,Hair.Count);
                Assert.NotEmpty(ClothGarment.Parse(File.ReadAllBytes(Path.Combine(Dir,Files.Cape!))).Points);
                Assert.NotEmpty(ClothGarment.Parse(File.ReadAllBytes(Path.Combine(Dir,Files.Skirt!))).Points);
            }
            var First=DccCharacterScene.PlaceLook(EmptyScene(),Look,Model,Files);
            var Node=Assert.Single(Children(JsonNode.Parse(First.Text)!["root"]!))!;
            string[] Names=[..Children(Node).Select(static Child=>(string)Child!["name"]!)];
            Assert.Equal(DccSampleBody.Expressions.Length,Names.Count(static Name=>Name.StartsWith("表情 ",StringComparison.Ordinal)));
            foreach(var Name in new[]{"頭の飾り","武器","マント","腰の布","髪"}){Assert.Contains(Name,Names);}
            {
                //マントは、腰の布の外側を通る
                int Layer(string Name)=>(int)Members(Children(Node).Single(Child=>(string?)Child!["name"]==Name)!,"SkinnedCloth")["Layer"]!;
                Assert.True(Layer("マント")>Layer("腰の布"));
            }
            {
                //帽子は頭の骨の所に置かれる
                var Head=Children(Children(Node).Single(static Child=>(string?)Child!["name"]=="頭の飾り")!)[0]!;
                Assert.True((double)Members(Head,"Transform")["Position"]!["U"]!>1.2);
            }
            {
                //マントと武器をやめて置き直すと、消える。物は増えず、作者が足した子は残る
                Look.SpringChains.Single(static Chain=>Chain.ChainName=="Cape").Enabled=false;
                Look.Outfit.Weapon="None";
                var (_,Next)=DccAssetBridge.SaveCharacterLook(Dir,Look);
                Assert.Null(Next.Cape);
                Assert.Null(Next.Weapon);
                var Scene=JsonNode.Parse(First.Text)!;
                Children(Children(Scene["root"]!)[0]!).Add((JsonNode)new JsonObject{["id"]="22222222-2222-4222-8222-222222222222",["name"]="作者の物",["components"]=new JsonArray(),["children"]=new JsonArray()});
                var Again=DccCharacterScene.PlaceLook(EmptyScene() with{Text=Scene.ToJsonString()},Look,Model,Next);
                Assert.Equal(First.Id,Again.Id);
                var Left=Children(Assert.Single(Children(JsonNode.Parse(Again.Text)!["root"]!))!).Select(static Child=>(string)Child!["name"]!).ToArray();
                Assert.DoesNotContain("マント",Left);
                Assert.DoesNotContain("武器",Left);
                Assert.Contains("作者の物",Left);
                Assert.Equal(Names.Length-1,Left.Length);
            }
        });
    }

    [Fact]public void UnknownValuesAreRefused(){
        WithGame(Dir=>{
            var Workspace=new GameWorkspace(AIGameEngine.Authoring.Tests.ComponentForms.RepositoryRoot(),Path.GetDirectoryName(Dir)!,null);
            var Name=Path.GetFileName(Dir);
            Assert.Throws<InvalidOperationException>(()=>DccAiCommandService.GenerateLocomotionGraph(Workspace,Name,"動き","氷"));
            Assert.Throws<InvalidOperationException>(()=>DccAiCommandService.GenerateCharacterLook(Workspace,Name,"姿","忍者"));
            Assert.Throws<InvalidOperationException>(()=>DccAiCommandService.GenerateCharacterRig(Workspace,Name,"骨","Assets/Models/無い.glb"));
            Assert.False(Directory.Exists(Path.Combine(Dir,"Assets/Motions")));
        });
        Assert.ThrowsAny<Exception>(()=>DccCharacterLookRecipe.ReadJson("""{"Name":"x","ActiveOutfit":"無い"}"""));
        Assert.ThrowsAny<Exception>(()=>DccRigRecipe.ReadJson("""{"Name":"x","HipRatio":5}"""));
    }

    private static Document EmptyScene()=>new("Scenes/試し.json","""{"schemaVersion":3,"namespace":"T","className":"S","root":{"id":"11111111-1111-4111-8111-111111111111","name":"S","components":[],"children":[]}}""","r");
    private static JsonArray Children(JsonNode Node)=>Node["children"]!.AsArray();
    private static JsonObject Members(JsonNode Node,string Type)=>Node["components"]!.AsArray().Single(Part=>((string)Part!["type"]!).EndsWith("."+Type,StringComparison.Ordinal))!["members"]!.AsObject();

    private static void WithGame(Action<string> Work){
        var Dir=Path.Combine(Path.GetTempPath(),"aige_dcc_character_"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(Dir,"Assets","Models"));
        File.WriteAllBytes(Path.Combine(Dir,BodyPath),DccSampleBody.Build());
        try{Work(Dir);}finally{Directory.Delete(Dir,recursive:true);}
    }
}
