using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public enum DccVideoRenderMode {
    RealtimeGame,
    PathTracingHighQuality
}

public sealed record DccCameraCut(long StartTick,long EndTick,string CameraName,float FovDegrees);

public sealed record DccSubtitleEntry(long StartTick,long EndTick,Dictionary<string,string> TextByLanguage);

public sealed record DccExternalClipOverlay(long StartTick,long EndTick,string AssetId,float FadeSeconds);

public sealed record DccLiveCameraSample(long Tick,Vector3 Position,Vector3 RotationEulerDegrees,float FovDegrees);

public sealed record DccReplayInputEvent(long Tick,string ActionName,string Value);

public sealed class DccLiveVideoProject {
    public required string ProjectId { get; init; }
    public required DccSequenceAsset Sequence { get; init; }
    public List<DccCameraCut> CameraCuts { get; set; }=[];
    public List<DccReplayInputEvent> ReplayInputs { get; set; }=[];
    public List<DccSubtitleEntry> Subtitles { get; set; }=[];
    public List<DccExternalClipOverlay> ExternalOverlays { get; set; }=[];
    public float Exposure { get; set; }=1.0f;
    public DccAudioPatch? BackgroundAudioPatch { get; set; }
}

public sealed record DccLiveCaptureTake(
    string TakeId,
    long StartTick,
    IReadOnlyList<DccPoseFrame> PoseFrames,
    IReadOnlyList<DccLiveCameraSample> CameraSamples,
    float[] AudioPcm,
    int SampleRate) {
    private static readonly JsonSerializerOptions JsonOptions=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        WriteIndented=true
    };

    public string ToJson()=>JsonSerializer.Serialize(this,JsonOptions);
}

public sealed record DccExportedVideoFrame(
    int FrameIndex,
    long Tick,
    string ActiveCamera,
    string ActiveSubtitle,
    DccVideoRenderMode RenderMode,
    string ReplayStateSummary,
    byte[] Rgba8Pixels);

public sealed record DccExportedVideoPackage(
    int Fps,
    int Width,
    int Height,
    DccVideoRenderMode RenderMode,
    IReadOnlyList<DccExportedVideoFrame> Frames,
    float[] MixedAudioPcm,
    int AudioSampleRate,
    double AudioVideoSyncDriftFrames,
    string DeterministicHash);

public static class DccLiveCaptureRecorder {
    public static DccLiveCaptureTake RecordSynchronized(
        string RawCameraDeviceOrPath,
        long StartTick,
        IReadOnlyList<DccVideoPoseSample> PoseSamples,
        IReadOnlyList<DccLiveCameraSample> HandheldCameraSamples,
        ReadOnlySpan<float> VoicePcm,
        int SampleRate,
        float GroundHeight){
        ArgumentNullException.ThrowIfNull(PoseSamples);
        ArgumentNullException.ThrowIfNull(HandheldCameraSamples);
        var Extracted=DccPerformanceCapture.ExtractFromVideo("live-session",PoseSamples,GroundHeight,Fps:30);
        var SyncedPoses=new List<DccPoseFrame>(Extracted.PoseFrames.Count);
        foreach(var Frame in Extracted.PoseFrames){
            SyncedPoses.Add(Frame with{Tick=StartTick+Frame.Tick});
        }
        var SyncedCameras=new List<DccLiveCameraSample>(HandheldCameraSamples.Count);
        foreach(var Sample in HandheldCameraSamples){
            SyncedCameras.Add(Sample with{Tick=StartTick+Sample.Tick});
        }
        var TakeId=DccElementId.FromName("LiveTake",$"start:{StartTick}:poses:{SyncedPoses.Count}:cams:{SyncedCameras.Count}").ToString();
        return new DccLiveCaptureTake(TakeId,StartTick,SyncedPoses,SyncedCameras,VoicePcm.ToArray(),SampleRate);
    }
}

