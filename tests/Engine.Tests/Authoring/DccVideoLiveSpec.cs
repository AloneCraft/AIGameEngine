using System.Numerics;
using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccVideoLiveSpec{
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
}
