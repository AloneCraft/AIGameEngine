namespace CSharpGameEngine.Audio;

/// <summary>置いて鳴らす音を出す装置。鳴らした音は番号で呼び分ける。</summary>
public interface IAudioTrackOutput {
    /// <summary>途中の <paramref name="FromFrame"/> から鳴らし始める。鳴らせなければ false。</summary>
    bool TryStart(PcmClip Clip,bool Loop,int FromFrame,in AudioTrackLevels Levels,out int Track);
    /// <summary>音量・左右・高さを変える。装置を作り直して番号が無効になっていれば false。</summary>
    bool TryUpdate(int Track,in AudioTrackLevels Levels);
    void Stop(int Track);
}

/// <summary>音量（距離の減衰を掛けた後）、左右（-1 が左、1 が右）、高さと速さの倍率。</summary>
public readonly record struct AudioTrackLevels(float Gain,float Pan,float Pitch);

/// <summary>音の中の再生位置（秒）を進める。位置の正本は ECS の音源が持つ。</summary>
public static class AudioPlayhead {
    public const float MinimumPitch=1f/16f;
    public const float MaximumPitch=4f;
    public static float ClampPitch(float Pitch)=>float.IsFinite(Pitch)?Math.Clamp(Pitch,MinimumPitch,MaximumPitch):1f;
    /// <summary>1 フレーム分進めた位置。繰り返さない音が終わりまで来たら <paramref name="Finished"/> が true になる。</summary>
    public static float Advance(float Elapsed,float DeltaSeconds,float Pitch,float Duration,bool Loop,out bool Finished){
        Finished=false;
        if(!float.IsFinite(Elapsed)||Elapsed<0f){ Elapsed=0f; }
        if(!float.IsFinite(Duration)||Duration<=0f){
            Finished=true;
            return 0f;
        }
        if(float.IsFinite(DeltaSeconds)&&DeltaSeconds>0f){ Elapsed+=DeltaSeconds*ClampPitch(Pitch); }
        if(Elapsed<Duration){ return Elapsed; }
        if(Loop){ return Elapsed%Duration; }
        Finished=true;
        return 0f;
    }
}

/// <summary>
/// 音源と、装置で鳴っている音の対応。毎フレーム <see cref="Begin"/>、鳴らす音源ごとに <see cref="Submit"/>、<see cref="End"/> の順に呼ぶ。
/// そのフレームに届かなかった音源（消えた、止めた）の音は End で止まる。
/// </summary>
public sealed class AudioSourceTracks<TKey>(IAudioTrackOutput Output) where TKey:notnull {
    /// <summary>同時に鳴らす置き音の上限。超えた分は空くまで待ち、空いたときに今の位置から鳴る。</summary>
    public const int MaximumTracks=64;
    private readonly Dictionary<TKey,Playing>Tracks=[];
    private readonly List<TKey>Ended=[];
    private uint Frame;
    public int Count=>this.Tracks.Count;
    /// <summary>これまでに鳴らし始めた数。試験と診断が読む。</summary>
    public int Started { get;private set;}
    public void Begin()=>this.Frame++;
    /// <summary>音源を <paramref name="Elapsed"/> の位置から鳴らし、<paramref name="DeltaSeconds"/> だけ進めた位置を返す。前回返した位置と違うとき（巻き戻し、保存からの再開）は、その位置から鳴らし直す。</summary>
    public float Submit(TKey Source,PcmClip Clip,bool Loop,float Elapsed,float DeltaSeconds,in AudioTrackLevels Levels,out bool Finished){
        var Next=AudioPlayhead.Advance(Elapsed,DeltaSeconds,Levels.Pitch,Clip.DurationSeconds,Loop,out Finished);
        this.Play(Source,Clip,Loop,Elapsed,Next,Levels);
        return Next;
    }
    private void Play(TKey Source,PcmClip Clip,bool Loop,float Elapsed,float Next,in AudioTrackLevels Levels){
        if(this.Tracks.TryGetValue(Source,out var Playing)){
            var Same=ReferenceEquals(Playing.Clip,Clip)&&Playing.Loop==Loop&&Playing.Next==Elapsed;
            if(Same&&(Playing.Levels==Levels||Output.TryUpdate(Playing.Track,Levels))){
                this.Tracks[Source]=Playing with { Levels=Levels,Next=Next,Frame=this.Frame };
                return;
            }
            Output.Stop(Playing.Track);
            this.Tracks.Remove(Source);
        }
        if(this.Tracks.Count>=MaximumTracks){ return; }
        var From=Math.Clamp((int)(Elapsed*Clip.SampleRate),0,Math.Max(0,Clip.FrameCount-1));
        if(!Output.TryStart(Clip,Loop,From,Levels,out var Track)){ return; }
        this.Started++;
        this.Tracks[Source]=new(Track,Clip,Loop,Levels,Next,this.Frame);
    }
    public void End(){
        foreach(var (Source,Playing) in this.Tracks){
            if(Playing.Frame!=this.Frame){ this.Ended.Add(Source); }
        }
        foreach(var Source in this.Ended){
            Output.Stop(this.Tracks[Source].Track);
            this.Tracks.Remove(Source);
        }
        this.Ended.Clear();
    }
    private readonly record struct Playing(int Track,PcmClip Clip,bool Loop,AudioTrackLevels Levels,float Next,uint Frame);
}
