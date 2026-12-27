using System.Numerics;
using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccAutoRigSpec {
    [Fact,Trait("Category","Unit")]public void FitHumanoid_AdaptsSymmetricallyToDifferentBodyHeights(){
        var ShortBones=DccAutoRig.FitHumanoid(new Vector3(-0.35f,0f,-0.15f),new Vector3(0.35f,1.2f,0.15f));
        var TallBones=DccAutoRig.FitHumanoid(new Vector3(-0.55f,0f,-0.25f),new Vector3(0.55f,2.4f,0.25f));
        Assert.True(ShortBones.Count>=13);
        Assert.Equal(ShortBones.Count,TallBones.Count);
        var ShortHead=ShortBones.Single(static B=>B.Name=="Head");
        var TallHead=TallBones.Single(static B=>B.Name=="Head");
        Assert.True(TallHead.Tail.Y>ShortHead.Tail.Y*1.8f);
        {
            //左右の腕と脚がX軸で対称に配置される
            var LeftHand=ShortBones.Single(static B=>B.Name=="LeftHand");
            var RightHand=ShortBones.Single(static B=>B.Name=="RightHand");
            Assert.Equal(-LeftHand.Tail.X,RightHand.Tail.X,4);
            Assert.Equal(LeftHand.Tail.Y,RightHand.Tail.Y,4);
        }
    }

    [Fact,Trait("Category","Unit")]public void ComputeWeights_NormalizesEveryVertexToOneWithinInfluenceLimit(){
        var Bones=DccAutoRig.FitHumanoid(new Vector3(-0.45f,0f,-0.2f),new Vector3(0.45f,1.8f,0.2f));
        var Vertices=new Vector3[]{
            new(0f,1.72f,0f),
            new(-0.38f,1.35f,0f),
            new(0.38f,1.35f,0f),
            new(-0.12f,0.45f,0f),
            new(0.12f,0.05f,0f)
        };
        var Weights=DccAutoRig.ComputeWeights(Bones,Vertices,MaxInfluences:4);
        Assert.Equal(Vertices.Length,Weights.Count);
        foreach(var Vertex in Weights){
            Assert.InRange(Vertex.Influences.Count,1,4);
            var Sum=0f;
            foreach(var Inf in Vertex.Influences){
                Assert.True(Inf.Weight>=0f&&Inf.Weight<=1f);
                Sum+=Inf.Weight;
            }
            Assert.InRange(Sum,0.9999f,1.0001f);
        }
        //頭頂部頂点の最大影響骨はHead
        var HeadIndex=Bones.ToList().FindIndex(static B=>B.Name=="Head");
        Assert.Equal(HeadIndex,Weights[0].Influences[0].BoneIndex);
    }

    [Fact,Trait("Category","Unit")]public void ComputeWeights_RespectsMinimalManualOverride(){
        var Bones=DccAutoRig.FitHumanoid(new Vector3(-0.45f,0f,-0.2f),new Vector3(0.45f,1.8f,0.2f));
        var Vertices=new Vector3[]{new(0f,1.72f,0f)};
        var HipsIndex=0;
        var Weights=DccAutoRig.ComputeWeights(Bones,Vertices,MaxInfluences:4,ManualBoneOverrides:new Dictionary<int,int>{{0,HipsIndex}});
        var Inf=Assert.Single(Weights[0].Influences);
        Assert.Equal(HipsIndex,Inf.BoneIndex);
        Assert.Equal(1f,Inf.Weight,5);
    }
}
