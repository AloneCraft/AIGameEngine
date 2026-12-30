// 近くの面までの距離。エンジンが間接光のために作る距離の場（細かい段から粗い段まで 4 枚の立体の画像）を読む。
Texture3D<float> UeDistanceLevels[4] : register(t0, space2);
// 描画の座標[m]から、いちばん近い面までの距離[m]。どの段も、升 4 個分より遠い所は、その長さで頭打ちになっている。
float UeDistanceAt(float3 position, out float stride)
{
    uint count = (uint)ProgramRows[4].x;
    float best = 1000.0;
    stride = 1.0;
    [loop] for (uint level = 0u; level < count; level++)
    {
        float4 scale = ProgramRows[5u + level];     // 升の大きさ、頭打ちの長さ、升の数、1/升の数
        float3 grid = (position - ProgramRows[9u + level].xyz) / scale.x;
        if (any(grid < 1.0) || any(grid > scale.z - 1.0)) { continue; }
        best = UeDistanceLevels[NonUniformResourceIndex(level)].SampleLevel(LinearSampler, (ProgramRows[13u + level].xyz + grid) * scale.w, 0);
        stride = scale.x;
        if (best < scale.y * 0.98) { break; }
    }
    return best;
}
float UeNearestDistance(UeParameters p, float3 at)
{
    float stride;
    return UeDistanceAt(EngineAxis(at) * 0.01 - p.Input.Origin, stride) * 100.0;
}
// 面から離れる向き。長さは、距離の変わり方の急さ（ふつうは 1）。
float3 UeNearestDirection(UeParameters p, float3 at)
{
    float3 position = EngineAxis(at) * 0.01 - p.Input.Origin;
    float stride, unused;
    UeDistanceAt(position, stride);
    float3 slope = float3(
        UeDistanceAt(position + float3(stride, 0.0, 0.0), unused) - UeDistanceAt(position - float3(stride, 0.0, 0.0), unused),
        UeDistanceAt(position + float3(0.0, stride, 0.0), unused) - UeDistanceAt(position - float3(0.0, stride, 0.0), unused),
        UeDistanceAt(position + float3(0.0, 0.0, stride), unused) - UeDistanceAt(position - float3(0.0, 0.0, stride), unused));
    return UeAxis(slope) / (2.0 * stride);
}
