using System.Numerics;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccCameraCut(long StartTick,long EndTick,string CameraName,float FovDegrees);

public sealed record DccLiveCameraSample(long Tick,Vector3 Position,Vector3 RotationEulerDegrees,float FovDegrees);

public sealed record DccLiveCaptureTake(
    string TakeId,
    long StartTick,
    IReadOnlyList<DccPoseFrame> PoseFrames,
    IReadOnlyList<DccLiveCameraSample> CameraSamples,
    float[] AudioPcm,
    int SampleRate){
    private static readonly JsonSerializerOptions JsonOptions=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        WriteIndented=true
    };

    public string ToJson()=>JsonSerializer.Serialize(this,JsonOptions);
}

public static class DccLiveCaptureRecorder{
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
