using System.Diagnostics;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Runtime.Portable;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Runtime.Android;
/// <summary>
/// Android でゲームの生成済み Main を専用スレッドで動かし、<see cref="GameActivity"/>へ実行状態を提供する。
/// 描画は GLSurfaceView のスレッドが担当し、入力は PortableInput を通してゲームへ渡す。
/// Android の SDK はアプリをライブラリとしてコンパイルするので、Main を呼ぶ人がいない。生成された入口が、アセンブリを
/// 読み込んだときに<see cref="SetEntryPoint"/>で Main を渡す。
/// </summary>
public static class AndroidGameHost {
    private const long FrameMilliseconds=16;
    private static readonly object Gate=new();
    private static readonly Stopwatch Clock=new();
    private static Action?EntryPoint;
    private static Thread?GameThread;
    private static long FrameCountStorage;
    private static long LastFrameMilliseconds;
    private static long StartupFramePresentedAt;
    private static long ResumedFrameAt;
    private static bool Paused,ResetFrameTime;
    internal static volatile bool ReportCharacterPosition;
    private static (Entity Entity,ReferenceFrameId Frame,Logical.Vector3 Position)?LastCharacter;
    private static long NextCharacterReport,CharacterSamples,CharacterPositionUpdates,CharacterHorizontalUpdates;
    private static volatile bool CheckLifecycle;
    private static volatile bool CloseRequestedStorage;
    private static volatile string?FailureStorage;
    private static volatile bool CompletedStorage;
    internal static PortableInput Input { get; }=new();
    private static PortableFrame? PublishedFrame;
    private static ScreenText[] PublishedText=[];
    internal static ScreenText[] LatestText=>Volatile.Read(ref PublishedText);
    internal static event Action? ScreenTextChanged;
    private static bool InteractionAvailableStorage;
    internal static bool InteractionAvailable=>Volatile.Read(ref InteractionAvailableStorage);
    internal static event Action? InteractionChanged;
    internal static void PublishInteraction(bool Available){
        if(InteractionAvailable==Available){return;}
        Volatile.Write(ref InteractionAvailableStorage,Available);
        InteractionChanged?.Invoke();
    }
    internal static void PublishScreenText(ScreenText[] Text){
        Volatile.Write(ref PublishedText,Text);
        ScreenTextChanged?.Invoke();
    }
    internal static PortableFrame? LatestFrame=>Volatile.Read(ref PublishedFrame);
    /// <summary>アプリの画面が閉じられ、ゲームのループに終わってほしいとき true。</summary>
    public static bool CloseRequested=>CloseRequestedStorage;
    /// <summary>ゲームのループが回したフレームの数。</summary>
    public static long FrameCount=>Interlocked.Read(ref FrameCountStorage);
    /// <summary>ゲームを始めてからの時間。</summary>
    public static TimeSpan Elapsed=>Clock.Elapsed;
    /// <summary>Main が例外で止まったときの内容。止まっていなければ null。</summary>
    public static string?Failure=>FailureStorage;
    /// <summary>Main が戻った(ゲームが終わった)とき true。</summary>
    public static bool Completed=>CompletedStorage;
    /// <summary>ゲームのループが動いているか。</summary>
    public static bool Running=>GameThread is{IsAlive:true};
    /// <summary>生成された入口が、ゲームの Main を渡す。[GameSystem] が無いゲームでは呼ばれない。</summary>
    public static void SetEntryPoint(Action Main){
        ArgumentNullException.ThrowIfNull(Main);
        lock(Gate){ EntryPoint=Main; }
    }
    /// <summary>
    /// 渡された Main を別のスレッドで動かす。まだ動いていれば、終わる頼みを取り消すだけにする。前のゲームが終わっていれば
    /// (画面を閉じてから開き直したとき)、新しく始め直す。Main は毎回 EngineHost を新しく作る。
    /// 画面のスレッドを止めないために、ゲームのループは専用のスレッドで回す。
    /// </summary>
    public static void Start(){
        lock(Gate){
            CloseRequestedStorage=false;
            Paused=false;
            Monitor.PulseAll(Gate);
            if(GameThread is{IsAlive:true}){ return; }
            if(EntryPoint is not{ }Main){
                FailureStorage="The game has no entry point. Add a [GameSystem] with an [Update] method so the build generates Main.";
                return;
            }
            Interlocked.Exchange(ref FrameCountStorage,0);
            Volatile.Write(ref PublishedFrame,null);
            PublishScreenText([]);
            PublishInteraction(false);
            LastFrameMilliseconds=0;
            StartupFramePresentedAt=0;
            ResumedFrameAt=0;
            ResetFrameTime=false;
            LastCharacter=null;
            NextCharacterReport=CharacterSamples=CharacterPositionUpdates=CharacterHorizontalUpdates=0;
            CheckLifecycle=false;
            FailureStorage=null;
            CompletedStorage=false;
            Clock.Restart();
            GameThread=new Thread(()=>Run(Main)){ IsBackground=true,Name="CgeGameLoop" };
            GameThread.Start();
        }
    }
    /// <summary>ゲームのループに終わるよう頼む。ループは次のフレームの初めに止まる。</summary>
    public static void RequestClose(){
        lock(Gate){
            CloseRequestedStorage=true;
            Monitor.PulseAll(Gate);
        }
    }
    internal static void Pause(){
        lock(Gate){
            Paused=true;
            ResetFrameTime=true;
            CheckLifecycle=true;
        }
    }
    /// <summary>
    /// 1フレームが終わるたびに<see cref="AIGameEngine.Runtime.Windows.EngineHost"/>から呼ばれる。描画の待ちが無いので、
    /// ここで約 60 回/秒に抑え、CPU と電池を使い切らないようにする。
    /// </summary>
    internal static void EndFrame(PortableFrame Frame){
        Volatile.Write(ref PublishedFrame,Frame);
        if(Interlocked.Increment(ref FrameCountStorage)==1){StartupFramePresentedAt=Stopwatch.GetTimestamp();}
        var Now=Clock.ElapsedMilliseconds;
        var Wait=LastFrameMilliseconds+FrameMilliseconds-Now;
        if(Wait>0){ Thread.Sleep((int)Wait); }
        LastFrameMilliseconds=Math.Max(Now,LastFrameMilliseconds+FrameMilliseconds);
    }
    // ゲームスレッドで ECS の固定小数点座標を比較する。時刻と文字列は毎秒の出力時にだけ作る。
    internal static void ObserveCharacter(Entity Entity,ReferenceFrameId Frame,Logical.Vector3 Position){
        if(LastCharacter is { }Last&&Last.Entity==Entity&&Last.Frame==Frame){
            if(Last.Position!=Position){CharacterPositionUpdates++;}
            if(Last.Position.R!=Position.R||Last.Position.F!=Position.F){CharacterHorizontalUpdates++;}
        }
        LastCharacter=(Entity,Frame,Position);
        CharacterSamples++;
        long Now=Clock.ElapsedMilliseconds;
        if(Now<NextCharacterReport){return;}
        NextCharacterReport=Now+1000;
        global::Android.Util.Log.Info("AigeEcsPosition",
            $"entity={Entity.Index}:{Entity.Generation} frame={Frame} r={Position.R} u={Position.U} f={Position.F} "+
            $"samples={CharacterSamples} updates={CharacterPositionUpdates} horizontal_updates={CharacterHorizontalUpdates}");
    }
    internal static (long Elapsed,long Frequency) FrameTime(long Elapsed,long Frequency){
        if(CheckLifecycle){
            lock(Gate){
                while(Paused&&!CloseRequestedStorage){Monitor.Wait(Gate);}
                if(ResetFrameTime){
                    ResetFrameTime=false;
                    CheckLifecycle=false;
                    StartupFramePresentedAt=0;
                    LastFrameMilliseconds=Clock.ElapsedMilliseconds;
                    ResumedFrameAt=Stopwatch.GetTimestamp();
                    return (0,Frequency);
                }
            }
        }
        // 生成ループは FrameTime の呼び出し前に計時する。復帰の次のフレームにも待機時間を持ち越さない。
        if(ResumedFrameAt!=0){
            long SinceResume=Stopwatch.GetTimestamp()-ResumedFrameAt;
            ResumedFrameAt=0;
            return (SinceResume,Stopwatch.Frequency);
        }
        if(StartupFramePresentedAt==0){return (Elapsed,Frequency);}
        // 初回のモデル準備と描画初期化は、ゲームが操作できるようになる前に行う。
        var SincePresentation=Stopwatch.GetTimestamp()-StartupFramePresentedAt;
        StartupFramePresentedAt=0;
        return (SincePresentation,Stopwatch.Frequency);
    }
    private static void Run(Action Main){
        try {
            Main();
        } catch(Exception Error){
            FailureStorage=Error.ToString();
            global::Android.Util.Log.Error("CSharpGameEngine",Error.ToString());
        } finally {
            Clock.Stop();
            CompletedStorage=true;
        }
    }
}
