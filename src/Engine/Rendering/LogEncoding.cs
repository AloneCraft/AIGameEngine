using System.Numerics;

namespace AIGameEngine.Rendering;

/// <summary>
/// 3D シーンの対数 HDR 色および対数深度符号化の単一正本。
/// <c>assets/Shaders/Common/LogEncoding.hlsli</c> と同一の係数・数式を維持し、
/// CPU/GPU・全バックエンド間で同じ変換境界を保証する。
/// </summary>
public static class LogEncoding {
    /// <summary>シーンカラー対数符号化のスケール係数（<c>log2(1 + 256 * L)</c>）。</summary>
    public const float SceneColorLogScale=256f;

    /// <summary>正規化バッファ（Android OpenGL ES など）における対数 HDR 最大値。</summary>
    public const float NormalizedSceneColorLogMax=16f;

    /// <summary>線形 HDR 色（RGB）を対数表現へ符号化する。負値は 0 にクランプする。</summary>
    public static Vector3 EncodeSceneColor(Vector3 LinearRgb)=>new(
        MathF.Log2(1f+SceneColorLogScale*MathF.Max(0f,LinearRgb.X)),
        MathF.Log2(1f+SceneColorLogScale*MathF.Max(0f,LinearRgb.Y)),
        MathF.Log2(1f+SceneColorLogScale*MathF.Max(0f,LinearRgb.Z)));

    /// <summary>線形 HDR 色（RGBA）の RGB を対数表現へ符号化し、アルファをそのまま保持する。</summary>
    public static Vector4 EncodeSceneColor(Vector4 LinearRgba){
        var Encoded=EncodeSceneColor(new Vector3(LinearRgba.X,LinearRgba.Y,LinearRgba.Z));
        return new Vector4(Encoded.X,Encoded.Y,Encoded.Z,LinearRgba.W);
    }

    /// <summary>対数表現されたシーンカラー（RGB）を線形 HDR 色へ復号する。</summary>
    public static Vector3 DecodeSceneColor(Vector3 EncodedRgb)=>new(
        (MathF.Pow(2f,EncodedRgb.X)-1f)/SceneColorLogScale,
        (MathF.Pow(2f,EncodedRgb.Y)-1f)/SceneColorLogScale,
        (MathF.Pow(2f,EncodedRgb.Z)-1f)/SceneColorLogScale);

    /// <summary>単一チャンネルの線形 HDR 値を正規化対数空間 <c>[0, 1]</c> へ符号化する。</summary>
    public static float EncodeNormalizedSceneChannel(float LinearValue)=>
        MathF.Log2(1f+SceneColorLogScale*MathF.Max(0f,LinearValue))/NormalizedSceneColorLogMax;

    /// <summary>正規化対数空間 <c>[0, 1]</c> の単一チャンネル値を線形 HDR 値へ復号する。</summary>
    public static float DecodeNormalizedSceneChannel(float NormalizedValue)=>
        (MathF.Pow(2f,NormalizedValue*NormalizedSceneColorLogMax)-1f)/SceneColorLogScale;

    /// <summary>正規化対数空間の RGB を線形 HDR 色へ復号する。</summary>
    public static Vector3 DecodeNormalizedSceneColor(Vector3 NormalizedRgb)=>new(
        DecodeNormalizedSceneChannel(NormalizedRgb.X),
        DecodeNormalizedSceneChannel(NormalizedRgb.Y),
        DecodeNormalizedSceneChannel(NormalizedRgb.Z));

    /// <summary>線形深度 <c>z ∈ [0, 1]</c> を対数シャドウ深度 <c>log2(1 + clamp(z, 0, 1))</c> へ符号化する。</summary>
    public static float EncodeShadowDepth(float LinearDepth)=>MathF.Log2(1f+Math.Clamp(LinearDepth,0f,1f));

    /// <summary>対数シャドウ深度を線形深度へ復号する。</summary>
    public static float DecodeShadowDepth(float EncodedDepth)=>MathF.Pow(2f,EncodedDepth)-1f;

    /// <summary>比較用対数深度 <c>max(z, log2(1 + z))</c> を評価する。</summary>
    public static float EncodeComparisonDepth(float LinearDepth)=>MathF.Max(LinearDepth,MathF.Log2(1f+LinearDepth));
}
