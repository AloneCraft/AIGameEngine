using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
namespace AIGameEngine.Authoring;
public sealed record PlaytestResult(string Screenshot,JsonElement Report);
public static class Playtest {
    /// <summary>本物の GPU で描く。省略時の描画装置。</summary>
    public const string Hardware="hardware";
    /// <summary>GPU を使わないソフト描画。GPU のない環境と、GPU による違いの切り分けに使う。</summary>
    public const string Warp="warp";
    public static string AssemblyPath(GameWorkspace Workspace,string Game)=>AssemblyPath(Workspace,Game,"Debug");
    private static string AssemblyPath(GameWorkspace Workspace,string Game,string Configuration){
        var Debug=Path.Combine(Workspace.GameDirectory(Game),"bin",Configuration);
        var PathName=Path.Combine(Debug,"net10.0-windows10.0.19041","win-x64",Game+".dll");
        if(!File.Exists(PathName)){PathName=Path.Combine(Debug,"net10.0-windows10.0.19041.0","win-x64",Game+".dll");}
        return File.Exists(PathName)?PathName:throw new FileNotFoundException("ゲームをビルドしてください。",PathName);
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
        if(!(CursorX>=0&&CursorX<=1&&CursorY>=0&&CursorY<=1)){throw new ArgumentOutOfRangeException(nameof(CursorX),"カーソルは 0～1 の範囲で指定してください。");}
        if(Adapter is not (Hardware or Warp)){throw new ArgumentException("描画装置は hardware か warp を指定してください。",nameof(Adapter));}
        if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException("画像と物理精度を含むプレイテストには Windows の D3D12 が必要です。");}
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
        if(Child.ExitCode!=0||!File.Exists(Image)||!File.Exists(Report)){throw new IOException($"ゲームの実行結果を取得できません。{Child.ExitCode}\n{await Errors}\n{await Output}");}
        using var Parsed=JsonDocument.Parse(await File.ReadAllTextAsync(Report,Token));
        if(Parsed.RootElement.GetProperty("frames").GetInt32()!=Frames){throw new InvalidDataException("指定したフレーム数に達しませんでした。");}
        // 指定と違う描画装置で動いた結果を、合格に数えない。
        if(Parsed.RootElement.GetProperty("isWarp").GetBoolean()!=(Adapter==Warp)){throw new InvalidDataException($"指定した描画装置 {Adapter} で実行されませんでした。 {Report}");}
        if(Parsed.RootElement.GetProperty("d3d12Errors").GetInt32()!=0){throw new InvalidDataException("D3D12 がエラーを報告しました。 "+Report);}
        return new(Image,Parsed.RootElement.Clone());
    }
}
