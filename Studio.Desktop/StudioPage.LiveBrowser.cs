using System.Diagnostics;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

/// <summary>ブラウザーでの「実行」。土台を一度だけ発行し、次からはゲームの dll だけを作って配る。</summary>
public sealed partial class StudioPage {
    /// <summary>ページから届いた誤りのうち、ログに残す数。毎コマ同じ誤りが出ても、増え続けないようにする。</summary>
    private const int PageErrorLimit=20;
    private LiveGame? BrowserLive;
    private readonly List<string> PageErrors=[];
    /// <summary>ページを開く方法。試験では、画面に出ないブラウザーに替える。</summary>
    private Action<string> OpenPage=Url=>{using var Browser=Process.Start(new ProcessStartInfo(Url){UseShellExecute=true});};

    private async Task RunInBrowser(string Name,CancellationToken Token){
        this.Status.Text="ブラウザー用に用意しています…";
        // 開いているゲームが替わると CloseLive が閉じるので、ここにあるのは今のゲームのもの。
        this.LiveFor(Name);
        if(this.BrowserLive is not { } Live){
            this.BrowserLive=Live=new LiveGame(GameCompiler,this.Workspace,Name,LivePlatform.Browser);
            Live.Building+=()=>this.DispatcherQueue.TryEnqueue(()=>{
                if(this.BrowserLive==Live){this.Status.Text="ブラウザー用の土台を作っています。次からは速くなります…";}
            });
        }
        var Version=await this.VersionToRun(Live,Token);
        if(this.BrowserLive!=Live){throw new OperationCanceledException(Token);}
        this.PageErrors.Clear();
        if(this.BrowserPreview?.Live==null){
            await this.CloseBrowserPreview();
            var Pages=new BrowserLivePages(Name);
            Pages.Failed+=Text=>this.DispatcherQueue.TryEnqueue(()=>{if(this.BrowserPreview?.Live==Pages){this.ShowPageError(Text);}});
            this.BrowserPreview=await BrowserGamePreview.Start(this.Workspace.BrowserLiveRoot(Name),this.Lifetime.Token,Live:Pages);
        }
        var Preview=this.BrowserPreview;
        Preview.Live!.Set(Version.Code);
        Token.ThrowIfCancellationRequested();
        if(Preview.Live.Count>0){
            Preview.Live.Reload();
            this.Status.Text="開いているページを新しい版にしました · "+Preview.Url;
        }else{
            this.OpenPage(Preview.Url);
            this.Status.Text="ブラウザー · "+Preview.Url;
        }
        this.WarmBrowser(Live);
    }
    /// <summary>次に C# かシーンを変えたとき、すぐ作れるようにしておく。</summary>
    private async void WarmBrowser(LiveGame Live)=>await this.Quietly(async()=>{
        await Task.Delay(TimeSpan.FromSeconds(3),this.Lifetime.Token);
        if(this.BrowserLive==Live&&HasRoom){await Live.Prepare(new Dictionary<string,string>(),this.Lifetime.Token);}
    });
    private void ShowPageError(string Text){
        if(this.PageErrors.Count>=PageErrorLimit){return;}
        this.PageErrors.Add(Text);
        this.Inspector.Text=string.Join(Environment.NewLine+Environment.NewLine,this.PageErrors);
        if(this.PageErrors.Count>1){return;}
        this.LogTab.IsChecked=true;
        this.ShowError(new IOException("ブラウザーのゲームで誤りがありました。理由は下部のログにあります。"));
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
