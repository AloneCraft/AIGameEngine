using System.Numerics;
using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccPerfCaptureSpec {
    [Fact,Trait("Category","Unit")]public void ExtractFromVideo_GroundsFeetAndExcludesRawVideoPath(){
        var Samples=new DccVideoPoseSample[]{
            new(0,new Vector3(0f,0.92f,0f),new Vector3(-0.1f,-0.06f,0f),new Vector3(0.1f,0.08f,0f),true,false,0.2f,0.5f,0.1f),
            new(1,new Vector3(0f,0.92f,0.1f),new Vector3(-0.1f,0.04f,0.05f),new Vector3(0.1f,-0.03f,0.1f),true,true,0.6f,0.4f,0.3f)
        };
        var Captured=DccPerformanceCapture.ExtractFromVideo("/home/user/.dcc-local-media/my_face_take01.mp4",Samples,GroundHeight:0.0f,Fps:30);
        {
            //接地補正により床面以下へのめり込みが解消され、接地足の滑りが止まる
            Assert.Equal(2,Captured.PoseFrames.Count);
            Assert.Equal(0.0f,Captured.PoseFrames[0].LeftFoot.Y,5);
            Assert.Equal(0.0f,Captured.PoseFrames[1].LeftFoot.Y,5);
            Assert.Equal(Captured.PoseFrames[0].LeftFoot.Z,Captured.PoseFrames[1].LeftFoot.Z,5);
            Assert.Equal(0.0f,Captured.PoseFrames[1].RightFoot.Y,5);
        }
        {
            //シリアライズJSONに元の実写動画ファイルパスが一切含まれない
            var Json=Captured.ToJson();
            Assert.DoesNotContain("my_face_take01",Json,StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".dcc-local-media",Json,StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact,Trait("Category","Unit")]public void DirectFromVoice_ClosesMouthOnSilenceAndZoomsInOnLoudSpeech(){
        var SampleRate=16000;
        var SamplesPerFrame=SampleRate/30;
        //前半10フレームは無音、後半10フレームは強い発話サイン波
        var Pcm=new float[SamplesPerFrame*20];
        for(var Index=SamplesPerFrame*10;Index<Pcm.Length;Index++){
            Pcm[Index]=0.8f*MathF.Sin(2f*MathF.PI*220f*Index/SampleRate);
        }
        var Directed=DccPerformanceCapture.DirectFromVoice(Pcm,SampleRate,Fps:30,BaseFovDegrees:50f);
        Assert.Equal(20,Directed.FacialFrames.Count);
        {
            //無音フレームでは口パク0、基本画角50度
            var Silent=Directed.FacialFrames[3];
            Assert.Equal(0f,Silent.MouthOpen,5);
            Assert.Equal(50f,Silent.CameraFovDegrees,4);
        }
        {
            //強い発話フレームでは口が開き、身振りエネルギーが増え、カメラが寄る（FOV狭まる）
            var Loud=Directed.FacialFrames[15];
            Assert.True(Loud.MouthOpen>0.4f);
            Assert.True(Loud.GestureEnergy>0.4f);
            Assert.True(Loud.CameraFovDegrees<46f);
        }
    }

    [Fact,Trait("Category","Unit")]public void DirectFromVoice_IsDeterministicAcrossRuns(){
        var Pcm=new float[3200];
        for(var Index=0;Index<Pcm.Length;Index++){
            Pcm[Index]=0.5f*MathF.Sin(Index*0.1f);
        }
        var First=DccPerformanceCapture.DirectFromVoice(Pcm,16000,30).ToJson();
        var Second=DccPerformanceCapture.DirectFromVoice(Pcm,16000,30).ToJson();
        Assert.Equal(First,Second);
    }
}
