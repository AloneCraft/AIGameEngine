using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring;
public sealed record PlaytestResult(string Screenshot,JsonElement Report);
public static class Playtest{
    /// <summary>本物の GPU で描く。省略時の描画装置。</summary>
    public const string Hardware="hardware";
    /// <summary>GPU を使わないソフト描画。GPU のない環境と、GPU による違いの切り分けに使う。</summary>
    public const string Warp="warp";
    public static string AssemblyPath(GameWorkspace Workspace,string Game)=>AssemblyPath(Workspace,Game,"Debug");
    private static string AssemblyPath(GameWorkspace Workspace,string Game,string Configuration){
        var Debug=Path.Combine(Workspace.GameDirectory(Game),"bin",Configuration);
        var PathName=Path.Combine(Debug,"net10.0-windows10.0.19041","win-x64",Game+".dll");
        if(!File.Exists(PathName)){PathName=Path.Combine(Debug,"net10.0-windows10.0.19041.0","win-x64",Game+".dll");}
        return File.Exists(PathName)?PathName:throw new FileNotFoundException(T("ゲームをビルドしてください。","Build the game.","Compile el juego.","请构建游戏。","게임을 빌드하세요."),PathName);
    }
    public static Task<PlaytestResult> Run(GameWorkspace Workspace,string Game,int Frames,string Input,CancellationToken Token)=>
        Run(Workspace,Game,Frames,Input,0.5f,0.5f,Token);
    public static Task<PlaytestResult> Run(GameWorkspace Workspace,string Game,int Frames,string Input,float CursorX,float CursorY,CancellationToken Token)=>
        Run(Workspace,Game,Frames,Input,CursorX,CursorY,Hardware,Token);
    public static async Task<PlaytestResult> Run(GameWorkspace Workspace,string Game,int Frames,string Input,float CursorX,float CursorY,string Adapter,CancellationToken Token)=>
        await Run(Workspace,Game,Frames,Input,CursorX,CursorY,Adapter,Release:false,null,Token);
    /// <param name="Release">先に組み立ててある、最適化した版を動かすか。false なら Debug 版を組み立ててから動かす。</param>
    /// <param name="Variables">ゲームに渡す環境変数。</param>
    internal static async Task<PlaytestResult> Run(GameWorkspace Workspace,string Game,int Frames,string Input,float CursorX,float CursorY,string Adapter,bool Release,IReadOnlyDictionary<string,string>? Variables,CancellationToken Token){
        if(Frames is <1 or >600){throw new ArgumentOutOfRangeException(nameof(Frames));}
        if(!(CursorX>=0&&CursorX<=1&&CursorY>=0&&CursorY<=1)){throw new ArgumentOutOfRangeException(nameof(CursorX),T("カーソルは 0～1 の範囲で指定してください。","Specify the cursor in the range 0–1.","Indique el cursor entre 0 y 1.","光标请指定在 0～1 范围内。","커서는 0~1 범위로 지정하세요."));}
        if(Adapter is not (Hardware or Warp)){throw new ArgumentException(T("描画装置は hardware か warp を指定してください。","Specify hardware or warp as the renderer.","Indique hardware o warp como renderizador.","渲染设备请指定 hardware 或 warp。","렌더링 장치는 hardware나 warp를 지정하세요."),nameof(Adapter));}
        if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException(T("画像と物理精度を含むプレイテストには Windows の D3D12 が必要です。","Playtests with images and physics precision require D3D12 on Windows.","Las pruebas con imágenes y precisión física requieren D3D12 en Windows.","包含图像和物理精度的试玩需要 Windows 的 D3D12。","이미지와 물리 정밀도를 포함한 시연에는 Windows의 D3D12가 필요합니다."));}
        if(!Release){
            var Build=await Workspace.Build(Game,Token);
            if(Build.ExitCode!=0){throw new InvalidOperationException(Build.Output);}
        }
        var Dll=AssemblyPath(Workspace,Game,Release?"Release":"Debug");
        var Dir=Directory.CreateDirectory(Path.Combine(Workspace.GameDirectory(Game),".cge","playtests",Guid.NewGuid().ToString("N"))).FullName;
        var Image=Path.Combine(Dir,"frame.png");var Report=Path.Combine(Dir,"report.json");
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Path.GetDirectoryName(Dll)!,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        Info.ArgumentList.Add(Dll);
        Info.Environment["CGE_AUTOMATION_FRAMES"]=Frames.ToString(CultureInfo.InvariantCulture);
        Info.Environment["CGE_AUTOMATION_INPUT"]=Input;
        Info.Environment["CGE_AUTOMATION_CURSOR"]=FormattableString.Invariant($"{CursorX},{CursorY}");
        Info.Environment["CGE_AUTOMATION_REPORT"]=Report;
        Info.Environment["CGE_AUTOMATION_CAPTURE"]=Image;
        Info.Environment["CGE_GRAPHICS_ADAPTER"]=Adapter;
        foreach(var (Name,Value) in Variables??new Dictionary<string,string>()){Info.Environment[Name]=Value;}
        using var Child=Process.Start(Info)!;
        var Errors=Child.StandardError.ReadToEndAsync();var Output=Child.StandardOutput.ReadToEndAsync();
        using var Limit=CancellationTokenSource.CreateLinkedTokenSource(Token);Limit.CancelAfter(TimeSpan.FromMinutes(5));
        using var Stopping=Child.KillWith(Limit.Token);
        try{await Child.WaitForExitAsync(Limit.Token);}finally{if(!Child.HasExited){Child.Kill(true);await Child.WaitForExitAsync();}}
        if(Child.ExitCode!=0||!File.Exists(Image)||!File.Exists(Report)){throw new IOException(T($"ゲームの実行結果を取得できません。{Child.ExitCode}\n{await Errors}\n{await Output}",$"Cannot get the game's run result. {Child.ExitCode}\n{await Errors}\n{await Output}",$"No se puede obtener el resultado de ejecución del juego. {Child.ExitCode}\n{await Errors}\n{await Output}",$"无法取得游戏的运行结果。{Child.ExitCode}\n{await Errors}\n{await Output}",$"게임 실행 결과를 가져올 수 없습니다. {Child.ExitCode}\n{await Errors}\n{await Output}"));}
        using var Parsed=JsonDocument.Parse(await File.ReadAllTextAsync(Report,Token));
        if(Parsed.RootElement.GetProperty("frames").GetInt32()!=Frames){throw new InvalidDataException(T("指定したフレーム数に達しませんでした。","The requested number of frames was not reached.","No se alcanzó el número de fotogramas indicado.","未达到指定的帧数。","지정한 프레임 수에 도달하지 못했습니다."));}
        // 指定と違う描画装置で動いた結果を、合格に数えない。
        if(Parsed.RootElement.GetProperty("isWarp").GetBoolean()!=(Adapter==Warp)){throw new InvalidDataException(T($"指定した描画装置 {Adapter} で実行されませんでした。 {Report}",$"Did not run on the requested renderer {Adapter}. {Report}",$"No se ejecutó en el renderizador {Adapter}. {Report}",$"未在指定的渲染设备 {Adapter} 上运行。{Report}",$"지정한 렌더링 장치 {Adapter}에서 실행되지 않았습니다. {Report}"));}
        if(Parsed.RootElement.GetProperty("d3d12Errors").GetInt32()!=0){throw new InvalidDataException(T("D3D12 がエラーを報告しました。 ","D3D12 reported an error. ","D3D12 notificó un error. ","D3D12 报告了错误。","D3D12가 오류를 보고했습니다. ")+Report);}
        return new(Image,Parsed.RootElement.Clone());
    }
}
