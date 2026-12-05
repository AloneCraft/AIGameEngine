using System.Numerics;
namespace AIGameEngine.Engine.Rendering;
/// <summary>ビューの投影が指定する深度符号化方式。</summary>
public enum RenderDepthEncoding:byte{
    OrthographicLogarithmic=0,
    Logarithmic=1,
    Observer=2,
}
/// <summary>検証済みの L4 深度パケット。透視投影は視点からの距離、正投影は近平面からの距離を対数化する。</summary>
public readonly record struct RenderViewDepth{
    private RenderViewDepth(RenderDepthEncoding Encoding,RadialDepthProjection Projection,Vector4 Packet0,Vector4 Packet1){
        this.Encoding=Encoding;
        this.Projection=Projection;
        this.Packet0=Packet0;
        this.Packet1=Packet1;
        this.IsValid=true;
    }
    public bool IsValid{get;}
    public RenderDepthEncoding Encoding{get;}
    public RadialDepthProjection Projection{get;}
    public Vector4 Packet0{get;}
    public Vector4 Packet1{get;}
    public static RenderViewDepth ForPerspective(in RadialDepthProjection Projection,bool ConservativeRasterDepth=true){
        ValidateProjection(Projection);
        Vector4 前の値=LogarithmicPacket(RenderDepthEncoding.Logarithmic,Projection);
        float 選んだ値;
        if(ConservativeRasterDepth){
            選んだ値=1f;
        }else{
            選んだ値=0f;
        }
        return new(RenderDepthEncoding.Logarithmic,Projection,前の値,new Vector4(0f,0f,0f,選んだ値));
    }
    public static RenderViewDepth ForOrthographic(in Matrix4x4 ViewProjection){
        if(!IsFinite(ViewProjection)||RadialDepthProjection.IsPerspective(ViewProjection)||ViewProjection.M44==0f
            ||!Matrix4x4.Invert(ViewProjection,out var Inverse)||!IsFinite(Inverse)){
            throw new ArgumentException("Orthographic view depth requires a finite orthographic projection.",nameof(ViewProjection));
        }
        var Z=new Vector3(ViewProjection.M13,ViewProjection.M23,ViewProjection.M33)/ViewProjection.M44;
        var Scale=MathF.Max(MathF.Abs(Z.X),MathF.Max(MathF.Abs(Z.Y),MathF.Abs(Z.Z)));
        float Slope;
        if(Scale>0f){
            Slope=Scale*(Z/Scale).Length();
        }else{
            Slope=0f;
        }
        var Range=1f/Slope;
        var InverseMaximum=1f/RadialDepthCurve.Log2OnePlus(Range);
        if(!(float.IsFinite(Range)&&Range>0f&&float.IsFinite(InverseMaximum)&&InverseMaximum>0f)){
            throw new ArgumentException("Orthographic depth must have a finite nonzero range.",nameof(ViewProjection));
        }
        return new(RenderDepthEncoding.OrthographicLogarithmic,default,new Vector4(0f,Range,InverseMaximum,0f),Vector4.Zero);
    }
    public static RenderViewDepth ForObserver(in RadialDepthProjection Projection,Vector3 Center){
        ValidateProjection(Projection);
        if(!float.IsFinite(Center.X)||!float.IsFinite(Center.Y)||!float.IsFinite(Center.Z)){
            throw new ArgumentException("An observer center must be finite.",nameof(Center));
        }
        return new(RenderDepthEncoding.Observer,Projection,LogarithmicPacket(RenderDepthEncoding.Observer,Projection),new Vector4(Center,0f));
    }
    private static Vector4 LogarithmicPacket(RenderDepthEncoding Encoding,in RadialDepthProjection Projection)=>
        new((float)Encoding,Projection.Curve.TransitionMeters,Projection.InverseMaximumG,Projection.FarDiscardDepth);
    private static void ValidateProjection(in RadialDepthProjection Projection){
        if(!(Projection.Curve.TransitionMeters>0f&&Projection.InverseMaximumG>0f&&float.IsFinite(Projection.InverseMaximumG)
            &&Projection.FarDiscardDepth>0f&&float.IsFinite(Projection.FarDiscardDepth))){
            throw new ArgumentException("Logarithmic view depth requires a validated physical projection.",nameof(Projection));
        }
    }
    private static bool IsFinite(in Matrix4x4 Matrix)=>
        float.IsFinite(Matrix.M11)&&float.IsFinite(Matrix.M12)&&float.IsFinite(Matrix.M13)&&float.IsFinite(Matrix.M14)
        &&float.IsFinite(Matrix.M21)&&float.IsFinite(Matrix.M22)&&float.IsFinite(Matrix.M23)&&float.IsFinite(Matrix.M24)
        &&float.IsFinite(Matrix.M31)&&float.IsFinite(Matrix.M32)&&float.IsFinite(Matrix.M33)&&float.IsFinite(Matrix.M34)
        &&float.IsFinite(Matrix.M41)&&float.IsFinite(Matrix.M42)&&float.IsFinite(Matrix.M43)&&float.IsFinite(Matrix.M44);
}
