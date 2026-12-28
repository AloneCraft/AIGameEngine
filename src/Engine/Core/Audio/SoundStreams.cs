namespace CSharpGameEngine.Audio;

/// <summary>
/// 鳴っている間、続きを作り続ける音。長さが決まっていない音、途中で値を変える音に使う。
/// 決まった波形を鳴らすだけなら <see cref="PcmClip"/> を使う。
/// </summary>
public interface ISoundStream {
    int SampleRate { get; }
    /// <summary>1（モノラル）か 2（ステレオ）。</summary>
    int Channels { get; }
    /// <summary>次の 1 区切り（<see cref="SoundStreamPlayer.BlockFrames"/> 標本、左右は交互）を書く。これが最後の区切りなら false。</summary>
    bool Render(Span<float>Block);
}

/// <summary>作り続ける音を受け取る装置。</summary>
public interface IAudioStreamOutput {
    /// <summary>受け取り口を開く。装置が無ければ false。</summary>
    bool TryOpen(int SampleRate,int Channels,in AudioTrackLevels Levels,out int Track);
    /// <summary>まだ鳴り終えていない区切りの数。口が無効になっていれば負。</summary>
    int Queued(int Track);
    /// <summary>区切りを 1 つ渡す。渡せなければ false。</summary>
    bool Write(int Track,ReadOnlySpan<float>Block);
    bool TryUpdate(int Track,in AudioTrackLevels Levels);
    void Stop(int Track);
}

/// <summary>作り続ける音 1 つを、装置が途切れない量だけ先に作って渡す。装置が無いときは、時間の分だけ進める。</summary>
public sealed class SoundStreamPlayer {
    public const int BlockFrames=480;
    /// <summary>先に渡しておく区切りの数。48000 Hz なら 80 ミリ秒。</summary>
    public const int BlocksAhead=8;
    private readonly float[]Block;
    private int Track;
    private AudioTrackLevels Levels;
    private float Owed;
    private bool Ended;
    /// <summary>作った音の新しい部分。聞こえるのは、装置で待っている分だけ前の音。</summary>
    private float[]?Recent;
    private int Waiting;
    public SoundStreamPlayer(ISoundStream Stream){
        ArgumentNullException.ThrowIfNull(Stream);
        if(Stream.Channels is <1 or >2){ throw new ArgumentException("A sound stream must have 1 or 2 channels.",nameof(Stream)); }
        if(Stream.SampleRate is <8000 or >192000){ throw new ArgumentException("The sample rate of a sound stream must be 8000 to 192000.",nameof(Stream)); }
        this.Stream=Stream;
        this.Block=new float[BlockFrames*Stream.Channels];
    }
    public ISoundStream Stream { get;}
    /// <summary>これまでに作った区切りの数。試験と診断が読む。</summary>
    public int BlocksRendered { get;private set;}
    /// <summary>1 フレーム分進める。鳴り終えたら false。</summary>
    public bool Drive(IAudioStreamOutput?Output,in AudioTrackLevels Levels,float DeltaSeconds){
        var Queued=this.Connect(Output,in Levels);
        if(Queued>=0){
            for(;Queued<BlocksAhead&&!this.Ended;Queued++){
                this.Render();
                if(!Output!.Write(this.Track,this.Block)){ break; }
            }
            this.Waiting=Queued;
            return !this.Ended||Queued>0;
        }
        this.Waiting=0;
        if(float.IsFinite(DeltaSeconds)&&DeltaSeconds>0f){ this.Owed+=MathF.Min(DeltaSeconds,1f)*AudioPlayhead.ClampPitch(Levels.Pitch)*this.Stream.SampleRate; }
        while(this.Owed>=BlockFrames&&!this.Ended){
            this.Owed-=BlockFrames;
            this.Render();
        }
        return !this.Ended;
    }
    /// <summary>今聞こえている音までの新しい部分を、<paramref name="Meter"/> に足す。初めて呼んだ時より後に作った音だけが入る。</summary>
    public void Measure(SoundMeter Meter,in AudioTrackLevels Levels){
        ArgumentNullException.ThrowIfNull(Meter);
        var Length=(BlocksAhead+1)*this.Block.Length;
        // 高く鳴らす音は、同じ時間に多くの標本を使う。
        this.Recent??=new float[Length+(int)(SoundMeter.Frames*AudioPlayhead.MaximumPitch)*this.Stream.Channels*(this.Stream.SampleRate/SoundMeter.SampleRate+1)];
        Meter.Add(this.Recent.AsSpan(0,this.Recent.Length-Math.Min(this.Waiting,BlocksAhead)*this.Block.Length),this.Stream.Channels,this.Stream.SampleRate,in Levels);
    }
    public void Stop(IAudioStreamOutput?Output){
        if(this.Track!=0){ Output?.Stop(this.Track); }
        this.Track=0;
    }
    /// <summary>装置の口をつなぎ、待っている区切りの数を返す。装置が無ければ負。</summary>
    private int Connect(IAudioStreamOutput?Output,in AudioTrackLevels Levels){
        if(Output is null){ return -1; }
        if(this.Track!=0){
            var Queued=Output.Queued(this.Track);
            if(Queued>=0&&(this.Levels==Levels||Output.TryUpdate(this.Track,in Levels))){
                this.Levels=Levels;
                return Queued;
            }
            this.Stop(Output);
        }
        if(!Output.TryOpen(this.Stream.SampleRate,this.Stream.Channels,in Levels,out this.Track)){
            this.Track=0;
            return -1;
        }
        this.Levels=Levels;
        return 0;
    }
    private void Render(){
        Array.Clear(this.Block);
        this.Ended=!this.Stream.Render(this.Block);
        this.BlocksRendered++;
        foreach(ref var Sample in this.Block.AsSpan()){
            if(!float.IsFinite(Sample)){ Sample=0f; }
        }
        if(this.Recent is{ }Kept){
            Kept.AsSpan(this.Block.Length).CopyTo(Kept);
            this.Block.CopyTo(Kept,Kept.Length-this.Block.Length);
        }
    }
}
