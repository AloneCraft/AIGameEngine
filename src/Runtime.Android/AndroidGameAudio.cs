using System.Diagnostics;
using Android.Media;
using CSharpGameEngine.Audio;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;

namespace CSharpGameEngine.Runtime.Android;

internal sealed class AndroidGameAudio:IAudioOutput {
    private readonly AudioMixer MixerStorage=new(AudioMixFormat.Default);
    private readonly List<(AudioTrack Track,long Until)> Voices=[];
    private const int VoiceLimit=16;

    public AudioMixer Mixer=>this.MixerStorage;
    public IAudioStreamOutput?StreamOutput=>null;
    public int OneShotsStarted { get;private set; }
    public int TracksStarted=>0;
    public bool SupportsTracks=>false;

    public bool PlayOneShot(PcmClip Clip,float Gain,float Pan)=>this.Play(Clip,Gain,Pan);
    public void ReapOneShots()=>this.Reap();
    public void BeginTracks(){}
    public void EndTracks(){}
    public float SubmitTrack(Entity Entity,PcmClip Clip,bool Loop,float Elapsed,float DeltaSeconds,in AudioTrackLevels Levels,out bool Finished)=>
        AudioPlayhead.Advance(Elapsed,DeltaSeconds,Levels.Pitch,Clip.DurationSeconds,Loop,out Finished);
    public float SubmitEchoTrack(Entity Entity,PcmClip Clip,bool Loop,float Elapsed,float DeltaSeconds,in AudioTrackLevels Levels,out bool Finished)=>
        AudioPlayhead.Advance(Elapsed,DeltaSeconds,Levels.Pitch,Clip.DurationSeconds,Loop,out Finished);

    internal bool Play(PcmClip Clip,float Gain,float Pan){
        this.Reap();
        if(this.Voices.Count>=VoiceLimit||Clip.FrameCount==0){return false;}
        var Left=Gain*(Pan>0?1-Pan:1);
        var Right=Gain*(Pan<0?1+Pan:1);
        var Samples=new short[checked(Clip.FrameCount*2)];
        var Source=Clip.Samples;
        for(var Frame=0;Frame<Clip.FrameCount;Frame++){
            var Index=Frame*Clip.Channels;
            Samples[Frame*2]=Scale(Source[Index],Left);
            Samples[Frame*2+1]=Scale(Source[Index+Clip.Channels-1],Right);
        }
        AudioTrack? Track=null;
        try{
            using var FormatBuilder=new AudioFormat.Builder();
            FormatBuilder.SetEncoding(Encoding.Pcm16bit);
            FormatBuilder.SetSampleRate(Clip.SampleRate);
            FormatBuilder.SetChannelMask(ChannelOut.Stereo);
            using var Format=FormatBuilder.Build()??throw new Java.Lang.IllegalStateException("Android PCM format is unavailable.");
            using var Builder=new AudioTrack.Builder();
            Builder.SetAudioFormat(Format);
            Builder.SetTransferMode(AudioTrackMode.Static);
            Builder.SetBufferSizeInBytes(checked(Samples.Length*sizeof(short)));
            Track=Builder.Build()??throw new Java.Lang.IllegalStateException("Android audio track is unavailable.");
            if(Track.Write(Samples,0,Samples.Length)!=Samples.Length){
                Console.Error.WriteLine("CGE-AUDIO-DEVICE-ERROR: incomplete Android PCM write");
                return false;
            }
            Track.Play();
            var Duration=(long)Clip.FrameCount*Stopwatch.Frequency/Clip.SampleRate;
            this.Voices.Add((Track,Stopwatch.GetTimestamp()+Duration+Stopwatch.Frequency/5));
            Track=null;
            this.OneShotsStarted++;
            return true;
        }catch(Java.Lang.IllegalArgumentException Error){
            Console.Error.WriteLine($"CGE-AUDIO-DEVICE-ERROR: {Error.Message}");
            return false;
        }catch(Java.Lang.IllegalStateException Error){
            Console.Error.WriteLine($"CGE-AUDIO-DEVICE-ERROR: {Error.Message}");
            return false;
        }finally{Release(Track);}
    }

    private static short Scale(short Sample,float Gain)=>(short)Math.Clamp(Sample*Gain,short.MinValue,short.MaxValue);
    internal void Reap(){
        var Now=Stopwatch.GetTimestamp();
        for(var Index=this.Voices.Count-1;Index>=0;Index--){
            if(this.Voices[Index].Until>Now){continue;}
            Release(this.Voices[Index].Track);
            this.Voices.RemoveAt(Index);
        }
    }
    public void Dispose(){
        foreach(var Voice in this.Voices){Release(Voice.Track);}
        this.Voices.Clear();
    }
    private static void Release(AudioTrack? Track){
        if(Track==null){return;}
        try{Track.Release();}
        finally{Track.Dispose();}
    }
}
