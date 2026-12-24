using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using CSharpGameEngine.Maps;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 地図に保存していない変更があるまま、ゲームを切り替えるときと、Studio を閉じるときに、変更が黙って消えないかを測る。
/// 操作は <c>tools/StudioCli</c> で行い、結果は地図ファイルを読み直して比べる。リポジトリの直下で実行する。
/// </summary>
internal static class StudioUnsavedMapProbe{
    private const string Png="iVBORw0KGgoAAAANSUhEUgAAACAAAAAQCAIAAAD4YuoOAAAAI0lEQVR4nGPQ6LEhCa1qCiAJMYxaMGrBqAWjFoxaYDMELAAA+WZsH+N+4WgAAAAASUVORK5CYII=";
    private const string Edited="Alpha",Other="Beta";

    internal static JsonObject Run(){
        var Root=Directory.GetCurrentDirectory();
        var Games=Path.Combine(Root,".artifacts","studio-unsaved-map-probe",Guid.NewGuid().ToString("N"),"Games");
        var MapPath=CreateGames(Games);
        var Original=File.ReadAllBytes(MapPath);
        var Result=new JsonObject();
        void Measure(string Name,bool Value)=>Result[Name]=Value?1:0;
        bool Same(byte[] Expected)=>File.ReadAllBytes(MapPath).AsSpan().SequenceEqual(Expected);
        bool Road(int X,int Y)=>TileMapDocument.Parse(File.ReadAllBytes(MapPath)).Rows[Y][X]=='=';

        using(var Studio=new Session(Root,Games)){
            //ゲームの切り替え。選ぶまで、ファイルにも編集中の地図にも触れない。
            Studio.Paint(1,1);
            Studio.Ok("run","ゲームを開く・作る");
            Studio.Ok("click",Other);
            Measure("switchAsks",Studio.Choices("切り替える")&&Same(Original));
            Studio.Ok("click","やめる");
            Measure("switchCancelKeeps",Studio.HasUnsaved()&&Same(Original));

            //外で書き換わった地図は上書きせず、選ぶ画面に留まる。
            var Outside=TileMapDocument.Create("a","Assets/t.cgetileset",8,6,'=').ToBytes();
            File.WriteAllBytes(MapPath,Outside);
            Studio.Ok("click",Other);
            Studio.Ok("click","保存して切り替える");
            Measure("switchSaveRefused",Studio.Choices("切り替える")&&Studio.HasUnsaved()&&Same(Outside));

            File.WriteAllBytes(MapPath,Original);
            Measure("switchSaves",Studio.Reply("click","保存して切り替える").StartsWith(Other,StringComparison.Ordinal)&&Road(1,1));

            //破棄した後に開き直して保存しても、捨てた変更が戻らない。
            var Saved=File.ReadAllBytes(MapPath);
            Studio.Ok("click",Edited);
            Studio.Paint(2,2);
            Studio.Ok("run","ゲームを開く・作る");
            Studio.Ok("click",Other);
            var Switched=Studio.Reply("click","破棄して切り替える").StartsWith(Other,StringComparison.Ordinal);
            Studio.Ok("click",Edited);
            Studio.Ok("run","地図を編集");
            Measure("switchDiscards",Studio.Ok("click","保存")&&Switched&&Same(Saved));

            //「終了」は、窓の × のボタンと同じ処理を通る。
            Studio.Paint(3,3);
            Studio.Ok("run","終了");
            Measure("closeAsks",Studio.Choices("閉じる")&&Same(Saved));
            Studio.Ok("click","やめる");
            Measure("closeCancelKeeps",Studio.HasUnsaved()&&Same(Saved));

            //OS から届く「閉じる」（Alt+F4 など）は、別の入口を通る。
            Measure("systemCloseAsks",Studio.AskClose()&&Studio.WaitChoices("閉じる")&&Same(Saved));
            Studio.Ok("click","やめる");

            Studio.Ok("run","終了");
            Measure("closeSaves",Studio.Ok("click","保存して閉じる")&&Studio.Gone()&&Road(3,3));
        }
        var Last=File.ReadAllBytes(MapPath);
        using(var Studio=new Session(Root,Games)){
            Studio.Paint(4,4);
            Studio.Ok("run","終了");
            Measure("closeDiscards",Studio.Ok("click","破棄して閉じる")&&Studio.Gone()&&Same(Last));
        }
        using(var Studio=new Session(Root,Games)){
            Studio.Paint(4,4);
            Measure("stopDiscards",Studio.HasUnsaved()&&Studio.Ok("stop","--discard")&&Studio.Gone()&&Same(Last));
        }
        //保存していない変更が無ければ、尋ねずに閉じる。
        using(var Studio=new Session(Root,Games)){
            Measure("cleanCloses",Studio.AskClose()&&Studio.Gone());
        }
        return Result;
    }

