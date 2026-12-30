using Target=AIGameEngine.Authoring.GameLeftovers;

namespace AIGameEngine.Authoring.Tests;

public sealed class GameLeftovers{
    [Fact,Trait("Category","Unit")]public void Remove(){
        var Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-leftovers-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            string Put(string Name){
                var PathName=Path.Combine(Root,"Games","Sample",Name);
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                File.WriteAllText(PathName,"1234");
                return PathName;
            }
            File.WriteAllText(Path.Combine(Root,"AIGameEngine.slnx"),"");
            Put("game.json");
            Put("Sample.csproj");
            var Workspace=new global::AIGameEngine.Authoring.GameWorkspace(Root,Path.Combine(Root,"Games"),null);
            {
                //まだ何も作っていないゲーム
                Assert.Equal(0,Target.Remove(Workspace,"Sample"));
            }
            var Kept=new[]{Put(".cge/scene.schema.json"),Put(".cge/browser-live/wwwroot/index.html"),Put(".cge/playtests/a/frame.png"),Put("game-view/作者の物.txt")};
            {
                //使わなくなったものと、消している途中のものだけを消す
                Put(".cge/game-view/a/Game.dll");
                Put(".cge/browser-preview/wwwroot/index.html");
                Put(".cge/browser-preview-aot/wwwroot/index.html");
                Put(".cge/removing-1/b.dll");
                Assert.Equal(16,Target.Remove(Workspace,"Sample"));
                Assert.All(Kept,PathName=>Assert.True(File.Exists(PathName),PathName));
                Assert.Equal(["browser-live","playtests"],Directory.GetDirectories(Path.Combine(Root,"Games","Sample",".cge")).Select(Path.GetFileName).Order());
            }
            if(OperatingSystem.IsWindows()){
                //使用中なら、一部だけ消さずにそのまま残し、使い終わったら消す
                var Used=Put(".cge/game-view/Game.dll");
                var Other=Put(".cge/game-view/Other.dll");
                using(File.Open(Used,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    Assert.Equal(0,Target.Remove(Workspace,"Sample"));
                    Assert.True(File.Exists(Used)&&File.Exists(Other));
                }
                //ほかでビルドしていれば、発行の途中かもしれないので触らない
                using(File.Open(Put(".cge/build.lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                    Assert.Equal(0,Target.Remove(Workspace,"Sample"));
                    Assert.True(File.Exists(Used));
                }
                Assert.Equal(8,Target.Remove(Workspace,"Sample"));
            }
        }finally{Directory.Delete(Root,recursive:true);}
    }
}
