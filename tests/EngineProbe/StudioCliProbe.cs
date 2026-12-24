using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using CSharpGameEngine.Maps;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// <c>tools/StudioCli</c> だけで Studio の地図エディタを動かし、ファイルに何が起きたかを測る。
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
        var Cli=Path.Combine(Root,"tools","StudioCli","bin","Debug","net10.0","StudioCli.dll");
        var Failures=new List<string>();
        var Pid=0;
        (int Code,string Text) Call(params string[] Args){
            var Start=new ProcessStartInfo("dotnet"){RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            Start.ArgumentList.Add(Cli);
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

        try{
            var Started=Call("start","--games",Path.Combine(Work,"Games"));
            var Line=Started.Text.Split('\n').FirstOrDefault(Item=>Item.StartsWith("pid=",StringComparison.Ordinal));
            Measure("started",Started.Code==0&&Line is not null);
            if(Line is null){
                Failures.Add("start → "+Started.Text.Trim());
            }else{
                Pid=int.Parse(Line[4..].Trim());
            }

            var Painted=Pid!=0&&Ok("run","地図を編集")&&Ok("click","塗りつぶす")&&Ok("click","タイル 道")&&Ok("click","塗りつぶす")&&Ok("cell","1","1")&&Ok("click","保存");
            Measure("painted",Painted&&TileMapDocument.Parse(File.ReadAllBytes(MapPath)).Rows.All(Row=>Row.All(Symbol=>Symbol=='=')));
            var Undone=Pid!=0&&Ok("click","元に戻す")&&Ok("click","保存");
            Measure("undone",Undone&&File.ReadAllBytes(MapPath).AsSpan().SequenceEqual(Original));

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

            //受け口は --control を付けたときだけ開く。
            var Plain=new ProcessStartInfo(Path.Combine(Root,"Studio.Desktop","bin","Debug","net10.0-desktop",OperatingSystem.IsWindows()?"Studio.Desktop.exe":"Studio.Desktop")){UseShellExecute=false,WorkingDirectory=Root};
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
            //この測定が起動した Studio だけを終了する。
            if(Pid!=0){
                try{Process.GetProcessById(Pid).Kill();}catch(ArgumentException){}
            }
        }
        foreach(var Failure in Failures){Console.Error.WriteLine(Failure);}
        return Result;

        static bool Gone(int Id){
            try{return Process.GetProcessById(Id).WaitForExit(20_000);}catch(ArgumentException){return true;}
        }
    }
}
