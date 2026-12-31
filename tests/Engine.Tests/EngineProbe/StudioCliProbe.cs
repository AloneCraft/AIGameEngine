using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using AIGameEngine.Maps;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// <c>Studio.Desktop --studio-cli</c> だけで Studio の地図エディタを動かし、ファイルに何が起きたかを測る。
/// 使うゲームは測るたびに作る小さなもので、手元のゲームには触れない。リポジトリの直下で実行する。
/// </summary>
internal static class StudioCliProbe{
    private const string Png="iVBORw0KGgoAAAANSUhEUgAAACAAAAAQCAIAAAD4YuoOAAAAI0lEQVR4nGPQ6LEhCa1qCiAJMYxaMGrBqAWjFoxaYDMELAAA+WZsH+N+4WgAAAAASUVORK5CYII=";

    internal static JsonObject Run(){
        var Root=Directory.GetCurrentDirectory();
        var Work=Path.Combine(Root,".artifacts","studio-cli-probe",Guid.NewGuid().ToString("N"));
        var Game=Path.Combine(Work,"Games","Probe");
        Directory.CreateDirectory(Path.Combine(Game,"Assets","地図"));
        File.WriteAllText(Path.Combine(Game,"game.json"),"""{"template":"Own"}""");
        File.WriteAllBytes(Path.Combine(Game,"Assets","t.png"),Convert.FromBase64String(Png));
        File.WriteAllText(Path.Combine(Game,"Assets","t.cgetileset"),
            """{"schema":"cge-tileset/1","image":"Assets/t.png","tilePixels":16,"columns":2,"tiles":[{"symbol":".","name":"草","index":0,"blocked":false},{"symbol":"=","name":"道","index":1,"blocked":false}]}""");
        var MapPath=Path.Combine(Game,"Assets","地図","a.cgemap");
        File.WriteAllBytes(MapPath,TileMapDocument.Create("a","Assets/t.cgetileset",8,6,'.').ToBytes());
        var Original=File.ReadAllBytes(MapPath);

        var Result=new JsonObject();
        var Cli=Path.Combine(Root,"Studio.Desktop","bin","Debug","Studio.Desktop.dll");
        var Failures=new List<string>();
        var Pid=0;
        (int Code,string Text) Call(params string[] Args){
            var Start=new ProcessStartInfo("dotnet"){RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            Start.ArgumentList.Add(Cli);
            Start.ArgumentList.Add("--studio-cli");
            foreach(var Arg in Args){Start.ArgumentList.Add(Arg);}
            if(Pid!=0){
                Start.ArgumentList.Add("--pid");
                Start.ArgumentList.Add(Pid.ToString());
            }
            using var Child=Process.Start(Start)!;
            var Errors=Child.StandardError.ReadToEndAsync();
            var Output=Child.StandardOutput.ReadToEnd();
            if(!Child.WaitForExit(120_000)){
                Child.Kill();
                return (-1,"時間切れ");
            }
            return (Child.ExitCode,Output+Errors.Result);
        }
        bool Ok(params string[] Args){
            var (Code,Text)=Call(Args);
            if(Code!=0){Failures.Add(string.Join(' ',Args)+" → "+Text.Trim());}
            return Code==0;
        }
        void Measure(string Name,bool Value)=>Result[Name]=Value?1:0;
        bool Launch(){
            var Started=Call("start","--games",Path.Combine(Work,"Games"));
            var Line=Started.Text.Split('\n').FirstOrDefault(Item=>Item.StartsWith("pid=",StringComparison.Ordinal));
            if(Line is null){
                Failures.Add("start → "+Started.Text.Trim());
                return false;
            }
            Pid=int.Parse(Line[4..].Trim());
            return Started.Code==0;
        }
        //この測定が起動した Studio だけを終了する。
        void Kill(){
            if(Pid!=0){
                try{Process.GetProcessById(Pid).Kill();}catch(ArgumentException){}
            }
            Pid=0;
        }
        bool Paint()=>Ok("run","地図を編集")&&Ok("click","塗りつぶす")&&Ok("click","タイル 道")&&Ok("click","塗りつぶす")&&Ok("cell","1","1");
        bool IsPainted()=>TileMapDocument.Parse(File.ReadAllBytes(MapPath)).Rows.All(Row=>Row.All(Symbol=>Symbol=='='));
        bool IsOriginal()=>File.ReadAllBytes(MapPath).AsSpan().SequenceEqual(Original);
        //元の地図で起動し直し、塗って、保存しないままにする。
        bool LaunchUnsaved(){
            Kill();
            File.WriteAllBytes(MapPath,Original);
            return Launch()&&Paint();
        }
        //閉じずに、どうするかを尋ねているか。
        bool Asks(){
            for(var Try=0;Try<20;Try++){
                if(Exited(Pid)){
                    Failures.Add("尋ねずに閉じた");
                    return false;
                }
                var Text=Call("list").Text;
                if(Text.Contains("保存して閉じる",StringComparison.Ordinal)&&Text.Contains("破棄して閉じる",StringComparison.Ordinal)&&Text.Contains("やめる",StringComparison.Ordinal)){return true;}
                Thread.Sleep(200);
            }
            Failures.Add("尋ねる画面が出ない");
            return false;
        }
        //命令に返事があり、その後で終わったか。
        bool Leaves(params string[] Args){
            if(!Ok(Args)||!Gone(Pid)){return false;}
            Pid=0;
            return true;
        }

        try{
            Measure("started",Launch());

            Measure("painted",Pid!=0&&Paint()&&Ok("click","保存")&&IsPainted());
            var Undone=Pid!=0&&Ok("click","元に戻す")&&Ok("click","保存");
            Measure("undone",Undone&&IsOriginal());

            var Placed=Pid!=0&&Ok("click","出来事と出入口")&&Ok("cell","2","2")&&Ok("set","名前","立て札")&&Ok("set","種類","目印")&&Ok("click","出来事を置く")&&Ok("click","保存");
            var Event=Placed?TileMapDocument.Parse(File.ReadAllBytes(MapPath)).EventAt(2,2):null;
            Measure("eventPlaced",Event is {Name:"立て札",Kind:TileMapEventKind.Marker});

            var Walked=Pid!=0&&Ok("click","歩いて試す")&&Ok("cell","0","0")&&Ok("key","Right");
            Measure("walked",Walked&&Call("list","--all").Text.Contains("(1,0)",StringComparison.Ordinal));

            var Shot=Path.Combine(Work,"shot.png");
            Measure("shot",Pid!=0&&Ok("shot",Shot)&&File.Exists(Shot)&&new FileInfo(Shot).Length>1000);
            Measure("unknownRejected",Pid!=0&&Call("click","どこにも無い名前").Code==1);

            var Target=Pid;
            var Stopped=Pid!=0&&Ok("stop");
            Measure("stopped",Stopped&&Gone(Target));
            if(Stopped){Pid=0;}

            //保存していない地図は、閉じる前にどうするかを尋ねる。× は OS から、終了はメニューから閉じる。
            HashSet<nint> Others=[];
            if(!OperatingSystem.IsWindows()){Others=X11Close.Windows();}
            var Asked=LaunchUnsaved()&&PressClose(Pid,Others)&&Asks()&&IsOriginal()&&Ok("click","やめる")&&Call("stop").Code==1;
            Measure("closeButtonAsks",Asked);
            Measure("closeSaves",Asked&&Ok("run","終了")&&Asks()&&Leaves("click","保存して閉じる")&&IsPainted());
            Measure("closeDiscards",LaunchUnsaved()&&Ok("run","終了")&&Asks()&&Leaves("click","破棄して閉じる")&&IsOriginal());
            Measure("stopDiscards",LaunchUnsaved()&&Leaves("stop","--discard")&&IsOriginal());
            Kill();

            //受け口は --control を付けたときだけ開く。
            var Plain=new ProcessStartInfo(Path.Combine(Root,"Studio.Desktop","bin","Debug",OperatingSystem.IsWindows()?"Studio.Desktop.exe":"Studio.Desktop")){UseShellExecute=false,WorkingDirectory=Root};
            Plain.ArgumentList.Add("--games");
            Plain.ArgumentList.Add(Path.Combine(Work,"Games"));
            using var Quiet=Process.Start(Plain)!;
            try{
                Thread.Sleep(8000);
                using var Pipe=new NamedPipeClientStream(".","aigameengine-studio-"+Quiet.Id,PipeDirection.InOut);
                var Open=true;
                try{Pipe.Connect(2000);}catch(TimeoutException){Open=false;}
                Measure("closedByDefault",!Quiet.HasExited&&!Open);
            }finally{
                Quiet.Kill();
            }
        }finally{
            Kill();
        }
        foreach(var Failure in Failures){Console.Error.WriteLine(Failure);}
        return Result;

        static bool Gone(int Id){
            try{return Process.GetProcessById(Id).WaitForExit(20_000);}catch(ArgumentException){return true;}
        }
        static bool Exited(int Id){
            try{return Process.GetProcessById(Id).HasExited;}catch(ArgumentException){return true;}
        }
        //窓の × を押したときと同じ知らせを、OS を通して送る。
        bool PressClose(int Id,HashSet<nint> Before){
            bool Sent;
            if(OperatingSystem.IsWindows()){
                using var Studio=Process.GetProcessById(Id);
                Sent=Studio.CloseMainWindow();
            }else{
                Sent=X11Close.Press(Before);
            }
            if(!Sent){Failures.Add("× を送る窓が 1 つに決まらない");}
            return Sent;
        }
    }
}

/// <summary>X11 の窓に、× を押したときの知らせ（WM_DELETE_WINDOW）を送る。</summary>
file static class X11Close{
    private const string Library="libX11.so.6";
    private const int ClientMessage=33;
    private delegate int ErrorHandler(nint Display,nint Error);
    //調べている間に消えた窓があっても、測定を止めない。
    private static readonly ErrorHandler Ignore=static(_,_)=>0;

    /// <summary>今ある Studio の窓。</summary>
    internal static HashSet<nint> Windows()=>Use(Find);
    /// <summary>起動する前には無かった窓が 1 つだけのときに送る。作者が開いている Studio は閉じない。</summary>
    internal static bool Press(HashSet<nint> Before)=>Use(Display=>{
        var Added=Find(Display).Except(Before).ToArray();
        if(Added.Length!=1){return false;}
        //XClientMessageEvent を 64 ビットの並びで作る。
        var Event=new nint[24];
        Event[0]=ClientMessage;
        Event[4]=Added[0];
        Event[5]=XInternAtom(Display,"WM_PROTOCOLS",false);
        Event[6]=32;
        Event[7]=XInternAtom(Display,"WM_DELETE_WINDOW",false);
        return XSendEvent(Display,Added[0],false,0,Event)!=0;
    });

    private static T Use<T>(Func<nint,T> Work){
        var Display=XOpenDisplay(null);
        if(Display==0){throw new InvalidOperationException("画面（DISPLAY）を開けません。xvfb-run の中で実行してください。");}
        XSetErrorHandler(Ignore);
        try{return Work(Display);}finally{XCloseDisplay(Display);}
    }
    private static HashSet<nint> Find(nint Display){
        var Found=new HashSet<nint>();
        var Delete=XInternAtom(Display,"WM_DELETE_WINDOW",false);
        Visit(XDefaultRootWindow(Display));
        return Found;
        void Visit(nint Window){
            if(XGetWMProtocols(Display,Window,out var Protocols,out var Count)!=0){
                var Closes=Enumerable.Range(0,Count).Any(Index=>Marshal.ReadIntPtr(Protocols,Index*nint.Size)==Delete);
                XFree(Protocols);
                if(Closes&&XFetchName(Display,Window,out var Name)!=0){
                    var Title=Marshal.PtrToStringUTF8(Name);
                    XFree(Name);
                    if(Title?.Contains("AIGameEngine Studio",StringComparison.Ordinal)==true){Found.Add(Window);}
                }
            }
            if(XQueryTree(Display,Window,out _,out _,out var Children,out var Length)==0||Children==0){return;}
            var Below=new nint[Length];
            Marshal.Copy(Children,Below,0,Below.Length);
            XFree(Children);
            foreach(var Child in Below){Visit(Child);}
        }
    }

    [DllImport(Library)]private static extern nint XOpenDisplay(string? Name);
    [DllImport(Library)]private static extern int XCloseDisplay(nint Display);
    [DllImport(Library)]private static extern nint XSetErrorHandler(ErrorHandler Handler);
    [DllImport(Library)]private static extern nint XDefaultRootWindow(nint Display);
    [DllImport(Library)]private static extern nint XInternAtom(nint Display,string Name,bool OnlyIfExists);
    [DllImport(Library)]private static extern int XQueryTree(nint Display,nint Window,out nint Root,out nint Parent,out nint Children,out uint Count);
    [DllImport(Library)]private static extern int XGetWMProtocols(nint Display,nint Window,out nint Protocols,out int Count);
    [DllImport(Library)]private static extern int XFetchName(nint Display,nint Window,out nint Name);
    [DllImport(Library)]private static extern int XSendEvent(nint Display,nint Window,bool Propagate,nint Mask,nint[] Event);
    [DllImport(Library)]private static extern int XFree(nint Data);
}
