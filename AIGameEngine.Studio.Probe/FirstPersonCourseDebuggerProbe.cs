using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
namespace AIGameEngine.Studio.Probe;
internal sealed class FirstPersonCourseDebuggerProbe(WorkspaceOptions Options):Application{
    private const string Game="FirstPerson Course",FileName="Gameplay/CheckpointCourse.cs";
    private Window?Host;
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options,Game);
        Host=new Window{Content=Page};
        Page.Loaded+=async(_,_)=>{
            try{await Verify(Page);}catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();Exit();}
        };
        Host.Activate();
    }
    private async Task Verify(StudioPage Page){
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        void Click(string Name)=>((IInvokeProvider)new ButtonAutomationPeer(Find<Button>(Name))).Invoke();
        Find<CheckBox>("Audio").IsChecked=false;
        Find<ListView>("Files").SelectedItem=FileName;
        await Task.Yield();
        var Code=Find<TextBox>("Code");
        var Original=Code.Text;
        var Workspace=Options.Open();
        var Source=Workspace.Read(Game,FileName);
        var SaveRoot=Path.Combine(Options.Engine,".artifacts","verification","round2","debug-saves",Guid.NewGuid().ToString("N"));
        var PreviousSaveDirectory=Environment.GetEnvironmentVariable("CGE_GAME_SAVE_DIRECTORY");
        const string Assignment="Course.Finished=true;";
        const string Stop="if(State.World.TrySetComponent(Parent.Entity,Course)){";
        int Anchor(string Text,string Needle){
            if(Text.IndexOf(Needle,StringComparison.Ordinal)is>=0 and var Offset){
                return Offset;
            }else{
                throw new InvalidDataException("チェックポイントの C# が見つかりません。 "+Needle);
            }
        }
        var Member=Anchor(Original,Assignment)+"Course.".Length;
        var Location=Find<TextBlock>("DebugLocation");
        var Value=Find<TextBlock>("DebugValue");
        var Label=Find<TextBlock>("DebugResultExpression");
        var Suggestions=Find<ListView>("Suggestions");
        var SourceRevision=Source.Revision;
        try{
            Code.Text=Original.Remove(Member,"Finished".Length);
            Code.Select(Member,0);
            Console.WriteLine($"補完を要求 · {FileName}, cursor={Code.SelectionStart}, expected={Member}");
            await Until(()=>Suggestions.Visibility==Visibility.Visible&&Suggestions.Items.Any(Item=>Item.ToString()=="Finished"),120);
            Console.WriteLine("編集中の Course. に Finished を補完できました。");
            Code.Text=Original;
            await Task.Yield();
            var OriginalLine=await StopAndInspect("Course.Count",1);
            Code.Select(Anchor(Code.Text,Stop),0);
            Click("DebugBreakButton");
            await Until(()=>Location.Text.StartsWith("解除",StringComparison.Ordinal),5);
            var Modified=Original.Insert(Anchor(Original,Stop),"var ObservedCount=Course.Count+10;\n        ");
            Code.Text=Modified;
            Click("SaveButton");
            await Until(()=>Workspace.Read(Game,FileName).Revision!=Source.Revision,8);
            SourceRevision=Workspace.Read(Game,FileName).Revision;
            var ChangedLine=await StopAndInspect("ObservedCount",11);
            if(ChangedLine!=OriginalLine+1){throw new InvalidDataException("変更後の停止行が一致しません。");}
        }finally{
            Environment.SetEnvironmentVariable("CGE_GAME_SAVE_DIRECTORY",PreviousSaveDirectory);
            var Latest=Workspace.Read(Game,FileName);
            if(Latest.Revision==SourceRevision&&Latest.Text!=Source.Text){Workspace.Save(Game,FileName,Source.Text,Latest.Revision);}
        }
        async Task<int>StopAndInspect(string Expression,int Expected){
            Environment.SetEnvironmentVariable("CGE_GAME_SAVE_DIRECTORY",Path.Combine(SaveRoot,Expected.ToString()));
            var Offset=Anchor(Code.Text,Stop);
            var Line=Code.Text[..Offset].ReplaceLineEndings("\n").Count(Character=>Character=='\n')+1;
            Code.Select(Offset,0);
            Click("DebugBreakButton");
            await Until(()=>Location.Text.StartsWith("設定",StringComparison.Ordinal),5);
            Click("DebugStartButton");
            await Until(()=>Page.IsEnabled&&Location.Text.StartsWith("停止",StringComparison.Ordinal),300);
            if(!Code.SelectedText.Contains(Stop,StringComparison.Ordinal)||!Location.Text.Contains(FileName,StringComparison.Ordinal)
                ||!Location.Text.Contains($"{Line} 行",StringComparison.Ordinal)){
                throw new InvalidDataException("ソースと停止行が一致しません。 "+Location.Text);
            }
            var Input=Find<TextBox>("DebugExpression");
            Input.Text=Expression;
            await Task.Yield();
            Click("DebugEvaluateButton");
            await Until(()=>Label.Text==Expression+" ="&&Value.Text==Expected.ToString()&&Value.TextAlignment==Microsoft.UI.Xaml.TextAlignment.Right,15);
            Console.WriteLine(Location.Text+" / "+Label.Text+" "+Value.Text);
            Input.Text="Parent.Entity.Id";
            await Task.Yield();
            Click("DebugEvaluateButton");
            await Until(()=>Label.Text=="Parent.Entity.Id ="&&int.TryParse(Value.Text,out _),15);
            Console.WriteLine(Label.Text+" "+Value.Text);
            Input.Text="\"123\"";
            await Task.Yield();
            Click("DebugEvaluateButton");
            await Until(()=>Label.Text=="\"123\" ="&&Value.Text.Trim('"')=="123"&&Value.TextAlignment==Microsoft.UI.Xaml.TextAlignment.Left,15);
            Click("DebugContinueButton");
            await Until(()=>Location.Text=="デバッグが終了しました。"||Location.Text.StartsWith("停止",StringComparison.Ordinal),60);
            if(Location.Text.StartsWith("停止",StringComparison.Ordinal)){
                Click("DebugContinueButton");
                await Until(()=>Location.Text=="デバッグが終了しました。",60);
            }
            return Line;
        }
        async Task Until(Func<bool>Condition,int Seconds){
            var End=DateTime.UtcNow.AddSeconds(Seconds);
            while(!Condition()){
                if(DateTime.UtcNow>=End){throw new TimeoutException(Location.Text+" / "+Value.Text+" / "+Find<TextBlock>("Status").Text);}
                await Task.Delay(50);
            }
        }
    }
}
