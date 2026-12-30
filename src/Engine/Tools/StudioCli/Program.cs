using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace AIGameEngine.StudioCli;

internal static class StudioCliEntry{
    internal static int RunMain(string[] args){
const string Prefix="aigameengine-studio-";
const string Usage="""
使い方: StudioCli 命令 [引数] [--pid 番号]
  start [--games フォルダー] [--assets フォルダー]   Studio を受け口つきで起動する
  list [--all]              触れる部品の一覧（--all は文字も）
  commands                  Studio の操作の一覧
  run 操作名                操作を実行する（例: run 地図を編集）
  click 名前か#番号          部品を押す、一覧の行を選ぶ
  set 名前か#番号 値          入力欄、数、選択肢、切り替えに値を入れる
  cell x y [x2 y2]          地図のマスを、今の道具で押す（4 つならドラッグ）
  key 名前 [--ctrl]          地図エディタにキーを送る（Up、Down、Left、Right、Z など）
  status                    状態の文を読む
  size 幅 高さ               窓の大きさを変える
  shot ファイル.png           画面を画像にする
  games                     開けるゲームの一覧
  open-game 名前            指定したゲームを開く
  files [検索語]            現在のゲームのファイル一覧
  open-file パス            指定したファイルやシーンを開く
  scene-info                現在のシーンの描画・警告状態を JSON で読む
  nodes                     アウトライナーのノード一覧
  select-node ID            指定したノードを選んで詳細を表示する
  prompt 依頼文             AI チャットにプロンプトを送る（非同期）
  prompt-wait 依頼文        AI チャットにプロンプトを送り、完了またはレビュー待ちまで待機する
  ai-state                  AI の進捗・レビュー状態・履歴を JSON で読む
  ai-apply / ai-reject      レビュー待ちの AI 変更を承認／却下する
  stop [--discard]          Studio を閉じる
""";

Console.OutputEncoding=new UTF8Encoding(false);
var Line=args.ToList();
int? Pid=null;
var At=Line.IndexOf("--pid");
if(At>=0){
    if(At+1>=Line.Count||!int.TryParse(Line[At+1],out var Number)){return Fail("--pid の後に番号を指定してください。");}
    Pid=Number;
    Line.RemoveRange(At,2);
}
if(Line.Count==0||Line[0] is "help" or "--help"){
    Console.WriteLine(Usage);
    return Line.Count==0?2:0;
}
try{
    if(Line[0]=="start"){return Start(Line.Skip(1).ToArray());}
    if(Line[0]=="shot"&&Line.Count==2){Line[1]=Path.GetFullPath(Line[1]);}
    if(Pid is null){
        var Running=FindRunning();
        if(Running.Length==0){return Fail("受け口を開いた Studio がありません。start で起動してください。");}
        if(Running.Length>1){return Fail("Studio が複数あります。--pid で指定してください: "+string.Join("、",Running));}
        Pid=Running[0];
    }
    if(Line[0]=="prompt-wait"){
        if(Line.Count<2){return Fail("依頼文を指定してください。");}
        var SendReply=Send(Pid.Value,["prompt",.. Line.Skip(1)],25_000);
        if(!SendReply.Ok){return Fail(SendReply.Text);}
        var Deadline=DateTime.UtcNow.AddMinutes(3);
        while(DateTime.UtcNow<Deadline){
            Thread.Sleep(1000);
            var State=Send(Pid.Value,["ai-state"],25_000);
            if(!State.Ok){return Fail(State.Text);}
            using var Doc=JsonDocument.Parse(State.Text);
            var Working=Doc.RootElement.GetProperty("working").GetBoolean();
            var ReviewPending=Doc.RootElement.GetProperty("reviewPending").GetBoolean();
            if(ReviewPending||!Working){
                Console.WriteLine(State.Text);
                return 0;
            }
        }
        return Fail("AI 応答がタイムアウトしました。");
    }
    var Reply=Send(Pid.Value,[.. Line],25_000);
    if(!Reply.Ok){return Fail(Reply.Text);}
    Console.WriteLine(Reply.Text);
    return 0;
}catch(Exception Error)when(Error is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or JsonException){
    return Fail(Error.Message);
}

static int Fail(string Message){
    Console.Error.WriteLine(Message);
    return 1;
}

/// <summary>受け口を開いている Studio の番号。Windows 以外の .NET では、名前付きパイプは一時フォルダーのソケットになる。</summary>
static int[] FindRunning(){
    if(OperatingSystem.IsWindows()){
        return [.. Directory.GetFiles(@"\\.\pipe\").Select(Path.GetFileName).Where(Name=>Name!.StartsWith(Prefix,StringComparison.Ordinal)).Select(Name=>int.Parse(Name![Prefix.Length..]))];
    }
    const string Socket="CoreFxPipe_"+Prefix;
    //強制終了した Studio はソケットを残すので、動いている物だけを数える。
    return [.. Directory.GetFiles(Path.GetTempPath(),Socket+"*").Select(Name=>int.Parse(Path.GetFileName(Name)[Socket.Length..])).Where(IsAlive)];
}

static bool IsAlive(int Pid){
    try{
        using var Found=Process.GetProcessById(Pid);
        if(Found.HasExited){return false;}
        //コンテナーでは、終わったプロセスが後始末されずに番号だけ残ることがある。状態は、名前を囲む括弧の次にある。
        if(!OperatingSystem.IsLinux()){return true;}
        var State=File.ReadAllText($"/proc/{Pid}/stat");
        return State[State.LastIndexOf(')')+2]!='Z';
    }catch(Exception Error)when(Error is ArgumentException or IOException){
        return false;
    }
}

static (bool Ok,string Text) Send(int Pid,string[] Command,int ConnectMilliseconds){
    using var Pipe=new NamedPipeClientStream(".",Prefix+Pid,PipeDirection.InOut,PipeOptions.CurrentUserOnly);
    Pipe.Connect(ConnectMilliseconds);
    var Bytes=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Command)+"\n");
    Pipe.Write(Bytes);
    Pipe.Flush();
    using var Reader=new StreamReader(Pipe,Encoding.UTF8);
    using var Reply=JsonDocument.Parse(Reader.ReadLine()??throw new IOException("Studio から返事がありません。"));
    return (Reply.RootElement.GetProperty("ok").GetBoolean(),Reply.RootElement.GetProperty("text").GetString()??"");
}

static int Start(string[] Options){
    var Folder=new DirectoryInfo(AppContext.BaseDirectory);
    while(Folder is not null&&!File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){Folder=Folder.Parent;}
    if(Folder is null){return Fail("AIGameEngine.slnx が見つかりません。");}
    var Studio=Path.Combine(Folder.FullName,"Studio.Desktop","bin","Debug",OperatingSystem.IsWindows()?"Studio.Desktop.exe":"Studio.Desktop");
    if(!File.Exists(Studio)){return Fail("Studio をビルドしてください: dotnet build Studio.Desktop/Studio.Desktop.csproj");}
    Process? Screen=null;
    if(OperatingSystem.IsLinux()&&string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))){
        Screen=StartScreen();
        if(Screen is null){return Fail("画面がありません。DISPLAY を指定するか、仮の画面の Xvfb を入れてください。");}
    }
    using var Child=Process.Start(StudioInfo(Folder.FullName,Studio,Options))!;
    var Reason=WaitReady(Child);
    if(Reason is null){
        Console.WriteLine("pid="+Child.Id);
        return 0;
    }
    Screen?.Kill();
    var Log=Path.Combine(LogFolder(Folder.FullName),Child.Id+".log");
    if(File.Exists(Log)){
        var Text=File.ReadAllText(Log).Trim();
        if(Text.Contains("wgpuInstanceCreateSurface",StringComparison.Ordinal)){Reason+="\n描画のドライバーがありません。Vulkan のドライバーを入れてください（Ubuntu では mesa-vulkan-drivers）。";}
        if(Text.Length>0){Reason+="\n記録: "+Log+"\n"+string.Join('\n',Text.Split('\n').TakeLast(10));}
    }
    return Fail(Reason);
}

