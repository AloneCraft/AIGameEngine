using System.Buffers.Binary;
using System.Net;
using System.Numerics;
using System.Text;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

public sealed class DccBatch3Tests{
    [Fact]
    public void ViewportDirectEditSupportsSculptCurveAndBoneRig(){
        var Session=new DccViewportEditSession{
            AnchorOrigin=new Vector3(0f,1.0f,0f),
            SculptRadius=0.25f,
            SculptStrength=1.0f,
            GroundFeet=true
        };

        // 1. 粘土スカルプト
        Session.SetMode(DccViewportEditMode.Sculpt);
        Assert.True(Session.TryBeginPointer(new Vector3(0f,1.0f,-4f),new Vector3(0f,0f,1f),new Vector3(0f,0f,1f)));
        Assert.True(Session.TryMovePointer(new Vector3(0.2f,1.1f,-4f),new Vector3(0f,0f,1f)));
        Assert.Equal(2,Session.SculptStrokes.Count);
        var SculptMesh=Session.BuildCurrentMesh();
        Assert.True(SculptMesh.Positions.Length>0);
        Assert.True(SculptMesh.Indices.Length>0);

        // 2. 3D カーブ制御点操作
        Session.SetMode(DccViewportEditMode.Curve3D);
        var FirstPoint=Session.CurveControlPoints[0];
        var RayOrigin=FirstPoint+new Vector3(0f,0f,-3f);
        Assert.True(Session.TryBeginPointer(RayOrigin,new Vector3(0f,0f,1f),new Vector3(0f,0f,1f)));
        Assert.Equal(0,Session.SelectedCurveIndex);
        Assert.True(Session.TryMovePointer(RayOrigin+new Vector3(0.3f,0.2f,0f),new Vector3(0f,0f,1f)));
        Assert.True(Vector3.Distance(FirstPoint,Session.CurveControlPoints[0])>0.1f);
        var CurveMesh=Session.BuildCurrentMesh();
        Assert.True(CurveMesh.Positions.Length>0);

        // 3. 17 ボーン骨格操作＋足接地 IK
        Session.SetMode(DccViewportEditMode.BoneRig);
        var Bones=Session.GetBoneOverlays();
        Assert.Equal(17,Bones.Count);
        var TargetBone=Bones[0];
        var BoneRayOrigin=TargetBone.Tail+new Vector3(0f,0f,-3f);
        Assert.True(Session.TryBeginPointer(BoneRayOrigin,new Vector3(0f,0f,1f),new Vector3(0f,0f,1f)));
        Assert.NotNull(Session.SelectedBoneName);
        Assert.True(Session.TryMovePointer(BoneRayOrigin+new Vector3(0f,-0.5f,0f),new Vector3(0f,0f,1f)));
        var UpdatedBones=Session.GetBoneOverlays();
        Assert.All(UpdatedBones,static B=>{
            Assert.True(B.Head.Y>=0f);
            Assert.True(B.Tail.Y>=0f);
        });
    }

    [Fact]
    public void LiveCaptureBridgeInfersFromFramesAndHttpProviderHidesSecret(){
        var Report=DccMediaDeviceDiscovery.Probe();
        Assert.False(string.IsNullOrWhiteSpace(Report.Summary));

        // 1. 内蔵モーション姿勢推定
        var Frames=DccVideoFrameExtractor.CreateSyntheticTestFrames(FrameCount:12,Width:32,Height:32);
        var Builtin=new DccBuiltinMotionPoseEstimator();
        var Perf=DccVideoFrameExtractor.RunFramesPosePipeline(Frames,Builtin,GroundHeight:0f,Fps:24);
        Assert.Equal(12,Perf.PoseFrames.Count);
        Assert.Equal(12,Perf.FacialFrames.Count);
        Assert.All(Perf.PoseFrames,static P=>{
            Assert.True(P.LeftFoot.Y>=0f);
            Assert.True(P.RightFoot.Y>=0f);
        });
        var Json=Perf.ToJson();
        Assert.DoesNotContain("in-memory-frames",Json);

        // 2. HTTP 姿勢推定プロバイダー（認証ヘッダ＆秘密非露出）
        const string Secret="pose-secret-token-xyz";
        string? AuthHeader=null;
        using var Client=new HttpClient(new StubPoseHandler(Req=>{
            AuthHeader=Req.Headers.Authorization?.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK){
                Content=new StringContent("{\"hip\":[0,0.95,0],\"leftFoot\":[-0.14,0,0],\"rightFoot\":[0.14,0,0],\"leftPlanted\":true,\"rightPlanted\":true,\"mouthOpen\":0.65,\"smile\":0.4,\"browRaise\":0.3}",Encoding.UTF8,"application/json")
            };
        }));
        var HttpProvider=new DccHttpPoseInferenceProvider(
            new DccHttpPoseInferenceConfig("https://pose.example.test/v1/estimate","onnx-pose","POSE_KEY"),
            Client,
            Env=>Env=="POSE_KEY"?Secret:null);
        var Sample=HttpProvider.EstimateFrame(Frames[0],null);
        Assert.Equal($"Bearer {Secret}",AuthHeader);
        Assert.Equal(0.65f,Sample.MouthOpen,3);

