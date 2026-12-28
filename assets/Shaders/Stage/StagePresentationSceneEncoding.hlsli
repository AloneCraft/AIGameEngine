float EncodeOrthographicDepth(float deviceDepth);

float EncodeShadowDepth(float deviceDepth)
{
   return EncodeComparisonDepth(saturate(deviceDepth));
}
float DecodeShadowDepth(float storedDepth)
{
   return exp2(storedDepth) - 1.0;
}