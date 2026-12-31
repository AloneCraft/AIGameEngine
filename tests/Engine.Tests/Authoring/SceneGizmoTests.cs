using System.Drawing;
using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Contracts;
using AIGameEngine.Editor;

namespace AIGameEngine.Authoring.Tests;

public sealed class SceneGizmoTests{
    private static SceneGizmo Make(string Mode,float Yaw=0,float Pitch=0,bool ViewSpace=false){
        const string Json="""
            {"root":{"id":"box","name":"Box","components":[{"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":0,"U":0,"F":0},"Rotation":{"EulerRuf":{"R":0,"U":0,"F":0}},"Scale":{"R":1,"U":1,"F":1}}}],"children":[]}}
            """;
        var Orientation=Quaternion.CreateFromYawPitchRoll(Yaw,Pitch,0);
        var Eye=Vector3.Transform(new Vector3(0,0,-6),Orientation);
        var Camera=new RenderPreviewCamera{
            Position=[Eye.X,Eye.Y,Eye.Z],
            Rotation=[Orientation.X,Orientation.Y,Orientation.Z,Orientation.W],
            FovYRadians=2*MathF.Atan(.5f),NearZ=.04f,FarZ=10000,
        };
        var Gizmo=new SceneGizmo(new Document("Scenes/Test.json",Json,"r1"),new Size(1000,800),Camera){Mode=Mode,ViewSpace=ViewSpace};
        Gizmo.Select("box");
        return Gizmo;
    }

    private static Point ToPoint(Vector2 P)=>new((int)MathF.Round(P.X),(int)MathF.Round(P.Y));

    [Fact,Trait("Category","Unit")]public void PlaneMoveChangesTwoAxesOnly(){
        var Gizmo=Make("Position",Yaw:.4f,Pitch:.45f);
        var Grab=ToPoint(Gizmo.GrabPoint(3)!.Value); // RF (0,2), 法線 U(1)
        Assert.True(Gizmo.TryBeginAxis(Grab));
        Assert.Equal(3,Gizmo.Active);
        var Edit=Gizmo.PointerUp(new Point(Grab.X+60,Grab.Y-40));
        Assert.NotNull(Edit);
        var R=Edit!.Value.Value.GetProperty("R").GetDouble();
        var U=Edit.Value.Value.GetProperty("U").GetDouble();
        var F=Edit.Value.Value.GetProperty("F").GetDouble();
        Assert.Equal(0,U,6);
        Assert.True(Math.Abs(R)>0.01&&Math.Abs(F)>0.01);
    }

    [Fact,Trait("Category","Unit")]public void FlatViewMovesByPicturePixels(){
        //平行投影では、奥行きによらず、画面の割合と写す高さで動く量が決まる
        const string Json="""
            {"root":{"id":"box","name":"Box","components":[{"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":0,"U":0,"F":0},"Rotation":{"EulerRuf":{"R":0,"U":0,"F":0}},"Scale":{"R":1,"U":1,"F":1}}}],"children":[]}}
            """;
        foreach(var Away in new[]{6f,200f}){
            var Camera=new RenderPreviewCamera{Position=[0,0,-Away],Rotation=[0,0,0,1],FovYRadians=2*MathF.Atan(.5f),NearZ=.04f,FarZ=10000};
            var Gizmo=new SceneGizmo(new Document("Scenes/Test.json",Json,"r1"),new Size(1000,800),Camera){Mode="Position"};
            Gizmo.SetView(Camera,new Size(1000,800),10);
            Gizmo.Select("box");
            var Grab=ToPoint(Gizmo.GrabPoint(0)!.Value);
            Assert.True(Gizmo.TryBeginAxis(Grab));
            //真横を向いた板は軸と重なるが、軸の方をつかむ
            Assert.Equal(0,Gizmo.Active);
            var Edit=Gizmo.PointerUp(new Point(Grab.X+80,Grab.Y));
            Assert.Equal(1,Edit!.Value.Value.GetProperty("R").GetDouble(),2);
            Assert.Equal(0,Edit.Value.Value.GetProperty("U").GetDouble(),6);
        }
    }

    [Fact,Trait("Category","Unit")]public void ScaleCenterCubeScalesAllAxes(){
        var Gizmo=Make("Scale",Yaw:.3f,Pitch:.3f);
        var Grab=ToPoint(Gizmo.GrabPoint(6)!.Value);
        Assert.True(Gizmo.TryBeginAxis(Grab));
        Assert.Equal(6,Gizmo.Active);
        var Edit=Gizmo.PointerUp(new Point(Grab.X+50,Grab.Y-25));
        Assert.NotNull(Edit);
        var R=Edit!.Value.Value.GetProperty("R").GetDouble();
        var U=Edit.Value.Value.GetProperty("U").GetDouble();
        var F=Edit.Value.Value.GetProperty("F").GetDouble();
        Assert.True(R>1.1);
        Assert.Equal(R,U,5);
        Assert.Equal(R,F,5);
    }

