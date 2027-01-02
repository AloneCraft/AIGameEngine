using System.Diagnostics;
using System.Runtime.CompilerServices;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Runtime.Android;
/// <summary>
/// Android でゲームの生成済み Main を専用スレッドで動かし、<see cref="GameActivity"/>へ実行状態を提供する。
/// 描画は GLSurfaceView のスレッドが担当し、入力は PortableInput を通してゲームへ渡す。
/// Android の SDK はアプリをライブラリとしてコンパイルするので、Main を呼ぶ人がいない。生成された入口が、ゲームの dll の
/// 初期化のときに<see cref="SetEntryPoint"/>で Main を渡す。
/// </summary>
public static class AndroidGameHost{
    private const long FrameMilliseconds=16;
    private static readonly object Gate=new();
    private static readonly Stopwatch Clock=new();
    private static Action?EntryPoint;
    private static Thread?GameThread;
    private static long FrameCountStorage;
    private static long LastFrameMilliseconds;
    private static long StartupFramePresentedAt;
    private static volatile bool CloseRequestedStorage;
    private static volatile string?FailureStorage;
    private static volatile bool CompletedStorage;
    internal static PortableInput Input{get;}=new();
    private static PortableFrame? PublishedFrame;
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
        RuntimeResourceLoader.Game=Main.Method.Module.Assembly;
        lock(Gate){EntryPoint=Main;}
    }
    /// <summary>
    /// 渡された Main を別のスレッドで動かす。まだ動いていれば、終わる頼みを取り消すだけにする。前のゲームが終わっていれば
    /// (画面を閉じてから開き直したとき)、新しく始め直す。Main は毎回 EngineHost を新しく作る。
    /// 画面のスレッドを止めないために、ゲームのループは専用のスレッドで回す。
    /// </summary>
    public static void Start(){
        lock(Gate){
            CloseRequestedStorage=false;
            if(GameThread is{IsAlive:true}){return;}
            if(EntryPoint is not{}Main){
                FailureStorage="The game has no entry point. Add a [GameSystem] with an [Update] method so the build generates Main.";
                global::Android.Util.Log.Error("AIGameEngine",FailureStorage);
                return;
            }
            Interlocked.Exchange(ref FrameCountStorage,0);
            Volatile.Write(ref PublishedFrame,null);
            LastFrameMilliseconds=0;
            StartupFramePresentedAt=0;
            FailureStorage=null;
            CompletedStorage=false;
            Clock.Restart();
            GameThread=new Thread(()=>Run(Main)){IsBackground=true,Name="CgeGameLoop"};
            GameThread.Start();
        }
    }
    /// <summary>
    /// ゲームの dll の初期化を動かし、<see cref="SetEntryPoint"/>を呼ばせる。画面の部品は、この dll にある。そのため、
    /// ゲームの dll は読み込まれていても、まだ誰も使っておらず、初期化が動いていない。
    /// 素材もゲームの dll から探すので、素材を開く前に呼ぶ。
    /// </summary>
    internal static void WakeGame(){
        var Own=typeof(AndroidGameHost).Assembly.GetName().Name;
        foreach(var Loaded in AppDomain.CurrentDomain.GetAssemblies()){
            if(Loaded.GetReferencedAssemblies().Any(Name=>Name.Name==Own)){RuntimeHelpers.RunModuleConstructor(Loaded.ManifestModule.ModuleHandle);}
        }
    }
    /// <summary>ゲームのループに終わるよう頼む。ループは次のフレームの初めに止まる。</summary>
    public static void RequestClose()=>CloseRequestedStorage=true;
    /// <summary>
    /// 1フレームが終わるたびに<see cref="AIGameEngine.Runtime.Windows.EngineHost"/>から呼ばれる。描画の待ちが無いので、
    /// ここで約 60 回/秒に抑え、CPU と電池を使い切らないようにする。
    /// </summary>
    internal static void EndFrame(PortableFrame Frame){
        Volatile.Write(ref PublishedFrame,Frame);
        if(Interlocked.Increment(ref FrameCountStorage)==1){StartupFramePresentedAt=Stopwatch.GetTimestamp();}
        var Now=Clock.ElapsedMilliseconds;
        var Wait=LastFrameMilliseconds+FrameMilliseconds-Now;
        if(Wait>0){Thread.Sleep((int)Wait);}
        LastFrameMilliseconds=Math.Max(Now,LastFrameMilliseconds+FrameMilliseconds);
    }
    internal static (long Elapsed,long Frequency) FrameTime(long Elapsed,long Frequency){
        if(StartupFramePresentedAt==0){return (Elapsed,Frequency);}
        // 初回のモデル準備と描画初期化は、ゲームが操作できるようになる前に行う。
        var SincePresentation=Stopwatch.GetTimestamp()-StartupFramePresentedAt;
        StartupFramePresentedAt=0;
        return (SincePresentation,Stopwatch.Frequency);
    }
    /// <summary>
    /// 画面の大きさが決まるまで待つ。大きさは、アプリを開いてから少し遅れて届く。先に始めると、最初のフレームの画面と演出が、出ないまま進む。
    /// 待つ間にアプリが閉じられたら false。
    /// </summary>
    private static bool WaitForSurface(){
        while(Input.Surface is not {Width:>0,Height:>0}){
            if(CloseRequestedStorage){return false;}
            Thread.Sleep(4);
        }
        return true;
    }
    private static void Run(Action Main){
        try{
            if(!WaitForSurface()){return;}
            Main();
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            FailureStorage=Error.ToString();
            global::Android.Util.Log.Error("AIGameEngine",Error.ToString());
        }finally{
            Clock.Stop();
            CompletedStorage=true;
        }
    }
}
