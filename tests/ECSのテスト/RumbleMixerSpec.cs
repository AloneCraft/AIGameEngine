using CSharpGameEngine.Input;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>重なる振動をまとめる計算。</summary>
public sealed class RumbleMixerSpec {
    [Fact,Trait("Category","Unit")]public void Play(){
        {
            //何も無ければ止まっている
            Assert.Equal(default,new RumbleMixer().Advance(0.1f));
        }
        {
            //重なる間は強い方を使い、時間が来たものから消える
            var Mixer=new RumbleMixer();
            Mixer.Play(0.8f,0.1f,0.2f);
            Mixer.Play(0.3f,0.6f,0.5f);
            Assert.Equal(new RumbleLevels(0.8f,0.6f),Mixer.Advance(0.1f));
            Assert.Equal(new RumbleLevels(0.8f,0.6f),Mixer.Advance(0.1f));
            Assert.Equal(new RumbleLevels(0.3f,0.6f),Mixer.Advance(0.1f));
            Assert.Equal(new RumbleLevels(0.3f,0.6f),Mixer.Advance(0.2f));
            Assert.Equal(default,Mixer.Advance(0.1f));
            Assert.Equal(0,Mixer.Count);
        }
        {
            //1 回の更新より短い振動も、1 回は伝わる
            var Mixer=new RumbleMixer();
            Mixer.Play(1,1,0.001f);
            Assert.Equal(new RumbleLevels(1,1),Mixer.Advance(0.1f));
            Assert.Equal(default,Mixer.Advance(0.1f));
        }
        {
            //範囲の外の強さは丸め、数でない値と長さの無い要求は捨てる
            var Mixer=new RumbleMixer();
            Mixer.Play(5,-1,1);
            Mixer.Play(float.NaN,1,1);
            Mixer.Play(1,1,0);
            Mixer.Play(1,1,float.PositiveInfinity);
            Assert.Equal(1,Mixer.Count);
            Assert.Equal(new RumbleLevels(1,0),Mixer.Advance(0.1f));
        }
        {
            //同時の数には上限がある
            var Mixer=new RumbleMixer();
            for(var Index=0;Index<100;Index++){ Mixer.Play(0.5f,0.5f,1); }
            Assert.Equal(RumbleMixer.Maximum,Mixer.Count);
        }
    }
    [Fact,Trait("Category","Unit")]public void Stop(){
        var Mixer=new RumbleMixer();
        Mixer.Play(1,1,10);
        Mixer.Stop();
        Assert.Equal(default,Mixer.Advance(0.1f));
    }
}
