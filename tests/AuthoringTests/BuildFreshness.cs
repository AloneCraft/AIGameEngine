using Target=AIGameEngine.Authoring.BuildFreshness;

namespace AIGameEngine.Authoring.Tests;

public sealed class BuildFreshness{
    private const string Game="Sample";

    [Fact,Trait("Category","Unit")]public void Check(){
        var Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-fresh-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            string Put(string Name,string Text){
                var PathName=Path.Combine(Root,Name);
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                File.WriteAllText(PathName,Text);
                return PathName;
            }
            Put("AIGameEngine.slnx","");
            Put("src/Runtime/World.cs","class World{}");
            Put("src/Engine/Engine.cs","class Engine{}");
            Put("Games/Sample/game.json","""{"template":"Own"}""");
            Put("Games/Sample/Sample.csproj","""<Project><Import Project="..\..\build\CSharpGameEngine.Game.props" /></Project>""");
            var Code=Put("Games/Sample/遊び/操作.cs","class A{}");
            var Scene=Put("Games/Sample/Scenes/Main.json","{}");
            var Dll=Path.Combine(Root,"Games","Sample","bin","Sample.dll");
            var Workspace=new global::AIGameEngine.Authoring.GameWorkspace(Root,Path.Combine(Root,"Games"),null);
            BuildNeed Now()=>new Target(Workspace,Game).Check(Dll);
            {
                //まだビルドしていない
                Assert.Equal(BuildNeed.Full,Now());
                Assert.Equal(BuildNeed.Full,new Target(Workspace,Game).Check(null));
            }
            Put("Games/Sample/bin/Sample.dll","built");
            {
                //ほかの道具で作ったビルドも、すべてのファイルより新しければ使う
                Assert.Equal(BuildNeed.None,Now());
                Assert.Equal(BuildNeed.None,Now());
            }
            {
                //時刻だけが変わっても、中身が同じなら作り直さない
                File.SetLastWriteTimeUtc(Code,DateTime.UtcNow.AddMinutes(1));
                Assert.Equal(BuildNeed.None,Now());
            }
            {
                //中身の変化を、することの多い方で答える
                File.WriteAllText(Scene,"[]");
                File.SetLastWriteTimeUtc(Scene,DateTime.UtcNow.AddMinutes(1));
                Assert.Equal(BuildNeed.Scene,Now());
                File.WriteAllText(Code,"class B{}");
                File.SetLastWriteTimeUtc(Code,DateTime.UtcNow.AddMinutes(2));
                Assert.Equal(BuildNeed.Code,Now());
                File.WriteAllText(Code,"class A{}");
                Assert.Equal(BuildNeed.Scene,Now());
                File.WriteAllText(Scene,"{}");
                Assert.Equal(BuildNeed.None,Now());
            }
            {
                //増減したファイルも数え、ゲームに入らないファイルは数えない
                foreach(var (Name,Need) in new[]{("Games/Sample/New.cs",BuildNeed.Code),("Games/Sample/Assets/絵.png",BuildNeed.Full),("Games/Sample/画面/1.png",BuildNeed.None),("Games/Sample/.cge/x.cs",BuildNeed.None),
                    ("Games/Sample/obj/x.cs",BuildNeed.None),("src/Runtime/New.cs",BuildNeed.Code),("src/Engine/New.cs",BuildNeed.Full),("src/Engine/obj/x.cs",BuildNeed.None),("src/Runtime/Portable/x.json",BuildNeed.Full)}){
                    var Added=Put(Name,"x");
                    Assert.Equal((Name,Need),(Name,Now()));
                    File.Delete(Added);
                }
                Assert.Equal(BuildNeed.None,Now());
                File.Delete(Scene);
                Assert.Equal(BuildNeed.Scene,Now());
                Put("Games/Sample/Scenes/Main.json","{}");
            }
            {
                //ビルドの途中に変わったファイルを、見落とさない
                var Before=new Target(Workspace,Game).Take();
                File.WriteAllText(Code,"class Late{}");
                Put("Games/Sample/bin/Sample.dll","built again");
                new Target(Workspace,Game).Save(Before,Dll);
                Assert.Equal(BuildNeed.Code,Now());
            }
            {
                //記録が壊れていたら、時刻だけで比べ直す
                File.WriteAllText(Path.Combine(Root,"Games","Sample",".cge","build-state.json"),"{");
                Assert.Equal(BuildNeed.None,Now());
                File.WriteAllText(Path.Combine(Root,"Games","Sample",".cge","build-state.json"),"{");
                File.SetLastWriteTimeUtc(Code,DateTime.UtcNow.AddMinutes(3));
                Assert.Equal(BuildNeed.Full,Now());
            }
        }finally{Directory.Delete(Root,true);}
    }
}
