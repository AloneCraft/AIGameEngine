using System.Numerics;
using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccMotionDrivenSpec {
    private static DccPoseClip CreateWalkClip(){
        return new DccPoseClip{
            Name="Walk",
            Frames=[
                new DccPoseFrame(0,new Vector3(0f,0.90f,0f),new Vector3(-0.1f,0.03f,0.0f),new Vector3(0.1f,0.12f,-0.2f),LeftPlanted:true,RightPlanted:false,TorsoPitchDegrees:5f),
                new DccPoseFrame(10,new Vector3(0f,0.92f,0.5f),new Vector3(-0.1f,-0.04f,0.08f),new Vector3(0.1f,0.15f,0.2f),LeftPlanted:true,RightPlanted:false,TorsoPitchDegrees:6f),
                new DccPoseFrame(20,new Vector3(0f,0.90f,1.0f),new Vector3(-0.1f,0.10f,0.3f),new Vector3(0.1f,-0.02f,0.6f),LeftPlanted:false,RightPlanted:true,TorsoPitchDegrees:5f)
            ],
            Notifies=[
                new DccMotionNotify(10,"Footstep","Left"),
                new DccMotionNotify(20,"Footstep","Right")
            ]
        };
    }

    [Fact,Trait("Category","Unit")]public void Retarget_ScalesRootAndHipByLegLengthRatio(){
        var Source=CreateWalkClip();
        var Giant=DccMotionEngine.RetargetByLegLength(Source,SourceLegLength:0.9f,TargetLegLength:1.35f);
        Assert.Equal(1.35f,Giant.Frames[0].HipPosition.Y,4);
        Assert.Equal(1.50f,Giant.Frames[2].HipPosition.Z,4);
    }

    [Fact,Trait("Category","Unit")]public void FootGrounding_ClampsHeightAndEliminatesPlantedSliding(){
        var Source=CreateWalkClip();
        var Grounded=DccMotionEngine.ApplyFootGrounding(Source.Frames,GroundHeight:0.0f);
        {
            //接地中の左足は地面高さ0に吸着し、フレーム0→10で水平滑りしない
            Assert.Equal(0.0f,Grounded[0].LeftFoot.Y,5);
            Assert.Equal(0.0f,Grounded[1].LeftFoot.Y,5);
            Assert.Equal(Grounded[0].LeftFoot.Z,Grounded[1].LeftFoot.Z,5);
            Assert.Equal(0.0f,Grounded[2].RightFoot.Y,5);
        }
        {
            //非破壊ポーズ上書き微調整が加算される
            var Tweaked=DccMotionEngine.ApplyOverride(Grounded[0],new DccPoseOverrideLayer(TorsoPitchOffsetDegrees:8f,HipHeightOffsetMeters:-0.05f));
            Assert.Equal(13f,Tweaked.TorsoPitchDegrees,4);
            Assert.Equal(0.85f,Tweaked.HipPosition.Y,4);
        }
    }

    [Fact,Trait("Category","Unit")]public void FixedRootMotionAndNotifies_AreFrameRateIndependent(){
        var Clip=CreateWalkClip();
        var Disp=DccMotionEngine.ComputeFixedRootDisplacement(Clip);
        Assert.Equal(new DccFixedMillimeters3(0,0,1000),Disp);
        {
            //1ステップでまとめて進めても細かく分けて進めても同じ合図がちょうど1回ずつ出る
            var Coarse=DccMotionEngine.CollectNotifies(Clip,FromTickExclusive:-1,ToTickInclusive:20);
            var Fine=new List<DccMotionNotify>();
            for(var T=0;T<=20;T++){
                Fine.AddRange(DccMotionEngine.CollectNotifies(Clip,FromTickExclusive:T-1,ToTickInclusive:T));
            }
            Assert.Equal(2,Coarse.Count);
            Assert.Equal(Coarse,Fine);
        }
    }
}
