using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using AIGameEngine.Maps;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// AI の作業中で画面を操作できない間に、「終了」で閉じられるか、使えない操作を断るかを測る。
/// 本物の <c>codex</c> は使わず、この検査役を <c>codex</c> の名前で写し、合図があるまで終わらない AI の代わりにする。
/// 操作は <c>Studio.Desktop --studio-cli</c> で行う。リポジトリの直下で実行する。
/// </summary>
internal static class StudioBusyProbe{
    /// <summary>この環境変数があるとき、検査役は AI の代わりとして動く。値は、合図のファイルを置くフォルダー。</summary>
    internal const string PretendVariable="AIGE_PROBE_CODEX";
    private const string Png="iVBORw0KGgoAAAANSUhEUgAAACAAAAAQCAIAAAD4YuoOAAAAI0lEQVR4nGPQ6LEhCa1qCiAJMYxaMGrBqAWjFoxaYDMELAAA+WZsH+N+4WgAAAAASUVORK5CYII=";
    private const string AliveFile="alive",StartedFile="started",FinishFile="finish";

    /// <summary>AI の代わり。動いている間だけ <see cref="AliveFile"/> をつかむ。合図が無くても 5 分で終わる。</summary>
    internal static int Pretend(string Folder){
        using var Alive=new FileStream(Path.Combine(Folder,AliveFile),FileMode.Create,FileAccess.ReadWrite,FileShare.None);
        File.WriteAllText(Path.Combine(Folder,StartedFile),"");
        Console.In.ReadToEnd();
        var Clock=Stopwatch.StartNew();
        while(!File.Exists(Path.Combine(Folder,FinishFile))&&Clock.Elapsed<TimeSpan.FromMinutes(5)){Thread.Sleep(100);}
        Console.WriteLine("""{"type":"item.completed","item":{"type":"agent_message","text":"done"}}""");
        return 0;
    }

    internal static JsonObject Run(){
        var Root=Directory.GetCurrentDirectory();
        var Work=Path.Combine(Root,".artifacts","studio-busy-probe",Guid.NewGuid().ToString("N"));
        var Tools=CopyAsCodex(Path.Combine(Work,"tools"));
        var Engine=CreateEngine(Path.Combine(Work,"engine"));
        var Result=new JsonObject();
        void Measure(string Name,bool Value)=>Result[Name]=Value?1:0;

        //保存していない地図が無ければ、作業中でも尋ねずに閉じる。AI のプロセスと作業コピーも残さない。
        using(var Studio=new Session(Root,Tools,Engine,Path.Combine(Work,"closes"))){
            var Closed=Studio.StartsWork()&&Studio.Ok("run","終了")&&Studio.Gone();
            Measure("busyExitCloses",Closed);
            Measure("busyExitLeavesNothing",Closed&&Studio.WorkEnds()&&!Studio.HasWorkingCopy());
        }

        //保存していない地図があれば尋ねる。やめると、作業も地図もそのまま続く。
        using(var Studio=new Session(Root,Tools,Engine,Path.Combine(Work,"asks"))){
            Studio.Paint();
            var Asked=Studio.StartsWork()&&Studio.Ok("run","終了")&&Studio.Asks();
            Measure("busyExitAsks",Asked&&Studio.Ok("click","やめる")&&Studio.IsWorking()&&Studio.HasUnsaved()&&!Studio.IsPainted());
            Measure("busyExitSaves",Asked&&Studio.Ok("run","終了")&&Studio.Ok("click","保存して閉じる")&&Studio.Gone()&&Studio.IsPainted());
        }

        //使えない操作は、理由を返して失敗する。作業が終わると使えるようになる。
        using(var Studio=new Session(Root,Tools,Engine,Path.Combine(Work,"rejects"))){
            var Working=Studio.StartsWork();
            var Refused=new[]{"地図を編集","保存","再読込","ゲームを開く・作る"}.Select(Studio.Refuses).ToArray();
            Measure("busyRejects",Working&&Refused.All(static Item=>Item)&&Studio.IsWorking());
            Studio.FinishWork();
            Measure("idleAccepts",Working&&Studio.WorkEnds()&&Studio.Accepts("地図を編集"));
        }
        return Result;
    }

