using CSharpGameEngine.Input;

namespace CSharpGameEngine.Runtime.Windows;

/// <summary>
/// ゲームパッドを振動させる入口。System の引数に <c>Rumble Rumble</c> と書くと渡される。
/// 装置へは、そのフレームの最後にまとめて送る。Windows の XInput のコントローラーだけが震える。
/// </summary>
public sealed class Rumble{
    private readonly RumbleMixer Mixer=new();
    private RumbleLevels Sent;
    internal Rumble(){}
    /// <summary><paramref name="Seconds"/> 秒震わせる。<paramref name="Low"/> は大きくゆっくり、<paramref name="High"/> は細かい振動（0 から 1）。</summary>
    public void Play(float Low,float High,float Seconds)=>this.Mixer.Play(Low,High,Seconds);
    public void Stop()=>this.Mixer.Stop();
    /// <summary>直近のフレームの強さ。</summary>
    public RumbleLevels Levels{get;private set;}
    /// <summary>時間を進める。前に送った強さから変わったら true。</summary>
    internal bool Advance(float DeltaSeconds,out RumbleLevels Changed){
        this.Levels=Changed=this.Mixer.Advance(DeltaSeconds);
        if(Changed==this.Sent){return false;}
        this.Sent=Changed;
        return true;
    }
}
