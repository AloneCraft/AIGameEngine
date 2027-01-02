using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.StudioCli;

internal static class StudioCliEntry{
    internal static int RunMain(string[] args){
const string Prefix="aigameengine-studio-";
var Usage=T(
"""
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
""",
"""
Usage: StudioCli command [arguments] [--pid number]
  start [--games folder] [--assets folder] Start Studio with a control endpoint
  list [--all]               List components you can operate (--all includes text)
  commands                   List Studio actions
  run <action>               Run an action (e.g. run "Edit map")
  click <name or #n>         Press a component or select a list row
  set <name or #n> <value>   Put a value into an input, number, choice or toggle
  cell x y [x2 y2]           Press map cells with the current tool (4 numbers drag)
  key <name> [--ctrl]        Send a key to the map editor (Up, Down, Left, Right, Z, ...)
  status                     Read the status text
  size <width> <height>      Resize the window
  shot <file.png>            Save the screen as an image
  games                      List games that can be opened
  open-game <name>           Open the given game
  files [query]              List files of the current game
  open-file <path>           Open the given file or scene
  scene-info                 Read the drawing and warning state of the scene as JSON
  nodes                      List Outliner nodes
  select-node ID             Select the node and show its details
  prompt <request>           Send a prompt to the AI chat (asynchronous)
  prompt-wait <request>      Send a prompt and wait until it completes or awaits review
  ai-state                   Read AI progress, review state and history as JSON
  ai-apply / ai-reject       Approve or reject AI changes awaiting review
  stop [--discard]           Close Studio
""",
"""
Uso: StudioCli orden [argumentos] [--pid número]
  start [--games carpeta] [--assets carpeta] Arranca Studio con un puerto de control
  list [--all]               Lista los componentes manejables (--all incluye el texto)
  commands                   Lista las acciones de Studio
  run <acción>               Ejecuta una acción (p. ej. run "Editar mapa")
  click <nombre o #n>        Pulsa un componente o elige una fila
  set <nombre o #n> <valor>  Pone un valor en un campo, número, opción o conmutador
  cell x y [x2 y2]           Pulsa casillas del mapa con la herramienta actual (4 números arrastran)
  key <nombre> [--ctrl]      Envía una tecla al editor de mapas (Up, Down, Left, Right, Z, etc.)
  status                     Lee el texto de estado
  size <ancho> <alto>        Cambia el tamaño de la ventana
  shot <archivo.png>         Guarda la pantalla como imagen
  games                      Lista los juegos que se pueden abrir
  open-game <nombre>         Abre el juego indicado
  files [búsqueda]           Lista los archivos del juego actual
  open-file <ruta>           Abre el archivo o la escena indicados
  scene-info                 Lee en JSON el dibujo y los avisos de la escena
  nodes                      Lista los nodos del esquema
  select-node ID             Selecciona el nodo y muestra sus detalles
  prompt <petición>          Envía una petición al chat de IA (asíncrono)
  prompt-wait <petición>     Envía la petición y espera a que termine o pida revisión
  ai-state                   Lee en JSON el progreso, la revisión y el historial de la IA
  ai-apply / ai-reject       Aprueba o rechaza los cambios de IA pendientes
  stop [--discard]           Cierra Studio
""",
"""
用法: StudioCli 命令 [参数] [--pid 编号]
  start [--games 文件夹] [--assets 文件夹] 启动带控制接口的 Studio
  list [--all]               列出可操作的组件（--all 包括文字）
  commands                   列出 Studio 的操作
  run 操作名                    执行操作（例: run 编辑地图）
  click 名称或#编号               点击组件或选择列表行
  set 名称或#编号 值               向输入框、数值、选项或开关填值
  cell x y [x2 y2]           用当前工具按地图格子（4 个数为拖动）
  key 名称 [--ctrl]            向地图编辑器发送按键（Up、Down、Left、Right、Z 等）
  status                     读取状态文字
  size 宽 高                   改变窗口大小
  shot 文件.png                把画面保存为图片
  games                      列出可打开的游戏
  open-game 名称               打开指定游戏
  files [搜索词]                列出当前游戏的文件
  open-file 路径               打开指定文件或场景
  scene-info                 以 JSON 读取当前场景的绘制与警告状态
  nodes                      列出大纲节点
  select-node ID             选择指定节点并显示详情
  prompt 请求                  向 AI 聊天发送提示（异步）
  prompt-wait 请求             发送提示并等待完成或进入待审核
  ai-state                   以 JSON 读取 AI 进度、审核状态和历史
  ai-apply / ai-reject       批准/拒绝待审核的 AI 更改
  stop [--discard]           关闭 Studio
""",
"""
사용법: StudioCli 명령 [인수] [--pid 번호]
  start [--games 폴더] [--assets 폴더] 접수구를 붙여 Studio를 실행
  list [--all]               조작할 수 있는 컴포넌트 목록(--all은 글자도)
  commands                   Studio의 작업 목록
  run 작업이름                   작업 실행(예: run 지도 편집)
  click 이름 또는 #번호            컴포넌트를 누르거나 목록의 행을 선택
  set 이름 또는 #번호 값            입력란, 숫자, 선택지, 전환에 값 넣기
  cell x y [x2 y2]           지금 도구로 지도 칸 누르기(4개면 드래그)
  key 이름 [--ctrl]            지도 편집기에 키 보내기(Up, Down, Left, Right, Z 등)
  status                     상태 글 읽기
  size 너비 높이                 창 크기 바꾸기
  shot 파일.png                화면을 그림으로 저장
  games                      열 수 있는 게임 목록
  open-game 이름               지정한 게임 열기
  files [검색어]                현재 게임의 파일 목록
  open-file 경로               지정한 파일이나 씬 열기
  scene-info                 현재 씬의 그리기·경고 상태를 JSON으로 읽기
  nodes                      아웃라이너의 노드 목록
  select-node ID             지정한 노드를 선택해 상세 표시
  prompt 요청문                 AI 채팅에 프롬프트 보내기(비동기)
  prompt-wait 요청문            프롬프트를 보내고 완료나 검토 대기까지 기다림
  ai-state                   AI 진행·검토 상태·기록을 JSON으로 읽기
  ai-apply / ai-reject       검토 대기 중인 AI 변경 승인/거부
  stop [--discard]           Studio 닫기
""");

Console.OutputEncoding=new UTF8Encoding(false);
var Line=args.ToList();
int? Pid=null;
var At=Line.IndexOf("--pid");
if(At>=0){
    if(At+1>=Line.Count||!int.TryParse(Line[At+1],out var Number)){return Fail(T("--pid の後に番号を指定してください。","Specify a number after --pid.","Indique un número después de --pid.","请在 --pid 后指定编号。","--pid 뒤에 번호를 지정하세요."));}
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
        if(Running.Length==0){return Fail(T("受け口を開いた Studio がありません。start で起動してください。","No Studio with an open endpoint. Start one with start.","No hay ningún Studio con el puerto abierto. Arránquelo con start.","没有开启接口的 Studio。请用 start 启动。","접수구를 연 Studio가 없습니다. start로 실행하세요."));}
        if(Running.Length>1){return Fail(T("Studio が複数あります。--pid で指定してください: ","Several Studios are running. Specify one with --pid: ","Hay varios Studio. Indique uno con --pid: ","有多个 Studio。请用 --pid 指定：","Studio가 여러 개 있습니다. --pid로 지정하세요: ")+string.Join(T("、",", ",", ","、",", "),Running));}
        Pid=Running[0];
    }
    if(Line[0]=="prompt-wait"){
        if(Line.Count<2){return Fail(T("依頼文を指定してください。","Specify the request text.","Indique el texto de la petición.","请指定请求内容。","요청 문장을 지정하세요."));}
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
        return Fail(T("AI 応答がタイムアウトしました。","The AI response timed out.","Se agotó el tiempo de espera de la IA.","AI 响应超时。","AI 응답 시간이 초과되었습니다."));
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
    using var Reply=JsonDocument.Parse(Reader.ReadLine()??throw new IOException(T("Studio から返事がありません。","No reply from Studio.","Studio no responde.","Studio 没有回应。","Studio에서 응답이 없습니다.")));
    return (Reply.RootElement.GetProperty("ok").GetBoolean(),Reply.RootElement.GetProperty("text").GetString()??"");
}

static int Start(string[] Options){
    var Folder=new DirectoryInfo(AppContext.BaseDirectory);
    while(Folder is not null&&!File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){Folder=Folder.Parent;}
    if(Folder is null){return Fail(T("AIGameEngine.slnx が見つかりません。","AIGameEngine.slnx was not found.","No se encontró AIGameEngine.slnx.","找不到 AIGameEngine.slnx。","AIGameEngine.slnx를 찾을 수 없습니다."));}
    var Studio=Path.Combine(Folder.FullName,"Studio.Desktop","bin","Debug",OperatingSystem.IsWindows()?"Studio.Desktop.exe":"Studio.Desktop");
    if(!File.Exists(Studio)){return Fail(T("Studio をビルドしてください: dotnet build Studio.Desktop/Studio.Desktop.csproj","Build Studio: dotnet build Studio.Desktop/Studio.Desktop.csproj","Compile Studio: dotnet build Studio.Desktop/Studio.Desktop.csproj","请先构建 Studio：dotnet build Studio.Desktop/Studio.Desktop.csproj","Studio를 빌드하세요: dotnet build Studio.Desktop/Studio.Desktop.csproj"));}
    Process? Screen=null;
    if(OperatingSystem.IsLinux()&&string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))){
        Screen=StartScreen();
        if(Screen is null){return Fail(T("画面がありません。DISPLAY を指定するか、仮の画面の Xvfb を入れてください。","There is no display. Set DISPLAY, or install the virtual display Xvfb.","No hay pantalla. Defina DISPLAY o instale la pantalla virtual Xvfb.","没有显示器。请指定 DISPLAY，或安装虚拟显示器 Xvfb。","화면이 없습니다. DISPLAY를 지정하거나 가상 화면 Xvfb를 설치하세요."));}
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
        if(Text.Contains("wgpuInstanceCreateSurface",StringComparison.Ordinal)){Reason+=T("\n描画のドライバーがありません。Vulkan のドライバーを入れてください（Ubuntu では mesa-vulkan-drivers）。","\nThere is no graphics driver. Install the Vulkan driver (mesa-vulkan-drivers on Ubuntu).","\nNo hay controlador gráfico. Instale el controlador de Vulkan (en Ubuntu, mesa-vulkan-drivers).","\n没有图形驱动。请安装 Vulkan 驱动（Ubuntu 上为 mesa-vulkan-drivers）。","\n그래픽 드라이버가 없습니다. Vulkan 드라이버를 설치하세요(Ubuntu는 mesa-vulkan-drivers).");}
        if(Text.Length>0){Reason+=T("\n記録: ","\nLog: ","\nRegistro: ","\n记录：","\n기록: ")+Log+"\n"+string.Join('\n',Text.Split('\n').TakeLast(10));}
    }
    return Fail(Reason);
}

/// <summary>受け口が開けば null、開かなければ理由を返す。</summary>
static string? WaitReady(Process Child){
    var Clock=Stopwatch.StartNew();
    while(Clock.Elapsed<TimeSpan.FromSeconds(90)){
        if(Child.HasExited){return T("Studio が終了しました。終了コード ","Studio exited. Exit code ","Studio se cerró. Código de salida ","Studio 已退出。退出代码 ","Studio가 종료되었습니다. 종료 코드 ")+Child.ExitCode;}
        try{
            if(Send(Child.Id,["ping"],500).Ok){return null;}
        }catch(Exception Error)when(Error is IOException or TimeoutException){
            Thread.Sleep(300);
        }
    }
    Child.Kill();
    return T("Studio の受け口が開きませんでした。","The Studio endpoint did not open.","No se abrió el puerto de Studio.","Studio 的接口未开启。","Studio의 접수구가 열리지 않았습니다.");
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
