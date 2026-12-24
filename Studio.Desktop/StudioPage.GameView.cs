using System.Text.Json;
using AIGameEngine.Authoring;
using CSharpGameEngine.Contracts;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace AIGameEngine.Studio;

/// <summary>
/// 「ゲームと同じ表示」と効果の入り切り。準備ができるまでと、できなかったときは、軽い表示を出したまま理由を書く。
/// ここで変える設定は画面だけのもので、シーンには保存しない。
/// </summary>
public sealed partial class StudioPage {
    private const string ViewFolder="game-view";
    /// <summary>ビルドは 1 つずつ行う。裏の準備と、利用者の「実行」「ビルド」がぶつからないようにする。</summary>
    private readonly SemaphoreSlim BuildTurn=new(1,1);
    private bool WantsGameView=StudioSettings.GameView;
    private RenderPreviewEffects ShownEffects=StudioSettings.Effects;
    private GameView? RunningView;
    private CancellationTokenSource? ViewStart;
    private (string Game,string Scene)? ViewTarget;
    private RenderPreviewTransformOverride? DragValue;
    /// <summary>描いている版。</summary>
    private GameViewSource? ViewSource;
    private DateTime ViewWritten;
    /// <summary>物の構成が、描いている版と違う間は真。合わせている間は、前の絵を残す。</summary>
    private bool ViewStale;
    /// <summary>構成が違うまま時間がかかっているか、合わせられなかったので、軽い表示にしている。</summary>
    private bool ViewHidden;
    /// <summary>最後に版を作ったときの、シーンの文字。同じ文字で繰り返さない。</summary>
    private string? ViewBuiltFor;
    private bool Matching,MatchAgain;
    /// <summary>描画のプロセスに、版の読み込みを頼んでいる。</summary>
    private bool ViewSwapping;
    /// <summary>C# かシーンの誤りで始められなかった。シーンを直したら、もう一度試す。</summary>
    private bool ViewBuildFailed;
    /// <summary>構成を合わせる間、前の絵を残す長さ。これより長ければ、足した物が見えるように軽い表示にする。</summary>
    private static readonly TimeSpan OldPictureTime=TimeSpan.FromSeconds(5);
    /// <summary>残った古い版がこれより多ければ、描画のプロセスを作り直す。</summary>
    private const int MostUnreleased=4;

    private static readonly (string Name,RenderPreviewEffects Effect)[] EffectNames=[
        (nameof(EffectIndirect),RenderPreviewEffects.GlobalIllumination),(nameof(EffectFog),RenderPreviewEffects.Fog),
        (nameof(EffectClouds),RenderPreviewEffects.Clouds),(nameof(EffectBloom),RenderPreviewEffects.Bloom),
    ];

