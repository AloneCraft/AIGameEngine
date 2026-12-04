namespace CSharpGameEngine.Numerics;

/// <summary>Right、Up、Forward の軸を持つ論理空間の値型。各フィールドは同じ数値型を使用する。</summary>
public static partial class Space<T> where T:unmanaged {
    /// <summary>同じ参照座標系の点について、保存型のまま原点との差を求める。</summary>
    public static bool TryRelativeTo<TMath>(Position Point,Position Origin,out Vector3 Relative)
        where TMath:struct,IScalarMath<T> {
        Relative=default;
        if(!TMath.TrySubtract(Point.R,Origin.R,out var R)
            ||!TMath.TrySubtract(Point.U,Origin.U,out var U)
            ||!TMath.TrySubtract(Point.F,Origin.F,out var F)){ return false; }

        Relative=new Vector3(R,U,F);
        return true;
    }

    /// <summary>同じ参照座標系の位置を減算してから、描画用の単精度ベクトルへ変換する。</summary>
    [CSharpGameEngine.Contracts.ExternalNumericAdapter]
    public static bool TryProjectRelativeToSingle<TMath>(Position Point,Position Origin,out System.Numerics.Vector3 Relative)
        where TMath:struct,IScalarMath<T> {
        Relative=default;
        if(!TryProjectAxis<TMath>(Point.R,Origin.R,out var R)
            ||!TryProjectAxis<TMath>(Point.U,Origin.U,out var U)
            ||!TryProjectAxis<TMath>(Point.F,Origin.F,out var F)){return false;}
        Relative=new(R,U,F);
        return true;
    }

    [CSharpGameEngine.Contracts.ExternalNumericAdapter]
    private static bool TryProjectAxis<TMath>(T Point,T Origin,out float Result) where TMath:struct,IScalarMath<T> {
        if(TMath.TrySubtract(Point,Origin,out var Delta)){return TMath.TryToSingle(Delta,out Result);}
        Result=default;
        if(TMath.FixedFractionBits<0){return false;}
        var WideDelta=TMath.ReadFixedInteger(Point)-TMath.ReadFixedInteger(Origin);
        return WideDelta.TryToSingle(TMath.FixedFractionBits,out Result);
    }

    public struct Position(T R,T U,T F) {
        public T R=R;
        public T U=U;
        public T F=F;
    }

    public struct Vector3(T R,T U,T F) {
        public T R=R;
        public T U=U;
        public T F=F;
    }

    public struct Rotation(T R,T U,T F,T W) {
        public T R=R;
        public T U=U;
        public T F=F;
        public T W=W;
    }

    public struct Scale(T R,T U,T F) {
        public T R=R;
        public T U=U;
        public T F=F;
    }

    public struct Transform(Position Position,Rotation Rotation,Scale Scale) {
        public Position Position=Position;
        public Rotation Rotation=Rotation;
        public Scale Scale=Scale;
    }

    public struct Ray(Position Origin,Vector3 Direction) {
        public Position Origin=Origin;
        public Vector3 Direction=Direction;
    }

    public struct Aabb(Position Min,Position Max) {
        public Position Min=Min;
        public Position Max=Max;
    }
}
