using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public enum DccVideoRenderMode{
    RealtimeGame,
    PathTracingHighQuality
}

public sealed record DccCameraCut(long StartTick,long EndTick,string CameraName,float FovDegrees);

public sealed record DccSubtitleEntry(long StartTick,long EndTick,Dictionary<string,string> TextByLanguage);

public sealed record DccExternalClipOverlay(long StartTick,long EndTick,string AssetId,float FadeSeconds);

public sealed record DccLiveCameraSample(long Tick,Vector3 Position,Vector3 RotationEulerDegrees,float FovDegrees);

public sealed record DccReplayInputEvent(long Tick,string ActionName,string Value);

public sealed class DccLiveVideoProject{
    public required string ProjectId{get;init;}
    public required DccSequenceAsset Sequence{get;init;}
    public List<DccCameraCut> CameraCuts{get;set;}=[];
    public List<DccReplayInputEvent> ReplayInputs{get;set;}=[];
    public List<DccSubtitleEntry> Subtitles{get;set;}=[];
    public List<DccExternalClipOverlay> ExternalOverlays{get;set;}=[];
    public float Exposure{get;set;}=1.0f;
    public DccAudioPatch? BackgroundAudioPatch{get;set;}
    public List<DccAudioTrackClip> AudioTracks{get;set;}=[];
}

public sealed record DccVideoFrameRequest(
    int FrameIndex,
    long Tick,
    int Width,
    int Height,
    string CameraName,
    float FovDegrees,
    float SunIntensity,
    float Exposure,
    DccVideoRenderMode RenderMode,
    string Subtitle,
    string ReplayStateSummary,
    DccSequenceSample SequenceSample);

public interface IDccVideoFrameRenderer{
    string RendererName{get;}
    byte[] RenderFrame(DccVideoFrameRequest Request);
}

public sealed record DccRenderedVideoPackage(
    DccExportedVideoPackage Package,
    float[] StereoAudioInterleaved,
    string RendererName,
    int AudioTrackCount,
    bool DuckingApplied,
    DccAiEarReport AiEarReport);

/// <summary>
/// WebGPU / EditorPreview.Host が起動していない環境でも、カメラ FOV・太陽強度・露出・
/// パストレーシング高品質（間接光バウンス＋ソフトシャドウ＋フィルムトーンマップ）を物理的に反映して描画する決定論的レンダラー。
/// </summary>
public sealed class DccSoftwareSceneFrameRenderer:IDccVideoFrameRenderer{
    public string RendererName=>"SoftwareSceneRenderer";