    private void InitializeGameView(){
        foreach(var (Name,Effect) in EffectNames){
            var Item=(CheckBox)this.FindName(Name);
            Item.IsChecked=(this.ShownEffects&Effect)!=0;
            Item.Click+=(_,_)=>{
                this.ShownEffects&=~Effect;
                if(Item.IsChecked==true){this.ShownEffects|=Effect;}
                this.NavigationPreview.Invalidate();
                this.SaveView(()=>StudioSettings.Effects=this.ShownEffects);
            };
        }
        this.LightViewButton.Click+=(_,_)=>this.ChooseView(false);
        this.GameViewButton.Click+=(_,_)=>this.ChooseView(true);
        this.ShowViewNotice(OperatingSystem.IsWindows()?"":"ゲームと同じ表示は、Windows 版の Studio で使えます。",InScene:false);
        this.ShowViewChoice();
    }
    private void SaveView(Action Save){
        try{Save();}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){this.ShowError(Error);}
    }
    private void ChooseView(bool Game){
        if(Game&&!OperatingSystem.IsWindows()){this.ShowViewChoice();return;}
        var Again=Game&&this.WantsGameView&&this.RunningView==null;
        this.WantsGameView=Game;
        this.SaveView(()=>StudioSettings.GameView=Game);
        // 失敗した後に選び直したら、もう一度準備する。
        if(Again){this.ViewTarget=null;}
        this.ShowViewChoice();
        this.UpdateGameView();
    }
    private void ShowViewChoice(){
        this.LightViewButton.IsChecked=!this.WantsGameView||!OperatingSystem.IsWindows();
        this.GameViewButton.IsChecked=this.WantsGameView&&OperatingSystem.IsWindows();
        this.GameViewButton.IsEnabled=OperatingSystem.IsWindows();
        foreach(var (Name,_) in EffectNames){((CheckBox)this.FindName(Name)).IsEnabled=this.GameViewButton.IsChecked==true;}
    }
    /// <summary>メニューと、3D 画面の左上に、いまの状態を出す。</summary>
    private void ShowViewNotice(string Text,bool InScene=true){
        this.ViewReason.Text=Text;
        this.ViewReason.Visibility=Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        this.GameViewNotice.Text=InScene?Text:"";
        this.GameViewNoticeArea.Visibility=InScene&&Text.Length>0?Visibility.Visible:Visibility.Collapsed;
    }

    /// <summary>シーン、設定、3D 画面の準備のどれかが変わったときに呼ぶ。</summary>
    private void UpdateGameView(){
        if(!OperatingSystem.IsWindows()){return;}
        (string,string)? Target=null;
        if(this.WantsGameView&&this.Game is { } Name&&this.ViewportDocument is { } Scene&&this.NavigationPreview.IsWebGpuInitialized==true){
            Target=(Name,Scene.Path);
        }
        if(Target!=this.ViewTarget){
            this.ViewTarget=Target;
            this.RestartGameView();
        }else if(this.ViewBuildFailed&&this.ViewStart==null&&this.ViewportDocument?.Text!=this.ViewBuiltFor){this.RestartGameView();}
        else if(this.ViewStale&&this.ViewportDocument?.Text!=this.ViewBuiltFor){this.MatchVersion();}
        this.NavigationPreview.Invalidate();
    }
    private void StopGameView(){
        this.ViewStart?.Cancel();
        this.ViewStart?.Dispose();
        this.ViewStart=null;
        this.CloseView();
    }
    private void CloseView(){
        this.RunningView?.Dispose();
        this.RunningView=null;
        this.ViewSource=null;
        (this.ViewStale,this.ViewHidden,this.ViewBroken,this.ViewSwapping)=(false,false,false,false);
        this.NavigationPreview.ConnectPicture(null,null);
    }
    /// <summary>描画のプロセスから作り直す。</summary>
    private void RestartGameView(){
        this.StopGameView();
        (this.ViewBuiltFor,this.ViewBuildFailed)=(null,false);
        if(this.ViewTarget==null){
            this.ShowViewNotice("");
            return;
        }
        this.ViewStart=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.ShowViewNotice("ゲームと同じ表示を準備しています…");
        this.MatchVersion();
    }

    /// <summary>
    /// 3D 画面を、今のコードとシーンに合わせる。保存していないシーンの変更も使う。
    /// 続けて呼ばれたら、動いている処理の後に、最後の分だけをもう一度行う。
    /// </summary>
    private async void MatchVersion(){
        this.MatchAgain=true;
        if(this.Matching){return;}
        this.Matching=true;
        try{
            while(this.MatchAgain&&this.ViewStart is { } Start){
                this.MatchAgain=false;
                var Token=Start.Token;
                try{await this.MatchOnce(Token);}
                catch(OperationCanceledException)when(Token.IsCancellationRequested){}
                catch(GameBuildException Error){if(!Token.IsCancellationRequested){this.ExplainBuildError(Error);}}
                catch(Exception Error)when(!this.Lifetime.IsCancellationRequested){if(!Token.IsCancellationRequested){this.FailGameView(Error.Message);}}
            }
        }finally{this.Matching=false;}
    }
    private async Task MatchOnce(CancellationToken Token){
        if(this.ViewTarget is not { } Target||this.ViewportDocument is not { } Scene){return;}
        var Live=this.LiveFor(Target.Game);
        // 少し古くても、前のビルドがあればすぐに出す。最新の版は、できてから替える。
        if(this.RunningView==null&&await Task.Run(Live.Shown,Token) is { } Shown){
            Token.ThrowIfCancellationRequested();
            this.StartView(new(Shown,null),Scene);
        }
        // 続けて起きる変更を 1 回にまとめる。
        await Task.Delay(120,Token);
        Scene=this.ViewportDocument??Scene;
        this.ViewBuiltFor=Scene.Text;
        var Version=await this.LatestVersion(Target.Game,new(){[Scene.Path]=Scene.Text},Token);
        Token.ThrowIfCancellationRequested();
        if(this.ViewStart?.Token!=Token){return;}
        if(this.RunningView is not { } View||this.ViewSource is not { } Now||View.Unreleased>MostUnreleased
            ||Now.Version.AssemblyPath!=Version.AssemblyPath||File.GetLastWriteTimeUtc(Version.AssemblyPath)!=this.ViewWritten){
            // 普通のビルドをした後は、エンジンの dll も替わったかもしれないので、プロセスから作り直す。
            this.StartView(Version,Scene);
        }else if(!SameCode(Now.Version.Code,Version.Code)){
            this.ViewSource=new(Version,SceneName(Scene.Text));
            this.ViewSwapping=true;
            View.Swap(this.ViewSource);
        }else if(!this.ViewSwapping){
            this.ViewBroken=false;
            if(this.ViewStale){this.HideStaleView(NeverMatches);}
            else if(View.Pictures>0){this.ShowViewNotice("");}
        }
        this.PrepareRun(Version);
    }
    private static bool SameCode(LiveAssembly? A,LiveAssembly? B)=>
        ReferenceEquals(A,B)||(A!=null&&B!=null&&A.Assembly.AsSpan().SequenceEqual(B.Assembly));

    private void StartView(GameVersion Version,Document Scene){
        this.CloseView();
        this.ViewSource=new(Version,SceneName(Scene.Text));
        this.ViewWritten=File.GetLastWriteTimeUtc(Version.AssemblyPath);
        // 読み込んでいる間に編集した分も、最初から渡す。
        var Moment=new ViewportMoment(this.NavigationPreview.ViewPose.Position,0,0,null,null,null);
        GameView? Made=null;
        Made=new GameView(ViewHost,this.ViewSource,this.WantView(Moment,this.ViewportDocument?.Text??Scene.Text,1280,720),
            Drawn:()=>this.OnView(Made,()=>{
                if(!this.ViewStale&&!this.ViewBroken&&!this.LiveBuilding){this.ShowViewNotice("");}
                this.NavigationPreview.Invalidate();
            }),
            StaleChanged:Stale=>this.OnView(Made,()=>this.ViewStaleChanged(Stale)),
            Swapped:Problem=>this.OnView(Made,()=>{
                (this.ViewBroken,this.ViewSwapping)=(Problem!=null,false);
                if(Problem!=null){this.ShowViewNotice("新しい版を始められないため、前の版を表示しています。"+Problem.Message);}
                else if(this.ViewStale&&!this.Matching&&this.ViewportDocument?.Text==this.ViewBuiltFor){this.HideStaleView(NeverMatches);}
                this.NavigationPreview.Invalidate();
            }),
            Failed:Error=>this.OnView(Made,()=>this.ExplainViewError(Error.Message)));
        this.RunningView=Made;
        this.NavigationPreview.ConnectPicture(
            ()=>this.ViewHidden?null:Made.Take(),
            (Now,Width,Height)=>{if(this.ViewportDocument is { } Shown){Made.Ask(this.WantView(Now,Shown.Text,Width,Height));}});
    }
    private static string ViewHost=>Path.Combine(AppContext.BaseDirectory,ViewFolder,"EditorPreview.Host.dll");
    /// <summary>前の版を描き続けていて、その理由を出している。</summary>
    private bool ViewBroken;

    private void ViewStaleChanged(bool Stale){
        this.ViewStale=Stale;
        if(!Stale){
            this.ViewHidden=false;
            this.NavigationPreview.Invalidate();
            return;
        }
        var Edited=this.ViewportDocument?.Text!=this.ViewBuiltFor;
        // 版を作っているか替えている途中なら、その結果を待つ。
        if(!Edited&&!this.Matching&&!this.ViewSwapping){
            this.HideStaleView(NeverMatches);
            return;
        }
        this.ShowViewNotice("物の構成を合わせています…");
        this.HideLater(this.ViewSource);
        if(Edited){this.MatchVersion();}
    }
    private const string NeverMatches="作り直しても物の構成がゲームと合わないため、軽い表示にしています。";
    private async void HideLater(GameViewSource? Source){
        try{await Task.Delay(OldPictureTime,this.Lifetime.Token);}catch(OperationCanceledException){return;}
        if(this.ViewStale&&!this.ViewHidden&&this.ViewSource==Source){this.HideStaleView("物の構成を合わせています…");}
    }
    private void HideStaleView(string Reason){
        this.ViewHidden=true;
        this.NavigationPreview.HidePicture();
        this.ShowViewNotice(Reason);
    }
    /// <summary>C# かシーンに誤りがある。前の版があれば、それを描き続ける。</summary>
    private void ExplainBuildError(GameBuildException Error){
        this.Inspector.Text=WithErrorsFirst(Error.Output);
        this.CatalogStale=this.Catalog!=null;
        if(this.RunningView==null){
            this.FailGameView(Error.Message);
            this.ViewBuildFailed=true;
        }
        else if(this.ViewStale){this.HideStaleView("ビルドに失敗したため、軽い表示にしています。理由はログにあります。");}
        else{
            this.ViewBroken=true;
            this.ShowViewNotice("ビルドに失敗したため、前の版を表示しています。理由はログにあります。");
        }
    }
    private GameViewWant WantView(ViewportMoment Moment,string Scene,int Width,int Height)=>
        new(Scene,Width,Height,this.ShownEffects,this.DragValue,Moment);
    /// <summary>止めた後に遅れて届いた知らせは捨てる。</summary>
    private void OnView(GameView? From,Action Then)=>this.DispatcherQueue.TryEnqueue(()=>{
        if(From!=null&&this.RunningView==From){Then();}
    });
    /// <summary>描画のプロセスが返した英語の理由のうち、直し方が決まっているもの。</summary>
    private void ExplainViewError(string Message){
        if(this.Matching){
            // 先に出した前の版が、今のシーンや Studio に合わなかった。最新の版ができたら始める。
            this.CloseView();
            this.ShowViewNotice("ゲームと同じ表示を準備しています…");
        }else if(Message.Contains("build it with this engine version",StringComparison.Ordinal)){
            this.FailGameView("ゲームの SDK が古いためです。左上のメニューの「SDK を更新」を選んでください。");
        }else{this.FailGameView(Message);}
    }
    private void FailGameView(string Reason){
        this.StopGameView();
        this.ShowViewNotice("ゲームと同じ表示にできないため、軽い表示にしています。"+Reason);
    }

    private static string SceneName(string Text){
        using var Data=JsonDocument.Parse(Text);
        return Data.RootElement.GetProperty("namespace").GetString()+"."+Data.RootElement.GetProperty("className").GetString();
    }
}
