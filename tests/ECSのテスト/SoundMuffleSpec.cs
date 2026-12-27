using CSharpGameEngine.Audio;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>壁ごしの音をこもらせる計算。</summary>
public sealed class SoundMuffleSpec {
    private const int Rate=48000;
    private static PcmClip Sine(float Hertz,int Channels=1){
        var Samples=new short[Rate/2*Channels];
        for(var Frame=0;Frame<Rate/2;Frame++){
            var Value=(short)(12000*MathF.Sin(2*MathF.PI*Hertz*Frame/Rate));
            for(var Channel=0;Channel<Channels;Channel++){ Samples[Frame*Channels+Channel]=Value; }
        }
        return new(Samples,Rate,Channels);
    }
    /// <summary>始めの 0.1 秒を除いた大きさ。</summary>
    private static double Level(PcmClip Clip,int Channel=0){
        var Sum=0.0;
        var Count=0;
        for(var Frame=Rate/10;Frame<Clip.FrameCount;Frame++){
            double Value=Clip.Samples[Frame*Clip.Channels+Channel];
            Sum+=Value*Value;
            Count++;
        }
        return Math.Sqrt(Sum/Count);
    }

    [Fact,Trait("Category","Unit")]public void Render(){
        {
            //切れ目より低い音は残り、高い音は大きく下がる
            var Low=Sine(100);
            var High=Sine(8000);
            Assert.True(Level(SoundMuffle.Render(Low,900,false))>Level(Low)*0.9);
            Assert.True(Level(SoundMuffle.Render(High,900,false))<Level(High)*0.05);
        }
        {
            //長さ、点の並び、左右は変えない
            var Source=Sine(440,2);
            var Result=SoundMuffle.Render(Source,900,false);
            Assert.Equal(Source.FrameCount,Result.FrameCount);
            Assert.Equal(Source.SampleRate,Result.SampleRate);
            Assert.Equal(2,Result.Channels);
            Assert.Equal(Level(Result,0),Level(Result,1),3);
        }
        {
            //繰り返す音は、継ぎ目で飛ばない
            var Result=SoundMuffle.Render(Sine(100),900,true);
            Assert.True(Math.Abs(Result.Samples[0]-Result.Samples[Result.FrameCount-1])<600);
        }
        {
            //切れ目が正でない値は、こもらせない
            var Source=Sine(8000);
            Assert.Equal(Level(Source),Level(SoundMuffle.Render(Source,float.NaN,false)),3);
        }
    }
}
