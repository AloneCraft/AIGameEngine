using System.ComponentModel;

namespace CSharpGameEngine.Entities;

public partial struct State {
    private readonly World WorldInstance;

    public State(World World){
        this.WorldInstance=World??throw new ArgumentNullException(nameof(World));
        this.Timing=SimulationTiming.Default;
        this.PlaybackState=SimulationPlaybackState.Running;
    }

    public bool Enabled { get;set; }
    public SimulationTiming Timing { get;set; }
    public SimulationPlaybackState PlaybackState { get;private set; }
    /// <summary>開いている画面が、ゲームを止めているか。<c>UiScreen</c> から毎フレーム求め直すので、保存しない。</summary>
    /// <remarks><see cref="PlaybackState"/> とは混ぜない。画面を閉じた時に、ゲームや Studio が止めた分まで動き出すのを防ぐため。</remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool IsHeldByScreen { get;set; }
    /// <summary>時計に合わせてティックを進めるか。</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly bool IsSimulationAdvancing=>this.PlaybackState==SimulationPlaybackState.Running&&!this.IsHeldByScreen;
    public float InterpolationAlpha { get;set; }
    private int PendingSimulationSteps;
    private long LastFrameTimestamp;
    public readonly ulong FixedTick=>this.Timing.Tick;
    public readonly int FixedTickRate=>this.Timing.TickRate;
    /// <summary>ADR-0072：前フレームからの実時間（秒）。フレーム内のシステム実行前に、生成されたループが設定する。</summary>
    public float FrameDeltaSeconds { get;set; }
    /// <summary>ADR-0072：固定シミュレーションティック1回分の時間（秒）。</summary>
    public readonly float FixedDeltaSeconds=>1f/this.FixedTickRate;
    /// <summary>呼び出し側（ゲームループ。固定ティックスケジューラーと同じカウンターを使う）が計測したフレーム。</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void SetFrameDelta(long ElapsedCounter,long CounterFrequency){
        if(CounterFrequency>0&&ElapsedCounter>0){
            this.FrameDeltaSeconds=(float)ElapsedCounter/CounterFrequency;
        }else{
            this.FrameDeltaSeconds=0f;
        }
        this.LastFrameTimestamp=System.Diagnostics.Stopwatch.GetTimestamp();
    }
    /// <summary>前フレームからの経過時間で計測するフレーム（エディターが独自のクロックで駆動するエディターフレーム）。最初の値は0。</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void MeasureFrameDelta(){
        var Now=System.Diagnostics.Stopwatch.GetTimestamp();
        if(this.LastFrameTimestamp==0){
            this.FrameDeltaSeconds=0f;
        }else{
            this.FrameDeltaSeconds=(float)(Now-this.LastFrameTimestamp)/System.Diagnostics.Stopwatch.Frequency;
        }
        this.LastFrameTimestamp=Now;
    }
    public readonly SystemPhase Phase=>this.Timing.Phase;

    public void SetSimulationTiming(ulong Tick,int TickRate,SystemPhase Phase){
        if(TickRate<=0){ throw new ArgumentOutOfRangeException(nameof(TickRate)); }
        this.Timing=new SimulationTiming(Tick,TickRate,Phase);
    }
    public void PauseSimulation(){
        this.PlaybackState=SimulationPlaybackState.Paused;
        this.PendingSimulationSteps=0;
    }
    public void ResumeSimulation(){
        this.PlaybackState=SimulationPlaybackState.Running;
        this.PendingSimulationSteps=0;
    }
    public void StepSimulation(){
        this.PlaybackState=SimulationPlaybackState.Paused;
        this.PendingSimulationSteps=checked(this.PendingSimulationSteps+1);
    }
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool TryConsumeSimulationStep(){
        if(this.PlaybackState!=SimulationPlaybackState.Paused||this.PendingSimulationSteps<=0){
            return false;
        }
        this.PendingSimulationSteps--;
        return true;
    }
    /// <summary>ホストモードを取得または設定する。ユーザー作成のStateではRuntimeが安全な既定値。</summary>
    public EngineExecutionMode ExecutionMode { get;set; }

    public readonly bool IsEditorPreview=>this.ExecutionMode==EngineExecutionMode.EditorPreview;

    public readonly World World=>this.WorldInstance;
}
