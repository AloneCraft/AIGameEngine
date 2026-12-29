using System.Numerics;
using CSharpGameEngine.Runtime.Windows;

namespace CSharpGameEngine.Runtime.Android;

internal static class AndroidViewCull {
    internal static bool Outside(in Matrix4x4 Pose,DirectionalShadowProjection.MeshBounds Bounds,float LensX,float LensY,float Near,bool Parallel=false){
        if(!(LensX>0)||!(LensY>0)||!(Near>0)){return false;}
        var X=Vector3.Abs(new Vector3(Pose.M11,Pose.M12,Pose.M13));
        var Y=Vector3.Abs(new Vector3(Pose.M21,Pose.M22,Pose.M23));
        var Z=Vector3.Abs(new Vector3(Pose.M31,Pose.M32,Pose.M33));
        var Center=Vector3.Transform(Bounds.Center,Pose);
        var Radius=X*Bounds.Extent.X+Y*Bounds.Extent.Y+Z*Bounds.Extent.Z;
        // CPU と GPU で変換の丸めが異なるため、各項の大きさから余裕を取る。
        var Magnitude=Vector3.Abs(Bounds.Center)+Bounds.Extent;
        var Margin=(X*Magnitude.X+Y*Magnitude.Y+Z*Magnitude.Z+Vector3.Abs(Pose.Translation)+Vector3.One)*2e-6f;
        Radius+=Margin;
        var Forward=Center.Z+Radius.Z;
        // 正投影では、画面に入る幅が奥行きによらない。
        var Edge=Forward;
        if(Parallel){Edge=1;}
        return Forward<Near || (MathF.Abs(Center.X)-Radius.X)*LensX>Edge ||
            (MathF.Abs(Center.Y)-Radius.Y)*LensY>Edge;
    }
}
