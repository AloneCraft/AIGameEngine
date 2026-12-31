using System.Numerics;
using AIGameEngine.Studio;

namespace AIGameEngine.Authoring.Tests;

public sealed class ViewLensTests{
    [Fact,Trait("Category","Unit")]public void OfDegrees(){
        {
            //90 度では、奥行きの 2 倍の高さが入る
            var Lens=ViewLens.OfDegrees(90);
            Assert.False(Lens.IsFlat);
            Assert.Equal(6,Lens.SpanAt(3),4);
            Assert.Equal(MathF.PI/2,Lens.FovY,4);
        }
        {
            //既定は、奥行きと同じ高さが入る
            Assert.Equal(3,ViewLens.Usual.SpanAt(3),4);
        }
        {
            //描けない画角は、描ける範囲に収める
            Assert.True(float.IsFinite(ViewLens.OfDegrees(0).Scale));
            Assert.True(ViewLens.OfDegrees(400).Scale>0);
        }
    }
    [Fact,Trait("Category","Unit")]public void SpanAt(){
        //平行投影では、奥行きによらない
        var Lens=new ViewLens(2,10);
        Assert.True(Lens.IsFlat);
        Assert.Equal(10,Lens.SpanAt(1));
        Assert.Equal(10,Lens.SpanAt(500));
    }
    [Fact,Trait("Category","Unit")]public void AnglesOf(){
        //種類ごとに、見る向きが違う
        (ViewKind Kind,Vector3 Toward)[] Cases=[(ViewKind.Perspective,new(0,0,1)),(ViewKind.Back,new(0,0,1)),(ViewKind.Front,new(0,0,-1)),
            (ViewKind.Left,new(1,0,0)),(ViewKind.Right,new(-1,0,0)),(ViewKind.Top,new(0,-1,0)),(ViewKind.Bottom,new(0,1,0))];
        foreach(var (Kind,Toward) in Cases){
            var (Yaw,Pitch)=ViewLens.AnglesOf(Kind);
            var Forward=Vector3.Transform(Vector3.UnitZ,Quaternion.CreateFromYawPitchRoll(Yaw,Pitch,0));
            Assert.True(Vector3.Distance(Toward,Forward)<1e-5f,Kind+" "+Forward);
        }
    }
    [Fact,Trait("Category","Unit")]public void Ray(){
        {
            //透視は、目から広がる
            var (Origin,Direction)=new ViewLens(2,0).Ray(new(1,2,3),Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ,new(.5f,0));
            Assert.Equal(new Vector3(1,2,3),Origin);
            Assert.True(Vector3.Distance(Vector3.Normalize(new(.5f,0,1)),Direction)<1e-5f);
        }
        {
            //平行投影は、向きを変えずに出る場所をずらす
            var (Origin,Direction)=new ViewLens(2,10).Ray(new(1,2,3),Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ,new(.5f,-.1f));
            Assert.Equal(new Vector3(6,1,3),Origin);
            Assert.Equal(Vector3.UnitZ,Direction);
        }
    }
}
