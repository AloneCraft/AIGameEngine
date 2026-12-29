float EncodeOrthographicDepth(float deviceDepth);

float EncodeShadowDepth(float deviceDepth)
{
    return EncodeLogShadow(deviceDepth);
}
float DecodeShadowDepth(float storedDepth)
{
    return DecodeLogShadow(storedDepth);
}