    [Fact,Trait("Category","Unit")]public void ScalePlaneChangesTwoAxes(){
        var Gizmo=Make("Scale",Yaw:.3f,Pitch:.4f);
        var Grab=ToPoint(Gizmo.GrabPoint(5)!.Value); // UR (1,0), 法線 F(2)
        Assert.True(Gizmo.TryBeginAxis(Grab));
        Assert.Equal(5,Gizmo.Active);
        var Edit=Gizmo.PointerUp(new Point(Grab.X+60,Grab.Y-60));
        Assert.NotNull(Edit);
        var R=Edit!.Value.Value.GetProperty("R").GetDouble();
        var U=Edit.Value.Value.GetProperty("U").GetDouble();
        var F=Edit.Value.Value.GetProperty("F").GetDouble();
        Assert.Equal(1.0,F,6);
        Assert.True(R>1.05);
        Assert.Equal(R,U,5);
    }

    [Fact,Trait("Category","Unit")]public void TwoAxisRotationCornerTurnsTwoAxes(){
        var Gizmo=Make("Rotation",Yaw:.5f,Pitch:.4f);
        var Grab=ToPoint(Gizmo.GrabPoint(3)!.Value); // RF 2 軸回転コーナー
        Assert.True(Gizmo.TryBeginAxis(Grab));
        Assert.Equal(3,Gizmo.Active);
        Gizmo.PointerMove(new Point(Grab.X+40,Grab.Y-30));
        Assert.True(MathF.Abs(Gizmo.Turned)>0.1f);
        Assert.True(MathF.Abs(Gizmo.Turned2)>0.1f);
        Assert.NotNull(Gizmo.Edit());
    }

    [Fact,Trait("Category","Unit")]public void ViewSpaceMoveHasZeroDepthDelta(){
        var Gizmo=Make("Position",Yaw:.6f,Pitch:.35f,ViewSpace:true);
        var Grab=ToPoint(Gizmo.GrabPoint(6)!.Value);
        Assert.True(Gizmo.TryBeginAxis(Grab));
        Assert.Equal(6,Gizmo.Active);
        Gizmo.PointerMove(new Point(Grab.X+70,Grab.Y-45));
        var Shift=Gizmo.Shift;
        Assert.True(Shift.Length()>0.05f);
        // 視点の奥行軸（ViewForward）成分は厳密に 0。
        Assert.Equal(0,Vector3.Dot(Shift,Gizmo.ViewForward),4);
        Assert.NotNull(Gizmo.Edit());
    }

    [Fact,Trait("Category","Unit")]public void ViewSpaceRotationTurnsAroundViewForward(){
        var Gizmo=Make("Rotation",Yaw:.4f,Pitch:.2f,ViewSpace:true);
        var Start=Gizmo.GrabPoint(9);
        Assert.NotNull(Start);
        Assert.True(Gizmo.TryBeginAxis(ToPoint(Start!.Value)));
        Assert.Equal(9,Gizmo.Active);
        var End=ToPoint(new Vector2(Start.Value.X-40,Start.Value.Y-40));
        Gizmo.PointerMove(End);
        Assert.True(MathF.Abs(Gizmo.Turned)>0.05f);
        Assert.NotNull(Gizmo.Edit());
    }

    [Fact,Trait("Category","Unit")]public void InfiniteDragContinuesFarPastScreenEdge(){
        // 単軸移動：画面端よりはるかに大きい 5000px でも滑らかに移動する
        var Move=Make("Position",Yaw:.4f,Pitch:.2f);
        Assert.True(Move.TryBeginAxis(ToPoint(Move.GrabPoint(0)!.Value)));
        Move.PointerMoveInfinite(new Vector2(5000,0));
        var MoveEdit=Move.Edit();
        Assert.NotNull(MoveEdit);
        Assert.True(Math.Abs(MoveEdit!.Value.Value.GetProperty("R").GetDouble())>5);

        // 2 軸平面移動（RF）：法線軸 U を 0 に保ったまま無限に移動する
        var Plane=Make("Position",Yaw:.4f,Pitch:.45f);
        Assert.True(Plane.TryBeginAxis(ToPoint(Plane.GrabPoint(3)!.Value)));
        Plane.PointerMoveInfinite(new Vector2(3000,-2000));
        var PlaneEdit=Plane.Edit();
        Assert.NotNull(PlaneEdit);
        Assert.Equal(0,PlaneEdit!.Value.Value.GetProperty("U").GetDouble(),5);
        Assert.True(Math.Abs(PlaneEdit.Value.Value.GetProperty("R").GetDouble())>2);
        Assert.True(Math.Abs(PlaneEdit.Value.Value.GetProperty("F").GetDouble())>2);

        // 単軸回転：大きく直線ドラッグしても複数周まで回転できる
        var Rot=Make("Rotation",Yaw:.4f,Pitch:.3f);
        Assert.True(Rot.TryBeginAxis(ToPoint(Rot.GrabPoint(1)!.Value)));
        Rot.PointerMoveInfinite(new Vector2(4000,0));
        Assert.True(MathF.Abs(Rot.Turned)>MathF.Tau);
    }
}
