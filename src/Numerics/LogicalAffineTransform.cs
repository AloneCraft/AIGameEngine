namespace CSharpGameEngine.Numerics;

public readonly record struct LogicalAffineTransform(
    Logical.Vector3 RAxis,Logical.Vector3 UAxis,Logical.Vector3 FAxis,Logical.Vector3 Translation) {
    public static LogicalAffineTransform Identity=>new(Logical.Vector3.UnitR,Logical.Vector3.UnitU,Logical.Vector3.UnitF,Logical.Vector3.Zero);

    public static bool TryCreateTrs(Logical.Vector3 Position,LogicalQuaternion Rotation,Logical.Vector3 Scale,out LogicalAffineTransform Result){
        var Pose=new Space<LogicalScalar>.Transform(new(Position.R,Position.U,Position.F),
            new(Rotation.R,Rotation.U,Rotation.F,Rotation.W),new(Scale.R,Scale.U,Scale.F));
        var Success=Space<LogicalScalar>.TryCreateAffineTransform<ProfileScalarMath>(Pose,out var Affine);
        Result=Success?FromAffine(Affine):default;
        return Success;
    }

    public bool TryTransformPoint(Logical.Vector3 Point,out Logical.Vector3 Result){
        var Success=this.ToAffine().TryTransformPoint<ProfileScalarMath>(new(Point.R,Point.U,Point.F),out var Value);
        Result=Success?new(Value.R,Value.U,Value.F):default;
        return Success;
    }

    public bool TryTransformVector(Logical.Vector3 Vector,out Logical.Vector3 Result){
        var Success=this.ToAffine().TryTransformVector<ProfileScalarMath>(new(Vector.R,Vector.U,Vector.F),out var Value);
        Result=Success?new(Value.R,Value.U,Value.F):default;
        return Success;
    }

    [CSharpGameEngine.Contracts.ExternalNumericAdapter]
    public bool TryCreateCameraRelativeMatrix(Logical.Vector3 CameraOrigin,out System.Numerics.Matrix4x4 Matrix)=>
        CSharpGameEngine.Rendering.Rendering<LogicalScalar>.TryCreateCameraRelativeMatrix<ProfileScalarMath>(
            this.ToAffine(),new(CameraOrigin.R,CameraOrigin.U,CameraOrigin.F),out Matrix);

    public static bool TryMultiply(LogicalAffineTransform Left,LogicalAffineTransform Right,out LogicalAffineTransform Result){
        if(Right==Identity){Result=Left;return true;}
        if(Left==Identity){Result=Right;return true;}
        var Success=Left.ToAffine().TryThen<ProfileScalarMath>(Right.ToAffine(),out var Value);
        Result=Success?FromAffine(Value):default;
        return Success;
    }

    internal Space<LogicalScalar>.AffineTransform ToAffine()=>new(
        new(this.RAxis.R,this.RAxis.U,this.RAxis.F),new(this.UAxis.R,this.UAxis.U,this.UAxis.F),
        new(this.FAxis.R,this.FAxis.U,this.FAxis.F),new(this.Translation.R,this.Translation.U,this.Translation.F));

    private static LogicalAffineTransform FromAffine(in Space<LogicalScalar>.AffineTransform Value)=>new(
        new(Value.RAxis.R,Value.RAxis.U,Value.RAxis.F),new(Value.UAxis.R,Value.UAxis.U,Value.UAxis.F),
        new(Value.FAxis.R,Value.FAxis.U,Value.FAxis.F),new(Value.Translation.R,Value.Translation.U,Value.Translation.F));
}
