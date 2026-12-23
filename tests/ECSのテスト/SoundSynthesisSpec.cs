using CSharpGameEngine.Audio;

public sealed class SoundSynthesis{
    [Fact,Trait("Category","Unit")]public void TryNote(){
        {
            //A4 は 440 Hz、1 オクターブ上は 2 倍
            Assert.True(CSharpGameEngine.Audio.SoundSynthesis.TryNote("A4",out var A4));
            Assert.Equal(440f,A4,.001f);
            Assert.True(CSharpGameEngine.Audio.SoundSynthesis.TryNote("A5",out var A5));
            Assert.Equal(880f,A5,.001f);
        }
        {
            //読めない名前
            Assert.False(CSharpGameEngine.Audio.SoundSynthesis.TryNote("H4",out _));
            Assert.False(CSharpGameEngine.Audio.SoundSynthesis.TryNote("C",out _));
        }
    }
    [Fact,Trait("Category","Unit")]public void Render(){
        var Settings=new SynthSettings(SynthWave.Sine,"A4 - C5",.1f,0f,1f,.01f,.02f,.5f,.05f,20000f,0f,false);
        var Rate=CSharpGameEngine.Audio.SoundSynthesis.SampleRate;
        var First=CSharpGameEngine.Audio.SoundSynthesis.Render(Settings);
        {
            //同じ値からは同じ音ができる
            var Second=CSharpGameEngine.Audio.SoundSynthesis.Render(Settings);
            Assert.Equal(First.Samples.ToArray(),Second.Samples.ToArray());
        }
        {
            //長さは音符の数だけ。繰り返さない音には消える分が付く
            Assert.Equal((int)(Rate*.3f)+(int)(Rate*.05f),First.FrameCount,2f);
            var Looped=CSharpGameEngine.Audio.SoundSynthesis.Render(Settings with { Loop=true });
            Assert.Equal((int)(Rate*.3f),Looped.FrameCount,2f);
        }
        {
            //残響は元の音より後ろまで続く
            var Wet=SoundReverb.Render(First,1f,.5f,false);
            Assert.Equal(First.FrameCount+First.SampleRate,Wet.FrameCount);
            Assert.Contains(Wet.Samples.ToArray().Skip(First.FrameCount*Wet.Channels),static Sample=>Sample!=0);
        }
    }
}