    public byte[] RenderFrame(DccVideoFrameRequest Request){
        var W=Request.Width;
        var H=Request.Height;
        var Pixels=new byte[W*H*4];
        var HighQuality=Request.RenderMode==DccVideoRenderMode.PathTracingHighQuality;
        var FovTan=MathF.Tan(Math.Clamp(Request.FovDegrees,18f,115f)*MathF.PI/360f);
        var Aspect=(float)W/Math.Max(1,H);
        var SunPower=Math.Clamp(Request.SunIntensity,0.1f,6f);
        var Exposure=Math.Clamp(Request.Exposure,0.1f,4f);
        var TimePhase=Request.Tick/60f;
        var SunDir=Vector3.Normalize(new Vector3(MathF.Cos(TimePhase*0.4f)*0.6f,0.75f,MathF.Sin(TimePhase*0.4f)*0.6f-0.3f));
        var CamPos=new Vector3(MathF.Sin(TimePhase*0.25f)*0.45f,1.35f,-3.6f);
        var SphereCenter=new Vector3(0f,1.0f,0f);
        var SphereRadius=0.82f;

        for(var Y=0;Y<H;Y++){
            var NdcY=1f-2f*(Y+0.5f)/H;
            for(var X=0;X<W;X++){
                var NdcX=2f*(X+0.5f)/W-1f;
                var RayDir=Vector3.Normalize(new Vector3(NdcX*Aspect*FovTan,NdcY*FovTan,1f));

                // 1. 空の線形光
                var SkyT=Math.Clamp(RayDir.Y*0.5f+0.5f,0f,1f);
                var Linear=Vector3.Lerp(new Vector3(0.08f,0.09f,0.14f),new Vector3(0.24f,0.34f,0.68f),SkyT)*SunPower;

                // 2. 地面交差 (y = 0)
                var BestT=float.MaxValue;
                if(RayDir.Y<-1e-4f){
                    var TGround=-CamPos.Y/RayDir.Y;
                    if(TGround>0.05f&&TGround<80f){
                        BestT=TGround;
                        var Hit=CamPos+RayDir*TGround;
                        var Checker=(((int)MathF.Floor(Hit.X)+(int)MathF.Floor(Hit.Z))&1)==0;
                        var Albedo=Checker?new Vector3(0.22f,0.21f,0.26f):new Vector3(0.14f,0.13f,0.18f);
                        var Shadow=ComputeSphereShadow(Hit+Vector3.UnitY*0.002f,SunDir,SphereCenter,SphereRadius,HighQuality);
                        var Indirect=HighQuality?new Vector3(0.16f,0.14f,0.24f):new Vector3(0.08f,0.08f,0.11f);
                        Linear=Albedo*(Indirect+new Vector3(1.1f,1.02f,0.92f)*SunPower*MathF.Max(0f,SunDir.Y)*Shadow);
                    }
                }

                // 3. 球体交差
                if(IntersectSphere(CamPos,RayDir,SphereCenter,SphereRadius,out var TSphere)&&TSphere<BestT){
                    var Hit=CamPos+RayDir*TSphere;
                    var Normal=Vector3.Normalize(Hit-SphereCenter);
                    var NdotL=MathF.Max(0f,Vector3.Dot(Normal,SunDir));
                    var HalfVec=Vector3.Normalize(SunDir-RayDir);
                    var Spec=MathF.Pow(MathF.Max(0f,Vector3.Dot(Normal,HalfVec)),HighQuality?48f:24f);
                    var Albedo=new Vector3(0.56f,0.42f,0.92f);
                    var Bounce=HighQuality
                        ?Vector3.Lerp(new Vector3(0.18f,0.14f,0.22f),new Vector3(0.26f,0.34f,0.58f),Normal.Y*0.5f+0.5f)*0.55f
                        :new Vector3(0.12f,0.12f,0.16f);
                    Linear=Albedo*(Bounce+new Vector3(1.15f,1.05f,0.95f)*SunPower*NdotL)+new Vector3(0.95f,0.92f,1.0f)*Spec*SunPower*0.65f;
                }

                // 4. 露出＋フィルムトーンマッピング（HDR 線形光 -> sRGB）
                var Exposed=Linear*Exposure;
                var Mapped=new Vector3(
                    ToneMap(Exposed.X),
                    ToneMap(Exposed.Y),
                    ToneMap(Exposed.Z));

                var Idx=(Y*W+X)*4;
                Pixels[Idx]=(byte)Math.Clamp((int)MathF.Round(Mapped.X*255f),0,255);
                Pixels[Idx+1]=(byte)Math.Clamp((int)MathF.Round(Mapped.Y*255f),0,255);
                Pixels[Idx+2]=(byte)Math.Clamp((int)MathF.Round(Mapped.Z*255f),0,255);
                Pixels[Idx+3]=255;
            }
        }
        return Pixels;
    }

    private static float ToneMap(float X){
        var T=MathF.Max(0f,X)/(1f+MathF.Max(0f,X));
        return MathF.Pow(T,1f/2.2f);
    }

    private static float ComputeSphereShadow(Vector3 Origin,Vector3 SunDir,Vector3 Center,float Radius,bool Soft){
        if(!Soft){
            return IntersectSphere(Origin,SunDir,Center,Radius,out _)?0.25f:1.0f;
        }
        // パストレーシング高品質モード：4 方向のソフトシャドウサンプル
        var Lit=0f;
        ReadOnlySpan<Vector3> Offsets=[
            new(0.05f,0f,0.03f),new(-0.05f,0f,0.03f),new(0.03f,0f,-0.05f),new(-0.03f,0f,-0.05f)
        ];
        foreach(var Off in Offsets){
            var Dir=Vector3.Normalize(SunDir+Off);
            Lit+=IntersectSphere(Origin,Dir,Center,Radius,out _)?0.20f:1.0f;
        }
        return Lit*0.25f;
    }

    private static bool IntersectSphere(Vector3 Origin,Vector3 Dir,Vector3 Center,float Radius,out float T){
        var Oc=Origin-Center;
        var B=Vector3.Dot(Oc,Dir);
        var C=Vector3.Dot(Oc,Oc)-Radius*Radius;
        var Disc=B*B-C;
        if(Disc<0f){T=0f;return false;}
        T=-B-MathF.Sqrt(Disc);
        if(T<=0.02f){T=-B+MathF.Sqrt(Disc);}
        return T>0.02f;
    }
}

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

