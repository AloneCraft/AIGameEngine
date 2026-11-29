using System.Text;
using System.Text.Json;
using Target=AIGameEngine.Authoring.GameWorkspace;

namespace AIGameEngine.Authoring.Tests;

public sealed class GameWorkspace{
    private const string Game="Clip Game";
    private const string SourceId="0123456789abcdef01234567";

    [Fact,Trait("Category","Unit")]public async Task ImportAudioKeepsReferenceAndLastValidData(){
        var Root=Directory.CreateTempSubdirectory("aige-audio-").FullName;
        try{
            var GameRoot=Directory.CreateDirectory(Path.Combine(Root,Game)).FullName;
            File.WriteAllText(Path.Combine(GameRoot,"game.json"),"{}");
            var Workspace=new Target(ComponentForms.RepositoryRoot(),Root,null);
            var Source=Path.Combine(Root,"Pickup.wav");
            var FirstBytes=AudioFile(160);
            await File.WriteAllBytesAsync(Source,FirstBytes);
            var First=await Workspace.ImportAssetAsync(Game,Source,CancellationToken.None);
            var Audio=Assert.Single(Assert.Single(Workspace.ImportedAssets(Game)).Children);
            Assert.Equal(ImportedAsset.AudioKind,Audio.Kind);
            Assert.Contains("8000 Hz",Audio.Detail);
            var PathName=Workspace.ResolveImportedAudio(Game,First,Audio);
            Assert.Equal(FirstBytes,await File.ReadAllBytesAsync(PathName));
            var SecondBytes=AudioFile(320);
            await File.WriteAllBytesAsync(Source,SecondBytes);
            var Second=await Workspace.ImportAssetAsync(Game,Source,CancellationToken.None);
            var Updated=Assert.Single(Second.Children);
            Assert.Equal(First.Id,Second.Id);
            Assert.Equal(Audio.Id,Updated.Id);
            Assert.Equal(Audio.AssetPath,Updated.AssetPath);
            Assert.Equal(SecondBytes,await File.ReadAllBytesAsync(PathName));
            await File.WriteAllTextAsync(Source,"Broken WAV");
            await Assert.ThrowsAsync<InvalidDataException>(()=>Workspace.ImportAssetAsync(Game,Source,CancellationToken.None));
            Assert.Equal(Updated,Assert.Single(Assert.Single(Workspace.ImportedAssets(Game)).Children));
            Assert.Equal(SecondBytes,await File.ReadAllBytesAsync(PathName));
        }finally{Directory.Delete(Root,true);}

        static byte[] AudioFile(int Frames){
            using var Buffer=new MemoryStream();
            using var Wave=new BinaryWriter(Buffer);
            Wave.Write("RIFF"u8);Wave.Write(36+Frames*2);Wave.Write("WAVEfmt "u8);Wave.Write(16);
            Wave.Write((short)1);Wave.Write((short)1);Wave.Write(8000);Wave.Write(16000);Wave.Write((short)2);Wave.Write((short)16);
            Wave.Write("data"u8);Wave.Write(Frames*2);Wave.Write(new byte[Frames*2]);
            return Buffer.ToArray();
        }
    }

    [Fact,Trait("Category","Unit")]public void LaunchProfilesForGenerationAndUpgrade(){
        var Root=Directory.CreateTempSubdirectory("aige-launch-").FullName;
        try{
            const string Name="Sample Game";
            const string Version="0.1.0-dev.123";
            var Feed=Directory.CreateDirectory(Path.Combine(Root,".artifacts","packages")).FullName;
            File.WriteAllText(Path.Combine(Feed,$"AIGameEngine.Sdk.{Version}.nupkg"),"");
            File.WriteAllText(Path.Combine(Root,"AIGameEngine.slnx"),"<Solution />");
            File.WriteAllText(Path.Combine(Root,"global.json"),"{}");
            var Build=Directory.CreateDirectory(Path.Combine(Root,"build")).FullName;
            File.WriteAllText(Path.Combine(Build,"CSharpGameEngine.Version.props"),
                $"<Project><PropertyGroup><AigeSdkVersion>{Version}</AigeSdkVersion></PropertyGroup></Project>");
            Directory.CreateDirectory(Path.Combine(Root,"Templates","FirstPerson"));
            var Workspace=new Target(Root,Path.Combine(Root,"Games"),null);
            Workspace.Create(Name,"FirstPerson");
            var Game=Workspace.GameDirectory(Name);
            var VisualStudio=Path.Combine(Game,"Properties","launchSettings.json");
            void CheckProfile(){
                using var Settings=JsonDocument.Parse(File.ReadAllText(VisualStudio));
                Assert.Equal("Project",Settings.RootElement.GetProperty("profiles").GetProperty(Name+" (Windows)")
                    .GetProperty("commandName").GetString());
            }
            CheckProfile();
            using var Code=JsonDocument.Parse(File.ReadAllText(Path.Combine(Game,".vscode","launch.json")));
            var Launch=Code.RootElement.GetProperty("configurations")[0];
            Assert.Equal(Name,Launch.GetProperty("name").GetString());
            Assert.Equal("${workspaceFolder}/Sample Game.csproj",Launch.GetProperty("projectPath").GetString());
            File.Delete(VisualStudio);
            Workspace.UpgradeGameSdk(Name);
            CheckProfile();
            const string Custom="""{"profiles":{"Custom":{"commandName":"Project","commandLineArgs":"--custom"}}}""";
            File.WriteAllText(VisualStudio,Custom);
            Workspace.UpgradeGameSdk(Name);
            Assert.Equal(Custom,File.ReadAllText(VisualStudio));
        }finally{Directory.Delete(Root,true);}
    }

