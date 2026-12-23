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
    /// <summary>物の構成がビルドと違い、ゲームの描画を使えない間は真。</summary>
    private bool ViewStale;
    /// <summary>構成を合わせるためにビルドした、保存済みのシーンの文字。同じ文字で繰り返さない。</summary>
    private string? ViewBuiltFor;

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
        if(Again){(this.ViewTarget,this.ViewBuiltFor)=(null,null);}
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
            this.ViewBuiltFor=null;
            this.StartGameView(Build:false);
        }else if(this.ViewStale){this.MatchBuild();}
        this.NavigationPreview.Invalidate();
    }
    private void StopGameView(){
        this.ViewStart?.Cancel();
        this.ViewStart=null;
        this.RunningView?.Dispose();
        this.RunningView=null;
        this.ViewStale=false;
        this.NavigationPreview.ConnectPicture(null,null);
    }
    /// <summary>ビルドが新しくなったので、読み直す。</summary>
    private void RestartGameView(){
        if(this.ViewTarget!=null){this.StartGameView(Build:false);}
    }

    private async void StartGameView(bool Build){
        this.StopGameView();
        if(this.ViewTarget is not { } Target||this.ViewportDocument is not { } Scene){this.ShowViewNotice("");return;}
        using var Start=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.ViewStart=Start;
        var Token=Start.Token;
        try{
            this.ShowViewNotice("ゲームと同じ表示を準備しています…");
            var Folder=this.Workspace.GameDirectory(Target.Game);
            if(Build||!await Task.Run(()=>BuildIsFresh(this.Workspace,Target.Game,Folder),Token)){await this.BuildForView(Target.Game,Folder,Token);}
            var Source=await Task.Run(()=>CopyBuild(this.Workspace,Target.Game,Folder,SceneName(Scene.Text)),Token);
            Token.ThrowIfCancellationRequested();
            // 読み込んでいる間に編集した分も、最初から渡す。
            var Moment=new ViewportMoment(this.NavigationPreview.ViewPose.Position,0,0,null,null,null);
            GameView? Made=null;
            var Host=Path.Combine(AppContext.BaseDirectory,ViewFolder,"EditorPreview.Host.dll");
            Made=new GameView(Host,Source,this.WantView(Moment,this.ViewportDocument?.Text??Scene.Text,1280,720),
                Drawn:()=>this.OnView(Made,()=>{
                    if(!this.ViewStale){this.ShowViewNotice("");}
                    this.NavigationPreview.Invalidate();
                }),
                StaleChanged:Stale=>this.OnView(Made,()=>{
                    this.ViewStale=Stale;
                    if(Stale){
                        this.NavigationPreview.HidePicture();
                        this.MatchBuild();
                    }else{this.NavigationPreview.Invalidate();}
                }),
                Failed:Error=>this.OnView(Made,()=>this.ExplainViewError(Error.Message)));
            this.RunningView=Made;
            this.NavigationPreview.ConnectPicture(
                ()=>this.ViewStale?null:Made.Take(),
                (Now,Width,Height)=>{if(this.ViewportDocument is { } Shown){Made.Ask(this.WantView(Now,Shown.Text,Width,Height));}});
        }catch(OperationCanceledException)when(Token.IsCancellationRequested){}
        catch(Exception Error){if(!Token.IsCancellationRequested){this.FailGameView(Error.Message);}}
        finally{if(this.ViewStart==Start){this.ViewStart=null;}}
    }
    private GameViewWant WantView(ViewportMoment Moment,string Scene,int Width,int Height)=>
        new(Scene,Width,Height,this.ShownEffects,this.DragValue,Moment);
    /// <summary>止めた後に遅れて届いた知らせは捨てる。</summary>
    private void OnView(GameView? From,Action Then)=>this.DispatcherQueue.TryEnqueue(()=>{
        if(From!=null&&this.RunningView==From){Then();}
    });
    /// <summary>描画のプロセスが返した英語の理由のうち、直し方が決まっているもの。</summary>
    private void ExplainViewError(string Message){
        if(Message.Contains("does not contain the scene",StringComparison.Ordinal)){
            // 前のビルドの後に作ったシーン。保存してあればビルドする。
            this.StopGameView();
            this.MatchBuild();
        }else if(Message.Contains("build it with this engine version",StringComparison.Ordinal)){
            this.FailGameView("ゲームの SDK が古いためです。左上のメニューの「SDK を更新」を選んでください。");
        }else{this.FailGameView(Message);}
    }
    private void FailGameView(string Reason){
        this.StopGameView();
        this.ShowViewNotice("ゲームと同じ表示にできないため、軽い表示にしています。"+Reason);
    }

    /// <summary>物を足す、消すなどで、ビルドしたゲームと構成が違うとき。保存してあれば、裏でビルドして合わせる。</summary>
    private void MatchBuild(){
        if(this.ViewTarget is not { } Target||this.ViewportDocument is not { } Scene){return;}
        string Saved;
        try{Saved=this.Workspace.Read(Target.Game,Target.Scene).Text;}
        catch(IOException Error){this.FailGameView(Error.Message);return;}
        if(Saved!=Scene.Text){
            this.ShowViewNotice("物の構成が変わったので、軽い表示にしています。保存すると、ゲームと同じ表示に戻します。");
        }else if(this.ViewBuiltFor==Saved){
            this.ShowViewNotice("ビルドしても物の構成がゲームと合わないため、軽い表示にしています。");
        }else{
            this.ViewBuiltFor=Saved;
            this.StartGameView(Build:true);
        }
    }
    private async Task BuildForView(string Name,string Folder,CancellationToken Token){
        this.ShowViewNotice("ゲームと同じ表示のために、裏でビルドしています…");
        await this.BuildTurn.WaitAsync(Token);
        BuildResult Result;
        try{
            var Began=DateTime.UtcNow;
            Result=await this.Workspace.Build(Name,Token);
            if(Result.ExitCode==0){MarkBuilt(Folder,Began);}
        }finally{this.BuildTurn.Release();}
        if(Result.ExitCode==0){return;}
        this.Inspector.Text=WithErrorsFirst(Result.Output);
        throw new IOException("ビルドに失敗しました。理由はログにあります。");
    }

    // ---- ビルドしたゲーム ----

    private static string SceneName(string Text){
        using var Data=JsonDocument.Parse(Text);
        return Data.RootElement.GetProperty("namespace").GetString()+"."+Data.RootElement.GetProperty("className").GetString();
    }
    private static string Mark(string Folder)=>Path.Combine(Folder,".cge",ViewFolder,"built");
    /// <summary>中身が同じビルドでは dll が新しくならないので、最後に成功したビルドを始めた時刻を別に残す。</summary>
    private static void MarkBuilt(string Folder,DateTime Began){
        Directory.CreateDirectory(Path.GetDirectoryName(Mark(Folder))!);
        File.WriteAllText(Mark(Folder),"");
        File.SetLastWriteTimeUtc(Mark(Folder),Began);
    }
    private static bool BuildIsFresh(GameWorkspace Workspace,string Name,string Folder){
        string Dll;
        try{Dll=Playtest.AssemblyPath(Workspace,Name);}
        catch(FileNotFoundException){return false;}
        var Built=File.GetLastWriteTimeUtc(Dll);
        var Marked=File.Exists(Mark(Folder))?File.GetLastWriteTimeUtc(Mark(Folder)):Built;
        if(Marked>Built){Built=Marked;}
        // デモはエンジンのソースから作るので、Studio より古いビルドは、描画のプロセスと型が合わないことがある。
        if(Workspace.IsDemo(Name)&&Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory,ViewFolder),"*.dll").Any(File=>System.IO.File.GetLastWriteTimeUtc(File)>Built)){return false;}
        return Sources(Folder).All(File=>System.IO.File.GetLastWriteTimeUtc(File)<=Built);
    }
    private static IEnumerable<string> Sources(string Folder){
        foreach(var File in Directory.EnumerateFiles(Folder)){
            if(Path.GetExtension(File) is ".cs" or ".csproj" or ".props" or ".targets"){yield return File;}
        }
        foreach(var Child in Directory.EnumerateDirectories(Folder)){
            if(Path.GetFileName(Child) is "bin" or "obj" or "Assets"||Path.GetFileName(Child).StartsWith('.')){continue;}
            foreach(var File in Directory.EnumerateFiles(Child,"*.cs",SearchOption.AllDirectories)){yield return File;}
        }
    }
    /// <summary>
    /// 描画のプロセスが読む dll を写す。元の dll を直接読むと、使っている間はビルドで置き換えられない。
    /// 素材とシェーダーは短い時間だけ開くので、元の場所から読む。
    /// </summary>
    private static GameViewSource CopyBuild(GameWorkspace Workspace,string Name,string Folder,string SceneName){
        var Dll=Playtest.AssemblyPath(Workspace,Name);
        var Content=Path.GetDirectoryName(Dll)!;
        var Root=Directory.CreateDirectory(Path.Combine(Folder,".cge",ViewFolder));
        foreach(var Old in Root.EnumerateDirectories()){
            // 使っている最中の写しは消せない。次の機会に消す。
            try{Old.Delete(true);}catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){}
        }
        var Copy=Root.CreateSubdirectory(Guid.NewGuid().ToString("N")).FullName;
        foreach(var File in Directory.EnumerateFiles(Content)){
            if(Path.GetExtension(File) is ".dll" or ".json"){System.IO.File.Copy(File,Path.Combine(Copy,Path.GetFileName(File)));}
        }
        return new(Path.Combine(Copy,Path.GetFileName(Dll)),Content,SceneName);
    }
}
