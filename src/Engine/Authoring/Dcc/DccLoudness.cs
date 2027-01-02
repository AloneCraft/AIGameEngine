using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <param name="Lufs">耳の感じ方に合わせた音の大きさ。無音なら null。</param>
/// <param name="Peak">いちばん大きい波の高さ。1 で、記録できる上限。</param>
public sealed record DccLoudnessResult(double? Lufs,float Peak);

/// <summary>放送で使う測り方（ITU-R BS.1770）で、音の大きさを測る。</summary>
public static class DccLoudness{
    private const double Silence=-70.0;

    public static DccLoudnessResult Measure(IReadOnlyList<float[]> Channels,int SampleRate){
        ArgumentNullException.ThrowIfNull(Channels);
        if(SampleRate<=0){throw new ArgumentOutOfRangeException(nameof(SampleRate),T("音の細かさが正しくありません。","The audio sample rate is invalid.","La frecuencia de muestreo no es válida.","声音的采样率不正确。","소리의 샘플링 레이트가 올바르지 않습니다."));}
        var Length=Channels.Count==0?0:Channels[0].Length;
        if(Length==0){return new(null,0f);}
        var Peak=Channels.Max(static Samples=>Samples.Max(MathF.Abs));
        // 0.4 秒ずつ、0.1 秒おきに測る。短い効果音は、全体を 1 回で測る
        var Block=Math.Min(Length,(int)(SampleRate*0.4));
        var Step=Math.Max(1,SampleRate/10);
        var Powers=new double[(Length-Block)/Step+1];
        foreach(var Samples in Channels){
            var Sums=new double[Length+1];
            var Filtered=Weight(Samples,SampleRate);
            for(var Index=0;Index<Length;Index++){Sums[Index+1]=Sums[Index]+Filtered[Index]*Filtered[Index];}
            for(var Index=0;Index<Powers.Length;Index++){Powers[Index]+=(Sums[Index*Step+Block]-Sums[Index*Step])/Block;}
        }
        var Heard=Powers.Where(static Power=>ToLufs(Power)>Silence).ToArray();
        if(Heard.Length==0){return new(null,Peak);}
        var Gate=ToLufs(Heard.Average())-10.0;
        return new(ToLufs(Heard.Where(Power=>ToLufs(Power)>Gate).Average()),Peak);
    }

    private static double ToLufs(double Power)=>-0.691+10.0*Math.Log10(Math.Max(Power,1e-20));

    /// <summary>高い音を少し強め、低い音を弱めて、耳の感じ方に合わせる。</summary>
    private static double[] Weight(float[] Samples,int SampleRate){
        var Result=new double[Samples.Length];
        for(var Index=0;Index<Samples.Length;Index++){Result[Index]=Samples[Index];}
        var K=Math.Tan(Math.PI*Math.Min(1681.974450955533/SampleRate,0.49));
        const double ShelfQ=0.7071752369554196;
        var High=Math.Pow(10.0,3.999843853973347/20.0);
        var Middle=Math.Pow(High,0.4996667741545416);
        var Scale=1.0+K/ShelfQ+K*K;
        Filter(Result,(High+Middle*K/ShelfQ+K*K)/Scale,2.0*(K*K-High)/Scale,(High-Middle*K/ShelfQ+K*K)/Scale,2.0*(K*K-1.0)/Scale,(1.0-K/ShelfQ+K*K)/Scale);
        K=Math.Tan(Math.PI*38.13547087602444/SampleRate);
        const double CutQ=0.5003270373238773;
        Scale=1.0+K/CutQ+K*K;
        Filter(Result,1.0,-2.0,1.0,2.0*(K*K-1.0)/Scale,(1.0-K/CutQ+K*K)/Scale);
        return Result;
    }

    private static void Filter(double[] Samples,double B0,double B1,double B2,double A1,double A2){
        var (X1,X2,Y1,Y2)=(0.0,0.0,0.0,0.0);
        for(var Index=0;Index<Samples.Length;Index++){
            var X=Samples[Index];
            var Y=B0*X+B1*X1+B2*X2-A1*Y1-A2*Y2;
            (X2,X1,Y2,Y1)=(X1,X,Y1,Y);
            Samples[Index]=Y;
        }
    }
}
