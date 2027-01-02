using System.Diagnostics;
using AIGameEngine.Authoring;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private readonly ProfilePane Profile=new();
    /// <summary>測っている間は、中止するための合図。ほかの画面は、そのまま使える。</summary>
    private CancellationTokenSource? ProfileStop;

    private void OpenProfile(object Sender,RoutedEventArgs Args){
        if(this.Game==null){this.Status.Text=T("ゲームを開いてください。","Open a game.","Abra un juego.","请打开游戏。","게임을 여세요.");return;}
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
                this.ProfileMessage.Text=T("まだ測っていません。「測る」を押すと、このゲームを最適化したビルドで作り、窓を出さずに動かして速さを測ります。計算のスレッドが 1 本の場合と複数の場合を比べます。初回は数分かかります。","Not measured yet. “Measure” builds an optimized version, runs it without a window and measures speed, comparing one compute thread with several. The first run takes a few minutes.","Aún sin medir. «Medir» compila una versión optimizada, la ejecuta sin ventana y compara un hilo de cálculo con varios. La primera vez tarda unos minutos.","尚未测量。点击“测量”会构建优化版本，无窗口运行并测速，比较单个与多个计算线程。首次需几分钟。","아직 측정하지 않았습니다. ‘측정’을 누르면 최적화 빌드를 만들어 창 없이 실행하며 속도를 재고, 계산 스레드 1개와 여러 개를 비교합니다. 처음에는 몇 분 걸립니다.");
                return;
            }
            // 文字の大きさが変わっていることがあるので、同じ結果でも描き直す。
            await this.ShowProfile(Path);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ProfileMessage.Text=T("前の結果を読めませんでした。","Could not read the previous result. ","No se pudo leer el resultado anterior. ","无法读取上次结果。","이전 결과를 읽을 수 없습니다. ")+Error.Message;}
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
            if(Level.Startup){Label+=T("（起動時）"," (startup)"," (al iniciar)","（启动时）","(시작 시)");}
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
        this.ProfileMessage.Text=T($"{File.GetLastWriteTime(Path):yyyy/MM/dd HH:mm} の結果。測った PC と条件での値です。グラフと帯は、複数のスレッドで測った 1 回目の記録です。",$"Result from {File.GetLastWriteTime(Path):yyyy/MM/dd HH:mm}. Values for the measured PC and conditions. Graphs and bands are the first multithreaded run.",$"Resultado del {File.GetLastWriteTime(Path):yyyy/MM/dd HH:mm}. Valores del PC y condiciones medidos. Gráficas y bandas: primera ejecución multihilo.",$"{File.GetLastWriteTime(Path):yyyy/MM/dd HH:mm} 的结果。为所测电脑和条件下的值。图表和色带是多线程第 1 次的记录。",$"{File.GetLastWriteTime(Path):yyyy/MM/dd HH:mm} 결과. 측정한 PC와 조건의 값입니다. 그래프와 띠는 여러 스레드 1회차 기록입니다.");
    }

    private void RunProfile(object Sender,RoutedEventArgs Args){
        if(this.ProfileStop is {} Active){Active.Cancel();return;}
        var Frames=this.ProfileFrames.Value;
        if(!(Frames is >=20 and <=600)||Frames!=Math.Truncate(Frames)){this.ProfileMessage.Text=T("フレーム数には 20～600 の整数を指定してください。","Enter an integer from 20 to 600 for the frame count.","Indique un entero de 20 a 600 para los fotogramas.","帧数请输入 20～600 的整数。","프레임 수는 20~600의 정수를 지정하세요.");return;}
        this.AfterMapCheck(T("速さを測る","Measure speed","Medir velocidad","测速","속도 측정"),T("測る","Measure","Medir","测量","측정"),T("測りませんでした。","Not measured.","No se midió.","未测量。","측정하지 않았습니다."),()=>this.MeasureProfile(Sender,(int)Frames));
    }

    private async void MeasureProfile(object Sender,int Frames){
        if(this.ProfileStop!=null){return;}
        if(this.Game is not {} Name){this.Status.Text=T("ゲームを開いてください。","Open a game.","Abra un juego.","请打开游戏。","게임을 여세요.");return;}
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
            if(this.BuildTurn.CurrentCount==0){this.Status.Text=this.ProfileMessage.Text=T("ほかのビルドが終わるのを待っています（終わると、測るためのゲームを作り始めます）…","Waiting for another build to finish (then the game for measuring is built)…","Esperando a que termine otra compilación (luego se compila el juego para medir)…","正在等待其他构建完成（之后开始构建测量用游戏）…","다른 빌드가 끝나기를 기다리는 중(끝나면 측정용 게임을 만듭니다)…");}
            await this.BuildTurn.WaitAsync(Stop.Token);
            Turn=true;
            var Level=(this.ProfileLevelBox.SelectedItem as ComboBoxItem)?.Tag as string;
            var Result=await Profiling.Run(this.Workspace,Name,new ProfileRequest(Frames,this.ProfileInput.Text,Level:Level),Stop.Token,((IProgress<string>)Step).Report);
            if(this.Game!=Name){return;}
            await this.ShowProfile(Result.Evidence);
            this.Status.Text=T("速さの測定が終わりました","Speed measurement finished","Medición de velocidad terminada","测速完成","속도 측정이 끝났습니다");
            this.Feedback("saved",this.StatusPanel);
        }catch(global::System.Exception Error)when(Stop.IsCancellationRequested&&!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            //中止でプロセスを止めた直後は、失敗の形で返ることもある。中止として扱う。
            Trace.WriteLine(Error.Message);
            if(!this.Lifetime.IsCancellationRequested&&this.Game==Name){this.Status.Text=this.ProfileMessage.Text=T("測るのを中止しました。","Measurement canceled.","Medición cancelada.","已中止测量。","측정을 중지했습니다.");}
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            if(!this.Lifetime.IsCancellationRequested){
                this.ProfileMessage.Text=T("測れませんでした。","Could not measure. ","No se pudo medir. ","无法测量。","측정하지 못했습니다. ")+Error.Message;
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
        Ui.SetLabel(this.ProfileRun,Measuring?StopLabel:T("測る","Measure","Medir","测量","측정"));
        this.ProfileLevelBox.IsEnabled=!Measuring;
        this.ProfileFrames.IsEnabled=!Measuring;
        this.ProfileInput.IsEnabled=!Measuring;
    }
}