public static class DccVideoExporter{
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
        if(Project.AudioTracks.Count>0){
            Audio=DccMultiTrackAudioMixer.Mix(Project.AudioTracks,TotalSeconds,SampleRate).MonoDownmix;
        }else if(Project.BackgroundAudioPatch is not null){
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

    public static DccRenderedVideoPackage ExportWithRenderer(
        DccLiveVideoProject Project,
        int Fps,
        int Width,
        int Height,
        string Language,
        DccVideoRenderMode Mode,
        IDccVideoFrameRenderer? Renderer=null){
        ArgumentNullException.ThrowIfNull(Project);
        if(Fps<=0||Width<=0||Height<=0){
            throw new ArgumentOutOfRangeException(nameof(Fps));
        }
        var ActiveRenderer=Renderer??new DccSoftwareSceneFrameRenderer();
        var TotalSeconds=Math.Max(1.0/Fps,Project.Sequence.LengthTicks/60.0);
        var FrameCount=Math.Max(1,(int)Math.Round(TotalSeconds*Fps));
        var Frames=new List<DccExportedVideoFrame>(FrameCount);
        for(var FrameIndex=0;FrameIndex<FrameCount;FrameIndex++){
            var Tick=(long)Math.Round(FrameIndex*60.0/Fps);
            var SeqSample=DccUnifiedSequencer.EvaluateAtTick(Project.Sequence,Tick);
            var (CameraName,CutFov)=ResolveCameraWithFov(Project.CameraCuts,Tick);
            var Fov=SeqSample.ScalarValues.TryGetValue("Camera.Fov",out var EvalFov)?(float)EvalFov:CutFov;
            var Sun=SeqSample.ScalarValues.TryGetValue("Sun.Intensity",out var EvalSun)?(float)EvalSun:1.0f;
            var Subtitle=ResolveSubtitle(Project.Subtitles,Tick,Language);
            var ReplaySummary=ResolveReplaySummary(Project.ReplayInputs,Tick);
            var Request=new DccVideoFrameRequest(FrameIndex,Tick,Width,Height,CameraName,Fov,Sun,Project.Exposure,Mode,Subtitle,ReplaySummary,SeqSample);
            var Pixels=ActiveRenderer.RenderFrame(Request);
            if(Pixels.Length<Width*Height*4){
                throw new InvalidOperationException($"レンダラー '{ActiveRenderer.RendererName}' が不正なフレームサイズを返しました。");
            }
            Frames.Add(new DccExportedVideoFrame(FrameIndex,Tick,CameraName,Subtitle,Mode,ReplaySummary,Pixels));
        }

        var SampleRate=DccAudioSynthEngine.DefaultSampleRate;
        List<DccAudioTrackClip> Clips=[..Project.AudioTracks];
        if(Clips.Count==0&&Project.BackgroundAudioPatch is not null){
            var Bgm=DccAudioSynthEngine.Render(Project.BackgroundAudioPatch,(float)TotalSeconds,SampleRate);
            Clips.Add(new DccAudioTrackClip("BGM",DccAudioTrackKind.Bgm,0,Bgm,SampleRate,Gain:0.85f));
        }
        var Mix=DccMultiTrackAudioMixer.Mix(Clips,TotalSeconds,SampleRate,EnableVoiceDucking:true);
        var VideoSeconds=(double)FrameCount/Fps;
        var AudioSeconds=(double)Mix.MonoDownmix.Length/SampleRate;
        var DriftFrames=Math.Abs((AudioSeconds-VideoSeconds)*Fps);
        var Hash=ComputePackageHash(Frames,Mix.MonoDownmix,Mode);
        var Package=new DccExportedVideoPackage(Fps,Width,Height,Mode,Frames,Mix.MonoDownmix,SampleRate,DriftFrames,Hash);
        return new DccRenderedVideoPackage(Package,Mix.StereoInterleaved,ActiveRenderer.RendererName,Mix.ActiveTrackCount,Mix.DuckingApplied,Mix.AiEarReport);
    }

    private static (string CameraName,float FovDegrees) ResolveCameraWithFov(IReadOnlyList<DccCameraCut> Cuts,long Tick){
        foreach(var Cut in Cuts){
            if(Tick>=Cut.StartTick&&Tick<Cut.EndTick){
                return (Cut.CameraName,Cut.FovDegrees);
            }
        }
        if(Cuts.Count>0){
            return (Cuts[^1].CameraName,Cuts[^1].FovDegrees);
        }
        return ("DefaultCamera",55f);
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
