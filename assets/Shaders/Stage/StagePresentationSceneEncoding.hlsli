float EncodeOrthographicDepth(float deviceDepth);

float EncodeShadowDepth(float deviceDepth)
{
    return EncodeLogShadow(deviceDepth);
}
float DecodeShadowDepth(float storedDepth)
{
    return DecodeLogShadow(storedDepth);
}
// 影の置き場の大きさと、枠の 1 辺の画素の数。置き場の幅は 4096 で、枠は正方形なので、枠の UV の大きさから求まる。
// 高さは、段付きの影を細かくしたときだけ 4096 より大きくなる（DirectionalShadowCascades.AtlasHeightPixels）。
float2 ShadowAtlasExtent(float4 uvScaleOffset)
{
    return float2(4096.0, round(4096.0 * uvScaleOffset.x / uvScaleOffset.y));
}
float ShadowTileExtent(float4 uvScaleOffset)
{
    return 4096.0 * uvScaleOffset.x;
}
