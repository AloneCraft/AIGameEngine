using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using CSharpGameEngine.Contracts;

/// <summary>動いている 3D 画面を、プロセスを残したまま新しい版へ替える時間と、替えた後に残るメモリ。</summary>
internal static class SwapProbe {
    private const int Width=1280,Height=720;
    internal static async Task Run(GameWorkspace Workspace,string Game,string Tool,string Host,string Code,string Scene,int Times){
        if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException();}
        var Folder=Workspace.GameDirectory(Game);
        var Dll=Playtest.AssemblyPath(Workspace,Game);
        var Content=Path.GetDirectoryName(Dll)!;
        var SceneText=File.ReadAllText(Path.Combine(Folder,Scene));
        using var Data=JsonDocument.Parse(SceneText);
        var SceneName=Data.RootElement.GetProperty("namespace").GetString()+"."+Data.RootElement.GetProperty("className").GetString();
        var Shader=Path.Combine(Content,"Shaders","Stage.cgeshaderartifact");
        var Name="AIGameEngine.Probe."+Guid.NewGuid().ToString("N");
        using var Image=MemoryMappedFile.CreateNew(Name,RenderPreviewHostProtocol.MaximumImagePixels*4L);
        using var Compiler=new LiveCompiler(Tool,Workspace,Game);
        var Clock=Stopwatch.StartNew();
        using var Client=RenderPreviewHostClient.Start(Host,TimeSpan.FromSeconds(120));
        var Camera=new RenderPreviewCamera{Position=[0,3,-10],Rotation=[0,0,0,1],FovYRadians=1,NearZ=.04f,FarZ=10000};
        Camera.ViewProjection.Values[0]=2f*Height/Width;
        (Camera.ViewProjection.Values[5],Camera.ViewProjection.Values[11],Camera.ViewProjection.Values[15])=(2,1,0);
        var Frame=new RenderPreviewFrame{Camera=Camera,Effects=RenderPreviewEffects.All};
        void Picture(string What,double Before){
            RenderPreviewHostResponse Done;
            var Draws=0;
            do{
                Done=Client.Render(false,Frame);
                Draws++;
            }while(Done.ImageWidth==0&&Draws<2000);
            using var Child=Process.GetProcessById(Client.ProcessId!.Value);
            Console.WriteLine($"{What,-8} 替える {Before,6:0} ms、最初の絵まで {Clock.Elapsed.TotalMilliseconds,6:0} ms（{Draws} コマ）メモリ {Child.PrivateMemorySize64/1048576} MB、残っている古い版 {Done.UnreleasedGames}");
        }
        Client.Open(0,Width,Height,Shader,new(){Camera=Camera},new(){AssemblyPath=Dll,ContentDirectory=Content,SceneName=SceneName,ImageName=Name},SceneText);
        Picture("開く",Clock.Elapsed.TotalMilliseconds);
        var CodeText=File.ReadAllText(Path.Combine(Folder,Code));
        for(var Index=1;Index<=Times;Index++){
            var Built=(await Compiler.Compile(new Dictionary<string,string>{[Code]=CodeText+$"\ninternal static class LatencyProbe{Index}{{}}\n"},default)).Built!;
            Clock.Restart();
            var Memory="AIGameEngine.Code."+Guid.NewGuid().ToString("N");
            using(var Bytes=MemoryMappedFile.CreateNew(Memory,Built.Assembly.Length+Built.Symbols.Length)){
                using(var To=Bytes.CreateViewStream()){
                    To.Write(Built.Assembly);
                    To.Write(Built.Symbols);
                }
                Client.Swap(Width,Height,Shader,new(){Camera=Camera},
                    new(){AssemblyPath=Dll,ContentDirectory=Content,SceneName=SceneName,ImageName=Name,CodeName=Memory,AssemblyLength=Built.Assembly.Length,SymbolsLength=Built.Symbols.Length},SceneText);
            }
            Picture("差し替え "+Index,Clock.Elapsed.TotalMilliseconds);
            await Task.Delay(500);
        }
        await Task.Delay(5000);
        Clock.Restart();
        Picture("5 秒後",0);
        // 参照元を調べる道具をつなぐ間、動かしたまま待つ。
        if(Environment.GetEnvironmentVariable("AIGE_PROBE_WAIT") is { } Seconds){
            Console.WriteLine($"描画のプロセス {Client.ProcessId}");
            await Task.Delay(TimeSpan.FromSeconds(int.Parse(Seconds)));
        }
    }
}
