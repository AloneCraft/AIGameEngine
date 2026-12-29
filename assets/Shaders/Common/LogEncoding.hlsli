#ifndef AIGE_LOG_ENCODING_HLSLI
#define AIGE_LOG_ENCODING_HLSLI

// Scalar formulas are shared with LogEncodingGenerator. Keep one expression per line.
static const float AIGE_SCENE_COLOR_LOG_SCALE = 256.0f;
static const float AIGE_NORMALIZED_LOG_MAX = 16.0f;
float EncodeSceneChannel(float x) { return log2(1.0f + AIGE_SCENE_COLOR_LOG_SCALE * max(0.0f, x)); }
float DecodeSceneChannel(float x) { return (exp2(x) - 1.0f) / AIGE_SCENE_COLOR_LOG_SCALE; }
float EncodeNormalizedSceneChannel(float x) { return EncodeSceneChannel(x) / AIGE_NORMALIZED_LOG_MAX; }
float DecodeNormalizedSceneChannel(float x) { return DecodeSceneChannel(x * AIGE_NORMALIZED_LOG_MAX); }
float EncodeComparisonDepth(float x) { return max(x, log2(1.0f + x)); }
float EncodeLogShadow(float x) { return EncodeComparisonDepth(saturate(x)); }
float DecodeLogShadow(float x) { return exp2(x) - 1.0f; }

float3 EncodeSceneColor3(float3 c)
{
    return float3(EncodeSceneChannel(c.x), EncodeSceneChannel(c.y), EncodeSceneChannel(c.z));
}
float4 EncodeSceneColor(float4 c)
{
    return float4(EncodeSceneColor3(c.rgb), c.a);
}
float3 DecodeSceneColor(float3 c)
{
    return float3(DecodeSceneChannel(c.x), DecodeSceneChannel(c.y), DecodeSceneChannel(c.z));
}
#endif
