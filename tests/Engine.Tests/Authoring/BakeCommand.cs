using AIGameEngine.Authoring;
using Target=AIGameEngine.Authoring.BakeCommand;

namespace AIGameEngine.Authoring.Tests;

public sealed class BakeCommand:IDisposable{
    private readonly string Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-bake-command-"+Guid.NewGuid().ToString("N"))).FullName;
    public void Dispose()=>Directory.Delete(this.Root,true);
    private string Put(string Name,string Text=""){
        var PathName=Path.Combine(this.Root,Name);
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        File.WriteAllText(PathName,Text);
        return PathName;
    }
    [Fact,Trait("Category","Unit")]public void Read(){
        var Built=Path.Combine(this.Root,"bin","Debug","win-x64");
        var Folder=Path.Combine(this.Root,"obj","Debug","win-x64","cge-navigation");
        Target? Now()=>Target.Read(this.Root,Built,"CgeCookNavigation");
        //古い SDK で作ったゲームには、命令がない
        Assert.Null(Now());
        var (Tool,Module)=(this.Put("道具/Cook.Cli.dll"),this.Put("道具/Navigation.Cook.dll"));
        void Keep(string To)=>this.Put("obj/Debug/win-x64/cge-navigation.command.txt",string.Join('\n',Tool,Module,To,"each","--project",this.Root));
        Keep(Folder);
        Assert.NotNull(Now());
        //道具は、焼き込みの仕事を --cook の後ろで受け取る。付けないと、知らない命令として止まる
        Assert.Equal([Tool,"--cook","cook",Module,"場面.json",Folder,"--project",this.Root],Now()!.Arguments("場面.json"));
        //消すフォルダーが決まった場所でなければ使わない
        Keep(this.Root);
        Assert.Null(Now());
        //道具が消えていたら、普通の道で作り直す
        Keep(Folder);
        File.Delete(Module);
        Assert.Null(Now());
    }
    [Fact,Trait("Category","Unit")]public void Scenes(){
        Assert.Empty(Target.Scenes(this.Root,"部品"));
        this.Put("Scenes/街.json","""{"type":"部品"}""");
        this.Put("Scenes/奥/置く.json","""{"scene":"街"}""");
        this.Put("Scenes/関係ない.json","{}");
        Assert.Equal(["街.json","置く.json"],Target.Scenes(this.Root,"部品").Select(Item=>Path.GetFileName(Item)));
    }
}
