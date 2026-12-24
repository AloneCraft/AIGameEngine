using System.Diagnostics;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;

/// <summary>ブラウザーでの「実行」。土台を作った後は、C# の変更がすぐページに届き、ページの誤りが Studio に出ること。</summary>
internal sealed partial class StudioGpuProbe {
    private async Task CheckBrowserRun(){
        this.Press("LightViewButton");
        typeof(StudioPage).GetField("TargetTag",Hidden)!.SetValue(this.Page,"Browser");
        await using var Edge=await HeadlessEdge.Start(Path.Combine(Output,"edge"));
        var Opened=new List<string>();
        typeof(StudioPage).GetField("OpenPage",Hidden)!.SetValue(this.Page,new Action<string>(Url=>{
            Opened.Add(Url);
            _=Edge.Open(Url);
        }));
        var Ids=new HashSet<string>();
        async Task Run(string Name,string Mark){
            if(Mark.Length>0){
                File.WriteAllText(this.Broken,$$"""
                    namespace Walk;
                    internal static class StudioProbeStart{
                        [System.Runtime.CompilerServices.ModuleInitializer]internal static void Tell()=>System.Console.{{Mark}};
                    }
                    """);
            }
            var Clock=Stopwatch.StartNew();
            new ButtonAutomationPeer(this.Find<Button>("RunGameButton")).Invoke();
            Require(this.Find<ContentControl>("WorkArea").IsEnabled,"「実行」の間、画面を操作できません。");
            var Limit=TimeSpan.FromSeconds(180);
            var Ready=TimeSpan.Zero;
            while(true){
                Require(Clock.Elapsed<Limit,$"{Name}: ページにゲームが出ません。 {this.Find<TextBlock>("Status").Text} {await Edge.Ask("document.querySelector('output')?.textContent")} {string.Join('\n',Edge.Lines.TakeLast(5))}");
                await Task.Delay(100);
                if(Ready==TimeSpan.Zero&&typeof(StudioPage).GetField("RunStop",Hidden)!.GetValue(this.Page)==null){Ready=Clock.Elapsed;}
                var Page=await Edge.Ask("window.probe?`${probe.id} ${probe.frames}`:''");
                if(((string?)Page??"").Split(' ') is [var Id,var Frames]&&int.Parse(Frames)>=3&&!Ids.Contains(Id)){Ids.Add(Id);break;}
            }
            Console.WriteLine($"ブラウザーの「実行」 {Name}: 渡すまで {Ready.TotalSeconds:0.0} 秒、3 コマ目まで {Clock.Elapsed.TotalSeconds:0.0} 秒");
        }
        try{
            await Run("最初（土台を作る）","");
            await Run("変更なし","");
            for(var Index=1;Index<=4;Index++){
                await Run("C# を変更 "+Index,$"WriteLine(\"probe-code-{Index}\")");
                Require(Edge.Lines.Contains("probe-code-"+Index),"変更した C# が、ページで動いていません。");
            }
            Require(Opened.Count==1,$"「実行」のたびに、ページが増えます。 {Opened.Count}");
            await Run("誤りを出す","Error.WriteLine(\"probe-error\")");
            await this.Until(()=>this.Find<TextBox>("Inspector").Text.Contains("probe-error",StringComparison.Ordinal),10,"ページで起きた誤りが、ログに出ません。 "+this.Find<TextBlock>("Status").Text);
            using(await this.Capture("browser-error",this.Page)){}
            // 配るのをやめても、Studio は待たされない。
            var Clock=Stopwatch.StartNew();
            await (Task)typeof(StudioPage).GetMethod("CloseBrowserPreview",Hidden)!.Invoke(this.Page,null)!;
            Require(Clock.Elapsed<TimeSpan.FromSeconds(1.5),$"ページが開いていると、配るのを終えるまで待たされます。 {Clock.Elapsed.TotalSeconds:0.0} 秒");
        }finally{File.Delete(this.Broken);}
    }
}
