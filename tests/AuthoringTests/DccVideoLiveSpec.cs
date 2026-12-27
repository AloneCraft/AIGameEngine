using System.Numerics;
using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccVideoLiveSpec {
    private static DccLiveVideoProject CreatePromoProject(string HeroAction="Slash"){
        var Seq=new DccSequenceAsset{
            SequenceId="seq-promo-30s",
            LengthTicks=60,
            ScalarTracks=[
                new DccScalarTrack{
                    TargetPath="Camera.Shake",
                    Keys=[new DccScalarKey(0,0.0),new DccScalarKey(60,1.0)]
                }
            ]
        };
        return new DccLiveVideoProject{
            ProjectId="promo-01",
            Sequence=Seq,
            CameraCuts=[
                new DccCameraCut(0,30,"WideCam",55f),
                new DccCameraCut(30,60,"HeroCloseUp",35f)
            ],
            ReplayInputs=[
                new DccReplayInputEvent(15,"HeroAction",HeroAction)
            ],
            Subtitles=[
                new DccSubtitleEntry(0,60,new Dictionary<string,string>(StringComparer.Ordinal){
                    ["ja"]="扉を開けろ",
                    ["en"]="Open the Door"
                })
            ],
            ExternalOverlays=[
                new DccExternalClipOverlay(0,15,"studio-logo.png",0.25f)
            ],
            Exposure=1.2f,
            BackgroundAudioPatch=new DccAudioPatch(DccWaveKind.Sine,220f,0.01f,0.05f,0.6f,0.05f,4000f,Loop:true,Seed:3u)
        };
    }

    [Fact,Trait("Category","Unit")]public void ExportDeterministic_SyncsFramesAndAudioAndReflectsLiveChanges(){
        var JaRealtime=DccVideoExporter.ExportDeterministic(CreatePromoProject("Slash"),Fps:30,Width:16,Height:9,Language:"ja",Mode:DccVideoRenderMode.RealtimeGame);
        var JaRealtimeAgain=DccVideoExporter.ExportDeterministic(CreatePromoProject("Slash"),Fps:30,Width:16,Height:9,Language:"ja",Mode:DccVideoRenderMode.RealtimeGame);
        {
            //1秒・30fpsで正確に30フレーム、48kHz音声長と1フレーム未満で同期し、2回書き出しで完全一致
            Assert.Equal(30,JaRealtime.Frames.Count);
            Assert.Equal(48000,JaRealtime.MixedAudioPcm.Length);
            Assert.True(JaRealtime.AudioVideoSyncDriftFrames<1.0);
            Assert.Equal(JaRealtime.DeterministicHash,JaRealtimeAgain.DeterministicHash);
            Assert.Equal("WideCam",JaRealtime.Frames[5].ActiveCamera);
            Assert.Equal("HeroCloseUp",JaRealtime.Frames[20].ActiveCamera);
            Assert.Equal("扉を開けろ",JaRealtime.Frames[5].ActiveSubtitle);
        }
        {
            //言語切替で多言語PVへ自動切替、リプレイ変更で撮り直しゼロ更新、経路追跡モード切替も反映
            var EnPathTraced=DccVideoExporter.ExportDeterministic(CreatePromoProject("Parry"),Fps:30,Width:16,Height:9,Language:"en",Mode:DccVideoRenderMode.PathTracingHighQuality);
            Assert.Equal("Open the Door",EnPathTraced.Frames[5].ActiveSubtitle);
            Assert.Contains("Parry",EnPathTraced.Frames[20].ReplayStateSummary);
            Assert.Equal(DccVideoRenderMode.PathTracingHighQuality,EnPathTraced.RenderMode);
            Assert.NotEqual(JaRealtime.DeterministicHash,EnPathTraced.DeterministicHash);
        }
    }

    [Fact,Trait("Category","Unit")]public void LiveCaptureRecorder_SynchronizesPoseHandheldCameraAndVoiceWithoutLeakingRawPath(){
        var Poses=new DccVideoPoseSample[]{
            new(0,new Vector3(0f,0.9f,0f),new Vector3(-0.1f,-0.04f,0f),new Vector3(0.1f,0.02f,0f),true,false,0.3f,0.2f,0.1f),
            new(1,new Vector3(0f,0.9f,0.05f),new Vector3(-0.1f,0.02f,0.03f),new Vector3(0.1f,0.0f,0.05f),true,true,0.5f,0.2f,0.2f)
        };
        var Handheld=new DccLiveCameraSample[]{
            new(0,new Vector3(0f,1.5f,3f),new Vector3(0f,180f,0f),45f),
            new(2,new Vector3(0.1f,1.52f,2.9f),new Vector3(-1f,178f,0f),42f)
        };
        var Voice=new float[4800];
        var Take=DccLiveCaptureRecorder.RecordSynchronized("/dev/video0_private_cam",StartTick:120,Poses,Handheld,Voice,SampleRate:48000,GroundHeight:0f);
        Assert.Equal(120L,Take.StartTick);
        Assert.Equal(120L,Take.PoseFrames[0].Tick);
        Assert.Equal(120L,Take.CameraSamples[0].Tick);
        Assert.Equal(0f,Take.PoseFrames[0].LeftFoot.Y,5);
        var Json=Take.ToJson();
        Assert.DoesNotContain("private_cam",Json,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/dev/video0",Json,StringComparison.OrdinalIgnoreCase);
    }

    [Fact,Trait("Category","Unit")]public void ExportDeterministic_ProducesExpectedPixelBufferSize(){
        var Exported=DccVideoExporter.ExportDeterministic(CreatePromoProject(),Fps:15,Width:8,Height:6,Language:"ja",Mode:DccVideoRenderMode.RealtimeGame);
        Assert.Equal(15,Exported.Frames.Count);
        foreach(var Frame in Exported.Frames){
            Assert.Equal(8*6*4,Frame.Rgba8Pixels.Length);
        }
    }
}
