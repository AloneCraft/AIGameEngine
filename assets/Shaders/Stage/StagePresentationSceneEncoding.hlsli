float EncodeOrthographicDepth(float deviceDepth);

float EncodeShadowDepth(float deviceDepth)
{
    float z = saturate(deviceDepth);
    return max(z, log2(1.0 + z));
}
float DecodeShadowDepth(float storedDepth)
{
    return exp2(storedDepth) - 1.0;
}