        using var FailClient=new HttpClient(new StubPoseHandler(_=>new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        var FailProvider=new DccHttpPoseInferenceProvider(
            new DccHttpPoseInferenceConfig("https://pose.example.test/v1/estimate","onnx-pose","POSE_KEY"),
            FailClient,
            Env=>Env=="POSE_KEY"?Secret:null);
        var Err=Assert.Throws<HttpRequestException>(()=>FailProvider.EstimateFrame(Frames[0],null));
        Assert.DoesNotContain(Secret,Err.Message);
    }

    [Fact]
    public void MultiTrackAudioMixerAndRenderedVideoExportWorkEndToEnd(){
        const int Rate=DccAudioSynthEngine.DefaultSampleRate;
        var Bgm=DccAudioSynthEngine.Render(new DccAudioPatch(DccWaveKind.Sine,220f,0.01f,0.05f,0.7f,0.05f,4000f,Loop:true,Seed:1u),1.0f,Rate);
        var Sfx=DccAudioSynthEngine.RenderImpact("Metal",8f,Seed:2u,SampleRate:Rate);
        var Voice=DccAudioSynthEngine.Render(new DccAudioPatch(DccWaveKind.Triangle,330f,0.005f,0.05f,0.8f,0.05f,3200f,Loop:false,Seed:3u),0.4f,Rate);

        var Clips=new List<DccAudioTrackClip>{
            new("BGM",DccAudioTrackKind.Bgm,0,Bgm,Rate,Gain:0.8f,Pan:0f),
            new("SFX",DccAudioTrackKind.Sfx,15,Sfx,Rate,Gain:0.7f,Pan:-0.5f),
            new("Voice",DccAudioTrackKind.Voice,10,Voice,Rate,Gain:0.9f,Pan:0.2f),
        };
        var Mix=DccMultiTrackAudioMixer.Mix(Clips,TotalSeconds:1.0,SampleRate:Rate,EnableVoiceDucking:true);
        Assert.Equal(3,Mix.ActiveTrackCount);
        Assert.True(Mix.DuckingApplied);
        Assert.False(Mix.AiEarReport.HasClipping);
        Assert.True(Mix.AiEarReport.Passed);
        Assert.Equal(Mix.MonoDownmix.Length*2,Mix.StereoInterleaved.Length);

        var Project=new DccLiveVideoProject{
            ProjectId="batch3-render-test",
            Sequence=new DccSequenceAsset{
                SequenceId="seq-b3",
                LengthTicks=30,
                ScalarTracks=[
                    new DccScalarTrack{TargetPath="Camera.Fov",Keys=[new(0,55.0),new(30,40.0)]},
                    new DccScalarTrack{TargetPath="Sun.Intensity",Keys=[new(0,1.0),new(30,1.5)]}
                ]
            },
            CameraCuts=[new DccCameraCut(0,30,"MainCam",55f)],
            AudioTracks=Clips
        };

        var Realtime=DccVideoExporter.ExportWithRenderer(Project,Fps:10,Width:24,Height:16,Language:"ja",Mode:DccVideoRenderMode.RealtimeGame);
        var PathTraced=DccVideoExporter.ExportWithRenderer(Project,Fps:10,Width:24,Height:16,Language:"ja",Mode:DccVideoRenderMode.PathTracingHighQuality);
        var PathTracedAgain=DccVideoExporter.ExportWithRenderer(Project,Fps:10,Width:24,Height:16,Language:"ja",Mode:DccVideoRenderMode.PathTracingHighQuality);

        Assert.Equal("SoftwareSceneRenderer",PathTraced.RendererName);
        Assert.NotEqual(Realtime.Package.DeterministicHash,PathTraced.Package.DeterministicHash);
        Assert.Equal(PathTraced.Package.DeterministicHash,PathTracedAgain.Package.DeterministicHash);

        var TempDir=Path.Combine(Path.GetTempPath(),"aige_batch3_"+Guid.NewGuid().ToString("N"));
        try{
            var Written=DccVideoFileWriter.WriteRenderedPackageToDirectory(PathTraced,TempDir,TryMuxMp4:false);
            Assert.Equal(PathTraced.Package.Frames.Count,Written.FramePngPaths.Count);
            Assert.True(File.Exists(Written.AudioWavPath));
            var WavBytes=File.ReadAllBytes(Written.AudioWavPath);
            // ステレオ 2ch PCM WAV ヘッダ検証
            Assert.Equal((short)2,BinaryPrimitives.ReadInt16LittleEndian(WavBytes.AsSpan(22,2)));
            var ManifestJson=File.ReadAllText(Written.ManifestPath,Encoding.UTF8);
            Assert.Contains("\"renderSource\": \"SoftwareSceneRenderer\"",ManifestJson);
            Assert.Contains("\"audioChannels\": 2",ManifestJson);
            Assert.Contains("\"audioTrackCount\": 3",ManifestJson);
            Assert.Contains("\"duckingApplied\": true",ManifestJson);
        }finally{
            try{Directory.Delete(TempDir,recursive:true);}catch{}
        }
    }

    private sealed class StubPoseHandler(Func<HttpRequestMessage,HttpResponseMessage> Responder):HttpMessageHandler{
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage Request,CancellationToken CancellationToken)=>
            Task.FromResult(Responder(Request));
    }
}
