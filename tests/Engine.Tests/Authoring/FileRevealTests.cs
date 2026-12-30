using Target=AIGameEngine.Studio.FileReveal;

namespace AIGameEngine.Authoring.Tests;

public sealed class FileRevealTests{
    [Fact,Trait("Category","Unit")]public void ResolveTargetPath(){
        var Root=Path.Combine(Path.GetTempPath(),"aige-file-reveal-test");
        Assert.Equal(Path.GetFullPath(Root),Target.ResolveTargetPath(Root,null));
        Assert.Equal(Path.GetFullPath(Root),Target.ResolveTargetPath(Root,""));
        Assert.Equal(Path.GetFullPath(Path.Combine(Root,"Scenes","UE","足す音.json")),
            Target.ResolveTargetPath(Root,"Scenes/UE/足す音.json"));
        Assert.Throws<InvalidOperationException>(()=>Target.ResolveTargetPath(Root,"../outside.json"));
        Assert.Throws<InvalidOperationException>(()=>Target.ResolveTargetPath(Root,"Scenes/../../outside.json"));
        Assert.Throws<InvalidOperationException>(()=>Target.ResolveTargetPath(Root,Path.GetFullPath(Path.Combine(Root,"Scenes","a.json"))));
    }

    [Fact,Trait("Category","Unit")]public void BuildCommands(){
        var (WinFile,WinArgs)=Target.BuildWindowsCommand(@"G:\Games\CLI 試作\Scenes\足す音.json",IsDirectory:false);
        Assert.Equal("explorer.exe",WinFile);
        Assert.Equal("/select,\"G:\\Games\\CLI 試作\\Scenes\\足す音.json\"",WinArgs);

        var (WinDirFile,WinDirArgs)=Target.BuildWindowsCommand(@"G:\Games\CLI 試作",IsDirectory:true);
        Assert.Equal("explorer.exe",WinDirFile);
        Assert.Equal("\"G:\\Games\\CLI 試作\"",WinDirArgs);

        var (MacFile,MacArgs)=Target.BuildUnixCommand("/tmp/game/Scenes/a.json",IsDirectory:false,IsMac:true);
        Assert.Equal("open",MacFile);
        Assert.Equal(["-R","/tmp/game/Scenes/a.json"],MacArgs);

        var (LinuxFile,LinuxArgs)=Target.BuildUnixCommand("/tmp/game/Scenes/a.json",IsDirectory:false,IsMac:false);
        Assert.Equal("xdg-open",LinuxFile);
        Assert.Equal(["/tmp/game/Scenes"],LinuxArgs);

        var (_,LinuxDirArgs)=Target.BuildUnixCommand("/tmp/game/Scenes",IsDirectory:true,IsMac:false);
        Assert.Equal(["/tmp/game/Scenes"],LinuxDirArgs);
    }
}
