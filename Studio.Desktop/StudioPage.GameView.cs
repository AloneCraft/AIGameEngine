using System.Diagnostics;
using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Contracts;
using Microsoft.UI.Xaml.Controls.Primitives;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 「ゲームと同じ表示」と効果の入り切り。準備ができるまでと、できなかったときは、軽い表示を出したまま理由を書く。
/// ここで変える設定は画面だけのもので、シーンには保存しない。
/// </summary>
public sealed partial class StudioPage{
    /// <summary>ビルドは 1 つずつ行う。裏の準備と、利用者の「実行」「ビルド」がぶつからないようにする。</summary>
    private readonly SemaphoreSlim BuildTurn=new(1,1);
    private bool WantsGameView=StudioSettings.GameView;
    private RenderPreviewEffects ShownEffects=StudioSettings.Effects;
    private GameView? RunningView;
    private CancellationTokenSource? ViewStart;
    private (string Game,string Scene)? ViewTarget;
    /// <summary>ドラッグ中の値。ゲームの描画が付いてこられない間は、軽い表示で動きを見せる。</summary>
    private RenderPreviewTransformOverride? DragValue{
        get;
        set{
            var (Begins,Ends)=(field==null&&value!=null,field!=null&&value==null);
            field=value;
            if(Begins){this.WatchDrag();}
            if(Ends){this.DragInLight=false;}
            if(Begins||Ends){this.ShowViewState();}
        }
    }
    /// <summary>ドラッグの間、新しい絵を待つ長さ。版の読み込み中は、数秒届かないことがある。</summary>
    private static readonly TimeSpan LateDrag=TimeSpan.FromMilliseconds(250);
    /// <summary>描いている版。差し替えを頼んだ後は、頼んだ版。</summary>
    private GameViewSource? ViewSource;
    private string? ViewStamp;
    /// <summary>最後に版を作ったときの、シーンの文字。同じ文字で繰り返さない。</summary>
    private string? ViewBuiltFor;
    /// <summary>最後に構成を調べたシーンの文字と、その構成。</summary>
    private (string? Text,string? Shape) LastShape;
    private bool Matching,MatchAgain;

    // 次の 7 つを変えたら ShowViewState を呼ぶ。知らせと、絵を出すかどうかは、そこだけで決める。

    /// <summary>描いている版には、今のシーンにある物か部品が足りない。描画のプロセスが知らせる。</summary>
    private bool ViewStale;
    /// <summary>描画のプロセスに、版の読み込みを頼んでいる。</summary>
    private bool ViewSwapping;
    /// <summary>頼んだ読み込みに、時間がかかっている。</summary>
    private bool ViewSlow;
    /// <summary>今の C# かシーンに誤りがあり、版を作れない。次に作れたときに消す。</summary>
    private bool BuildFailed;
    /// <summary>C# の誤りではない理由で、新しい版を作れなかった。ログにはないので、ここに出す。</summary>
    private string? MatchProblem;
    /// <summary>シーンを読めない間に、合わせる機会を逃した。読めるようになったら合わせる。</summary>
    private bool MatchMissed;
    /// <summary>最後に頼んだ版を始められなかった理由。</summary>
    private string? SwapFailure;
    /// <summary>ゲームと同じ表示をやめた理由。</summary>
    private string? ViewFailure;

    /// <summary>ドラッグの間に新しい絵が届かなくなったので、離すまで軽い表示にする。</summary>
    private bool DragInLight;

    /// <summary>やめたが、シーンを直したら、もう一度試す。</summary>
    private bool ViewFailed;
    /// <summary>構成が違うまま時間がかかっているか、合わせられなかったので、軽い表示にしている。</summary>
    private bool ViewHidden;
    /// <summary>描いている版と、今のシーンの構成が違う間は真。<see cref="ViewLate"/> は、それが長く続いている。</summary>
    private bool ViewDiffers,ViewLate;
    /// <summary>構成の違いが始まった回数。前の違いのための待ちを見分ける。</summary>
    private int DifferCount;
    /// <summary>構成を合わせる間、前の絵を残す長さ。これより長ければ、足した物が見えるように軽い表示にする。</summary>
    private static readonly TimeSpan OldPictureTime=TimeSpan.FromSeconds(5);
    /// <summary>差し替えがこれより長ければ、待っていることを知らせる。</summary>
    private static readonly TimeSpan SwapNoticeTime=TimeSpan.FromSeconds(1);
    /// <summary>新しい版を頼んでも、描画のプロセスがこれより長く進まなければ、作り直す。</summary>
    private static readonly TimeSpan ViewStuckTime=TimeSpan.FromSeconds(10);
    /// <summary>残った古い版がこれより多ければ、描画のプロセスを作り直す。</summary>
    private const int MostUnreleased=4;

