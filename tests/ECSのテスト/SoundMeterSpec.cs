using CSharpGameEngine.Audio;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>鳴っている音の、高さごとの強さ。</summary>
public sealed class SoundMeterSpec{
    private static readonly AudioTrackLevels Levels=new(1f,0f,1f);
    /// <summary>1 つの高さの音。</summary>
    private static PcmClip Tone(float Hertz,int Rate=48000,int Channels=1)=>new([..Enumerable.Range(0,Rate*Channels).Select(Index=>(short)(16384f*MathF.Sin(2f*MathF.PI*Hertz*(Index/Channels)/Rate)))],Rate,Channels);
    private sealed class Sine:ISoundStream{
        private int At;
        public int SampleRate=>48000;
        public int Channels=>1;
        public bool Render(Span<float> Block){
            foreach(ref var Value in Block){ Value=0.5f*MathF.Sin(2f*MathF.PI*1000f*this.At++/48000f); }
            return true;
        }
    }
    [Fact,Trait("Category","Unit")]public void Clear(){
        {
            //消した後は、何も聞こえない
            var Meter=new SoundMeter();
            Meter.Add(Tone(1000f),0.5f,false,Levels);
            Assert.True(Meter.Decibels(0,1000f)>-60f);
            Meter.Clear();
            Assert.Equal(SoundMeter.Silence,Meter.Decibels(0,1000f));
        }
    }
    [Fact,Trait("Category","Unit")]public void Add(){
        {
            //標本の細かさが違っても、同じ音は同じ強さになる。左右のある音は、両側へそのまま出る分だけ大きい
            foreach(var (Rate,Channels,Expected) in new[]{ (48000,1,-22.6f),(44100,1,-22.6f),(22050,2,-19.6f) }){
                var Meter=new SoundMeter();
                Meter.Add(Tone(1000f,Rate,Channels),0.5f,false,Levels);
                Assert.Equal(Expected,Meter.Decibels(0,1000f),0.4f);
            }
        }
        {
            //終わった所と始まる前には、音が無い。繰り返す音は、始めの所でも前の回の終わりが聞こえる
            var Clip=Tone(1000f);
            var Meter=new SoundMeter();
            Meter.Add(Clip,0f,false,Levels);
            Meter.Add(Clip,2f,false,Levels);
            Assert.Equal(SoundMeter.Silence,Meter.Decibels(0,1000f));
            Meter.Clear();
            Meter.Add(Clip,0f,true,Levels);
            Assert.InRange(Meter.Decibels(0,1000f),-23f,-22.2f);
        }
        {
            //作り続ける音。測り始めてから作った分が聞こえる
            var (Meter,Player)=(new SoundMeter(),new SoundStreamPlayer(new Sine()));
            Player.Measure(Meter,in Levels);
            Assert.Equal(SoundMeter.Silence,Meter.Decibels(0,1000f));
            for(var Frame=0;Frame<6;Frame++){ Player.Drive(null,in Levels,1f/60f); }
            Meter.Clear();
            Player.Measure(Meter,in Levels);
            // 片側だけの音は、真ん中で左右に分かれる分だけ小さい。
            Assert.InRange(Meter.Decibels(0,1000f),-23f,-22.2f);
        }
    }
    [Fact,Trait("Category","Unit")]public void Decibels(){
        {
            //鳴らした高さがいちばん強い。離れた高さは、ずっと弱い
            var Meter=new SoundMeter();
            Meter.Add(Tone(1000f),0.5f,false,Levels);
            Assert.InRange(Meter.Decibels(0,1000f),-23f,-22.2f);
            Assert.True(Meter.Decibels(0,2000f)<Meter.Decibels(0,1000f)-50f);
            Assert.True(Meter.Decibels(0,200f)<Meter.Decibels(0,1000f)-50f);
        }
        {
            //音量を半分にすると 6 dB 下がる。高く鳴らすと、強い所もその分だけ上がる
            var (Loud,Small,High)=(new SoundMeter(),new SoundMeter(),new SoundMeter());
            Loud.Add(Tone(1000f),0.5f,false,Levels);
            Small.Add(Tone(1000f),0.5f,false,Levels with{ Gain=0.5f });
            High.Add(Tone(1000f),0.5f,false,Levels with{ Pitch=2f });
            Assert.Equal(6.02f,Loud.Decibels(0,1000f)-Small.Decibels(0,1000f),0.1f);
            Assert.InRange(High.Decibels(0,2000f),-23f,-22.2f);
        }
        {
            //左へ寄せた音は、右から聞こえない
            var Meter=new SoundMeter();
            Meter.Add(Tone(1000f),0.5f,false,Levels with{ Pan=-1f });
            Assert.True(Meter.Decibels(0,1000f)>-20f);
            Assert.True(Meter.Decibels(1,1000f)<-100f);
        }
        {
            //広い幅で平均すると、1 つの高さの音は弱くなる
            var Meter=new SoundMeter();
            Meter.Add(Tone(1000f),0.5f,false,Levels);
            Assert.True(Meter.Decibels(0,1000f,500f)<Meter.Decibels(0,1000f)-6f);
        }
        {
            //聞こえない高さ、数でない値
            var Meter=new SoundMeter();
            Meter.Add(Tone(1000f),0.5f,false,Levels);
            foreach(var Hertz in new[]{ -1f,30000f,float.NaN }){ Assert.Equal(SoundMeter.Silence,Meter.Decibels(0,Hertz)); }
        }
    }
}
