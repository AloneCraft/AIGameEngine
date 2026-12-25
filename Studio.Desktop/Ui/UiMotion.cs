using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;

namespace AIGameEngine.Studio;

/// <summary>
/// 画面の動きの時計。動きを 1 か所で数えて、描き直しを 1 秒に 30 回までに抑える。
/// 動きを切っている間は、一度だけの動きもすべて終わりの形へ直接切り替える。
/// </summary>
internal static partial class UiMotion {
    /// <summary>選んだ道具を示す動きの 1 周。移動と回転は R・U・F の順に 3 分の 1 ずつ、拡縮は広がって集まる。</summary>
    internal const double CueSeconds=2.4;
    private const double Interval=1.0/30,SystemSeconds=1;
    private static readonly Stopwatch Clock=Stopwatch.StartNew();
    private static readonly List<(double From,double Length,Action<double> Step)> Playing=[];
    private static DispatcherQueueTimer? Timer;
    private static bool Chosen=true,AllowedBySystem=ReadSystem();
    private static double SystemReadAt;

    /// <summary>利用者の設定。Windows の「アニメーション効果」がオフなら、オンにしても動かさない。</summary>
    internal static bool Enabled{
        get=>Chosen&&AllowedBySystem;
        set{
            if(Chosen==value){return;}
            Chosen=value;
            Changed?.Invoke();
        }
    }
    /// <summary>利用者はオンにしているのに、Windows の設定で止まっている。</summary>
    internal static bool StoppedBySystem=>Chosen&&!AllowedBySystem;
    /// <summary>Windows の設定の読み方。試験では、OS の設定を変えずに置き換える。</summary>
    internal static Func<bool> SystemAllows{private get;set;}=ReadSystem;
    /// <summary>利用者か Windows の設定が変わった。止まった画面も 1 回は描き直すために使う。</summary>
    internal static event Action? Changed;
    internal static double Now=>Clock.Elapsed.TotalSeconds;
    internal static event Action<double>? Tick;

    /// <summary>画面のスレッドで時計を動かす。何度呼んでも 1 つだけ動く。</summary>
    internal static void Start(){
        if(Timer==null){
            Timer=DispatcherQueue.GetForCurrentThread().CreateTimer();
            Timer.Interval=TimeSpan.FromSeconds(Interval);
            Timer.Tick+=(_,_)=>Advance();
        }
        Timer.Start();
    }
    internal static void Stop()=>Timer?.Stop();

    private static void Advance(){
        FollowSystem();
        for(var Index=Playing.Count-1;Index>=0;Index--){
            var (From,Length,Step)=Playing[Index];
            var Part=Math.Min(1,(Now-From)/Length);
            if(!Enabled){Part=1;}
            if(Part>=1){Playing.RemoveAt(Index);}
            Step(Ease(Part));
        }
        Tick?.Invoke(Now);
    }

    /// <summary>起動した後に Windows の設定が変わっても従う。1 秒に 1 回だけ読む。</summary>
    private static void FollowSystem(){
        if(Now-SystemReadAt<SystemSeconds){return;}
        SystemReadAt=Now;
        var Allowed=SystemAllows();
        if(Allowed==AllowedBySystem){return;}
        AllowedBySystem=Allowed;
        Changed?.Invoke();
    }

    /// <summary>始まりが速く、終わりがゆっくりの動き。</summary>
    internal static double Ease(double Part)=>1-Math.Pow(1-Math.Clamp(Part,0,1),3);
    /// <summary>0 から 1 へ上がって戻る、滑らかな波。</summary>
    internal static double Wave(double Seconds,double Period)=>.5-.5*Math.Cos(Seconds/Period*Math.Tau);

    /// <summary>1 回だけの動き。<paramref name="Step"/> には 0〜1 を渡し、最後は必ず 1 で呼ぶ。</summary>
    internal static void Play(double Milliseconds,Action<double> Step){
        if(!Enabled||Timer?.IsRunning!=true){Step(1);return;}
        Step(0);
        Playing.Add((Now,Milliseconds/1000,Step));
    }

    /// <summary>現れるときに、薄い状態から少しずれて入る。</summary>
    internal static void Enter(FrameworkElement Item,double Milliseconds,double FromY){
        var Shift=new TranslateTransform();
        Item.RenderTransform=Shift;
        Play(Milliseconds,Part=>{
            Item.Opacity=Part;
            Shift.Y=FromY*(1-Part);
        });
    }

    private static bool ReadSystem(){
        const uint GetClientAreaAnimation=0x1042;
        var On=1;
        return !OperatingSystem.IsWindows()||!SystemParametersInfo(GetClientAreaAnimation,0,ref On,0)||On!=0;
    }
    [LibraryImport("user32.dll",EntryPoint="SystemParametersInfoW")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint Action,uint Parameter,ref int Value,uint Flags);
}
