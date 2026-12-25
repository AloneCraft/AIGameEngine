using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Target=AIGameEngine.Authoring.GameWorkspace;

namespace AIGameEngine.Authoring.Tests;

public sealed class GameWorkspace{
    private const string Game="Clip Game";
    private const string SourceId="0123456789abcdef01234567";

    [Fact,Trait("Category","Unit")]public void Demos(){
        var Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-demos-"+Guid.NewGuid().ToString("N"))).FullName;
        void Put(string Folder,string? Manifest){
            var Dir=Directory.CreateDirectory(Path.Combine(Root,Folder)).FullName;
            if(Manifest!=null){File.WriteAllText(Path.Combine(Dir,"game.json"),Manifest);}
        }
        try{
            File.WriteAllText(Path.Combine(Root,"AIGameEngine.slnx"),"");
            var Workspace=new Target(Root,Path.Combine(Root,"Games"),null);
            {
                //tests フォルダーがない配布版では空
                Assert.Empty(Workspace.Demos());
            }
            Put("tests/Crowd","""{"template":"Demo","title":"大勢を描く"}""");
            Put("tests/Plain","""{"template":"Demo"}""");
            Put("tests/Not.A.Demo",null);
            Put("tests/Copied","""{"template":"TopDown"}""");
            Put("Games/Fake","""{"template":"Demo"}""");
            {
                //game.json の種類が Demo のものだけを出し、ゲームの一覧には混ぜない
                Assert.Equal(new[]{new DemoInfo("Crowd","大勢を描く"),new DemoInfo("Plain","Plain")},Workspace.Demos());
                Assert.Equal(new[]{"Fake"},Workspace.Games());
                Assert.False(Workspace.IsDemo("Fake"));
                Assert.Throws<IOException>(()=>Workspace.Inspect("Fake"));
                Assert.Throws<IOException>(()=>Workspace.Inspect("Copied"));
            }
            {
                //素材を自分で持つゲームは、テンプレートの素材なしで開ける
                Put("Games/Original","""{"template":"Own"}""");
                Assert.True(Workspace.Inspect("Original").AssetsAvailable);
                Directory.Delete(Path.Combine(Root,"Games","Original"),true);
            }
            {
                //元の場所のまま開き、編集も元のファイルへ保存する
                Directory.CreateDirectory(Path.Combine(Root,"tests","Crowd","Scenes"));
                Workspace.Save("Crowd","Scenes/Level.json","{}","new");
                var Info=Workspace.Inspect("Crowd");
                Assert.True(Info.AssetsAvailable);
                Assert.Equal(new[]{"Scenes/Level.json"},Info.Files);
                Assert.True(File.Exists(Path.Combine(Root,"tests","Crowd","Scenes","Level.json")));
            }
            {
                //エンジンのソースを直接使うデモではできない操作
                Assert.Throws<InvalidOperationException>(()=>Workspace.UpgradeGameSdk("Crowd"));
                Assert.Throws<InvalidOperationException>(()=>Workspace.BindAssets("Crowd"));
                Assert.Throws<InvalidOperationException>(()=>new Authoring.GameChangeReview(new(Root,Path.Combine(Root,"Games"),null),Workspace,"Crowd"));
                Assert.Throws<IOException>(()=>Workspace.Create("Crowd","TopDown"));
            }
            {
                //同じ名前のゲームがあれば、ゲームを開き、デモは出さない
                Put("Games/Crowd","""{"template":"TopDown"}""");
                Assert.Equal(Path.Combine(Root,"Games","Crowd"),Workspace.GameDirectory("Crowd"));
                Assert.Equal(new[]{"Plain"},Workspace.Demos().Select(Demo=>Demo.Name));
            }
            {
                //リポジトリのデモは、フォルダー名とプロジェクト名が同じで、レベルを持つ
                var Real=new Target(ComponentForms.RepositoryRoot(),Path.Combine(Root,"None"),null);
                Assert.NotEmpty(Real.Demos());
                foreach(var Demo in Real.Demos()){
                    Assert.True(File.Exists(Path.Combine(Real.GameDirectory(Demo.Name),Demo.Name+".csproj")));
                    Assert.Contains(Real.Inspect(Demo.Name).Files,PathName=>PathName.StartsWith("Scenes/Lvl_",StringComparison.Ordinal));
                }
            }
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
            {
                //何も設定していなくても、取り込み素材でないメッシュと同じフォルダーの GLB を出す
                var Choices=Workspace.AnimationClipChoices(Game,"Assets/Anims/Idle.glb",[]);
                Assert.Equal(new[]{"Idle","Run","Walk"},Choices.Select(Choice=>Choice.Label));
            }
        }finally{
            Directory.Delete(Games,true);
        }
    }

    [Fact,Trait("Category","Unit")]public void DataAssets(){
        var Games=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-data-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var Workspace=new Target(ComponentForms.RepositoryRoot(),Games,null);
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Games,Game)).FullName,"game.json"),"{}");
            {
                //素材がなければ空
                Assert.Empty(Workspace.DataAssets(Game));
            }
            {
                //保存した中身を、そのまま読み戻せる
                var Data=JsonNode.Parse("{\"状態\":[{\"名前\":\"見回る\",\"秒\":1.5}]}")!;
                Workspace.SaveDataAsset(Game,"Assets/行動/歩き.json",Data);
                Assert.Equal(new[]{"Assets/行動/歩き.json"},Workspace.DataAssets(Game));
                Assert.True(JsonNode.DeepEquals(Data,Workspace.ReadDataAsset(Game,"Assets/行動/歩き.json")));
            }
            {
                //Assets の外と、JSON でないファイルは扱わない
                Assert.Throws<ArgumentException>(()=>Workspace.ReadDataAsset(Game,"game.json"));
                Assert.Throws<ArgumentException>(()=>Workspace.SaveDataAsset(Game,"Assets/../../x.json",new JsonObject()));
                Assert.Throws<ArgumentException>(()=>Workspace.SaveDataAsset(Game,"Assets/x.txt",new JsonObject()));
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
