using System.Diagnostics;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;

/// <summary>ブラウザーでの「実行」。土台を作った後は、C# の変更がすぐページに届き、ページの誤りが Studio に出ること。</summary>
internal sealed partial class StudioGpuProbe {
    private async Task CheckBrowserRun(){
        this.Press("LightViewButton");
        typeof(StudioPage).GetField("TargetTag",Hidden)!.SetValue(this.Page,"Browser");
        // メニューを通すと、測り始める前に裏の準備が動く。見る人が迷わないように、表示だけを合わせる。
        Ui.SetIcon(this.Find<Button>("TargetButton"),"globe");
        Ui.SetLabel(this.Find<Button>("TargetButton"),"ブラウザー 通常");
        System.Diagnostics.Trace.Listeners.Add(new TimedLog());
        await using var Edge=await HeadlessEdge.Start();
        var Opened=new List<string>();
        typeof(StudioPage).GetField("OpenPage",Hidden)!.SetValue(this.Page,new Action<string>(Url=>{
            Opened.Add(Url);
            _=Edge.Open(Url);
        }));
        var Ids=new HashSet<string>();
        // 読み直しを始めてからの時刻。どこで待つかを、Studio の側の時間と分ける。
        const string PageTimes="(()=>{const all=performance.getEntriesByType('resource'),game=all.find(item=>item.name.endsWith('/Walk.dll'));return `今 ${performance.now()|0}、ゲームの dll ${game?.startTime|0}〜${game?.responseEnd|0}、最後のファイル ${Math.max(...all.map(item=>item.responseEnd))|0}`;})()";
        async Task<TimeSpan> Run(string Name,string Mark,bool Rested=false){
            if(Mark.Length>0){
                File.WriteAllText(this.Broken,$$"""
                    namespace Walk;
                    internal static class StudioProbeStart{
                        [System.Runtime.CompilerServices.ModuleInitializer]internal static void Tell()=>System.Console.{{Mark}};
                    }
                    """);
            }
            if(Rested){
                var Live=typeof(StudioPage).GetField("BrowserLive",Hidden)!.GetValue(this.Page)!;
                int Made()=>(int)Live.GetType().GetProperty("Compilations",Hidden)!.GetValue(Live)!;
                var Before=Made();
                await this.Until(()=>Made()>Before,60,"外で保存しても、ブラウザー用の版を裏で作りません。");
                // 裏のコンパイルが終わるまで。
                await Task.Delay(8000);
            }
            var Clock=Stopwatch.StartNew();
            new ButtonAutomationPeer(this.Find<Button>("RunGameButton")).Invoke();
            Require(this.Find<ContentControl>("WorkArea").IsEnabled,"「実行」の間、画面を操作できません。");
            var Limit=TimeSpan.FromSeconds(180);
            var Ready=TimeSpan.Zero;
            while(true){
                Require(this.Find<UiIcon>("StatusIcon").Kind!="error",$"{Name}: 「実行」が失敗しました。 {this.Find<TextBlock>("Status").Text}");
                Require(Clock.Elapsed<Limit,$"{Name}: ページにゲームが出ません。 {this.Find<TextBlock>("Status").Text} {await Edge.Ask("document.querySelector('output')?.textContent")} {await Edge.Ask(PageTimes)} {string.Join('\n',Edge.Lines.TakeLast(5))}");
                await Task.Delay(100);
                if(Ready==TimeSpan.Zero&&typeof(StudioPage).GetField("RunStop",Hidden)!.GetValue(this.Page)==null){Ready=Clock.Elapsed;}
                var Page=await Edge.Ask("window.probe?`${probe.id} ${probe.frames}`:''");
                if(((string?)Page??"").Split(' ') is [var Id,var Frames]&&int.Parse(Frames)>=3&&!Ids.Contains(Id)){Ids.Add(Id);break;}
            }
            Console.WriteLine("ページの中（ミリ秒）: "+await Edge.Ask(PageTimes));
            Console.WriteLine($"ブラウザーの「実行」 {Name}: 渡すまで {Ready.TotalSeconds:0.0} 秒、3 コマ目まで {Clock.Elapsed.TotalSeconds:0.0} 秒");
            return Ready;
        }
        try{
            await Run("最初（土台を作る）","");
            // この時は、裏でコンパイラーを温めている。
            var Same=await Run("変更なし","");
            Require(Same<TimeSpan.FromSeconds(3),$"変わっていないのに、裏の準備が終わるのを待たされます。 {Same.TotalSeconds:0.0} 秒");
            await this.Warmed("BrowserLive");
            for(var Index=1;Index<=4;Index++){
                await Run("C# を変更 "+Index,$"WriteLine(\"probe-code-{Index}\")");
                Require(Edge.Lines.Contains("probe-code-"+Index),"変更した C# が、ページで動いていません。");
            }
            for(var Index=1;Index<=3;Index++){await Run("外で保存し、裏で済ませてから "+Index,$"WriteLine(\"probe-rested-{Index}\")",Rested:true);}
            Require(Edge.Lines.Contains("probe-rested-3"),"裏で作った版が、ページで動いていません。");
            Require(Opened.Count==1,$"「実行」のたびに、ページが増えます。 {Opened.Count}");
            // 動いているゲームの注意は、ログに載るだけ。
            await Run("注意を書く","Error.WriteLine(\"probe-notice\")");
            await this.Until(()=>this.Find<TextBox>("Inspector").Text.Contains("probe-notice",StringComparison.Ordinal),10,"ゲームが書いた注意が、ログに出ません。");
            Require(this.Find<UiIcon>("StatusIcon").Kind!="error","動いているゲームを、誤りで止まったと知らせます。 "+this.Find<TextBlock>("Status").Text);
            // 止まったら、理由を先頭に出して知らせる。
            File.WriteAllText(this.Broken,"namespace Walk;\nusing CSharpGameEngine.Entities;\n[SystemPhase(SystemPhase.Presentation)]\ninternal struct StudioProbeFails:ISystem{public void Update(ref Transform Place)=>throw new System.InvalidOperationException(\"probe-stopped\");}\n");
            new ButtonAutomationPeer(this.Find<Button>("RunGameButton")).Invoke();
            await this.Until(()=>this.Find<UiIcon>("StatusIcon").Kind=="error",60,"ゲームが止まったことを知らせません。");
            Require(this.Find<TextBox>("Inspector").Text.Split('\n')[0].Contains("probe-stopped",StringComparison.Ordinal),"止まった理由が、ログの先頭にありません。 "+this.Find<TextBox>("Inspector").Text);
            using(await this.Capture("browser-error",this.Page)){}
            // ページが固まって読み直せないのに、新しい版にしたと言わない。次は新しいページを開く。
            await Run("止まった後に直す","WriteLine(\"probe-fixed\")");
            File.WriteAllText(this.Broken,"namespace Walk;\nusing CSharpGameEngine.Entities;\n[SystemPhase(SystemPhase.Presentation)]\ninternal struct StudioProbeEndless:ISystem{public void Update(ref Transform Place){while(true){}}}\n");
            async Task Press(){
                new ButtonAutomationPeer(this.Find<Button>("RunGameButton")).Invoke();
                await this.Until(()=>typeof(StudioPage).GetField("RunStop",Hidden)!.GetValue(this.Page)==null,90,"「実行」が終わりません。");
            }
            await Press();
            // 新しい版を読み終え、終わらない処理に入るまで。
            await Task.Delay(12000);
            File.WriteAllText(this.Broken,"namespace Walk;\n");
            await Press();
            Require(this.Find<UiIcon>("StatusIcon").Kind=="error"&&this.Find<TextBlock>("Status").Text.Contains("応答しません",StringComparison.Ordinal),"固まったページを、新しい版にしたと知らせます。 "+this.Find<TextBlock>("Status").Text);
            var Pages=Opened.Count;
            await Press();
            Require(Opened.Count==Pages+1,"固まったページの代わりを開きません。 "+this.Find<TextBlock>("Status").Text);
            // 配るのをやめても、Studio は待たされない。
            var Clock=Stopwatch.StartNew();
            await (Task)typeof(StudioPage).GetMethod("CloseBrowserPreview",Hidden)!.Invoke(this.Page,null)!;
            Require(Clock.Elapsed<TimeSpan.FromSeconds(1.5),$"ページが開いていると、配るのを終えるまで待たされます。 {Clock.Elapsed.TotalSeconds:0.0} 秒");
        }finally{File.Delete(this.Broken);}
    }
}
