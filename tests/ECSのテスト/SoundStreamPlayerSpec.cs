using CSharpGameEngine.Audio;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>作り続ける音が、途切れず、終わりまで、装置が無くても同じ速さで進むこと。</summary>
public sealed class SoundStreamPlayerSpec{
    private static readonly AudioTrackLevels Levels=new(1f,0f,1f);
    /// <summary>決まった数の区切りで終わる音。書いた値は、区切りの番号。</summary>
    private sealed class Counting(int Blocks):ISoundStream{
        internal int Made;
        public int SampleRate=>48000;
        public int Channels=>1;
        public bool Render(Span<float> Block){
            Block.Fill(++this.Made);
            return this.Made<Blocks;
        }
    }
    private sealed class Device:IAudioStreamOutput{
        internal readonly List<float> Written=[];
        internal int Opened,Stopped,Waiting,Updated;
        internal bool Refuses,Lost;
        public bool TryOpen(int SampleRate,int Channels,in AudioTrackLevels Levels,out int Track){
            Track=0;
            if(this.Refuses){ return false; }
            Track=++this.Opened;
            this.Waiting=0;
            this.Lost=false;
            return true;
        }
        public int Queued(int Track){
            if(this.Lost){ return -1; }
            return this.Waiting;
        }
        public bool Write(int Track,ReadOnlySpan<float> Block){
            this.Written.Add(Block[0]);
            this.Waiting++;
            return true;
        }
        public bool TryUpdate(int Track,in AudioTrackLevels Levels){
            this.Updated++;
            return true;
        }
        public void Stop(int Track)=>this.Stopped++;
    }
    [Fact,Trait("Category","Unit")]public void Drive(){
        {
            //装置があるときは、先に渡しておく数だけ作り、減った分だけ足す。
            var (Output,Stream)=(new Device(),new Counting(1000));
            var Player=new SoundStreamPlayer(Stream);
            Assert.True(Player.Drive(Output,in Levels,0.016f));
            Assert.Equal(SoundStreamPlayer.BlocksAhead,Stream.Made);
            Assert.True(Player.Drive(Output,in Levels,0.016f));
            Assert.Equal(SoundStreamPlayer.BlocksAhead,Stream.Made);
            Output.Waiting-=3;
            Assert.True(Player.Drive(Output,in Levels,0.016f));
            Assert.Equal(SoundStreamPlayer.BlocksAhead+3,Stream.Made);
            Assert.Equal(Enumerable.Range(1,SoundStreamPlayer.BlocksAhead+3).Select(static Item=>(float)Item),Output.Written);
            Assert.Equal(1,Output.Opened);
        }
        {
            //最後の区切りを渡しても、鳴り終えるまでは続く。
            var Output=new Device();
            var Player=new SoundStreamPlayer(new Counting(2));
            Assert.True(Player.Drive(Output,in Levels,0.016f));
            Assert.Equal(2,Output.Written.Count);
            Output.Waiting=0;
            Assert.False(Player.Drive(Output,in Levels,0.016f));
            Assert.Equal(2,Output.Written.Count);
        }
        {
            //音量などが変わったときだけ、装置へ伝える。
            var Output=new Device();
            var Player=new SoundStreamPlayer(new Counting(1000));
            Player.Drive(Output,in Levels,0.016f);
            Player.Drive(Output,in Levels,0.016f);
            Assert.Equal(0,Output.Updated);
            var Quiet=new AudioTrackLevels(0.5f,0f,1f);
            Player.Drive(Output,in Quiet,0.016f);
            Player.Drive(Output,in Quiet,0.016f);
            Assert.Equal(1,Output.Updated);
        }
        {
            //装置の口が無効になったら、続きから開き直す。
            var (Output,Stream)=(new Device(),new Counting(1000));
            var Player=new SoundStreamPlayer(Stream);
            Player.Drive(Output,in Levels,0.016f);
            Output.Lost=true;
            Assert.True(Player.Drive(Output,in Levels,0.016f));
            Assert.Equal(2,Output.Opened);
            Assert.Equal(SoundStreamPlayer.BlocksAhead*2,Stream.Made);
        }
        {
            //装置が無いときは、過ぎた時間の分だけ進めて、同じ所で終わる。
            foreach(var Output in new Device?[]{ null,new(){ Refuses=true } }){
                var Stream=new Counting(100);
                var Player=new SoundStreamPlayer(Stream);
                Assert.True(Player.Drive(Output,in Levels,0.5f));
                Assert.Equal(50,Stream.Made);
                Assert.True(Player.Drive(Output,in Levels,0f));
                Assert.Equal(50,Stream.Made);
                Assert.False(Player.Drive(Output,in Levels,0.75f));
                Assert.Equal(100,Stream.Made);
            }
        }
        {
            //数でない値は、無音に直す。
            var Output=new Device();
            new SoundStreamPlayer(new Broken()).Drive(Output,in Levels,0.016f);
            Assert.All(Output.Written,static Item=>Assert.Equal(0f,Item));
        }
    }
    private sealed class Broken:ISoundStream{
        public int SampleRate=>48000;
        public int Channels=>2;
        public bool Render(Span<float> Block){
            Block.Fill(float.NaN);
            return true;
        }
    }
    [Fact,Trait("Category","Unit")]public void Stop(){
        {
            //開いた口を 1 度だけ閉じる。
            var Output=new Device();
            var Player=new SoundStreamPlayer(new Counting(1000));
            Player.Stop(Output);
            Assert.Equal(0,Output.Stopped);
            Player.Drive(Output,in Levels,0.016f);
            Player.Stop(Output);
            Player.Stop(Output);
            Assert.Equal(1,Output.Stopped);
        }
    }
}