    // 一覧は外へ出した窓にも開くので、名前で探さず、部品を直に指す。
    private (CheckBox Item,RenderPreviewEffects Effect)[] EffectChecks=>[
        (this.EffectIndirect,RenderPreviewEffects.GlobalIllumination),(this.EffectFog,RenderPreviewEffects.Fog),
        (this.EffectClouds,RenderPreviewEffects.Clouds),(this.EffectBloom,RenderPreviewEffects.Bloom),
    ];

    private void InitializeGameView(){
        foreach(var (Item,Effect) in this.EffectChecks){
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
        this.ShowViewNotice(OperatingSystem.IsWindows()?"":T("ゲームと同じ表示は、Windows 版の Studio で使えます。","The in-game view is available in the Windows version of Studio.","La vista igual al juego está disponible en Studio para Windows.","与游戏一致的画面可在 Windows 版 Studio 中使用。","게임과 같은 화면은 Windows판 Studio에서 쓸 수 있습니다."),InScene:false);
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
        foreach(var (Item,_) in this.EffectChecks){Item.IsEnabled=this.GameViewButton.IsChecked==true;}
    }
    /// <summary>メニューと、3D 画面の左上に、いまの状態を出す。ステータスバーと同じ文言は重複させない。</summary>
    private void ShowViewNotice(string Text,bool InScene=true){
        this.ViewReason.Text=Text;
        this.ViewReason.Visibility=Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        var ShowInScene=InScene&&Text.Length>0&&!string.Equals(Text,this.Status.Text,StringComparison.Ordinal);
        this.GameViewNotice.Text=ShowInScene?Text:"";
        this.GameViewNoticeArea.Visibility=ShowInScene?Visibility.Visible:Visibility.Collapsed;
    }

    /// <summary>シーン、設定、3D 画面の準備のどれかが変わったときに呼ぶ。</summary>
    private void UpdateGameView(){
        if(!OperatingSystem.IsWindows()){return;}
        (string,string)? Target=null;
        if(this.WantsGameView&&this.Game is {} Name&&this.ViewportDocument is {} Scene&&this.NavigationPreview.IsWebGpuInitialized==true){
            Target=(Name,Scene.Path);
        }
        if(Target!=this.ViewTarget){
            this.ViewTarget=Target;
            this.RestartGameView();
        }else if(this.ViewStart==null){
            if(this.ViewFailed&&this.ViewportDocument is {} Edited&&Edited.Text!=this.ViewBuiltFor){this.RestartGameView();}
        }else if(!this.Matching&&(this.RunningView==null||this.NeedsMatch())){this.MatchVersion();}
        this.ShowViewState();
        this.NavigationPreview.Invalidate();
    }
    private static string PreparingNotice=>T("ゲームと同じ表示を準備しています…","Preparing the in-game view…","Preparando la vista del juego…","正在准备与游戏一致的画面…","게임과 같은 화면을 준비 중…");
    /// <summary>今の状態から、左上の知らせと、ゲームの絵を出すかどうかを決める。</summary>
    private void ShowViewState(){
        if(!OperatingSystem.IsWindows()){return;}
        var Differs=this.ViewStale||this.IsReshaped;
        if(Differs!=this.ViewDiffers){
            (this.ViewDiffers,this.ViewLate)=(Differs,false);
            if(Differs){this.HideLater(++this.DifferCount);}
        }
        // 物が足りない版には、ドラッグの値を渡せない。離した後も、合うまで軽い表示のままにする。
        if(this.ViewStale&&this.DragValue!=null){this.ViewLate=true;}
        // 作り直しも差し替えも終わったのに、まだ合わない。
        var Settled=!this.Matching&&!this.ViewSwapping&&this.ViewportDocument?.Text==this.ViewBuiltFor;
        var NoGame=Differs&&(this.ViewLate||this.BuildFailed||this.SwapFailure!=null||Settled);
        var Hidden=this.ViewportDocument==null||this.DragInLight||NoGame||this.LightViewReason().Length>0;
        if(Hidden!=this.ViewHidden){
            this.ViewHidden=Hidden;
            // 隠している間に届いた絵は捨てる。戻すときは、今の絵を描かせる。
            if(Hidden){this.NavigationPreview.HidePicture();}
            else{this.RunningView?.Redraw();}
            this.NavigationPreview.Invalidate();
        }
        this.ShowViewNotice(this.ViewNotice(Differs,NoGame,Settled));
    }
    private string ViewNotice(bool Differs,bool Hidden,bool Settled){
        if(this.LiveBuilding){return this.CurrentBuildNotice();}
        if(this.ViewFailure is {} Failure){return T("ゲームと同じ表示にできないため、軽い表示にしています。","Can't show the in-game view, so using the light view. ","No se puede mostrar la vista del juego; se usa la vista ligera. ","无法显示与游戏一致的画面，改用简易显示。","게임과 같은 화면을 만들 수 없어 가벼운 화면으로 표시합니다. ")+Failure;}
        if(this.ViewTarget==null||this.ViewportDocument==null){return "";}
        if(this.LightViewReason() is {Length:>0} Light){return Light;}
        if(this.RunningView is not {} View){return PreparingNotice;}
        var Shown=T("前の版を表示しています。","Showing the previous version. ","Se muestra la versión anterior. ","正在显示旧版本。","이전 버전을 표시합니다. ");
        if(Hidden){Shown=T("軽い表示にしています。","Using the light view. ","Se usa la vista ligera. ","改用简易显示。","가벼운 화면으로 표시합니다. ");}
        if(this.MatchProblem is {} Reason){return T("新しい版を作れないため、","Can't create the new version. ","No se puede crear la versión nueva. ","无法创建新版本。","새 버전을 만들 수 없습니다. ")+Shown+Reason;}
        if(this.BuildFailed){return T("ビルドに失敗したため、","The build failed. ","Falló la compilación. ","构建失败。","빌드에 실패했습니다. ")+Shown+T("理由はログにあります。","See the log.","Vea el registro.","原因见日志。","이유는 로그에 있습니다.");}
        if(this.SwapFailure is {} Problem){return T("新しい版を始められないため、","Can't start the new version. ","No se puede iniciar la versión nueva. ","无法启动新版本。","새 버전을 시작할 수 없습니다. ")+Shown+Problem;}
        if(Hidden&&Settled){return T("作り直しても物の構成がゲームと合わないため、軽い表示にしています。","Even after rebuilding, objects don't match the game, so using the light view.","Tras recompilar los objetos no coinciden con el juego; se usa la vista ligera.","重建后物体构成仍与游戏不符，改用简易显示。","다시 만들어도 물체 구성이 게임과 맞지 않아 가벼운 화면으로 표시합니다.");}
        if(Differs){return T("物の構成を合わせています…","Matching objects…","Ajustando los objetos…","正在匹配物体构成…","물체 구성을 맞추는 중…");}
        if(this.ViewSwapping&&this.ViewSlow){return T("新しい版を読み込んでいます…","Loading the new version…","Cargando la versión nueva…","正在读取新版本…","새 버전을 읽는 중…");}
        if(View.Pictures==0){return PreparingNotice;}
        return "";
    }
    /// <summary>ドラッグの間、絵が付いてくるかを見張る。</summary>
    private async void WatchDrag(){
        var (Seen,Since)=(this.NavigationPreview.ShownMoment,Stopwatch.GetTimestamp());
        while(this.DragValue!=null&&!this.DragInLight){
            if(!this.NavigationPreview.PictureLags||this.NavigationPreview.ShownMoment!=Seen){
                (Seen,Since)=(this.NavigationPreview.ShownMoment,Stopwatch.GetTimestamp());
            }else if(Stopwatch.GetElapsedTime(Since)>LateDrag){
                this.DragInLight=true;
                this.ShowViewState();
            }
            try{await Task.Delay(50,this.Lifetime.Token);}catch(OperationCanceledException){return;}
        }
    }
    private async void HideLater(int Count){
        try{await Task.Delay(OldPictureTime,this.Lifetime.Token);}catch(OperationCanceledException){return;}
        if(!this.ViewDiffers||Count!=this.DifferCount){return;}
        this.ViewLate=true;
        this.ShowViewState();
    }
    /// <summary>描いている版と、今のシーンの構成が違うか。描画のプロセスは、外した部品に気づけないので、こちらでも比べる。</summary>
    private bool IsReshaped=>this.RunningView?.Source.Shape is {} Old&&this.ViewportDocument is {} Now&&this.ShapeOf(Now.Text) is {} Shape&&Shape!=Old;
    /// <summary>最後に版を作った後にシーンが変わり、描いている版では表せない。値だけの変更は、描いている版へそのまま渡せる。</summary>
    private bool NeedsMatch()=>this.RunningView!=null&&this.ViewportDocument is {} Now
        &&(this.MatchMissed||(this.ViewBuiltFor!=null&&Now.Text!=this.ViewBuiltFor&&(this.ViewStale||this.BuildFailed||this.SwapFailure!=null||this.IsReshaped)));
    private string? ShapeOf(string Text){
        if(this.LastShape.Text!=Text){this.LastShape=(Text,SceneShape.Of(this.ExpandScene(Text)));}
        return this.LastShape.Shape;
    }
    private void StopGameView(){
        this.ViewStart?.Cancel();
        this.ViewStart?.Dispose();
        this.ViewStart=null;
        (this.BuildFailed,this.MatchProblem)=(false,null);
        this.CloseView();
    }
    private void CloseView(){
        this.RunningView?.Dispose();
        this.RunningView=null;
        this.ViewSource=null;
        (this.ViewStale,this.ViewSwapping,this.ViewSlow,this.SwapFailure)=(false,false,false,null);
        this.NavigationPreview.ConnectPicture(null,null);
    }
    /// <summary>ゲームのビルドか素材が変わった。3D 画面を合わせる。前に失敗して止まっていたら、最初から試す。</summary>
    private void RefreshGameView(){
        if(this.ViewTarget==null){return;}
        if(this.ViewStart==null){this.RestartGameView();}
        else{this.MatchVersion();}
    }
    /// <summary>描画のプロセスから作り直す。</summary>
    private void RestartGameView(){
        this.StopGameView();
        (this.ViewBuiltFor,this.ViewFailed,this.ViewFailure)=(null,false,null);
        if(this.ViewTarget!=null){
            this.ViewStart=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
            this.MatchVersion();
        }
        this.ShowViewState();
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
            while(this.MatchAgain&&this.ViewStart is {} Start){
                this.MatchAgain=false;
                var Token=Start.Token;
                try{await this.MatchOnce(Token);}
                catch(OperationCanceledException)when(Token.IsCancellationRequested){}
                catch(GameBuildException Error){if(!Token.IsCancellationRequested&&!this.EditedWhileStarting()){this.ExplainBuildError(Error);}}
                catch(Exception Error)when(!this.Lifetime.IsCancellationRequested){
                    if(Token.IsCancellationRequested||this.EditedWhileStarting()){}
                    // ほかの道具が書いている途中のファイルを読んだ、など。前の版を残し、次の変更でもう一度試す。
                    else if(this.RunningView!=null){(this.BuildFailed,this.MatchProblem)=(true,Error.Message);}
                    else{this.FailGameView(Error.Message);}
                }
                // 待つ間に、また構成が変わった。
                this.MatchAgain|=this.NeedsMatch();
            }
        }finally{
            this.Matching=false;
            this.ShowViewState();
        }
    }
    /// <summary>まだ何も出ていない間に、待つ間の編集がある。失敗を確定せずに、その編集でもう一度試す。</summary>
    private bool EditedWhileStarting(){
        if(this.RunningView!=null){return false;}
        if(this.ViewBuiltFor!=null&&this.ViewportDocument is {} Now&&Now.Text!=this.ViewBuiltFor){this.MatchAgain=true;}
        return this.MatchAgain;
    }
    private async Task MatchOnce(CancellationToken Token){
        this.MatchMissed=this.ViewportDocument==null;
        if(this.ViewTarget is not {} Target||this.ViewportDocument is not {} Scene){return;}
        // 中に置いた場面は、外側の文が同じでも変わる。
        (this.ExpandedScene,this.LastShape)=(default,default);
        var Live=this.LiveFor(Target.Game);
        // 少し古くても、前のビルドがあればすぐに出す。最新の版は、できてから替える。
        if(this.RunningView==null&&await Task.Run(Live.Shown,Token) is {} Shown){
            Token.ThrowIfCancellationRequested();
            // 前のビルドのときの構成は、分からない。
            this.StartView(new(new(Shown,null),SceneName(Scene.Text)),Scene);
        }
        // 続けて起きる変更を 1 回にまとめる。
        await Task.Delay(120,Token);
        Scene=this.ViewportDocument??Scene;
        this.ViewBuiltFor=Scene.Text;
        var Shape=this.ShapeOf(Scene.Text);
        var Version=await this.LatestVersion(Target.Game,new(){[Scene.Path]=Scene.Text},Token);
        Token.ThrowIfCancellationRequested();
        if(this.ViewStart?.Token!=Token){return;}
        (this.BuildFailed,this.MatchProblem)=(false,null);
        this.SolveLogProblem(LogSource.Build);
        // 前の失敗で出した「最後に成功したときの値」の印を消す。
        if(this.CatalogStale){this.RefreshTypes();}
        if(this.RunningView is not {} View||this.ViewSource is not {} Now||View.Unreleased>MostUnreleased
            ||Now.Version.AssemblyPath!=Version.AssemblyPath||Version.BuiltStamp()!=this.ViewStamp){
            // 普通のビルドで、ゲームかエンジンの dll が替わった。プロセスから作り直す。
            this.StartView(new(Version,SceneName(Scene.Text)){Shape=Shape},Scene);
        }else if(!SameCode(Now.Version.Code,Version.Code)){
            this.ViewSource=new(Version,SceneName(Scene.Text)){Shape=Shape};
            this.ViewSwapping=true;
            var Steps=View.Steps;
            View.Swap(this.ViewSource);
            this.WatchSwap(View,Steps);
        }else{
            Now.Shape=Shape;
            // 動いている版に戻った。
            if(!this.ViewSwapping){this.SwapFailure=null;}
        }
        this.PrepareRun(Version);
    }
    /// <param name="Steps">頼んだときに、描画のプロセスがどこまで進んでいたか。</param>
    private async void WatchSwap(GameView View,int Steps){
        var Asked=this.ViewSource;
        try{
            await Task.Delay(SwapNoticeTime,this.Lifetime.Token);
            if(this.RunningView==View&&this.ViewSwapping&&ReferenceEquals(this.ViewSource,Asked)){
                this.ViewSlow=true;
                this.ShowViewState();
            }
            await Task.Delay(ViewStuckTime-SwapNoticeTime,this.Lifetime.Token);
        }catch(OperationCanceledException){return;}
        // 前の版に終わらない処理がある。返事を待つ時間の上限まで待たずに、頼んだ版で始め直す。
        if(this.RunningView==View&&this.ViewSwapping&&View.Steps==Steps){this.StartAsked();}
    }
    /// <summary>頼んだ版を、まだ試していないうちに、前の版が止まった。頼んだ版から始める。</summary>
    private void StartAsked(){
        if(this.ViewSource is {} Asked&&this.ViewportDocument is {} Scene){this.StartView(Asked,Scene);}
        else{this.RestartGameView();}
        this.ShowViewState();
    }
    private static bool SameCode(LiveAssembly? A,LiveAssembly? B)=>
        ReferenceEquals(A,B)||(A!=null&&B!=null&&A.Assembly.AsSpan().SequenceEqual(B.Assembly));

