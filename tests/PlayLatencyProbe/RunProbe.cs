using System.Diagnostics;
using AIGameEngine.Authoring;

/// <summary>
/// 「実行」してから、ゲームが最初の数コマを描いて終わるまでの時間。ふつうに起動したときと、先に用意したプロセスを使ったときを比べる。
/// 直してすぐの「実行」は、全体を作る道と、変わったメソッドだけを作る道の両方を測る。同じ直しなので、最後に描いた絵の印は一致する。
/// </summary>
internal static class RunProbe {
    internal static async Task Run(GameWorkspace Workspace,string Game,string Tool,string Host,string Code,string Scene,int Times,Edit? InCode,Edit? InScene){
        var Folder=Workspace.GameDirectory(Game);
        var Report=Path.Combine(Path.GetTempPath(),"aige-run-"+Guid.NewGuid().ToString("N"));
        void Automate(ProcessStartInfo Info){
            Info.Environment["CGE_AUTOMATION_FRAMES"]="2";
            Info.Environment["CGE_AUTOMATION_INPUT"]="Space@0-1";
            Info.Environment["CGE_AUTOMATION_REPORT"]=Report+".json";
            Info.Environment["CGE_AUTOMATION_CAPTURE"]=Report+".png";
        }
        string Picture(){
            if(!File.Exists(Report+".png")){return "なし";}
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Report+".png")))[..8];
        }
        using var Live=new LiveGame(Tool,Workspace,Game);
        var None=new Dictionary<string,string>();
        await Live.Prepare(None,default);
        var (CodeText,SceneText)=(File.ReadAllText(Path.Combine(Folder,Code)),File.ReadAllText(Path.Combine(Folder,Scene)));
        for(var Index=1;Index<=Times;Index++){
            var Clock=Stopwatch.StartNew();
            var Version=await Live.Latest(None,default);
            var Same=Clock.Elapsed.TotalMilliseconds;
            var Info=new ProcessStartInfo("dotnet",[Version.AssemblyPath]){WorkingDirectory=Path.GetDirectoryName(Version.AssemblyPath)!,CreateNoWindow=true};
            Automate(Info);
            Clock.Restart();
            using(var Plain=Process.Start(Info)!){await Plain.WaitForExitAsync();}
            var Cold=Clock.Elapsed.TotalMilliseconds;
            Console.WriteLine($"{Index} 回目 変更なしの確認 {Same,4:0} ms、ふつうの起動 {Cold,5:0} ms、絵 {Picture()}");
            // 直してすぐ押したときと、入力が止まってから裏のコンパイルが済んだ後に押したとき。
            foreach(var (OfScene,Rested,Soon) in new[]{(false,false,false),(false,false,true),(false,true,true),(true,false,false),(true,false,true),(true,true,true)}){
                var Prepared=PreparedGame.Start(Host,Version.AssemblyPath,Automate);
                var Changed=new Dictionary<string,string>();
                var Kind="C# 1 行";
                if(OfScene){
                    Kind="シーン";
                    Changed[Scene]=InScene?.Apply(SceneText,Index*10)??SceneText.Replace("\"name\": \"",$"\"name\": \"測定{Index}{Rested}",StringComparison.Ordinal);
                }else{
                    Changed[Code]=InCode?.Apply(CodeText,Index*10)??CodeText+$"\ninternal static class RunProbe{Index}{Rested}{{}}\n";
                }
                // 画面の文字は、改行が保存した後と違う。
                await Live.Prepare(None,default);
                if(Rested){await Live.Prepare(Changed.ToDictionary(Item=>Item.Key,Item=>Item.Value.ReplaceLineEndings("\r")),default);}
                await Task.Delay(9000);
                using(var Waiting=Process.GetProcessById(Prepared.ProcessId)){Console.WriteLine($"  待つプロセス {Waiting.PrivateMemorySize64/1048576} MB");}
                Clock.Restart();
                GameVersion? Edited=null;
                if(Soon){Edited=await Live.Soon(Changed,default);}
                Edited??=await Live.Latest(Changed,default,ToRun:true);
                var Compiled=Clock.Elapsed.TotalMilliseconds;
                File.Delete(Report+".json");
                File.Delete(Report+".png");
                using var Child=await Prepared.Run(Edited);
                await Child.WaitForExitAsync();
                Console.WriteLine($"  {Kind}（裏で済ませた {Rested}、急ぐ道 {Soon}、違いだけ {Edited.Code?.Delta!=null}） コンパイルを待つ {Compiled,5:0} ms、用意した起動 {Clock.Elapsed.TotalMilliseconds-Compiled,5:0} ms（終了 {Child.ExitCode}、報告 {File.Exists(Report+".json")}、絵 {Picture()}）");
            }
        }
        foreach(var Extra in Directory.EnumerateFiles(Path.GetTempPath(),Path.GetFileName(Report)+"*")){File.Delete(Extra);}
    }
}
/// <summary>1 か所だけの書き換え。変えた後の文字の # は、毎回違う数になる。</summary>
internal sealed record Edit(string Before,string After){
    internal string Apply(string Text,int Number){
        if(!Text.Contains(this.Before,StringComparison.Ordinal)){throw new ArgumentException("変える所がありません: "+this.Before);}
        return Text.Replace(this.Before,this.After.Replace("#",Number.ToString()),StringComparison.Ordinal);
    }
}
