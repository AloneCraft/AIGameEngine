using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private readonly ProfilePane Profile=new();

    private async void OpenProfile(object Sender,RoutedEventArgs Args){
        if(this.Game is not {} Name){this.Status.Text="ゲームを開いてください。";return;}
        this.ProfileContent.Content=this.Profile;
        this.ShowSheet(this.ProfileSheet);
        this.ProfileRun.Focus(FocusState.Programmatic);
        try{
            if(Profiling.Latest(this.Workspace,Name) is not {} Path){
                this.Profile.Visibility=Visibility.Collapsed;
                this.ProfileMessage.Text="まだ測っていません。「測る」を押すと、最適化した版を作り、同じ入力で 1 本と複数本を動かして比べます。";
                return;
            }
            // 文字の大きさが変わっていることがあるので、同じ結果でも描き直す。
            await this.ShowProfile(Path);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ProfileMessage.Text="前の結果を読めませんでした。"+Error.Message;}
    }

    private async Task ShowProfile(string Path){
        var (Result,Recording)=await Task.Run(()=>{
            var Loaded=Profiling.Load(Path);
            return (Loaded,Profiling.LoadRecording(Loaded.Recordings[0]));
        });
        this.Profile.Show(Result,Recording);
        this.ProfileMessage.Text=$"{File.GetLastWriteTime(Path):yyyy/MM/dd HH:mm} の結果。測った PC と条件での値です。グラフと帯は、複数本の 1 回目の記録です。";
    }

    private async void RunProfile(object Sender,RoutedEventArgs Args){
        var Frames=this.ProfileFrames.Value;
        if(!(Frames is >=20 and <=600)||Frames!=Math.Truncate(Frames)){this.ProfileMessage.Text="フレーム数には 20～600 の整数を指定してください。";return;}
        await this.Run(Sender,async Name=>{
            var Step=new Progress<string>(Text=>{if(this.Working){this.Status.Text=this.ProfileMessage.Text=Text;}});
            try{
                var Result=await Profiling.Run(this.Workspace,Name,new ProfileRequest((int)Frames,this.ProfileInput.Text),this.Lifetime.Token,((IProgress<string>)Step).Report);
                await this.ShowProfile(Result.Evidence);
            }catch(Exception Error)when(!this.Lifetime.IsCancellationRequested){
                this.ProfileMessage.Text="測れませんでした。"+Error.Message;
                throw;
            }
            this.Status.Text="速さの測定が終わりました";
            this.Feedback("saved",this.StatusPanel);
        });
    }
}
