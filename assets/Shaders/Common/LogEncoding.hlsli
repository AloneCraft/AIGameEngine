#ifndef AIGE_LOG_ENCODING_HLSLI
#define AIGE_LOG_ENCODING_HLSLI

// 3D シーンの対数 HDR 色・対数深度符号化の HLSL 単一正本。
// C# 側の AIGameEngine.Rendering.LogEncoding と同一の数式・定数を維持する。
static const float AIGE_SCENE_COLOR_LOG_SCALE = 256.0;

float3 EncodeSceneColor3(float3 linearRgb)
{
    return log2(1.0 + AIGE_SCENE_COLOR_LOG_SCALE * max(0.0, linearRgb));
}

float4 EncodeSceneColor(float4 linearColor)
{
    return float4(EncodeSceneColor3(linearColor.rgb), linearColor.a);
}

float3 DecodeSceneColor(float3 encoded)
{
    return (exp2(encoded) - 1.0) / AIGE_SCENE_COLOR_LOG_SCALE;
}

float EncodeComparisonDepth(float linearDepth)
{
    return max(linearDepth, log2(1.0 + linearDepth));
}

#endif
