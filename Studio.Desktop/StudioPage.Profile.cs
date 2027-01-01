using System.Diagnostics;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private readonly ProfilePane Profile=new();
    /// <summary>測っている間は、中止するための合図。ほかの画面は、そのまま使える。</summary>
    private CancellationTokenSource? ProfileStop;

    private void OpenProfile(object Sender,RoutedEventArgs Args){
        if(this.Game==null){this.Status.Text="ゲームを開いてください。";return;}
        this.OpenPane(ProfileTabPane);
    }
    private async void LoadProfile(){
        if(this.Game is not {} Name){return;}
        this.ProfileContent.Content=this.Profile;
        //測っている間は、進み具合の表示を残す。
        if(this.ProfileStop!=null){return;}
        try{
            this.ListProfileLevels(Name);
            if(Profiling.Latest(this.Workspace,Name) is not {} Path){
                this.Profile.Visibility=Visibility.Collapsed;
                this.ProfileMessage.Text="まだ測っていません。「測る」を押すと、このゲームを最適化したビルドで作り、窓を出さずに動かして速さを測ります。計算のスレッドが 1 本の場合と複数の場合を比べます。初回は数分かかります。";
                return;
            }
            // 文字の大きさが変わっていることがあるので、同じ結果でも描き直す。
            await this.ShowProfile(Path);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ProfileMessage.Text="前の結果を読めませんでした。"+Error.Message;}
    }

    /// <summary>測るレベルを並べる。最初は今開いているレベル。シーンを開いていなければ、起動時のレベル。</summary>
    private void ListProfileLevels(string Name){
        var All=ProfileLevels.List(this.Workspace,Name);
        //窓や描画の土台だけのシーンは、レベルではない。
        var Levels=All.Where(static Item=>!Item.Boot).ToArray();
        if(Levels.Length==0){Levels=[..All];}
        this.ProfileLevelBox.Items.Clear();
        foreach(var Level in Levels){
            var Label=Level.Name;
            if(Level.Startup){Label+="（起動時）";}
            this.ProfileLevelBox.Items.Add(new ComboBoxItem{Content=Label,Tag=Level.Path});
        }
        var Start=Array.FindIndex(Levels,Item=>Item.Path.Equals(this.OpenScenePath,StringComparison.OrdinalIgnoreCase));
        if(Start<0){Start=Array.IndexOf(Levels,ProfileLevels.Main(All));}
        this.ProfileLevelBox.SelectedIndex=Start<0&&Levels.Length>0?0:Start;
    }

    private async Task ShowProfile(string Path){
        var (Result,Recording)=await Task.Run(()=>{
            var Loaded=Profiling.Load(Path);
            return (Loaded,Profiling.LoadRecording(Loaded.Recordings[0]));
        });
        this.Profile.Show(Result,Recording);
        this.ProfileMessage.Text=$"{File.GetLastWriteTime(Path):yyyy/MM/dd HH:mm} の結果。測った PC と条件での値です。グラフと帯は、複数のスレッドで測った 1 回目の記録です。";
    }

    private void RunProfile(object Sender,RoutedEventArgs Args){
        if(this.ProfileStop is {} Active){Active.Cancel();return;}
        var Frames=this.ProfileFrames.Value;
        if(!(Frames is >=20 and <=600)||Frames!=Math.Truncate(Frames)){this.ProfileMessage.Text="フレーム数には 20～600 の整数を指定してください。";return;}
        this.AfterMapCheck("速さを測る","測る","測りませんでした。",()=>this.MeasureProfile(Sender,(int)Frames));
    }

    private async void MeasureProfile(object Sender,int Frames){
        if(this.ProfileStop!=null){return;}
        if(this.Game is not {} Name){this.Status.Text="ゲームを開いてください。";return;}
        using var Stop=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.ProfileStop=Stop;
        var Turn=false;
        try{
            this.SavePending();
            this.Feedback("click",(FrameworkElement)Sender);
            this.ShowMeasuring(true);
            this.Working=true;
            var Step=new Progress<string>(Text=>{if(this.ProfileStop==Stop&&!Stop.IsCancellationRequested){this.Status.Text=this.ProfileMessage.Text=Text;}});
            //ほかのビルドと重ねない。測っている間の「実行」やビルドは、終わるまで待つ。
            if(this.BuildTurn.CurrentCount==0){this.Status.Text=this.ProfileMessage.Text="ほかのビルドが終わるのを待っています（終わると、測るためのゲームを作り始めます）…";}
            await this.BuildTurn.WaitAsync(Stop.Token);
            Turn=true;
            var Level=(this.ProfileLevelBox.SelectedItem as ComboBoxItem)?.Tag as string;
            var Result=await Profiling.Run(this.Workspace,Name,new ProfileRequest(Frames,this.ProfileInput.Text,Level:Level),Stop.Token,((IProgress<string>)Step).Report);
            if(this.Game!=Name){return;}
            await this.ShowProfile(Result.Evidence);
            this.Status.Text="速さの測定が終わりました";
            this.Feedback("saved",this.StatusPanel);
        }catch(global::System.Exception Error)when(Stop.IsCancellationRequested&&!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            //中止でプロセスを止めた直後は、失敗の形で返ることもある。中止として扱う。
            Trace.WriteLine(Error.Message);
            if(!this.Lifetime.IsCancellationRequested&&this.Game==Name){this.Status.Text=this.ProfileMessage.Text="測るのを中止しました。";}
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            if(!this.Lifetime.IsCancellationRequested){
                this.ProfileMessage.Text="測れませんでした。"+Error.Message;
                this.ShowError(Error);
            }
        }finally{
            if(Turn){this.BuildTurn.Release();}
            this.ProfileStop=null;
            if(!this.Lifetime.IsCancellationRequested){
                this.ShowMeasuring(false);
                // 失敗の印は、次の操作まで残す。
                if(this.StatusIcon.Kind=="error"){this.IsWorking=false;}else{this.Working=false;}
            }
        }
    }

    private void ShowMeasuring(bool Measuring){
        Ui.SetIcon(this.ProfileRun,Measuring?"close":"run");
        Ui.SetLabel(this.ProfileRun,Measuring?StopLabel:"測る");
        this.ProfileLevelBox.IsEnabled=!Measuring;
        this.ProfileFrames.IsEnabled=!Measuring;
        this.ProfileInput.IsEnabled=!Measuring;
    }
}
