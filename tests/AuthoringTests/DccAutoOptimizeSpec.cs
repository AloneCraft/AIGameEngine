using System.Numerics;
using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccAutoOptimizeSpec {
    [Fact,Trait("Category","Unit")]public void AutoPipeline_GeneratesValidUvClustersAndDistanceField(){
        var Sphere=DccSdfNode.Sphere(Vector3.Zero,0.6f);
        var Output=DccAutoOptimizePipeline.Run(Sphere,new Vector3(-1f,-1f,-1f),new Vector3(1f,1f,1f),MeshResolution:14,FieldResolution:10);
        {
            //自動UVが[0,1]^2に収まりNaNを含まない
            Assert.Equal(Output.MeshWithAutoUv.Positions.Length,Output.MeshWithAutoUv.Uvs.Length);
            foreach(var Uv in Output.MeshWithAutoUv.Uvs){
                Assert.True(float.IsFinite(Uv.X)&&float.IsFinite(Uv.Y));
                Assert.InRange(Uv.X,0f,1f);
                Assert.InRange(Uv.Y,0f,1f);
            }
        }
        {
            //仮想ジオメトリは全クラスター128三角形以下で全三角形を覆う
            Assert.NotEmpty(Output.VirtualGeometry.Clusters);
            var TotalTriangles=0;
            foreach(var Cluster in Output.VirtualGeometry.Clusters){
                Assert.InRange(Cluster.TriangleCount,1,128);
                Assert.True(Cluster.BoundsRadius>0f);
                TotalTriangles+=Cluster.TriangleCount;
            }
            Assert.Equal(Output.MeshWithAutoUv.TriangleCount,TotalTriangles);
            Assert.NotEmpty(Output.VirtualGeometry.ProxyIndices);
        }
        {
            //距離場は中心で負（約-0.6）、外側(0.9,0,0)で正（約+0.3）
            var CenterDist=Output.DistanceField.Sample(Vector3.Zero);
            var OutsideDist=Output.DistanceField.Sample(new Vector3(0.9f,0f,0f));
            Assert.InRange(CenterDist,-0.75f,-0.45f);
            Assert.InRange(OutsideDist,0.15f,0.45f);
        }
    }

    [Fact,Trait("Category","Unit")]public void AutoColliders_PreserveArchOpeningAndCoverSolidPillars(){
        //中央に幅0.8m・高さ1.2mの通路が開いたアーチ形状
        var Wall=DccSdfNode.Box(new Vector3(0f,1.0f,0f),new Vector3(1.0f,1.0f,0.3f));
        var Opening=DccSdfNode.Box(new Vector3(0f,0.5f,0f),new Vector3(0.45f,0.65f,0.6f));
        var Arch=DccSdfNode.Subtract(Wall,Opening);
        var Output=DccAutoOptimizePipeline.Run(Arch,new Vector3(-1.3f,-0.2f,-0.6f),new Vector3(1.3f,2.3f,0.6f),MeshResolution:12,FieldResolution:12);
        Assert.NotEmpty(Output.Colliders);
        var PassagePoint=DccFixedMillimeters3.FromMeters(new Vector3(0f,0.5f,0f));
        var LeftPillarPoint=DccFixedMillimeters3.FromMeters(new Vector3(-0.75f,0.5f,0f));
        var TopBeamPoint=DccFixedMillimeters3.FromMeters(new Vector3(0f,1.65f,0f));
        {
            //中央の通路は塞がれていない
            Assert.DoesNotContain(Output.Colliders,Collider=>Collider.Contains(PassagePoint));
        }
        {
            //左柱と上梁は当たり判定で覆われている
            Assert.Contains(Output.Colliders,Collider=>Collider.Contains(LeftPillarPoint));
            Assert.Contains(Output.Colliders,Collider=>Collider.Contains(TopBeamPoint));
        }
    }

    [Fact,Trait("Category","Unit")]public void AutoJoints_ExportsFixedPointHingeAxisWithoutFloatDrift(){
        var Door=DccSdfNode.Box(new Vector3(0.5f,1.0f,0f),new Vector3(0.5f,1.0f,0.04f));
        var Hints=new DccJointAxisHint[]{
            new("LeftHinge",new Vector3(0f,1.0f,0f),new Vector3(0f,1f,0f),0f,90f)
        };
        var Output=DccAutoOptimizePipeline.Run(Door,new Vector3(-0.2f,-0.2f,-0.2f),new Vector3(1.2f,2.2f,0.2f),MeshResolution:10,FieldResolution:8,JointHints:Hints);
        var Hinge=Assert.Single(Output.Joints);
        Assert.Equal("LeftHinge",Hinge.Name);
        Assert.Equal(new DccFixedMillimeters3(0,1000,0),Hinge.Anchor);
        Assert.Equal(new DccFixedMillimeters3(0,1000,0),Hinge.AxisScaled1000);
        Assert.Equal(0,Hinge.MinMilliDegrees);
        Assert.Equal(90000,Hinge.MaxMilliDegrees);
    }
}