    private static string CreateGames(string Games){
        var Assets=Path.Combine(Games,Edited,"Assets");
        Directory.CreateDirectory(Path.Combine(Assets,"地図"));
        Directory.CreateDirectory(Path.Combine(Games,Other));
        foreach(var Name in new[]{Edited,Other}){File.WriteAllText(Path.Combine(Games,Name,"game.json"),"""{"template":"Own"}""");}
        File.WriteAllBytes(Path.Combine(Assets,"t.png"),Convert.FromBase64String(Png));
        File.WriteAllText(Path.Combine(Assets,"t.cgetileset"),
            """{"schema":"cge-tileset/1","image":"Assets/t.png","tilePixels":16,"columns":2,"tiles":[{"symbol":".","name":"草","index":0,"blocked":false},{"symbol":"=","name":"道","index":1,"blocked":false}]}""");
        var MapPath=Path.Combine(Assets,"地図","a.cgemap");
        File.WriteAllBytes(MapPath,TileMapDocument.Create("a","Assets/t.cgetileset",8,6,'.').ToBytes());
        return MapPath;
    }

    /// <summary>この測定が起動した 1 つの Studio。測り終えたら必ず終了させる。</summary>
    private sealed class Session:IDisposable{
        private readonly string Cli;
        private readonly int Pid;

        internal Session(string Root,string Games){
            this.Cli=Path.Combine(Root,"tools","StudioCli","bin","Debug","net10.0","StudioCli.dll");
            var (Code,Text)=this.Call("start","--games",Games);
            var Line=Text.Split('\n').FirstOrDefault(Item=>Item.StartsWith("pid=",StringComparison.Ordinal));
            if(Code!=0||Line is null){throw new InvalidOperationException("Studio を起動できません。"+Text.Trim());}
            this.Pid=int.Parse(Line[4..].Trim());
        }

        internal bool Ok(params string[] Args){
            var (Code,Text)=this.Call(Args);
            if(Code!=0){Console.Error.WriteLine(string.Join(' ',Args)+" → "+Text.Trim());}
            return Code==0;
        }
        internal string Reply(params string[] Args){
            var (Code,Text)=this.Call(Args);
            if(Code==0){return Text;}
            Console.Error.WriteLine(string.Join(' ',Args)+" → "+Text.Trim());
            return "";
        }
        internal void Paint(int X,int Y){
            this.Ok("run","地図を編集");
            this.Ok("click","タイル 道");
            this.Ok("cell",X.ToString(),Y.ToString());
            this.Ok("click","閉じる");
        }
        /// <summary>押せるものが、やめる、破棄、保存の 3 つだけになっているか。</summary>
        internal bool Choices(string Verb){
            var Names=this.Call("list").Text.Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(static Line=>Line.Split('\t')).Where(static Part=>Part.Length>2).Select(static Part=>Part[2]).ToHashSet();
            return Names.SetEquals(["やめる","破棄して"+Verb,"保存して"+Verb]);
        }
        internal bool WaitChoices(string Verb){
            for(var Clock=Stopwatch.StartNew();Clock.Elapsed<TimeSpan.FromSeconds(5);Thread.Sleep(200)){
                if(this.Choices(Verb)){return true;}
            }
            return false;
        }
        /// <summary>保存していない変更がある間、<c>stop</c> は理由を返して閉じない。</summary>
        internal bool HasUnsaved(){
            var (Code,Text)=this.Call("stop");
            return Code==1&&Text.Contains("保存していない変更",StringComparison.Ordinal);
        }
        internal bool Gone()=>this.Gone(20_000);
        private bool Gone(int Milliseconds){
            try{
                using var Target=Process.GetProcessById(this.Pid);
                return Target.WaitForExit(Milliseconds);
            }catch(ArgumentException){
                return true;
            }
        }
        /// <summary>OS の「閉じる」を送る。マウスとキーは使わない。</summary>
        internal bool AskClose(){
            if(this.Gone(0)){return false;}
            using var Target=Process.GetProcessById(this.Pid);
            if(OperatingSystem.IsWindows()){return Target.CloseMainWindow();}
            return OperatingSystem.IsLinux()&&X11.AskClose(this.Pid);
        }
        public void Dispose(){
            try{
                using var Target=Process.GetProcessById(this.Pid);
                Target.Kill();
            }catch(Exception Error)when(Error is ArgumentException or InvalidOperationException){
                //既に閉じている。
            }
        }

