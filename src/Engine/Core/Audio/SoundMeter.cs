using System.Numerics;
namespace CSharpGameEngine.Audio;

/// <summary>
/// 今鳴っている音を足し合わせ、高さ（周波数）ごとの強さを測る。音に合わせて動く見た目に使う。装置が無くても同じ値になる。
/// <see cref="Clear"/> の後、鳴っている音ごとに Add を呼び、<see cref="Decibels"/> で読む。
/// </summary>
public sealed class SoundMeter {
    public const int SampleRate=48000;
    /// <summary>1 回に調べる長さ（標本の数）。約 21 ミリ秒。</summary>
    public const int WindowFrames=1024;
    /// <summary>調べる長さの半分だけずらした 2 回分。これだけの過去の音が要る。</summary>
    public const int Frames=WindowFrames*3/2;
    /// <summary>何も聞こえないときの値。</summary>
    public const float Silence=-160f;
    // 長さを 0 で伸ばして分けると、隣の高さとの間をなめらかに読める。
    private const int Bins=8192;
    private static readonly float[]Window=[..Enumerable.Range(0,WindowFrames).Select(static Index=>0.42f-0.5f*MathF.Cos(2f*MathF.PI*Index/WindowFrames)+0.08f*MathF.Cos(4f*MathF.PI*Index/WindowFrames))];
    private static readonly Vector2[]Turns=[..Enumerable.Range(0,Bins/2).Select(static Index=>new Vector2(MathF.Cos(2f*MathF.PI*Index/Bins),-MathF.Sin(2f*MathF.PI*Index/Bins)))];
    private readonly float[][]Mixed=[new float[Frames],new float[Frames]];
    private readonly float[][]Power=[new float[Bins/2+1],new float[Bins/2+1]];
    private readonly Vector2[]Work=new Vector2[Bins];
    private bool Measured,Heard;
    public void Clear(){
        if(this.Heard){ foreach(var Channel in this.Mixed){ Array.Clear(Channel); } }
        this.Heard=this.Measured=false;
    }
    /// <summary>鳴らしている途中の音を足す。</summary>
    /// <param name="Elapsed">今の位置（秒）。ここまでの音を調べる。</param>
    public void Add(PcmClip Clip,float Elapsed,bool Loop,in AudioTrackLevels Levels){
        ArgumentNullException.ThrowIfNull(Clip);
        var (Count,Channels)=(Clip.FrameCount,Clip.Channels);
        if(Count==0||!Audible(in Levels,out var Left,out var Right)){ return; }
        var Step=Levels.Pitch*Clip.SampleRate/SampleRate;
        var Now=Elapsed*Clip.SampleRate;
        var Samples=Clip.Samples;
        for(var Index=0;Index<Frames;Index++){
            var At=Now-(Frames-Index)*Step;
            if(Loop){ At-=MathF.Floor(At/Count)*Count; }
            var Whole=(int)MathF.Floor(At);
            if(Whole<0||Whole>=Count){ continue; }
            var Next=Whole+1;
            if(Next>=Count){
                Next=Whole;
                if(Loop){ Next=0; }
            }
            var Part=At-Whole;
            this.Mix(Index,float.Lerp(Samples[Whole*Channels],Samples[Next*Channels],Part)/32768f,float.Lerp(Samples[Whole*Channels+Channels-1],Samples[Next*Channels+Channels-1],Part)/32768f,Channels==1,Left,Right);
        }
        this.Heard=true;
    }
    /// <summary>作り続ける音の、いちばん新しい部分を足す。左右は交互。最後の標本が今の音。</summary>
    public void Add(ReadOnlySpan<float>Latest,int Channels,int Rate,in AudioTrackLevels Levels){
        var Count=Latest.Length/Channels;
        if(Count==0||!Audible(in Levels,out var Left,out var Right)){ return; }
        var Step=Levels.Pitch*Rate/SampleRate;
        for(var Index=0;Index<Frames;Index++){
            var At=Count-1-(Frames-1-Index)*Step;
            if(At<0f){ continue; }
            var Whole=(int)At;
            var (Next,Part)=(Math.Min(Whole+1,Count-1),At-Whole);
            this.Mix(Index,float.Lerp(Latest[Whole*Channels],Latest[Next*Channels],Part),float.Lerp(Latest[Whole*Channels+Channels-1],Latest[Next*Channels+Channels-1],Part),Channels==1,Left,Right);
        }
        this.Heard=true;
    }
    /// <summary>左（0）か右（1）の音の、<paramref name="Hertz"/> の高さの強さ（dB）。いちばん大きい 1 つの高さの音で約 -13.6。</summary>
    /// <param name="Width">平均する高さの幅（Hz）。0 なら、その高さだけを読む。</param>
    public float Decibels(int Channel,float Hertz,float Width=0f){
        if(!this.Heard||!float.IsFinite(Hertz)||Hertz is <0f or >SampleRate/2f){ return Silence; }
        if(!this.Measured){
            for(var Side=0;Side<this.Mixed.Length;Side++){ this.Measure(this.Mixed[Side],this.Power[Side]); }
            this.Measured=true;
        }
        const float BinHertz=(float)SampleRate/Bins;
        var Values=this.Power[Math.Clamp(Channel,0,this.Power.Length-1)];
        var Middle=Hertz/BinHertz;
        var Spread=Width/BinHertz;
        float Sum=0f,Weight=0f;
        // 幅が目盛りより細ければ、前後の 2 つの間を取る。
        if(!(Spread>0.5f)){
            var Below=Math.Min((int)Middle,Values.Length-2);
            (Sum,Weight)=(float.Lerp(Values[Below],Values[Below+1],Middle-Below),1f);
        }else{
            for(var Bin=Math.Max((int)MathF.Ceiling(Middle-Spread*4f),0);Bin<=Math.Min((int)(Middle+Spread*4f),Values.Length-1);Bin++){
                var Share=MathF.Exp(-0.5f*(Bin-Middle)*(Bin-Middle)/(Spread*Spread));
                Sum+=Values[Bin]*Share;
                Weight+=Share;
            }
        }
        if(!(Sum>0f)){ return Silence; }
        return MathF.Max(10f*MathF.Log10(Sum/Weight),Silence);
    }
    private static bool Audible(in AudioTrackLevels Levels,out float Left,out float Right){
        // 片側だけの音は、装置と同じ分け方で左右に振る。
        var Angle=(Math.Clamp(Levels.Pan,-1f,1f)+1f)*(MathF.PI/4f);
        (Left,Right)=(Levels.Gain*MathF.Cos(Angle),Levels.Gain*MathF.Sin(Angle));
        return float.IsFinite(Levels.Gain)&&Levels.Gain>0f;
    }
    private void Mix(int Index,float First,float Last,bool Mono,float Left,float Right){
        if(!Mono){ Left=Right=MathF.Sqrt(Left*Left+Right*Right); }
        this.Mixed[0][Index]+=First*Left;
        this.Mixed[1][Index]+=Last*Right;
    }
    private void Measure(float[]Samples,float[]Power){
        Array.Clear(Power);
        const int Parts=2;
        for(var Part=0;Part<Parts;Part++){
            Array.Clear(this.Work);
            for(var Index=0;Index<WindowFrames;Index++){ this.Work[Index].X=Samples[Part*(Frames-WindowFrames)+Index]*Window[Index]; }
            Transform(this.Work);
            for(var Bin=0;Bin<Power.Length;Bin++){ Power[Bin]+=this.Work[Bin].LengthSquared()/((float)WindowFrames*WindowFrames*Parts); }
        }
    }
    /// <summary>高速フーリエ変換（その場で書き換える）。</summary>
    private static void Transform(Vector2[]Values){
        for(int Index=1,Mirror=0;Index<Bins;Index++){
            var Bit=Bins>>1;
            for(;(Mirror&Bit)!=0;Bit>>=1){ Mirror^=Bit; }
            Mirror^=Bit;
            if(Index<Mirror){ (Values[Index],Values[Mirror])=(Values[Mirror],Values[Index]); }
        }
        for(var Half=1;Half<Bins;Half*=2){
            var Stride=Bins/(Half*2);
            for(var Start=0;Start<Bins;Start+=Half*2){
                for(var Index=0;Index<Half;Index++){
                    var Turn=Turns[Index*Stride];
                    var (Near,Far)=(Values[Start+Index],Values[Start+Index+Half]);
                    Far=new(Far.X*Turn.X-Far.Y*Turn.Y,Far.X*Turn.Y+Far.Y*Turn.X);
                    (Values[Start+Index],Values[Start+Index+Half])=(Near+Far,Near-Far);
                }
            }
        }
    }
}