    [Fact,Trait("Category","Unit")]public void AnimationClipChoices(){
        var Games=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-clips-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var Workspace=new Target(ComponentForms.RepositoryRoot(),Games,null);
            var Root=Directory.CreateDirectory(Path.Combine(Games,Game)).FullName;
            File.WriteAllText(Path.Combine(Root,"game.json"),"{}");
            var Imported=Directory.CreateDirectory(Path.Combine(Root,"Assets","Imported",SourceId)).FullName;
            var MeshPath="Assets/Imported/"+SourceId+"/hero.glb";
            WriteGlb(Path.Combine(Imported,"hero.glb"));
            File.WriteAllText(Path.Combine(Imported,"other.glb"),"メッシュの GLB");
            var Source=new AssetSource(SourceId,"G:/Art/hero.blend",[
                new("a","アニメーション","Wave",""),new("b","アニメーション","Prop",""),new("c","アニメーション","Bad:Name",""),
                new("d","メッシュ","Hero","",MeshPath,true)]);
            File.WriteAllText(Path.Combine(Imported,"source.json"),JsonSerializer.Serialize(Source));
            var Anims=Directory.CreateDirectory(Path.Combine(Root,"Assets","Anims")).FullName;
            foreach(var Name in new[]{"Idle.glb","Run.glb","Walk.glb","notes.txt"}){File.WriteAllText(Path.Combine(Anims,Name),"");}
            {
                //取り込んだ骨格には、同じ元ファイルのうち骨格の関節を動かすクリップだけを出す
                var Choices=Workspace.AnimationClipChoices(Game,MeshPath,[]);
                Assert.Equal(new[]{MeshPath+":Wave"},Choices.Select(Choice=>Choice.Value));
                Assert.Equal("Wave",Choices[0].Label);
            }
            {
                //設定済みのクリップファイルと同じフォルダーの GLB を出す。クリップ名付きの値もファイルのフォルダーで扱う
                var Choices=Workspace.AnimationClipChoices(Game,null,["Assets/Anims/Idle.glb","Assets/Anims/Run.glb:Fast",""]);
                Assert.Equal(new[]{"Assets/Anims/Idle.glb","Assets/Anims/Run.glb","Assets/Anims/Walk.glb"},Choices.Select(Choice=>Choice.Value));
                Assert.Equal(new[]{"Idle","Run","Walk"},Choices.Select(Choice=>Choice.Label));
            }
            {
                //取り込みフォルダーのメッシュと、ゲームの外のフォルダーは候補にしない
                var Choices=Workspace.AnimationClipChoices(Game,null,[MeshPath+":Wave","../Outside/x.glb","Assets/Missing/y.glb"]);
                Assert.Empty(Choices);
            }
        }finally{
            Directory.Delete(Games,true);
        }
    }

    /// <summary>関節0を動かす Wave と、骨格外のノードを動かす Prop を持つ、JSON だけの GLB。</summary>
    private static void WriteGlb(string PathName){
        var Json=JsonSerializer.Serialize(new{
            asset=new{version="2.0"},
            nodes=new object[]{new{name="Root"},new{name="Body",mesh=0,skin=0},new{name="Prop"}},
            skins=new[]{new{joints=new[]{0}}},
            meshes=new[]{new{primitives=Array.Empty<object>()}},
            animations=new object[]{
                new{name="Wave",channels=new[]{new{sampler=0,target=new{node=0,path="rotation"}}},samplers=Array.Empty<object>()},
                new{name="Prop",channels=new[]{new{sampler=0,target=new{node=2,path="rotation"}}},samplers=Array.Empty<object>()}
            }
        });
        var Chunk=Encoding.UTF8.GetBytes(Json);
        var Padded=(Chunk.Length+3)&~3;
        using var Writer=new BinaryWriter(File.Create(PathName));
        Writer.Write(0x46546C67u);
        Writer.Write(2u);
        Writer.Write((uint)(20+Padded));
        Writer.Write((uint)Padded);
        Writer.Write(0x4E4F534Au);
        Writer.Write(Chunk);
        for(var Index=Chunk.Length;Index<Padded;Index++){Writer.Write((byte)' ');}
    }
}
