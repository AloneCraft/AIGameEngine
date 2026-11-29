using System.Numerics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Rendering;

/// <summary>型付きの論理空間から、描画バックエンドに渡すカメラ相対値を作る。</summary>
public static partial class Rendering<T> where T:unmanaged {
    /// <summary>同じ参照座標枠でカメラ原点を引き、描画用のアフィン行列へ変換する。カメラの向きはビュー行列で適用する。</summary>
    [ExternalNumericAdapter]
    public static bool TryCreateCameraRelativeMatrix<TMath>(in Space<T>.AffineTransform Object,
        in Space<T>.Position CameraOrigin,out Matrix4x4 Matrix) where TMath:struct,IScalarMath<T> {
        Matrix=default;
        return Space<T>.TryProjectRelativeToSingle<TMath>(Object.Translation,CameraOrigin,out var Relative)
            &&TryCreateRelativeMatrix<TMath>(Object,Relative,out Matrix);
    }

    [ExternalNumericAdapter]
    internal static bool TryCreateRelativeMatrix<TMath>(in Space<T>.AffineTransform Object,
        in Vector3 Relative,out Matrix4x4 Matrix) where TMath:struct,IScalarMath<T> {
        Matrix=default;
        if(!TryProjectAxis<TMath>(Object.RAxis,out var R)
            ||!TryProjectAxis<TMath>(Object.UAxis,out var U)
            ||!TryProjectAxis<TMath>(Object.FAxis,out var F)){return false;}
        Matrix=new(
            R.X,R.Y,R.Z,0f,
            U.X,U.Y,U.Z,0f,
            F.X,F.Y,F.Z,0f,
            Relative.X,Relative.Y,Relative.Z,1f);
        return true;
    }

    [ExternalNumericAdapter]
    private static bool TryProjectAxis<TMath>(in Space<T>.Vector3 Axis,out Vector3 Result) where TMath:struct,IScalarMath<T> {
        Result=default;
        if(!TMath.TryToSingle(Axis.R,out var R)||!TMath.TryToSingle(Axis.U,out var U)||!TMath.TryToSingle(Axis.F,out var F)
            ||!float.IsFinite(R)||!float.IsFinite(U)||!float.IsFinite(F)){return false;}
        Result=new(R,U,F);
        return true;
    }
}
