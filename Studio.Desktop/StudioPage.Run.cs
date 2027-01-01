using System.Diagnostics;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private BrowserGamePreview? BrowserPreview;
    private (string Platform,bool Aot) SelectedTarget=>this.TargetTag switch{
        "AndroidAot"=>("Android",true),
        "BrowserAot"=>("Browser",true),
        string Platform=>(Platform,false)
    };

    private async Task BuildForRun(string Name,string Target,bool Aot,bool LaunchAndroid,CancellationToken Token,string? PublishDirectory=null){
        if(this.ProfileStop!=null){this.Status.Text="速さの測定が終わるのを待っています（中止は「速さを調べる」の画面でできます）…";}
        await this.BuildTurn.WaitAsync(Token);
        BuildResult Result;
        try{
            Result=LaunchAndroid
                ?await this.Workspace.DeployAndroid(Name,Token,Aot)
                :PublishDirectory!=null
                    ?await this.Workspace.PublishBrowserPreview(Name,PublishDirectory,Token,Aot)
                    :await this.Workspace.Build(Name,Token,Target,Aot);
        }finally{this.BuildTurn.Release();}
        this.Inspector.Text=Result.Output;
        this.LogProblem=null;
        if(Result.ExitCode!=0){
            this.ShowBuildErrors(Result.Output,LogSource.Publish);
            throw new IOException(LaunchAndroid
                ?"Android での実行に失敗しました。端末の接続と下部のビルドログを確認してください。"
                :"ビルドに失敗しました。下部のビルドログを確認してください。");
        }
        // ビルドで C# の型の一覧が新しくなるので、詳細の欄を合わせる。
        this.ReadCatalog();
        this.RefreshDetail();
        if(Target=="Windows"){this.RefreshGameView();}
    }
    /// <summary>
    /// 配布用の版を発行し、置いた場所を返す。発行のたびに名前の違うファイルができるので、前の版と入れ替える。
    /// </summary>
    private async Task<string> PublishForBrowser(string Name,bool Aot,CancellationToken Token){
        var Place=Path.Combine(this.Workspace.GameDirectory(Name),"bin","Browser","publish");
        var Swap=new FolderSwap(Place);
        await Task.Run(Swap.Begin,Token);
        await this.BuildForRun(Name,"Browser",Aot,false,Token,Swap.Next);
        await Task.Run(Swap.Finish,CancellationToken.None);
        return Path.Combine(Place,"wwwroot");
    }
    private void ShowBuildErrors(string Output,LogSource From=LogSource.Build){
        this.ShowLogProblem(WithErrorsFirst(Output),From);
        this.Docks.Show(LogPane);
        // 直前に成功したときの型を使い続けるので、最新のコードとは違うことがあると知らせる。
        this.CatalogStale=this.Catalog!=null;
        this.RefreshDetail();
    }

    /// <summary>誤りの出どころ。Build は 3D 画面と「実行」の版、Publish は端末や配布用のビルド。別の出どころが成功しても、直ったことにはならない。</summary>
    private enum LogSource{Build,Check,BrowserCheck,Publish}
    /// <summary>ログに出ている誤り。直ったら消す。ログの文字がその後に替わっていれば、触らない。</summary>
    private (string Text,LogSource From)? LogProblem;
    private void ShowLogProblem(string Text,LogSource From){
        this.Inspector.Text=Text;
        // 改行などを画面の部品が直すので、入った後の文字を覚える。
        this.LogProblem=(this.Inspector.Text,From);
    }
    private void SolveLogProblem(LogSource From){
        if(this.LogProblem?.From==From){this.ForgetLogProblem();}
    }
    private void ForgetLogProblem(){
        if(this.ShowsLogProblem){this.Inspector.Text="";}
        this.LogProblem=null;
    }
    private bool ShowsLogProblem=>this.LogProblem is {} Shown&&this.Inspector.Text==Shown.Text;

    private CancellationTokenSource? RunStop;
    private Process? RunningGame;
    private int RunningGameNumber;
    private const string RunLabel="実行";
    private const string StopGameLabel="停止";
    private const string StopLabel="中止";

    private void ShowRunButton(bool Running){
        Ui.SetIcon(this.RunGameButton,Running?"stop":"run");
        Ui.SetLabel(this.RunGameButton,Running?StopGameLabel:RunLabel);
        ToolTipService.SetToolTip(this.RunGameButton,Running?"実行中のゲームウィンドウを閉じる（F5）":"ビルドして実行（F5）");
    }

    private void StopRunningGame(Process Running){
        var Reverted=false;
        try{
            if(!Running.HasExited){
                if(!Running.CloseMainWindow()||!Running.WaitForExit(1200)){
                    if(!Running.HasExited){Running.Kill(entireProcessTree:true);}
                }
            }
        }catch(Exception Error)when(Error is InvalidOperationException or System.ComponentModel.Win32Exception){
            Trace.WriteLine(Error.Message);
        }finally{
            if(ReferenceEquals(this.RunningGame,Running)){
                this.RunningGame=null;
                this.DetachLiveSync();
                Reverted=this.EndPlayModeAndRevert();
                this.ShowRunButton(false);
            }
        }
        this.Status.Text=Reverted?"ゲームを停止し、実行中の変更を取り消しました":"ゲームを停止しました";
    }

    /// <summary>
    /// ビルドと実行の準備。待つ間も編集を続けられる。長くかかるときは、「実行」ボタンが「中止」になる。
    /// </summary>
    private async Task RunAside(object Sender,Func<string,CancellationToken,Task> Work){
        if(this.RunStop is {} Active){
            // 続けて 2 回押しただけでは止めない。
            if(Ui.GetLabel(this.RunGameButton)==StopLabel){Active.Cancel();}
            return;
        }
        if(this.Game is not {} Name){this.Status.Text="ゲームを開いてください。";return;}
        using var Stop=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        try{
            if(!this.SavePlacedTimeline()){throw new InvalidOperationException("演出を保存できないため、始めませんでした。"+this.Status.Text);}
            this.SavePending();
            this.Feedback("click",(FrameworkElement)Sender);
            this.RunStop=Stop;
            this.BuildButton.IsEnabled=false;
            this.Working=true;
            var Doing=Work(Name,Stop.Token);
            if(await Task.WhenAny(Doing,Task.Delay(500,Stop.Token))!=Doing){
                Ui.SetIcon(this.RunGameButton,"close");
                Ui.SetLabel(this.RunGameButton,StopLabel);
            }
            await Doing;
        }catch(OperationCanceledException)when(Stop.IsCancellationRequested){
            // ゲームを切り替えて止まったときは、次のゲームの名前を残す。
            if(this.Game==Name){this.Status.Text="中止しました";}
        }
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
        finally{
            this.RunStop=null;
            this.ShowRunButton(this.RunningGame is {HasExited:false});
            this.BuildButton.IsEnabled=true;
            // 失敗の印は、次の操作まで残す。
            if(this.StatusIcon.Kind=="error"){this.IsWorking=false;}else{this.Working=false;}
        }
    }

    /// <summary>長い出力の中からエラーの行を抜き出し、先頭に並べる。元の出力もその下に残す。</summary>
    private static string WithErrorsFirst(string Output){
        var Errors=Output.Split('\n').Select(Line=>Line.Trim()).Where(Line=>System.Text.RegularExpressions.Regex.IsMatch(Line,@"\berror [A-Z]+\d+"))
            // MSBuild は同じエラーを最後にもう一度並べる。末尾のプロジェクトのパスは、どの行も同じなので省く。
            .Select(Line=>System.Text.RegularExpressions.Regex.Replace(Line,@"\s*\[[^\[\]]+proj[^\[\]]*\]$","")).Distinct().ToArray();
        if(Errors.Length==0){return Output;}
        return $"エラー {Errors.Length} 件"+Environment.NewLine+string.Join(Environment.NewLine,Errors)
            +Environment.NewLine+Environment.NewLine+"すべての出力"+Environment.NewLine+Output;
    }

    private async Task<GameVersion> VersionToRun(LiveGame Live,CancellationToken Token){
        try{
            var Version=await this.LatestToRun(Live,Token);
            this.SolveLogProblem(LogSource.Build);
            // 前の失敗で出した「最後に成功したときの値」の印を消す。
            if(this.CatalogStale){this.RefreshTypes();}
            return Version;
        }catch(GameBuildException Error){
            this.ShowBuildErrors(Error.Output);
            throw new IOException("ビルドに失敗しました。下部のビルドログを確認してください。");
        }
    }
    private async void RunGame(object Sender,RoutedEventArgs Args){
        if(this.RunStop==null&&this.RunningGame is {HasExited:false} Active){
            this.Feedback("click",(FrameworkElement)Sender);
            this.StopRunningGame(Active);
            return;
        }
        //中止は、すぐに届ける。
        if(this.RunStop!=null){await this.LaunchGame(Sender);return;}
        this.AfterMapCheck("実行する","実行","実行しませんでした。",()=>_=this.LaunchGame(Sender));
    }
    private Task LaunchGame(object Sender)=>this.RunAside(Sender,async(Name,Token)=>{
        var (Target,Aot)=this.SelectedTarget;
        if(Target=="Windows"){
            this.Status.Text="ゲームを起動しています…";
            var Live=this.LiveFor(Name);
            var Version=await this.VersionToRun(Live,Token);
            // 普通のビルドをした間は、その理由を出している。
            this.Status.Text="ゲームを起動しています…";
            await this.StartGame(Live,Name,Version,Token);
            this.Status.Text="Windows ゲームを起動しました";
            // 普通のビルドをしたかもしれないので、3D 画面も同じ版にする。
            this.RefreshGameView();
            this.Feedback("saved",this.StatusPanel);
            return;
        }
        if(Target=="Browser"&&!Aot){
            await this.RunInBrowser(Name,Token);
            this.Feedback("saved",this.StatusPanel);
            return;
        }
        this.Status.Text=Target=="Android"?"Android 端末にインストールしています…":"実行用にビルドしています…";
        await this.CloseBrowserPreview();
        var PublishDirectory=Target=="Browser"?Path.Combine(this.Workspace.GameDirectory(Name),".cge","browser-preview-aot"):null;
        // 発行するたびに名前の違うファイルができ、前のものが残り続けるので、先に片付ける。
        if(PublishDirectory!=null&&Directory.Exists(PublishDirectory)){Directory.Delete(PublishDirectory,recursive:true);}
        await this.BuildForRun(Name,Target,Aot,Target=="Android",Token,PublishDirectory);
        this.RunCount++;
        if(Target=="Browser"){
            var Root=Path.Combine(PublishDirectory!,"wwwroot");
            var Preview=await BrowserGamePreview.Start(Root,this.Lifetime.Token);
            try{
                Token.ThrowIfCancellationRequested();
                this.OpenPage(Preview.Url);
            }catch{
                await Preview.DisposeAsync();
                throw;
            }
            this.BrowserPreview=Preview;
            this.Status.Text="ブラウザー · "+Preview.Url;
        }else{
            this.Status.Text="Android 端末で起動しました";
        }
        this.Feedback("saved",this.StatusPanel);
    });
}