    private void StartView(GameViewSource Source,Document Scene){
        this.CloseView();
        this.ViewSource=Source;
        this.ViewStamp=Source.Version.BuiltStamp();
        // 読み込んでいる間に編集した分も、最初から渡す。
        var Moment=new ViewportMoment(this.NavigationPreview.ViewPose.Position,0,0,null,null,null);
        GameView? Made=null;
        Made=new GameView(ViewHost,Source,this.WantView(Moment,this.ViewportDocument?.Text??Scene.Text,1280,720),
            Drawn:()=>this.OnView(Made,()=>{
                if(this.ViewReason.Text.Length>0){this.ShowViewState();}
                this.NavigationPreview.Invalidate();
            }),
            StaleChanged:Stale=>this.OnView(Made,()=>{
                this.ViewStale=Stale;
                this.MatchIfNeeded();
            }),
            Swapped:(Tried,Problem)=>this.OnView(Made,()=>{
                // 次の版をもう頼んである。その結果を待つ。
                if(!ReferenceEquals(this.ViewSource,Tried)){return;}
                (this.ViewSwapping,this.ViewSlow,this.SwapFailure)=(false,false,Problem?.Message);
                // 動いている版を覚え直す。同じ版をもう一度頼まれたら、もう一度試す。
                if(Problem!=null){this.ViewSource=Made!.Source;}
                // 替わる間に、構成を元に戻したかもしれない。
                this.MatchIfNeeded();
            }),
            Failed:Error=>this.OnView(Made,()=>this.ExplainViewError(Error.Message)));
        this.RunningView=Made;
        this.NavigationPreview.ConnectPicture(
            ()=>{
                var New=Made.Take();
                return this.ViewHidden?null:New;
            },
            (Now,Width,Height)=>{if(this.ViewportDocument is {} Shown){Made.Ask(this.WantView(Now,Shown.Text,Width,Height));}});
    }
    private static string ViewHost=>Path.Combine(AppContext.BaseDirectory,"Studio.Desktop.dll");
    private void MatchIfNeeded(){
        if(this.NeedsMatch()){this.MatchVersion();}
        this.ShowViewState();
        this.NavigationPreview.Invalidate();
    }
    /// <summary>C# かシーンに誤りがある。前の版があれば、それを描き続ける。</summary>
    private void ExplainBuildError(GameBuildException Error){
        this.ShowLogProblem(WithErrorsFirst(Error.Output),LogSource.Build);
        this.CatalogStale=this.Catalog!=null;
        if(this.RunningView==null){this.FailGameView(Error.Message);}
        else{
            (this.BuildFailed,this.MatchProblem)=(true,null);
            this.ShowViewState();
        }
    }
    private GameViewWant WantView(ViewportMoment Moment,string Scene,int Width,int Height){
        var Expanded=this.TimelineSceneFor(Scene)??this.ExpandScene(Scene);
        return new(this.WithLook(Expanded),Width,Height,this.ShownEffects,this.DragValue,Moment,this.CurrentLiveOverrides(Expanded));
    }
    /// <summary>止めた後に遅れて届いた知らせは捨てる。</summary>
    private void OnView(GameView? From,Action Then)=>this.DispatcherQueue.TryEnqueue(()=>{
        if(From!=null&&this.RunningView==From){Then();}
    });
    /// <summary>描画のプロセスが返した英語の理由のうち、直し方が決まっているもの。</summary>
    private void ExplainViewError(string Message){
        if(this.ViewSwapping&&!ReferenceEquals(this.RunningView?.Trying,this.ViewSource)){
            this.StartAsked();
        }else if(this.Matching){
            // 先に出した前の版が、今のシーンや Studio に合わなかった。最新の版ができたら始める。
            this.CloseView();
            this.ShowViewState();
        }else if(Message.Contains("build it with this engine version",StringComparison.Ordinal)){
            this.FailGameView(T("ゲームの SDK が古いためです。左上のメニューの「SDK を更新」を選んでください。","The game's SDK is old. Choose “Update SDK” from the top-left menu.","El SDK del juego es antiguo. Elija «Actualizar SDK» en el menú superior izquierdo.","游戏的 SDK 过旧。请在左上菜单选择“更新 SDK”。","게임의 SDK가 오래되었습니다. 왼쪽 위 메뉴에서 ‘SDK 업데이트’를 선택하세요."),Again:false);
        }else{this.FailGameView(Message);}
    }
    /// <param name="Again">シーンを直したら、もう一度試す。</param>
    private void FailGameView(string Reason,bool Again=true){
        this.StopGameView();
        (this.ViewFailed,this.ViewFailure)=(Again,Reason);
        this.ShowViewState();
    }

    private static string SceneName(string Text){
        using var Data=JsonDocument.Parse(Text);
        return Data.RootElement.GetProperty("namespace").GetString()+"."+Data.RootElement.GetProperty("className").GetString();
    }
}
