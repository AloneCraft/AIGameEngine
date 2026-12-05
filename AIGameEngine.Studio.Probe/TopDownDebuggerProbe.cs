using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
namespace AIGameEngine.Studio.Probe;
internal sealed class TopDownDebuggerProbe(WorkspaceOptions Options,bool EditScore,bool StopAtBreakpoint=false):Application{
    private Window?Window;
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options,"TopDown Pickup");
        this.Window=new Window{Content=Page};
        Page.Loaded+=async(_,_)=>{
            try{await Check(Page);}catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }
    private async Task Check(StudioPage Page){
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        void Click(string Name)=>((IInvokeProvider)new ButtonAutomationPeer(Find<Button>(Name))).Invoke();
        var Editor=Find<TextBox>("Code");
        Find<CheckBox>("Audio").IsChecked=false;
        Find<ListView>("Files").SelectedItem="Gameplay/Pickups.cs";
        var Original=Editor.Text;
        try{
            if(EditScore){
                const string Rule="Score.Points+Pickup.Points";
                if(!Original.Contains(Rule,StringComparison.Ordinal)){throw new InvalidDataException("編集対象の得点式がありません。");}
                Editor.Text=Original.Replace(Rule,Rule+"+1",StringComparison.Ordinal);
                Click("SaveButton");
                await Task.Yield();
                if(!Options.Open().Read("TopDown Pickup","Gameplay/Pickups.cs").Text.Contains(Rule+"+1",StringComparison.Ordinal)){
                    throw new InvalidDataException("コード画面の得点式を保存できません。");
                }
            }
            await DebugPickup();
        }finally{
            if(EditScore){
                Find<ListView>("Files").SelectedItem="Gameplay/Pickups.cs";
                Editor.Text=Original;
                Click("SaveButton");
                await Task.Yield();
            }
        }
        async Task DebugPickup(){
            const string Statement="Pickup.Collected=true;";
            var ScoreUpdate=Editor.Text.IndexOf("Score.Points=checked(",StringComparison.Ordinal);
            int Offset;
            if(ScoreUpdate<0){
                Offset=-1;
            }else{
                Offset=Editor.Text.IndexOf(Statement,ScoreUpdate,StringComparison.Ordinal);
            }
            if(Offset<0){throw new InvalidDataException("取得処理をコード画面で開けません。");}
            Editor.Select(Offset,0);
            Click("DebugBreakButton");
            await Task.Yield();
            var Location=Find<TextBlock>("DebugLocation");
            if(!Location.Text.StartsWith("設定",StringComparison.Ordinal)){
                throw new InvalidDataException("ブレークポイントを設定できません。 "+Location.Text);
            }
            Click("DebugStartButton");
            await Task.Yield();
            await WaitFor(()=>Page.IsEnabled&&Location.Text.StartsWith("停止",StringComparison.Ordinal),TimeSpan.FromMinutes(5));
            if(Editor.Text.Substring(Editor.SelectionStart,Editor.SelectionLength).Trim()!=Statement||!Location.Text.Contains("Gameplay/Pickups.cs",StringComparison.Ordinal)){
                throw new InvalidDataException("取得処理以外で停止しました。 "+Location.Text);
            }
            if(StopAtBreakpoint){
                var Report=Environment.GetEnvironmentVariable("CGE_AUTOMATION_REPORT")
                    ??throw new InvalidOperationException("ゲームの観測先が指定されていません。");
                if(!int.TryParse(await File.ReadAllTextAsync(Report+".pid"),out var Pid)||Pid==Environment.ProcessId){
                    throw new InvalidDataException("ゲームのプロセスを特定できませんでした。");
                }
                using var Game=System.Diagnostics.Process.GetProcessById(Pid);
                Click("DebugStopButton");
                await WaitFor(()=>Location.Text=="デバッグを終了しました。"&&Game.HasExited,TimeSpan.FromSeconds(25));
                if(Find<Button>("DebugStopButton").IsEnabled||Find<Button>("DebugContinueButton").IsEnabled||Find<Button>("DebugEvaluateButton").IsEnabled){
                    throw new InvalidDataException("デバッグを終了した後も停止中の操作が有効です。");
                }
                Console.WriteLine($"ブレーク中の終了操作でゲームプロセス {Pid} が停止しました。");
                return;
            }
            var Expression=Find<TextBox>("DebugExpression");
            Expression.Text="Score.Points";
            await Task.Yield();
            var Evaluate=Find<Button>("DebugEvaluateButton");
            Console.WriteLine($"Watch: page={Page.IsEnabled}, button={Evaluate.IsEnabled}, expression={Expression.Text}");
            Click("DebugEvaluateButton");
            var Value=Find<TextBlock>("DebugValue");
            var Label=Find<TextBlock>("DebugResultExpression");
            await WaitFor(()=>{string 選んだ値;
            if(EditScore){
                選んだ値="11";
            }else{
                選んだ値="10";
            }
            return Label.Text=="Score.Points ="&&Value.Text==選んだ値&&Value.TextAlignment==Microsoft.UI.Xaml.TextAlignment.Right;},TimeSpan.FromSeconds(15));
            Console.WriteLine("Pickup breakpoint: "+Label.Text+" "+Value.Text);
            Click("DebugContinueButton");
            await WaitFor(()=>Location.Text.StartsWith("停止",StringComparison.Ordinal)&&Value.Text=="",TimeSpan.FromSeconds(30));
            Click("DebugEvaluateButton");
            await WaitFor(()=>{string 選んだ値2;
            if(EditScore){
                選んだ値2="37";
            }else{
                選んだ値2="35";
            }
            return Label.Text=="Score.Points ="&&Value.Text==選んだ値2;},TimeSpan.FromSeconds(15));
            Console.WriteLine("Pickup breakpoint after continue: "+Label.Text+" "+Value.Text);
            Click("DebugContinueButton");
            await WaitFor(()=>Location.Text=="デバッグが終了しました。",TimeSpan.FromSeconds(40));
            async Task WaitFor(Func<bool>Ready,TimeSpan Timeout){
                using var Deadline=new CancellationTokenSource(Timeout);
                try{
                    while(!Ready()){await Task.Delay(50,Deadline.Token);}
                }catch(OperationCanceledException){
                    throw new TimeoutException(Location.Text+" / "+Find<TextBlock>("Status").Text+" / "+Find<TextBlock>("DebugValue").Text
                        +"\n"+Find<TextBox>("Inspector").Text);
                }
            }
        }
    }
}
