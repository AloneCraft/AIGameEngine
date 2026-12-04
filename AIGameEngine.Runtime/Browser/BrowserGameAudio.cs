using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using AIGameEngine.Engine.Core.Audio;

namespace AIGameEngine.Runtime.Browser;

internal sealed partial class BrowserGameAudio {
    private readonly Dictionary<PcmClip,int> Buffers=[];

    internal bool Play(PcmClip Clip,float Gain,float Pan){
        if(!OperatingSystem.IsBrowser()||Clip.FrameCount==0){return false;}
        if(this.Buffers.TryGetValue(Clip,out var Cached)){return PlayBuffer(Cached,null,Clip.SampleRate,Clip.Channels,Gain,Pan);}
        var Id=this.Buffers.Count;
        if(!PlayBuffer(Id,MemoryMarshal.AsBytes(Clip.Samples).ToArray(),Clip.SampleRate,Clip.Channels,Gain,Pan)){return false;}
        this.Buffers.Add(Clip,Id);
        return true;
    }

    [JSImport("globalThis.aigeGamePlaySound")]
    private static partial bool PlayBuffer(int Id,byte[]? Pcm,int Rate,int Channels,float Gain,float Pan);
}