    /// <summary>この検査役を <c>codex</c> の名前で起動できるように写す。</summary>
    private static string CopyAsCodex(string Folder){
        Directory.CreateDirectory(Folder);
        foreach(var Item in Directory.GetFiles(AppContext.BaseDirectory)){File.Copy(Item,Path.Combine(Folder,Path.GetFileName(Item)));}
        var Extension="";
        if(OperatingSystem.IsWindows()){Extension=".exe";}
        File.Move(Path.Combine(Folder,"Engine.Tests"+Extension),Path.Combine(Folder,"codex"+Extension));
        return Folder;
    }
    /// <summary>Studio は MCP のファイルが無いと AI を起動しない。リポジトリには触れず、ここに空のファイルを置く。AI の代わりは MCP を使わない。</summary>
    private static string CreateEngine(string Folder){
        var Mcp=Path.Combine(Folder,"Mcp","bin","Debug","net10.0");
        Directory.CreateDirectory(Mcp);
        File.WriteAllText(Path.Combine(Folder,"AIGameEngine.slnx"),"<Solution/>");
        File.WriteAllText(Path.Combine(Mcp,"Mcp.dll"),"");
        return Folder;
    }

    /// <summary>この測定が起動した 1 つの Studio。測り終えたら、Studio と AI の代わりを必ず終わらせる。</summary>
    private sealed class Session:IDisposable{
        private readonly string Cli,Tools,Games,MapPath,Signals;
        private readonly int Pid;

        internal Session(string Root,string Tools,string Engine,string Work){
            this.Cli=Path.Combine(Root,"Studio.Desktop","bin","Debug","Studio.Desktop.dll");
            this.Tools=Tools;
            this.Games=Path.Combine(Work,"Games");
            this.Signals=Directory.CreateDirectory(Path.Combine(Work,"signals")).FullName;
            var Assets=Path.Combine(this.Games,"Probe","Assets");
            Directory.CreateDirectory(Path.Combine(Assets,"地図"));
            File.WriteAllText(Path.Combine(this.Games,"Probe","game.json"),"""{"template":"Own"}""");
            File.WriteAllBytes(Path.Combine(Assets,"t.png"),Convert.FromBase64String(Png));
            File.WriteAllText(Path.Combine(Assets,"t.cgetileset"),
                """{"schema":"cge-tileset/1","image":"Assets/t.png","tilePixels":16,"columns":2,"tiles":[{"symbol":".","name":"草","index":0,"blocked":false},{"symbol":"=","name":"道","index":1,"blocked":false}]}""");
            this.MapPath=Path.Combine(Assets,"地図","a.cgemap");
            File.WriteAllBytes(this.MapPath,TileMapDocument.Create("a","Assets/t.cgetileset",8,6,'.').ToBytes());
            var (Code,Text)=this.Call("start","--engine",Engine,"--games",this.Games);
            var Line=Text.Split('\n').FirstOrDefault(Item=>Item.StartsWith("pid=",StringComparison.Ordinal));
            if(Code!=0||Line is null){throw new InvalidOperationException("Studio を起動できません。"+Text.Trim());}
            this.Pid=int.Parse(Line[4..].Trim());
        }

