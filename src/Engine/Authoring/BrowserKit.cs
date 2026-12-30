using System.Diagnostics;
using System.Text;

namespace AIGameEngine.Authoring;

/// <summary>
/// ブラウザー版 Studio の「実行」に要る物を、ゲームの <c>.cge/browser-kit</c> にまとめる。
/// 中身は、発行したブラウザー用の土台と、ブラウザーの中でコンパイルするための材料。
/// </summary>
public static class BrowserKit{
    /// <summary>束を置くフォルダー。</summary>
    public static string Folder(GameWorkspace Workspace,string Name)=>Path.Combine(Workspace.GameDirectory(Name),".cge","browser-kit");

    /// <param name="Tool">AIGameEngine.GameCompiler.dll の場所。</param>
    public static async Task<BuildResult> Make(string Tool,GameWorkspace Workspace,string Name,CancellationToken Token){
        var Published=await Workspace.PublishBrowserLive(Name,Token);
        if(Published.ExitCode!=0){return Published;}
        using var Compiler=new LiveCompiler(Tool,Workspace,Name,LivePlatform.Browser);
        var Info=new ProcessStartInfo("dotnet"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        var KitArgs=string.Equals(Path.GetFileNameWithoutExtension(Tool),"Studio.Desktop",StringComparison.OrdinalIgnoreCase)
            ?(string[])[Tool,"--game-compiler","--browser-kit",await Compiler.Arguments(Token),Workspace.GameDirectory(Name),Workspace.EngineRoot,Workspace.BrowserLiveRoot(Name),Folder(Workspace,Name),..BuildFreshness.Bakes.Select(Item=>Item.Part)]
            :(string[])[Tool,"--browser-kit",await Compiler.Arguments(Token),Workspace.GameDirectory(Name),Workspace.EngineRoot,Workspace.BrowserLiveRoot(Name),Folder(Workspace,Name),..BuildFreshness.Bakes.Select(Item=>Item.Part)];
        foreach(var Item in KitArgs){
            Info.ArgumentList.Add(Item);
        }
        using var Child=ChildProcess.Start(Info,Token,out var Stopping);
        using var Registered=Stopping;
        var (Out,Error)=(Child.StandardOutput.ReadToEndAsync(CancellationToken.None),Child.StandardError.ReadToEndAsync(CancellationToken.None));
        await Child.WaitForExitAsync(CancellationToken.None);
        Token.ThrowIfCancellationRequested();
        return new(Child.ExitCode,Published.Output+await Out+await Error);
    }
}
