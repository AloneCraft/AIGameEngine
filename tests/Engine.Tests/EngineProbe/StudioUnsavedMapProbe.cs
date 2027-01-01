using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using AIGameEngine.Maps;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 地図に保存していない変更があるままゲームを切り替えるときに、変更が黙って消えないかを測る。閉じるときは <see cref="StudioCliProbe"/> が測る。
/// 操作は <c>Studio.Desktop --studio-cli</c> で行い、結果は地図ファイルを読み直して比べる。リポジトリの直下で実行する。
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
            //切り替えた後はレベルの画面に移るので、ホームから選び直す。
            Studio.Ok("run","ゲームを開く・作る");
            Studio.Ok("click",Edited);
            Studio.Paint(2,2);
            Studio.Ok("run","ゲームを開く・作る");
            Studio.Ok("click",Other);
            var Switched=Studio.Reply("click","破棄して切り替える").StartsWith(Other,StringComparison.Ordinal);
            Studio.Ok("run","ゲームを開く・作る");
            Studio.Ok("click",Edited);
            Studio.Ok("run","地図を編集");
            Measure("switchDiscards",Studio.Ok("click","保存")&&Switched&&Same(Saved));

            //地図を開いていても、保存していない変更が無ければ、尋ねずに閉じる。
            Measure("cleanCloses",Studio.Ok("run","終了")&&Studio.Gone());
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
            this.Cli=Path.Combine(Root,"Studio.Desktop","bin","Debug","Studio.Desktop.dll");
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
            this.Ok("click","地図を閉じる");
        }
        /// <summary>押せるものが、やめる、破棄、保存の 3 つだけになっているか。</summary>
        internal bool Choices(string Verb){
            var Names=this.Call("list").Text.Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(static Line=>Line.Split('\t')).Where(static Part=>Part.Length>2).Select(static Part=>Part[2]).ToHashSet();
            return Names.SetEquals(["やめる","破棄して"+Verb,"保存して"+Verb]);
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
            Start.ArgumentList.Add("--studio-cli");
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
}
