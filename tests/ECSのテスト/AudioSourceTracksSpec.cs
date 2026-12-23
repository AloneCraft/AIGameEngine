using CSharpGameEngine.Audio;
namespace CSharpGameEngine.Entities.Tests;

/// <summary>置いて鳴らす音が、続き・繰り返し・停止・装置の作り直しで正しく鳴ること。</summary>
public sealed class AudioSourceTracksSpec {
    private sealed class Device:IAudioTrackOutput {
        public readonly Dictionary<int,(bool Loop,int From,AudioTrackLevels Levels)>Playing=[];
        private int Next;
        public bool TryStart(PcmClip Clip,bool Loop,int FromFrame,in AudioTrackLevels Levels,out int Track){
            Track=++this.Next;
            this.Playing.Add(Track,(Loop,FromFrame,Levels));
            return true;
        }
        public bool TryUpdate(int Track,in AudioTrackLevels Levels){
            if(!this.Playing.TryGetValue(Track,out var Now)){ return false; }
            this.Playing[Track]=Now with { Levels=Levels };
            return true;
        }
        public void Stop(int Track)=>this.Playing.Remove(Track);
    }
    private static readonly PcmClip Clip=new(new short[20000],10000,1);
    private static readonly AudioTrackLevels Near=new(1f,0f,1f);

    [Fact,Trait("Category","Unit")]public void Advance(){
        {
            //繰り返す音は、終わりを越えた分だけ先頭から続く
            Assert.Equal(.5f,AudioPlayhead.Advance(1.5f,1f,1f,2f,true,out var Finished),4);
            Assert.False(Finished);
        }
        {
            //繰り返さない音は、終わりで止まる。速さは高さの倍率に従う
            Assert.Equal(1f,AudioPlayhead.Advance(0f,.5f,2f,2f,false,out var Early),4);
            Assert.False(Early);
            Assert.Equal(0f,AudioPlayhead.Advance(1.5f,.5f,1f,2f,false,out var Finished));
            Assert.True(Finished);
        }
        {
            //長さのない音や壊れた値で、止まらなくならない
            AudioPlayhead.Advance(0f,.1f,1f,0f,true,out var Finished);
            Assert.True(Finished);
            Assert.Equal(.1f,AudioPlayhead.Advance(float.NaN,.1f,float.NaN,2f,true,out _),4);
        }
    }

    [Fact,Trait("Category","Unit")]public void Submit(){
        {
            //鳴っている間は鳴らし直さず、大きさだけが変わる
            var Device=new Device();
            var Tracks=new AudioSourceTracks<int>(Device);
            var Elapsed=0f;
            for(var Frame=0;Frame<30;Frame++){
                Tracks.Begin();
                Elapsed=Tracks.Submit(7,Clip,true,Elapsed,.1f,new(1f-Frame*.01f,.5f,1f),out _);
                Tracks.End();
            }
            Assert.Equal(1,Tracks.Started);
            Assert.Equal(.71f,Assert.Single(Device.Playing).Value.Levels.Gain,4);
        }
        {
            //保存から再開した音源は、続きの位置から鳴る
            var Device=new Device();
            var Tracks=new AudioSourceTracks<int>(Device);
            Tracks.Begin();
            Tracks.Submit(1,Clip,true,1.25f,.1f,Near,out _);
            Assert.Equal(12500,Assert.Single(Device.Playing).Value.From);
            //始めからやり直すと、鳴らし直す
            Tracks.Begin();
            Tracks.Submit(1,Clip,true,0f,.1f,Near,out _);
            Tracks.End();
            Assert.Equal(0,Assert.Single(Device.Playing).Value.From);
        }
        {
            //装置を作り直した後は、今の位置から鳴らし直す
            var Device=new Device();
            var Tracks=new AudioSourceTracks<int>(Device);
            Tracks.Begin();
            Tracks.Submit(1,Clip,true,0f,.1f,Near,out _);
            Device.Playing.Clear();
            Tracks.Begin();
            Tracks.Submit(1,Clip,true,.1f,.1f,new(.5f,0f,1f),out _);
            Tracks.End();
            Assert.Equal(1000,Assert.Single(Device.Playing).Value.From);
        }
        {
            //上限を超えた音源は待ち、空いたら鳴る
            var Device=new Device();
            var Tracks=new AudioSourceTracks<int>(Device);
            Tracks.Begin();
            for(var Source=0;Source<=AudioSourceTracks<int>.MaximumTracks;Source++){ Tracks.Submit(Source,Clip,true,0f,.1f,Near,out _); }
            Tracks.End();
            Assert.Equal(AudioSourceTracks<int>.MaximumTracks,Tracks.Count);
        }
    }

    [Fact,Trait("Category","Unit")]public void End(){
        //消えた音源の音だけが止まる
        var Device=new Device();
        var Tracks=new AudioSourceTracks<int>(Device);
        Tracks.Begin();
        Tracks.Submit(1,Clip,true,0f,.1f,Near,out _);
        Tracks.Submit(2,Clip,true,0f,.1f,Near,out _);
        Tracks.End();
        Tracks.Begin();
        Tracks.Submit(2,Clip,true,.1f,.1f,Near,out _);
        Tracks.End();
        Assert.Equal(1,Tracks.Count);
        Assert.Single(Device.Playing);
    }
}
