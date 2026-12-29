using System.Numerics;

namespace AIGameEngine.Rendering;

/// <summary>スカラーの式と定数は Common/LogEncoding.hlsli から生成する。</summary>
public static partial class LogEncoding {
    public const float SceneColorLogScale=AIGE_SCENE_COLOR_LOG_SCALE;
    public const float NormalizedSceneColorLogMax=AIGE_NORMALIZED_LOG_MAX;
    public static Vector3 EncodeSceneColor(Vector3 Linear)=>new(
        EncodeSceneChannel(Linear.X),EncodeSceneChannel(Linear.Y),EncodeSceneChannel(Linear.Z));
    public static Vector4 EncodeSceneColor(Vector4 Linear)=>new(EncodeSceneColor(new Vector3(Linear.X,Linear.Y,Linear.Z)),Linear.W);
    public static Vector3 DecodeSceneColor(Vector3 Encoded)=>new(
        DecodeSceneChannel(Encoded.X),DecodeSceneChannel(Encoded.Y),DecodeSceneChannel(Encoded.Z));
    public static Vector3 DecodeNormalizedSceneColor(Vector3 Encoded)=>new(
        DecodeNormalizedSceneChannel(Encoded.X),DecodeNormalizedSceneChannel(Encoded.Y),DecodeNormalizedSceneChannel(Encoded.Z));
    public static float EncodeShadowDepth(float Depth)=>EncodeLogShadow(Depth);
    public static float DecodeShadowDepth(float Depth)=>DecodeLogShadow(Depth);
}