/// <summary>受け口が開けば null、開かなければ理由を返す。</summary>
static string? WaitReady(Process Child){
    var Clock=Stopwatch.StartNew();
    while(Clock.Elapsed<TimeSpan.FromSeconds(90)){
        if(Child.HasExited){return "Studio が終了しました。終了コード "+Child.ExitCode;}
        try{
            if(Send(Child.Id,["ping"],500).Ok){return null;}
        }catch(Exception Error)when(Error is IOException or TimeoutException){
            Thread.Sleep(300);
        }
    }
    Child.Kill();
    return "Studio の受け口が開きませんでした。";
}

/// <summary>出力の受け口を子に引き継ぐと、呼び出し側が Studio の終了まで待たされるので、シェル経由で切り離す。</summary>
static ProcessStartInfo StudioInfo(string Root,string Studio,string[] Options){
    ProcessStartInfo Info;
    if(OperatingSystem.IsWindows()){
        Info=new ProcessStartInfo(Studio){UseShellExecute=true,WorkingDirectory=Root};
    }else{
        //exec で置き換えるので、シェルの番号（$$）がそのまま Studio の番号になる。
        Info=new ProcessStartInfo("/bin/sh"){UseShellExecute=false,WorkingDirectory=Root};
        Directory.CreateDirectory(LogFolder(Root));
        foreach(var Part in new[]{"-c","Log=\"$1/$$.log\"; shift; exec \"$@\" </dev/null >\"$Log\" 2>&1","sh",LogFolder(Root),Studio}){Info.ArgumentList.Add(Part);}
        //公式の導入スクリプトで入れた .NET は決まった場所に無いので、この CLI が使っている場所を教える。
        if(!Info.Environment.ContainsKey("DOTNET_ROOT")){
            Info.Environment["DOTNET_ROOT"]=Path.GetFullPath(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(),"..","..",".."));
        }
    }
    Info.ArgumentList.Add("--control");
    foreach(var Option in Options){Info.ArgumentList.Add(Option);}
    return Info;
}

static string LogFolder(string Root)=>Path.Combine(Root,".artifacts","studio-cli");

/// <summary>仮の画面を開き、このプロセスの <c>DISPLAY</c> に入れる。最後の窓が閉じると、仮の画面も自分で終わる。</summary>
static Process? StartScreen(){
    var Info=new ProcessStartInfo("/bin/sh"){UseShellExecute=false,RedirectStandardOutput=true};
    Info.ArgumentList.Add("-c");
    //Studio は起動の途中で画面との接続を一度切るので、終わるまでに 10 秒の猶予を付ける。
    Info.ArgumentList.Add("exec Xvfb -displayfd 1 -screen 0 1920x1200x24 -nolisten tcp -terminate 10 </dev/null 2>/dev/null");
    var Screen=Process.Start(Info)!;
    var Number=Screen.StandardOutput.ReadLine();
    if(string.IsNullOrEmpty(Number)){return null;}
    Environment.SetEnvironmentVariable("DISPLAY",":"+Number);
    return Screen;
}
    }
}