        private (int Code,string Text) Call(params string[] Args){
            //閉じた Studio への接続を待たず、残りの測定へ進む。
            if(this.Pid!=0&&this.Gone(0)){return (1,"Studio は閉じています。");}
            var Start=new ProcessStartInfo("dotnet"){RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            Start.ArgumentList.Add(this.Cli);
            foreach(var Arg in Args){Start.ArgumentList.Add(Arg);}
            if(this.Pid!=0){
                Start.ArgumentList.Add("--pid");
                Start.ArgumentList.Add(this.Pid.ToString());
            }
            using var Child=Process.Start(Start)!;
            var Errors=Child.StandardError.ReadToEndAsync();
            var Output=Child.StandardOutput.ReadToEnd();
            Child.WaitForExit();
            return (Child.ExitCode,Output+Errors.Result);
        }
    }

    /// <summary>X11 の窓に、窓の管理役と同じ <c>WM_DELETE_WINDOW</c> を送る。</summary>
    private static class X11{
        private delegate int ErrorHandler(nint Display,nint Event);
        //途中で窓が消えても、この測定まで終了させない。
        private static readonly ErrorHandler Ignore=static(_,_)=>0;

        internal static bool AskClose(int Pid){
            //CLI が仮の画面を開いたときは、この測定の DISPLAY とは違う画面にいる。
            var Screen=File.ReadAllText($"/proc/{Pid}/environ").Split('\0').FirstOrDefault(static Item=>Item.StartsWith("DISPLAY=",StringComparison.Ordinal))?["DISPLAY=".Length..];
            var Display=XOpenDisplay(Screen);
            if(Display==0){return false;}
            try{
                XSetErrorHandler(Ignore);
                //窓に PID が付いていないので題名で探す。どれか決められないときは、ほかの Studio を閉じないように送らない。
                var Windows=new List<nint>();
                Find(Display,XDefaultRootWindow(Display),Windows);
                if(Windows is not [var Window]){
                    Console.Error.WriteLine($"同じ画面に Studio の窓が {Windows.Count} 個あるので、「閉じる」を送りません。");
                    return false;
                }
                //XEvent は long 24 個分。ClientMessage（33）の並びで入れる。
                var Event=new nint[24];
                Event[0]=33;
                Event[3]=Display;
                Event[4]=Window;
                Event[5]=XInternAtom(Display,"WM_PROTOCOLS",false);
                Event[6]=32;
                Event[7]=XInternAtom(Display,"WM_DELETE_WINDOW",false);
                var Sent=XSendEvent(Display,Window,false,0,Event)!=0;
                XSync(Display,false);
                return Sent;
            }finally{
                XCloseDisplay(Display);
            }
        }
        private static void Find(nint Display,nint Window,List<nint> Found){
            if(XFetchName(Display,Window,out var Name)!=0&&Name!=0){
                if(Marshal.PtrToStringUTF8(Name)!.EndsWith("AIGameEngine Studio",StringComparison.Ordinal)){Found.Add(Window);}
                XFree(Name);
            }
            if(XQueryTree(Display,Window,out _,out _,out var Children,out var Length)==0||Children==0){return;}
            for(var Index=0;Index<Length;Index++){Find(Display,Marshal.ReadIntPtr(Children,Index*nint.Size),Found);}
            XFree(Children);
        }

        [DllImport("libX11.so.6")]private static extern nint XOpenDisplay(string? Name);
        [DllImport("libX11.so.6")]private static extern int XCloseDisplay(nint Display);
        [DllImport("libX11.so.6")]private static extern nint XSetErrorHandler(ErrorHandler Handler);
        [DllImport("libX11.so.6")]private static extern nint XDefaultRootWindow(nint Display);
        [DllImport("libX11.so.6")]private static extern nint XInternAtom(nint Display,string Name,bool OnlyIfExists);
        [DllImport("libX11.so.6")]private static extern int XQueryTree(nint Display,nint Window,out nint Root,out nint Parent,out nint Children,out uint Length);
        [DllImport("libX11.so.6")]private static extern int XFetchName(nint Display,nint Window,out nint Name);
        [DllImport("libX11.so.6")]private static extern int XSendEvent(nint Display,nint Window,bool Propagate,nint Mask,nint[] Event);
        [DllImport("libX11.so.6")]private static extern int XSync(nint Display,bool Discard);
        [DllImport("libX11.so.6")]private static extern int XFree(nint Data);
    }
}
