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
