using System.Diagnostics;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

/// <summary>ブラウザーでの「実行」。土台を一度だけ発行し、次からはゲームの dll だけを作って配る。</summary>
public sealed partial class StudioPage {
    /// <summary>ページから届いた誤りのうち、ログに残す数。毎コマ同じ誤りが出ても、増え続けないようにする。</summary>
    private const int PageLogLimit=20;
    /// <summary>読み直させたページが、つながり直すのを待つ時間。</summary>
    private static readonly TimeSpan ReloadLimit=TimeSpan.FromSeconds(10);
    private LiveGame? BrowserLive;
    private readonly List<string> PageLog=[];
    private bool PageStopped;
    /// <summary>ページで動いているゲームの、始めた順の番号。</summary>
    private int PageRun;
    /// <summary>ページを開く方法。試験では、画面に出ないブラウザーに替える。</summary>
    private Action<string> OpenPage=Url=>{using var Browser=Process.Start(new ProcessStartInfo(Url){UseShellExecute=true});};

    private async Task RunInBrowser(string Name,CancellationToken Token){
        this.Status.Text="ブラウザー用に用意しています…";
        var Live=this.BrowserLiveFor(Name);
        var Version=await this.VersionToRun(Live,Token);
        this.PageLog.Clear();
        this.PageStopped=false;
        if(this.BrowserPreview?.Live==null){
            await this.CloseBrowserPreview();
            var Pages=new BrowserLivePages(Name);
            Pages.Wrote+=(Text,Stopped)=>this.DispatcherQueue.TryEnqueue(()=>{if(this.BrowserPreview?.Live==Pages){this.ShowPageLog(Text,Stopped);}});
            Token.ThrowIfCancellationRequested();
            var Made=await BrowserGamePreview.Start(this.Workspace.BrowserLiveRoot(Name),this.Lifetime.Token,Live:Pages);
            // 待つ間にゲームが切り替わったら、前のゲームを配らない。
            if(Token.IsCancellationRequested||this.BrowserLive!=Live){
                await Made.DisposeAsync();
                throw new OperationCanceledException(Token);
            }
            this.BrowserPreview=Made;
        }
        Token.ThrowIfCancellationRequested();
        var Preview=this.BrowserPreview;
        Preview.Live!.Set(Version.Code);
        this.PageRun=++this.RunCount;
        var Reloaded=Preview.Live.Reload();
        if(Reloaded){
            // ゲームに終わらない処理があると、ページは読み直しの合図を受け取れない。
            if(!await Preview.Live.Arrives(ReloadLimit,Token)){
                Preview.Live.GiveUp();
                throw new IOException("ブラウザーのページが応答しません。そのタブを閉じて、もう一度実行してください。");
            }
            this.Status.Text="開いているページを新しい版にしました · "+Preview.Url;
        }else if(!await this.PageComes(Preview,Token)){
            Preview.Live.Expect();
            try{this.OpenPage(Preview.Url);}
            catch{
                Preview.Live.GiveUp();
                throw;
            }
        }
        if(!Reloaded){this.Status.Text="ブラウザー · "+Preview.Url;}
        // ページは、動いているノードを知らせない。前に動かした Windows のゲームの色を、このゲームのものに見せない。
        this.LeaveGraphWatch();
        this.WarmBrowser(Live);
    }
    private LiveGame BrowserLiveFor(string Name){
        // 開いているゲームが替わると CloseLive が閉じるので、ここにあるのは今のゲームのもの。
        this.LiveFor(Name);
        if(this.BrowserLive is { } Active){return Active;}
        var Live=new LiveGame(GameCompiler,this.Workspace,Name,LivePlatform.Browser);
        this.BrowserLive=Live;
        void Tell(){if(this.BrowserLive==Live){this.Status.Text="ブラウザー用の土台を作っています。次からは速くなります…";}}
        // 後に回すと、すぐに失敗したときの理由を上書きする。
        Live.Building+=()=>{
            if(this.DispatcherQueue.HasThreadAccess){Tell();}else{this.DispatcherQueue.TryEnqueue(Tell);}
        };
        Live.Checked+=Found=>this.DispatcherQueue.TryEnqueue(()=>{if(this.BrowserLive==Live){this.ShowCheck(Found,LogSource.BrowserCheck);}});
        return Live;
    }
    /// <summary>少し前に開いたか読み直させたページが、つながるのを待つ。そのページをもう閉じていれば偽。</summary>
    private async Task<bool> PageComes(BrowserGamePreview Preview,CancellationToken Token){
        var Left=Preview.Live!.Coming;
        if(Left<=TimeSpan.Zero){return false;}
        this.Status.Text="ページが開くのを待っています · "+Preview.Url;
        return await Preview.Live.Arrives(Left,Token);
    }
    /// <summary>次に C# かシーンを変えたとき、すぐ作れるようにしておく。</summary>
    private async void WarmBrowser(LiveGame Live)=>await this.Quietly(async()=>{
        await Task.Delay(TimeSpan.FromSeconds(3),this.Lifetime.Token);
        // 待つ間に別の動かし先へ戻したら、2 つ目のコンパイラーを起動しない。
        if(this.BrowserLive==Live&&this.TargetTag=="Browser"&&HasRoom){await Live.Prepare(new Dictionary<string,string>(),this.Lifetime.Token);}
    });
    /// <summary>動いているゲームの注意は、ログに載せるだけにする。止まった理由は、注意が多くても必ず先頭に出す。</summary>
    private void ShowPageLog(string Text,bool Stopped){
        if(this.PageRun!=this.RunCount){
            // 後から始めた別の「実行」のログを上書きしない。
            if(Stopped&&!this.PageStopped){
                this.PageStopped=true;
                this.Status.Text="前にブラウザーで始めたゲームが、誤りで止まりました。";
            }
            return;
        }
        var First=Stopped&&!this.PageStopped;
        if(!First&&this.PageLog.Count>=PageLogLimit){return;}
        this.PageLog.Insert(First?0:this.PageLog.Count,Text);
        this.Inspector.Text=string.Join(Environment.NewLine+Environment.NewLine,this.PageLog);
        if(!First){return;}
        this.PageStopped=true;
        this.LogTab.IsChecked=true;
        this.ShowError(new IOException("ブラウザーのゲームが、誤りで止まりました。理由は下部のログにあります。"));
    }
    private async Task CloseBrowserPreview(){
        if(this.BrowserPreview is not { } Previous){return;}
        this.BrowserPreview=null;
        await Previous.DisposeAsync();
    }
    private async void CloseBrowserLive(){
        this.BrowserLive?.Dispose();
        this.BrowserLive=null;
        await this.Quietly(this.CloseBrowserPreview);
    }
}
