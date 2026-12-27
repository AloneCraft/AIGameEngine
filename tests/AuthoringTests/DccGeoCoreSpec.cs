using System.Numerics;
using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccGeoCoreSpec {
    [Fact,Trait("Category","Unit")]public void SdfPrimitivesAndSmoothUnion_ProduceClosedOutwardManifold(){
        var Left=DccSdfNode.Sphere(new Vector3(-0.35f,0f,0f),0.55f);
        var Right=DccSdfNode.Box(new Vector3(0.35f,0f,0f),new Vector3(0.4f,0.4f,0.4f));
        var Blended=DccSdfNode.SmoothUnion(Left,Right,0.2f);
        {
            //スムースブレンドは単なるUnionより接合部で滑らかに負（内側）になる
            var Hard=DccSdfNode.Union(Left,Right);
            var Mid=new Vector3(0f,0.42f,0f);
            Assert.True(Blended.Sample(Mid)<Hard.Sample(Mid));
        }
        {
            //Surface Netsでメッシュ化すると穴0・非多様体0・正の体積になる
            var Mesh=DccSdfMesher.ToMesh(Blended,new Vector3(-1.3f,-1.0f,-1.0f),new Vector3(1.3f,1.0f,1.0f),Resolution:14);
            Assert.True(Mesh.TriangleCount>100);
            var Check=Mesh.ValidateManifold();
            Assert.True(Check.IsClosedManifold,$"Open={Check.OpenEdgeCount}, NonManifold={Check.NonManifoldEdgeCount}, Vol={Check.SignedVolume}");
            Assert.Equal(0,Check.OpenEdgeCount);
            Assert.Equal(0,Check.NonManifoldEdgeCount);
            Assert.True(Check.SignedVolume>0.4);
        }
    }

    [Fact,Trait("Category","Unit")]public void CurveTube_SweepProducesClosedPositiveVolumeMesh(){
        var Points=new Vector3[]{
            new(0f,0f,0f),
            new(0f,0.6f,0.1f),
            new(0.4f,1.2f,0.0f)
        };
        var Mesh=DccCurveTube.Sweep(Points,Radius:0.08f,RadialSegments:10);
        Assert.True(Mesh.TriangleCount>=40);
        var Check=Mesh.ValidateManifold();
        Assert.True(Check.IsClosedManifold,$"Open={Check.OpenEdgeCount}, NonManifold={Check.NonManifoldEdgeCount}");
        Assert.True(Check.SignedVolume>0.01);
    }

    [Fact,Trait("Category","Unit")]public void Meshing_IsBitDeterministicAcrossRuns(){
        var Shape=DccSdfNode.Subtract(
            DccSdfNode.Box(Vector3.Zero,new Vector3(0.6f,0.6f,0.6f)),
            DccSdfNode.Sphere(new Vector3(0f,0f,0.4f),0.35f));
        var First=DccSdfMesher.ToMesh(Shape,new Vector3(-1f,-1f,-1f),new Vector3(1f,1f,1f),Resolution:12);
        var Second=DccSdfMesher.ToMesh(Shape,new Vector3(-1f,-1f,-1f),new Vector3(1f,1f,1f),Resolution:12);
        Assert.Equal(First.ComputeDeterministicHash(),Second.ComputeDeterministicHash());
        Assert.Equal(First.Indices,Second.Indices);
        Assert.Equal(First.Positions,Second.Positions);
    }
}
