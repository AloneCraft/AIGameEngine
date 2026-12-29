float4 EncodeSceneColor(float4 linearColor)
{
    return float4(log2(1.0 + 256.0 * max(0.0, linearColor.rgb)), linearColor.a);
}
float3 DecodeSceneColor(float3 encoded)
{
    return (exp2(encoded) - 1.0) / 256.0;
}
#line 1