        internal bool Ok(params string[] Args){
            var (Code,Text)=this.Call(Args);
            if(Code!=0){Console.Error.WriteLine(string.Join(' ',Args)+" → "+Text.Trim());}
            return Code==0;
        }
        /// <summary>地図の 1 マスを塗り、保存しないまま閉じる。</summary>
        internal void Paint(){
            this.Ok("run","地図を編集");
            this.Ok("click","タイル 道");
            this.Ok("cell","1","1");
            this.Ok("click","地図を閉じる");
        }
        internal bool IsPainted()=>TileMapDocument.Parse(File.ReadAllBytes(this.MapPath)).Rows[1][1]=='=';
        /// <summary>保存していない変更がある間、<c>stop</c> は理由を返して閉じない。</summary>
        internal bool HasUnsaved(){
            var (Code,Text)=this.Call("stop");
            return Code==1&&Text.Contains("保存していない変更",StringComparison.Ordinal);
        }
        /// <summary>押せるものが、やめる、破棄、保存の 3 つだけになっているか。</summary>
        internal bool Asks()=>this.Call("list").Text.Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(static Line=>Line.Split('\t')).Where(static Part=>Part.Length>2).Select(static Part=>Part[2])
            .ToHashSet().SetEquals(["やめる","破棄して閉じる","保存して閉じる"]);
        internal bool Refuses(string Operation){
            var (Code,Text)=this.Call("run",Operation);
            var Refused=Code==1&&Text.Contains("今は使えません",StringComparison.Ordinal);
            if(!Refused){Console.Error.WriteLine($"作業中の run {Operation} を断らない → {Code} {Text.Trim()}");}
            return Refused;
        }
        /// <summary>作業が終わった後、画面が使えるようになるまで少し待つ。</summary>
        internal bool Accepts(string Operation)=>Until(()=>this.Call("run",Operation).Code==0);

        // ---- AI の代わり ----

        internal bool StartsWork(){
            var Sent=this.Ok("run","AI に相談")&&this.Ok("set","AI への指示","x")&&this.Ok("click","送信");
            var Started=Sent&&Until(()=>File.Exists(Path.Combine(this.Signals,StartedFile)))&&this.IsWorking();
            if(!Started){Console.Error.WriteLine("AI の作業が始まらない → "+this.Call("status").Text.Trim());}
            return Started;
        }
        /// <summary>AI の代わりがつかんでいるファイルを開けない間は、まだ動いている。</summary>
        internal bool IsWorking(){
            try{
                using var Alive=new FileStream(Path.Combine(this.Signals,AliveFile),FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                return false;
            }catch(IOException){
                return true;
            }
        }
        internal bool WorkEnds()=>Until(()=>!this.IsWorking());
        internal void FinishWork()=>File.WriteAllText(Path.Combine(this.Signals,FinishFile),"");
        internal bool HasWorkingCopy()=>Directory.GetDirectories(this.Games,".ai-review-*").Length>0;

        internal bool Gone()=>this.Gone(20_000);
        private bool Gone(int Milliseconds){
            try{
                using var Target=Process.GetProcessById(this.Pid);
                return Target.WaitForExit(Milliseconds);
            }catch(ArgumentException){
                return true;
            }
        }
        public void Dispose(){
            this.FinishWork();
            try{
                using var Target=Process.GetProcessById(this.Pid);
                Target.Kill();
            }catch(Exception Error)when(Error is ArgumentException or InvalidOperationException){
                //既に閉じている。
            }
        }

        private static bool Until(Func<bool> Reached){
            for(var Try=0;Try<50;Try++){
                if(Reached()){return true;}
                Thread.Sleep(200);
            }
            return false;
        }
        private (int Code,string Text) Call(params string[] Args){
            //閉じた Studio への接続を待たず、残りの測定へ進む。
            if(this.Pid!=0&&this.Gone(0)){return (-1,"Studio は閉じています。");}
            var Start=new ProcessStartInfo("dotnet"){RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            Start.Environment["PATH"]=this.Tools+Path.PathSeparator+Environment.GetEnvironmentVariable("PATH");
            Start.Environment[PretendVariable]=this.Signals;
            Start.ArgumentList.Add(this.Cli);
            Start.ArgumentList.Add("--studio-cli");
            foreach(var Arg in Args){Start.ArgumentList.Add(Arg);}
            if(this.Pid!=0){
                Start.ArgumentList.Add("--pid");
                Start.ArgumentList.Add(this.Pid.ToString());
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
    }
}
