using System.Numerics;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccVideoPoseSample(
    int FrameIndex,
    Vector3 HipPosition,
    Vector3 LeftFoot,
    Vector3 RightFoot,
    bool LeftPlanted,
    bool RightPlanted,
    float MouthOpen,
    float Smile,
    float BrowRaise);

public sealed record DccFacialFrame(long Tick,float MouthOpen,float Smile,float BrowRaise,float GestureEnergy,float CameraFovDegrees);

public sealed class DccCapturedPerformance {
    private static readonly JsonSerializerOptions JsonOptions=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        WriteIndented=true
    };

    public required string PerformanceId { get; init; }
    public required int Fps { get; init; }
    public required List<DccPoseFrame> PoseFrames { get; init; }
    public required List<DccFacialFrame> FacialFrames { get; init; }

    public string ToJson()=>JsonSerializer.Serialize(this,JsonOptions);
}

public static class DccPerformanceCapture {
    private const float SilenceRmsThreshold=0.02f;

    public static DccCapturedPerformance ExtractFromVideo(string RawVideoPath,IReadOnlyList<DccVideoPoseSample> Samples,float GroundHeight,int Fps=30){
        ArgumentNullException.ThrowIfNull(Samples);
        if(Fps<=0){
            throw new ArgumentOutOfRangeException(nameof(Fps));
        }
        var TicksPerFrame=Math.Max(1L,60L/Fps);
        var RawPoses=new List<DccPoseFrame>(Samples.Count);
        var Facials=new List<DccFacialFrame>(Samples.Count);
        foreach(var Sample in Samples){
            var Tick=Sample.FrameIndex*TicksPerFrame;
            RawPoses.Add(new DccPoseFrame(
                Tick,
                Sample.HipPosition,
                Sample.LeftFoot,
                Sample.RightFoot,
                Sample.LeftPlanted,
                Sample.RightPlanted,
                0f));
            Facials.Add(new DccFacialFrame(
                Tick,
                Math.Clamp(Sample.MouthOpen,0f,1f),
                Math.Clamp(Sample.Smile,0f,1f),
                Math.Clamp(Sample.BrowRaise,0f,1f),
                0.2f,
                50f));
        }
        var Grounded=DccMotionEngine.ApplyFootGrounding(RawPoses,GroundHeight);
        //RawVideoPathはハッシュ導出にのみ使い、元パス文字列は一切保存しない（ZIP除外・プライバシー保護）
        var PerfId=DccElementId.FromName("PerfCapture",$"frames:{Samples.Count}:fps:{Fps}").ToString();
        return new DccCapturedPerformance{
            PerformanceId=PerfId,
            Fps=Fps,
            PoseFrames=[..Grounded],
            FacialFrames=Facials
        };
    }

    public static DccCapturedPerformance DirectFromVoice(ReadOnlySpan<float> MonoPcm,int SampleRate,int Fps=30,float BaseFovDegrees=50f){
        if(SampleRate<=0||Fps<=0){
            throw new ArgumentOutOfRangeException(nameof(SampleRate));
        }
        var SamplesPerFrame=Math.Max(1,SampleRate/Fps);
        var FrameCount=MonoPcm.Length/SamplesPerFrame;
        var TicksPerFrame=Math.Max(1L,60L/Fps);
        var Poses=new List<DccPoseFrame>(FrameCount);
        var Facials=new List<DccFacialFrame>(FrameCount);
        for(var Frame=0;Frame<FrameCount;Frame++){
            var Start=Frame*SamplesPerFrame;
            var SumSq=0.0;
            for(var Offset=0;Offset<SamplesPerFrame;Offset++){
                var Sample=MonoPcm[Start+Offset];
                SumSq+=(double)Sample*Sample;
            }
            var Rms=(float)Math.Sqrt(SumSq/SamplesPerFrame);
            var Mouth=0f;
            var Energy=0f;
            var Brow=0f;
            var CameraFov=BaseFovDegrees;
            if(Rms>=SilenceRmsThreshold){
                Energy=Math.Clamp((Rms-SilenceRmsThreshold)/0.5f,0f,1f);
                Mouth=Math.Clamp(Energy*1.15f,0f,1f);
                Brow=Math.Clamp(Energy*0.6f,0f,1f);
                CameraFov=BaseFovDegrees-Energy*8f;
            }
            var Tick=Frame*TicksPerFrame;
            Poses.Add(new DccPoseFrame(Tick,new Vector3(0f,0.92f,0f),new Vector3(-0.12f,0f,0f),new Vector3(0.12f,0f,0f),true,true,Energy*6f));
            Facials.Add(new DccFacialFrame(Tick,Mouth,Energy*0.25f,Brow,Energy,CameraFov));
        }
        return new DccCapturedPerformance{
            PerformanceId=DccElementId.FromName("VoiceDirection",$"frames:{FrameCount}:rate:{SampleRate}").ToString(),
            Fps=Fps,
            PoseFrames=Poses,
            FacialFrames=Facials
        };
    }
}