public static class DccVideoExporter {
    public static DccExportedVideoPackage ExportDeterministic(
        DccLiveVideoProject Project,
        int Fps,
        int Width,
        int Height,
        string Language,
        DccVideoRenderMode Mode){
        ArgumentNullException.ThrowIfNull(Project);
        if(Fps<=0||Width<=0||Height<=0){
            throw new ArgumentOutOfRangeException(nameof(Fps));
        }
        var TotalSeconds=Math.Max(1.0/Fps,Project.Sequence.LengthTicks/60.0);
        var FrameCount=Math.Max(1,(int)Math.Round(TotalSeconds*Fps));
        var Frames=new List<DccExportedVideoFrame>(FrameCount);
        for(var FrameIndex=0;FrameIndex<FrameCount;FrameIndex++){
            var Tick=(long)Math.Round(FrameIndex*60.0/Fps);
            var SeqSample=DccUnifiedSequencer.EvaluateAtTick(Project.Sequence,Tick);
            var CameraName=ResolveCamera(Project.CameraCuts,Tick);
            var Subtitle=ResolveSubtitle(Project.Subtitles,Tick,Language);
            var ReplaySummary=ResolveReplaySummary(Project.ReplayInputs,Tick);
            var Pixels=RenderDeterministicFrame(Width,Height,Tick,CameraName,Subtitle,ReplaySummary,Project.Exposure,Mode,SeqSample);
            Frames.Add(new DccExportedVideoFrame(FrameIndex,Tick,CameraName,Subtitle,Mode,ReplaySummary,Pixels));
        }
        var SampleRate=DccAudioSynthEngine.DefaultSampleRate;
        float[] Audio;
        if(Project.BackgroundAudioPatch is not null){
            Audio=DccAudioSynthEngine.Render(Project.BackgroundAudioPatch,(float)TotalSeconds,SampleRate);
        }else{
            Audio=new float[(int)Math.Round(TotalSeconds*SampleRate)];
        }
        var VideoSeconds=(double)FrameCount/Fps;
        var AudioSeconds=(double)Audio.Length/SampleRate;
        var DriftFrames=Math.Abs((AudioSeconds-VideoSeconds)*Fps);
        var Hash=ComputePackageHash(Frames,Audio,Mode);
        return new DccExportedVideoPackage(Fps,Width,Height,Mode,Frames,Audio,SampleRate,DriftFrames,Hash);
    }

    private static string ResolveCamera(IReadOnlyList<DccCameraCut> Cuts,long Tick){
        foreach(var Cut in Cuts){
            if(Tick>=Cut.StartTick&&Tick<Cut.EndTick){
                return Cut.CameraName;
            }
        }
        if(Cuts.Count>0){
            return Cuts[^1].CameraName;
        }
        return "DefaultCamera";
    }

    private static string ResolveSubtitle(IReadOnlyList<DccSubtitleEntry> Subtitles,long Tick,string Language){
        foreach(var Entry in Subtitles){
            if(Tick>=Entry.StartTick&&Tick<=Entry.EndTick){
                if(Entry.TextByLanguage.TryGetValue(Language,out var Localized)){
                    return Localized;
                }
            }
        }
        return "";
    }

    private static string ResolveReplaySummary(IReadOnlyList<DccReplayInputEvent> Events,long Tick){
        var Parts=new List<string>();
        foreach(var Evt in Events){
            if(Evt.Tick<=Tick){
                Parts.Add($"{Evt.ActionName}={Evt.Value}");
            }
        }
        return string.Join(";",Parts);
    }

    private static byte[] RenderDeterministicFrame(
        int Width,
        int Height,
        long Tick,
        string CameraName,
        string Subtitle,
        string ReplaySummary,
        float Exposure,
        DccVideoRenderMode Mode,
        DccSequenceSample SeqSample){
        var Pixels=new byte[Width*Height*4];
        var Signature=$"{Tick}|{CameraName}|{Subtitle}|{ReplaySummary}|{(int)Mode}|{Exposure:0.###}";
        var Digest=SHA256.HashData(Encoding.UTF8.GetBytes(Signature));
        var ModeBoost=0;
        if(Mode==DccVideoRenderMode.PathTracingHighQuality){
            ModeBoost=32;
        }
        var RBase=(byte)Math.Clamp(Digest[0]+ModeBoost,0,255);
        var GBase=(byte)Math.Clamp(Digest[1]+ModeBoost,0,255);
        var BBase=(byte)Math.Clamp(Digest[2]+ModeBoost,0,255);
        for(var Pixel=0;Pixel<Width*Height;Pixel++){
            var Offset=Pixel*4;
            Pixels[Offset]=RBase;
            Pixels[Offset+1]=GBase;
            Pixels[Offset+2]=BBase;
            Pixels[Offset+3]=255;
        }
        return Pixels;
    }

    private static string ComputePackageHash(IReadOnlyList<DccExportedVideoFrame> Frames,float[] Audio,DccVideoRenderMode Mode){
        using var Stream=new MemoryStream();
        using(var Writer=new BinaryWriter(Stream,Encoding.UTF8,leaveOpen:true)){
            Writer.Write((int)Mode);
            Writer.Write(Frames.Count);
            foreach(var Frame in Frames){
                Writer.Write(Frame.FrameIndex);
                Writer.Write(Frame.Tick);
                Writer.Write(Frame.ActiveCamera);
                Writer.Write(Frame.ActiveSubtitle);
                Writer.Write(Frame.ReplayStateSummary);
                Writer.Write(Frame.Rgba8Pixels.Length);
                Writer.Write(Frame.Rgba8Pixels);
            }
            Writer.Write(Audio.Length);
            for(var Index=0;Index<Audio.Length;Index+=Math.Max(1,Audio.Length/64)){
                Writer.Write(BitConverter.SingleToInt32Bits(Audio[Index]));
            }
        }
        return Convert.ToHexStringLower(SHA256.HashData(Stream.ToArray()));
    }
}
