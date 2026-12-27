namespace CSharpGameEngine.Input;

/// <summary>ゲームパッドの 2 つの振動の強さ（0 から 1）。<paramref name="Low"/> は大きくゆっくり、<paramref name="High"/> は細かい振動。</summary>
public readonly record struct RumbleLevels(float Low,float High);

/// <summary>重なって出された振動を、装置へ送る 1 つの強さにまとめる。重なる間は、強い方を使う。</summary>
public sealed class RumbleMixer{
    /// <summary>同時に持つ振動の上限。超える要求は捨てる。</summary>
    public const int Maximum=16;
    private readonly List<(RumbleLevels Levels,float Remaining)>Active=[];
    public int Count=>this.Active.Count;
    /// <summary><paramref name="Seconds"/> 秒の振動を足す。</summary>
    public void Play(float Low,float High,float Seconds){
        if(!float.IsFinite(Low)||!float.IsFinite(High)||!float.IsFinite(Seconds)||Seconds<=0f||this.Active.Count>=Maximum){return;}
        this.Active.Add((new(Math.Clamp(Low,0f,1f),Math.Clamp(High,0f,1f)),Seconds));
    }
    public void Stop()=>this.Active.Clear();
    /// <summary>これから <paramref name="DeltaSeconds"/> 秒の間の強さを返し、時間を進める。短い振動も、1 回は返す。</summary>
    public RumbleLevels Advance(float DeltaSeconds){
        float Low=0f,High=0f;
        var Delta=float.IsFinite(DeltaSeconds)&&DeltaSeconds>0f?DeltaSeconds:0f;
        var Kept=0;
        for(var Index=0;Index<this.Active.Count;Index++){
            var (Levels,Remaining)=this.Active[Index];
            Low=MathF.Max(Low,Levels.Low);
            High=MathF.Max(High,Levels.High);
            // 足し算の誤差で、1 回分だけ余分に残らないようにする。
            if(Remaining-Delta>0.0001f){this.Active[Kept++]=(Levels,Remaining-Delta);}
        }
        this.Active.RemoveRange(Kept,this.Active.Count-Kept);
        return new(Low,High);
    }
}
