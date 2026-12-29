using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using CSharpGameEngine.Audio;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;

namespace CSharpGameEngine.Runtime.Browser;

[SupportedOSPlatform("browser")]
internal sealed partial class BrowserGameAudio:IAudioOutput {
    private readonly AudioMixer MixerStorage=new(AudioMixFormat.Default);
    private readonly Dictionary<PcmClip,int> Buffers=[];
    private bool Disposed;

    public AudioMixer Mixer=>this.MixerStorage;
    public IAudioStreamOutput?StreamOutput=>null;
    public int OneShotsStarted { get;private set; }
    public int TracksStarted=>0;
    public bool SupportsTracks=>false;

    public bool PlayOneShot(PcmClip Clip,float Gain,float Pan){
        if(this.Disposed||!OperatingSystem.IsBrowser()||Clip.FrameCount==0){ return false; }
        if(this.Buffers.TryGetValue(Clip,out var Cached)){
            if(!PlayBuffer(Cached,null,Clip.SampleRate,Clip.Channels,Gain,Pan)){ return false; }
            this.OneShotsStarted++;
            return true;
        }
        var Id=this.Buffers.Count;
        if(!PlayBuffer(Id,MemoryMarshal.AsBytes(Clip.Samples).ToArray(),Clip.SampleRate,Clip.Channels,Gain,Pan)){ return false; }
        this.Buffers.Add(Clip,Id);
        this.OneShotsStarted++;
        return true;
    }

    public void ReapOneShots(){}
    public void BeginTracks(){}
    public void EndTracks(){}

    public float SubmitTrack(Entity Entity,PcmClip Clip,bool Loop,float Elapsed,float DeltaSeconds,in AudioTrackLevels Levels,out bool Finished)=>
        AudioPlayhead.Advance(Elapsed,DeltaSeconds,Levels.Pitch,Clip.DurationSeconds,Loop,out Finished);

    public float SubmitEchoTrack(Entity Entity,PcmClip Clip,bool Loop,float Elapsed,float DeltaSeconds,in AudioTrackLevels Levels,out bool Finished)=>
        AudioPlayhead.Advance(Elapsed,DeltaSeconds,Levels.Pitch,Clip.DurationSeconds,Loop,out Finished);

    public void Dispose(){
        if(this.Disposed){ return; }
        this.Disposed=true;
        this.Buffers.Clear();
    }

    [JSImport("globalThis.aigeGamePlaySound")]
    private static partial bool PlayBuffer(int Id,byte[]? Pcm,int Rate,int Channels,float Gain,float Pan);
}
