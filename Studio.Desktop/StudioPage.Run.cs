using System.Diagnostics;
using AIGameEngine.Authoring;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private BrowserGamePreview? BrowserPreview;
    private (string Platform,bool Aot) SelectedTarget=>this.TargetTag switch{
        "AndroidAot"=>("Android",true),
        "BrowserAot"=>("Browser",true),
        string Platform=>(Platform,false)
    };

    private async Task BuildForRun(string Name,string Target,bool Aot,bool LaunchAndroid,CancellationToken Token,string? PublishDirectory=null){
        if(this.ProfileStop!=null){this.Status.Text=T("速さの測定が終わるのを待っています（中止は「速さを調べる」の画面でできます）…","Waiting for the speed measurement to finish (cancel it on the “Profile” screen)…","Esperando a que termine la medición de velocidad (cancélala en la pantalla de velocidad)…","正在等待性能测量结束（可在“性能检查”画面中止）…","속도 측정이 끝나기를 기다리는 중(중지는 “속도 조사” 화면에서)…");}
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
                ?T("Android での実行に失敗しました。端末の接続と下部のビルドログを確認してください。","Running on Android failed. Check the device connection and the build log below.","Falló la ejecución en Android. Revisa la conexión del dispositivo y el registro de compilación de abajo.","在 Android 上运行失败。请检查设备连接和下方构建日志。","Android 실행에 실패했습니다. 기기 연결과 아래 빌드 로그를 확인하세요.")
                :T("ビルドに失敗しました。下部のビルドログを確認してください。","Build failed. Check the build log below.","Falló la compilación. Revisa el registro de abajo.","构建失败。请查看下方构建日志。","빌드에 실패했습니다. 아래 빌드 로그를 확인하세요."));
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
    private static string RunLabel=>T("実行","Run","Ejecutar","运行","실행");
    private static string StopGameLabel=>T("停止","Stop","Detener","停止","정지");
    private static string StopLabel=>T("中止","Cancel","Cancelar","中止","중지");

    private void ShowRunButton(bool Running){
        Ui.SetIcon(this.RunGameButton,Running?"stop":"run");
        Ui.SetLabel(this.RunGameButton,Running?StopGameLabel:RunLabel);
        ToolTipService.SetToolTip(this.RunGameButton,Running?T("実行中のゲームウィンドウを閉じる（F5）","Close the running game window (F5)","Cerrar la ventana del juego en marcha (F5)","关闭运行中的游戏窗口（F5）","실행 중인 게임 창 닫기(F5)"):T("ビルドして実行（F5）","Build and run (F5)","Compilar y ejecutar (F5)","构建并运行（F5）","빌드하고 실행(F5)"));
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
        this.Status.Text=Reverted?T("ゲームを停止し、実行中の変更を取り消しました","Game stopped; changes made while running were discarded","Juego detenido; se descartaron los cambios hechos en ejecución","已停止游戏并撤销运行中的更改","게임을 멈추고 실행 중의 변경을 취소했습니다"):T("ゲームを停止しました","Game stopped","Juego detenido","已停止游戏","게임을 멈췄습니다");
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
        if(this.Game is not {} Name){this.Status.Text=T("ゲームを開いてください。","Open a game.","Abre un juego.","请打开游戏。","게임을 여세요.");return;}
        using var Stop=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        try{
            if(!this.SavePlacedTimeline()){throw new InvalidOperationException(T("演出を保存できないため、始めませんでした。","Not started because the cutscene could not be saved.","No se inició porque no se pudo guardar la secuencia.","无法保存演出，因此未开始。","연출을 저장할 수 없어 시작하지 않았습니다.")+this.Status.Text);}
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
            if(this.Game==Name){this.Status.Text=T("中止しました","Cancelled","Cancelado","已中止","중지했습니다");}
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
        return T($"エラー {Errors.Length} 件",$"{Errors.Length} errors",$"{Errors.Length} errores",$"{Errors.Length} 个错误",$"오류 {Errors.Length}건")+Environment.NewLine+string.Join(Environment.NewLine,Errors)
            +Environment.NewLine+Environment.NewLine+T("すべての出力","All output","Toda la salida","全部输出","전체 출력")+Environment.NewLine+Output;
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
            throw new IOException(T("ビルドに失敗しました。下部のビルドログを確認してください。","Build failed. Check the build log below.","Falló la compilación. Revisa el registro de abajo.","构建失败。请查看下方构建日志。","빌드에 실패했습니다. 아래 빌드 로그를 확인하세요."));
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
        this.AfterMapCheck(T("実行する","Run the game","Ejecutar el juego","运行游戏","실행"),T("実行","Run","Ejecutar","运行","실행"),T("実行しませんでした。","The game was not run.","No se ejecutó.","未运行。","실행하지 않았습니다."),()=>_=this.LaunchGame(Sender));
    }
    private Task LaunchGame(object Sender)=>this.RunAside(Sender,async(Name,Token)=>{
        var (Target,Aot)=this.SelectedTarget;
        if(Target=="Windows"){
            this.Status.Text=T("ゲームを起動しています…","Starting the game…","Iniciando el juego…","正在启动游戏…","게임을 시작하는 중…");
            var Live=this.LiveFor(Name);
            var Version=await this.VersionToRun(Live,Token);
            // 普通のビルドをした間は、その理由を出している。
            this.Status.Text=T("ゲームを起動しています…","Starting the game…","Iniciando el juego…","正在启动游戏…","게임을 시작하는 중…");
            await this.StartGame(Live,Name,Version,Token);
            this.Status.Text=T("Windows ゲームを起動しました","Windows game started","Juego de Windows iniciado","已启动 Windows 游戏","Windows 게임을 시작했습니다");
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
        this.Status.Text=Target=="Android"?T("Android 端末にインストールしています…","Installing on the Android device…","Instalando en el dispositivo Android…","正在安装到 Android 设备…","Android 기기에 설치 중…"):T("実行用にビルドしています…","Building to run…","Compilando para ejecutar…","正在为运行进行构建…","실행용으로 빌드 중…");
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
            this.Status.Text=T("ブラウザー · ","Browser · ","Navegador · ","浏览器 · ","브라우저 · ")+Preview.Url;
        }else{
            this.Status.Text=T("Android 端末で起動しました","Started on the Android device","Iniciado en el dispositivo Android","已在 Android 设备上启动","Android 기기에서 시작했습니다");
        }
        this.Feedback("saved",this.StatusPanel);
    });
}
