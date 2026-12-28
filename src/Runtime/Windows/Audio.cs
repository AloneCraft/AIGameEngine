using CSharpGameEngine.Audio;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// ゲームコードから効果音を鳴らす入口(ADR-0077)。System の引数に <c>Audio Audio</c> と書くと、生成されたループが
/// <c>EngineHost.Sound</c> を渡す。鳴らす要求は貯めておき、そのフレームの最後(<c>Present</c>の直前)にまとめて処理する。
/// その時点ではリスナー(<c>AudioListener</c>)の姿勢が確定しているので、System の実行順を気にしなくてよい。
/// </summary>
public sealed partial class Audio {
    /// <summary>1フレームに受け付ける要求の上限。これを超える分は捨てる(音の洪水でデバイスを詰まらせない)。</summary>
    public const int MaxRequestsPerFrame=32;
    private readonly EngineHost Host;
    private readonly Dictionary<string,PcmClip?>Clips=new(StringComparer.Ordinal);
    private readonly List<Request>Pending=[];
    internal Audio(EngineHost Host){
        this.Host=Host;
    }
    /// <summary>この frame に捨てた要求の数(上限超過)。</summary>
    public int DroppedRequests { get;private set;}
    /// <summary>鳴らし終えた(または捨てた)要求の数。</summary>
    public int FlushedRequests { get;private set;}
    /// <summary>
    /// <paramref name="Source"/>(Entity)の位置から鳴らす。リスナーとの距離で音量が下がり、左右に振られる。
    /// <paramref name="Sound"/>は型付きの参照(<c>Assets.Sounds.Jump</c>。<c>Assets/Sounds/Jump.wav</c>)。モデルや画像は渡せない。
    /// </summary>
    public void Play(SoundAsset Sound,Entity Source,float Volume=1f)=>this.Add(new Request(Sound.Path,Source,false,Volume));
    /// <summary>位置を持たない音(自分の耳元の音、UIの音)を鳴らす。</summary>
    public void PlayLocal(SoundAsset Sound,float Volume=1f)=>this.Add(new Request(Sound.Path,default,true,Volume));
    private void Add(Request Value){
        if(this.Pending.Count>=MaxRequestsPerFrame){
            this.DroppedRequests++;
            return;
        }
        this.Pending.Add(Value);
    }
    /// <summary>このフレームに鳴らしている、長さの決まった音。</summary>
    private readonly record struct Sounding(PcmClip Clip,float Elapsed,bool Loop,AudioTrackLevels Levels);
    private readonly List<Sounding>Heard=[];
    /// <summary>1 度だけ鳴らす音の、今の位置。</summary>
    private readonly List<Sounding>Shots=[];
    private readonly SoundMeter Meter=new();
    private bool MeterReady;
    /// <summary>
    /// 今鳴っている音の、左（0）か右（1）の、<paramref name="Hertz"/> の高さの強さ（dB。聞こえなければ <see cref="SoundMeter.Silence"/>）。
    /// 音に合わせて動く見た目に使う。1 つ前のフレームで鳴らした音を測る。
    /// </summary>
    /// <param name="Width">平均する高さの幅（Hz）。</param>
    public float Decibels(int Channel,float Hertz,float Width=0f){
        if(!this.MeterReady){
            this.MeterReady=true;
            this.Meter.Clear();
            foreach(var One in this.Heard){ this.Meter.Add(One.Clip,One.Elapsed,One.Loop,One.Levels); }
            foreach(var One in this.Shots){ this.Meter.Add(One.Clip,One.Elapsed,false,One.Levels); }
            foreach(var One in this.Echoes.Values){ this.Meter.Add(One.Clip,One.Elapsed,One.Loop,new(One.Gain,0f,One.Pitch)); }
            foreach(var One in this.Streams.Values){ One.Player.Measure(this.Meter,One.Levels); }
        }
        return this.Meter.Decibels(Channel,Hertz,Width);
    }
    private void Shoot(PcmClip Clip,float Gain,float Pan){
        this.Host.PlayOneShot(Clip,Gain,Pan);
        this.Shots.Add(new(Clip,0f,false,new(Gain,Pan,1f)));
    }
    /// <summary>始めから鳴らした音源の数。装置が無くても数える。</summary>
    internal int SourcesPlayed { get;private set;}
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
    internal int TracksStarted=>0;
#else
    private AudioSourceTracks<Entity>?Tracks;
    /// <summary>装置で鳴り始めた音源の数。</summary>
    internal int TracksStarted=>this.Tracks?.Started??0;
#endif
    /// <summary>音源 1 つの再生位置を進め、今の大きさと左右で鳴らす。耳から届かない音源は、位置だけを進める。</summary>
    internal void Drive(Entity Entity,ref AudioSource Source,in AudioSpatialMix Mix,float DeltaSeconds){
        if(!Source.Playing){
            Source.Elapsed=0f;
            return;
        }
        if(this.DriveProgram(Entity,ref Source,in Mix,DeltaSeconds)){ return; }
        var Clip=this.Load(Source.Sound);
        if(Clip is null||Clip.FrameCount==0){
            Source.Playing=false;
            return;
        }
        var Gain=float.IsFinite(Source.Volume)?Math.Clamp(Source.Volume,0f,4f)*Mix.Attenuation:0f;
        var Heard=this.Occluded(Entity,Clip,Source.Loop,ref Gain);
        this.LastGain=Gain;
        this.LastMuffled=!ReferenceEquals(Heard,Clip);
        var Levels=new AudioTrackLevels(Gain,Mix.Pan,AudioPlayhead.ClampPitch(Source.Pitch));
        this.Feed(Entity,Clip,in Source,Gain,Levels.Pitch,Source.Elapsed==0f);
        if(Source.Elapsed==0f){
            this.SourcesPlayed++;
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
            if(Gain>0f){ this.Host.PlayOneShot(Heard,Gain,Mix.Pan); }
#endif
        }
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        this.Tracks??=new(this.Host.EnsureAudioDevice());
        Source.Elapsed=this.Tracks.Submit(Entity,Heard,Source.Loop,Source.Elapsed,DeltaSeconds,Levels,out var Finished);
#else
        Source.Elapsed=AudioPlayhead.Advance(Source.Elapsed,DeltaSeconds,Levels.Pitch,Clip.DurationSeconds,Source.Loop,out var Finished);
#endif
        if(Finished){ Source.Playing=false; }else if(Gain>0f){ this.Heard.Add(new(Heard,Source.Elapsed,Source.Loop,Levels)); }
    }
    /// <summary>直近に鳴らした置き音の音量と、こもらせたか。試験と診断が読む。</summary>
    internal float LastGain{get;private set;}
    internal bool LastMuffled{get;private set;}
    private readonly Dictionary<(PcmClip Clip,float Cutoff,bool Loop),PcmClip>MuffledClips=[];
    /// <summary>音源に <see cref="AudioOcclusion"/> があれば、音量を下げ、遮られている間はこもった音に替える。</summary>
    private PcmClip Occluded(Entity Source,PcmClip Clip,bool Loop,ref float Gain){
        if(!this.Host.World.TryGetComponent(Source,out AudioOcclusion Occlusion)){ return Clip; }
        Gain*=Occlusion.Gain;
        if(!Occlusion.Muffled||!(Occlusion.CutoffHertz>0f)){ return Clip; }
        // 細かな値の違いでは作り直さない。
        var Key=(Clip,MathF.Ceiling(Occlusion.CutoffHertz/50f)*50f,Loop);
        if(!this.MuffledClips.TryGetValue(Key,out var Muffled)){
            if(this.MuffledClips.Count>=64){ this.MuffledClips.Clear(); }
            this.MuffledClips.Add(Key,Muffled=SoundMuffle.Render(Clip,Key.Item2,Loop));
        }
        return Muffled;
    }
    private readonly Dictionary<SynthSettings,string>SynthNames=[];
    /// <summary>作った音を名前で鳴らせるようにする。同じ作り方の音は、1 度だけ作る。</summary>
    internal string Synthesize(in SynthSettings Settings){
        if(this.SynthNames.TryGetValue(Settings,out var Name)){ return Name; }
        // つまみを動かし続けても、覚えておく音が増え続けないようにする。
        if(this.SynthNames.Count>=MaximumSynths){
            foreach(var Old in this.SynthNames.Values){ this.Clips.Remove(Old); }
            this.SynthNames.Clear();
            this.WetClips.Clear();
            this.MuffledClips.Clear();
        }
        Name="synth:"+this.SynthsMade++;
        this.SynthNames.Add(Settings,Name);
        this.Clips[Name]=SoundSynthesis.Render(in Settings);
        return Name;
    }
    private const int MaximumSynths=64;
    private int SynthsMade;
    /// <summary>このフレームの耳の所の響き。</summary>
    internal ReverbSetting?Reverb { get;private set; }
    internal void Offer(ReverbSetting Setting){
        if(this.Reverb is not{ } Now||Setting.Amount>Now.Amount){ this.Reverb=Setting; }
    }
    private readonly Dictionary<(PcmClip Clip,float Seconds,float Damping,bool Loop),PcmClip>WetClips=[];
    /// <summary>元の音とは別に鳴らす、残響だけの音。元の音が終わっても、消えるまで続く。</summary>
    private sealed class Echo {
        internal required PcmClip Clip;
        internal bool Loop;
        internal float Elapsed;
        internal float Gain;
        internal float Pitch;
        internal bool Fed;
    }
    private readonly Dictionary<Entity,Echo>Echoes=[];
    private readonly List<Entity>EchoesDone=[];
    private PcmClip WetOf(PcmClip Clip,in ReverbSetting Setting,bool Loop){
        // 部屋の値の細かな違いでは作り直さない。
        var Key=(Clip,MathF.Round(Setting.Seconds*4f)/4f,MathF.Round(Setting.Damping*4f)/4f,Loop);
        if(!this.WetClips.TryGetValue(Key,out var Wet)){
            if(this.WetClips.Count>=64){ this.WetClips.Clear(); }
            this.WetClips.Add(Key,Wet=SoundReverb.Render(Clip,MathF.Max(Key.Item2,0.25f),Key.Item3,Loop));
        }
        return Wet;
    }
    /// <summary>音源の残響を始めるか、続ける。離れた音ほど、元の音より響きの割合が大きくなる。</summary>
    private void Feed(Entity Entity,PcmClip Clip,in AudioSource Source,float Gain,float Pitch,bool Started){
        if(this.Reverb is not{ } Setting||!(Gain>0f)){ return; }
        var Known=this.Echoes.TryGetValue(Entity,out var Echo);
        var Wet=this.WetOf(Clip,in Setting,Source.Loop);
        if(!Known||Started||Echo!.Loop!=Source.Loop||Source.Loop&&!ReferenceEquals(Echo.Clip,Wet)){ this.Echoes[Entity]=Echo=new(){ Clip=Wet,Loop=Source.Loop,Elapsed=Source.Elapsed }; }
        Echo!.Gain=Gain*Setting.Amount;
        Echo.Pitch=Pitch;
        Echo.Fed=true;
    }
    private void DriveEchoes(float DeltaSeconds){
        foreach(var (Entity,Echo) in this.Echoes){
            // 繰り返す音の響きは、元の音が止まったら小さくして終える。
            if(Echo.Loop&&!Echo.Fed){ Echo.Gain*=MathF.Exp(-6f*DeltaSeconds); }
            var Levels=new AudioTrackLevels(Echo.Gain,0f,Echo.Pitch);
            var Finished=false;
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
            this.EchoTracks??=new(this.Host.EnsureAudioDevice());
            Echo.Elapsed=this.EchoTracks.Submit(Entity,Echo.Clip,Echo.Loop,Echo.Elapsed,DeltaSeconds,Levels,out Finished);
#else
            Echo.Elapsed=AudioPlayhead.Advance(Echo.Elapsed,DeltaSeconds,Levels.Pitch,Echo.Clip.DurationSeconds,Echo.Loop,out Finished);
#endif
            if(Finished||Echo.Loop&&!Echo.Fed&&Echo.Gain<0.001f){ this.EchoesDone.Add(Entity); }
            Echo.Fed=false;
        }
        foreach(var Entity in this.EchoesDone){ this.Echoes.Remove(Entity); }
        this.EchoesDone.Clear();
    }
    /// <summary>鳴っている残響の数。</summary>
    internal int EchoCount=>this.Echoes.Count;
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
    private AudioSourceTracks<Entity>?EchoTracks;
#endif
    /// <summary>このフレームに鳴らす音源を集め始める。</summary>
    internal void BeginSources(){
        this.Reverb=null;
        this.Heard.Clear();
        this.MeterReady=false;
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        this.Tracks?.Begin();
        this.EchoTracks?.Begin();
#endif
    }
    /// <summary>貯めた要求をデバイスへ渡す。フレームの最後に1回呼ぶ。</summary>
    internal void Flush(float DeltaSeconds){
        this.DriveEchoes(DeltaSeconds);
        for(var Index=this.Shots.Count-1;Index>=0;Index--){
            var Elapsed=this.Shots[Index].Elapsed+DeltaSeconds;
            if(Elapsed<this.Shots[Index].Clip.DurationSeconds){ this.Shots[Index]=this.Shots[Index] with{ Elapsed=Elapsed }; }else{ this.Shots.RemoveAt(Index); }
        }
        this.EndPrograms();
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        this.Tracks?.End();
        this.EchoTracks?.End();
#endif
        if(this.Pending.Count==0){ return; }
        foreach(var Value in this.Pending){
            this.FlushedRequests++;
            var Clip=this.Load(Value.Sound);
            if(Clip is null||!float.IsFinite(Value.Volume)||Value.Volume<=0f){ continue; }
            var Gain=Math.Min(Value.Volume,4f);
            var Pan=0f;
            var Heard=Clip;
            if(!Value.Local&&this.Host.TrySpatialize(Value.Source,out var Mix)){
                Gain*=Mix.Attenuation;
                Pan=Mix.Pan;
                Heard=this.Occluded(Value.Source,Clip,false,ref Gain);
            }
            this.Shoot(Heard,Gain,Pan);
            if(this.Reverb is{ } Setting){ this.Shoot(this.WetOf(Clip,in Setting,false),Gain*Setting.Amount,0f); }
        }
        this.Pending.Clear();
    }
    private PcmClip?Load(string Sound){
        if(string.IsNullOrWhiteSpace(Sound)){ return null; }
        if(this.Clips.TryGetValue(Sound,out var Cached)){ return Cached; }
        PcmClip?Clip=null;
        try {
            if(!WavReader.TryRead(GameFiles.Read(Sound)??throw new FileNotFoundException("The sound was not found.",Sound),out Clip,out var Error)){
                Console.Error.WriteLine($"CGE-AUDIO-CLIP-REJECTED path={Sound} reason={Error}");
            }
        }
        catch(IOException Exception){
            Console.Error.WriteLine($"CGE-AUDIO-CLIP-MISSING path={Sound} reason={Exception.Message}");
        }
        catch(UnauthorizedAccessException Exception){
            Console.Error.WriteLine($"CGE-AUDIO-CLIP-MISSING path={Sound} reason={Exception.Message}");
        }
        this.Clips[Sound]=Clip;
        return Clip;
    }
    private readonly record struct Request(string Sound,Entity Source,bool Local,float Volume);
}
