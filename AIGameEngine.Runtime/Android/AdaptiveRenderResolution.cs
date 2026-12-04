namespace CSharpGameEngine.Runtime.Android;

/// <summary>描画コールバックの間隔から、オフスクリーン描画の解像度だけを調整する。</summary>
internal sealed class AdaptiveRenderResolution {
    private static readonly int[] Scales=[100,85,70,60,50];
    private const int FramesPerWindow=16;
    private const int MinimumRecoveryWindows=12;
    private const int MaximumRecoveryWindows=96;
    private const long LateFrameMicroseconds=19_500;
    private const long MaximumSampleMicroseconds=250_000;
    private int Level,Frames,LateFrames,OnTimeWindows;
    private int RecoveryWindows=MinimumRecoveryWindows;
    private bool TryingHigherQuality;

    internal int Percent=>Scales[this.Level];
    internal int Scale(int Pixels)=>Math.Max(1,(int)((long)Pixels*this.Percent/100));

    // A completed 3D render measures work even when it takes longer than the callback sampling limit.
    internal bool ObserveCompletedRender(long Microseconds)=>this.Observe(Math.Min(Microseconds,MaximumSampleMicroseconds));

    internal bool Observe(long Microseconds){
        if(Microseconds<=0||Microseconds>MaximumSampleMicroseconds){
            this.ResetSamples();
            return false;
        }
        this.Frames++;
        if(Microseconds>LateFrameMicroseconds){ this.LateFrames++; }
        if(this.Frames<FramesPerWindow){ return false; }
        int Missed=this.LateFrames;
        this.Frames=this.LateFrames=0;
        if(Missed>=4){
            this.OnTimeWindows=0;
            if(this.TryingHigherQuality){
                this.RecoveryWindows=Math.Min(this.RecoveryWindows*2,MaximumRecoveryWindows);
            }
            this.TryingHigherQuality=false;
            if(this.Level==Scales.Length-1){ return false; }
            this.Level++;
            return true;
        }
        if(Missed!=0||this.Level==0){
            this.OnTimeWindows=0;
            return false;
        }
        if(++this.OnTimeWindows<this.RecoveryWindows){ return false; }
        this.OnTimeWindows=0;
        this.TryingHigherQuality=true;
        this.Level--;
        return true;
    }

    internal void ResetSamples(){
        this.Frames=this.LateFrames=this.OnTimeWindows=0;
        this.TryingHigherQuality=false;
    }
}
