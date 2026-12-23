using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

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
  shot ファイル.png           画面を画像にする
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
        var Running=Directory.GetFiles(@"\\.\pipe\").Select(Path.GetFileName).Where(Name=>Name!.StartsWith(Prefix,StringComparison.Ordinal)).ToArray();
        if(Running.Length==0){return Fail("受け口を開いた Studio がありません。start で起動してください。");}
        if(Running.Length>1){return Fail("Studio が複数あります。--pid で指定してください: "+string.Join("、",Running.Select(Name=>Name![Prefix.Length..])));}
        Pid=int.Parse(Running[0]![Prefix.Length..]);
    }
    var Reply=Send(Pid.Value,[.. Line],10_000);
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
    var Studio=Path.Combine(Folder.FullName,"Studio.Desktop","bin","Debug","net10.0-desktop","Studio.Desktop.exe");
    if(!File.Exists(Studio)){return Fail("Studio をビルドしてください: dotnet build Studio.Desktop/Studio.Desktop.csproj");}
    //シェル経由で起動する。出力の受け口を子に引き継ぐと、呼び出し側が Studio の終了まで待たされる。
    var Info=new ProcessStartInfo(Studio){UseShellExecute=true,WorkingDirectory=Folder.FullName};
    Info.ArgumentList.Add("--control");
    foreach(var Option in Options){Info.ArgumentList.Add(Option);}
    using var Child=Process.Start(Info)!;
    var Clock=Stopwatch.StartNew();
    while(Clock.Elapsed<TimeSpan.FromSeconds(90)){
        if(Child.HasExited){return Fail("Studio が終了しました。終了コード "+Child.ExitCode);}
        try{
            if(Send(Child.Id,["ping"],500).Ok){
                Console.WriteLine("pid="+Child.Id);
                return 0;
            }
        }catch(Exception Error)when(Error is IOException or TimeoutException){
            Thread.Sleep(300);
        }
    }
    Child.Kill();
    return Fail("Studio の受け口が開きませんでした。");
}
