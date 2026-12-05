using System.Numerics;
namespace AIGameEngine.Runtime.Portable;
internal struct DirectionalShadowProjection{
    internal readonly record struct MeshBounds(Vector3 Center,Vector3 Extent);
    private readonly Vector3 Right,Up,Forward;
    private Vector3 Low,High;
    internal DirectionalShadowProjection(Vector3 TowardLight,Vector3 WorldUp,Vector3 WorldRight){
        this.Forward=-TowardLight;
        Vector3 Seed;
        if(MathF.Abs(Vector3.Dot(WorldUp,this.Forward))<.95f){
            Seed=WorldUp;
        }else{
            Seed=WorldRight;
        }
        this.Right=Vector3.Normalize(Vector3.Cross(Seed,this.Forward));
        this.Up=Vector3.Cross(this.Forward,this.Right);
        this.Low=new(float.PositiveInfinity);
        this.High=new(float.NegativeInfinity);
    }
    internal void Include(in Matrix4x4 Pose,MeshBounds Bounds){
        var Center=Vector3.Transform(Bounds.Center,Pose);
        var X=new Vector3(Pose.M11,Pose.M12,Pose.M13);
        var Y=new Vector3(Pose.M21,Pose.M22,Pose.M23);
        var Z=new Vector3(Pose.M31,Pose.M32,Pose.M33);
        Vector3 Project(Vector3 Value,Vector3 Right,Vector3 Up,Vector3 Forward)=>
            new(Vector3.Dot(Value,Right),Vector3.Dot(Value,Up),Vector3.Dot(Value,Forward));
        var Middle=Project(Center,this.Right,this.Up,this.Forward);
        var Radius=Vector3.Abs(Project(X,this.Right,this.Up,this.Forward))*Bounds.Extent.X+
            Vector3.Abs(Project(Y,this.Right,this.Up,this.Forward))*Bounds.Extent.Y+
            Vector3.Abs(Project(Z,this.Right,this.Up,this.Forward))*Bounds.Extent.Z;
        this.Low=Vector3.Min(this.Low,Middle-Radius);
        this.High=Vector3.Max(this.High,Middle+Radius);
    }
    internal(Matrix4x4 Projection,float Bias)Finish(float BiasMeters){
        // フィルターの足幅を見越して、境界の各方向を1メートル広げる。
        var Span=this.High-this.Low+new Vector3(2);
        var R=this.Right*(2/Span.X);
        var U=this.Up*(2/Span.Y);
        var F=this.Forward/Span.Z;
        var Projection=new Matrix4x4(R.X,U.X,F.X,0,R.Y,U.Y,F.Y,0,R.Z,U.Z,F.Z,0,
            -(this.Low.X+this.High.X)/Span.X,-(this.Low.Y+this.High.Y)/Span.Y,(1-this.Low.Z)/Span.Z,1);
        return(Projection,BiasMeters/Span.Z);
    }
}
