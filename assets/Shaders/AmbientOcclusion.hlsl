// スクリーン空間アンビエントオクルージョン（ADR-0069）：物理的なシーン距離に対する Scalable Ambient Obscurance（McGuire ほか、2012年）
// を半解像度で計算し、その後、深度を考慮した分離可能なぼかしを適用します。Stage
// program は結果を間接光（sky light、GI、均一な ambient）だけに乗算します。
// Root signature（host が所有する StageAmbientOcclusion）：b0 AoCB、t0-t1 table（物理シーン距離の
// Texture2D<float>、blur source Texture2D<float>）、u0 table（出力の RWTexture2D<float>）。
// 位置は inverse
// view-projection から renderer のカメラ相対空間で再構築するため、任意の透視と正投影の行列で動作します。
cbuffer AoCB : register(b0)
{
    row_major float4x4 InverseViewProjection;
    float4 ViewDepthRow;       // view-projection の第4列：clip w（linear depth、透視のとき）= dot(float4(p, 1), row)
    float4 CameraPosition;     // カメラ相対の眼の xyz
    float4 AoParams;           // x = radius（m）、y = bias（m）、z = intensity、w = 1メートルあたりのピクセル数（透視では深度が単位値のとき、正投影ではどこでも）
    uint4 Pass;                // x = 0 AO、1 horizontal blur、2 vertical blur。yz = texture size
};
Texture2D<float> SceneDistance : register(t0);
Texture2D<float> BlurSource : register(t1);
RWTexture2D<float> Output : register(u0);

static const uint SampleCount = 12;
static const float SpiralTurns = 7.0;
static const int BlurRadius = 4;

float PhysicalDistance(int2 pixel)
{
    return SceneDistance.Load(int3(pixel, 0));
}

// 正投影か（画面のどこでも光線が平行か）。このとき逆行列の w の列は、平行移動の行を除いて 0 になる。
bool ParallelView()
{
    return all(float3(InverseViewProjection[0].w, InverseViewProjection[1].w, InverseViewProjection[2].w) == 0.0);
}
// 正投影の画素 ndc の、カメラから半径方向に distance だけ離れた点。光線はカメラを通らず、画面の位置だけ横へずれる。
float3 ParallelPosition(float2 ndc, float distance)
{
    float4 nearPoint = mul(float4(ndc, 0.0, 1.0), InverseViewProjection);
    float3 forward = normalize(InverseViewProjection[2].xyz);
    float3 offset = nearPoint.xyz / nearPoint.w - CameraPosition.xyz;
    float3 lateral = offset - forward * dot(offset, forward);
    return CameraPosition.xyz + lateral + forward * sqrt(max(distance * distance - dot(lateral, lateral), 0.0));
}
float3 ViewPosition(int2 pixel)
{
    float distance = PhysicalDistance(pixel);
    float2 ndc = ((float2)pixel + 0.5) / (float2)Pass.yz * 2.0 - 1.0;
    ndc.y = -ndc.y;
    float4 farPoint = mul(float4(ndc, 1.0, 1.0), InverseViewProjection);
    float3 farPosition = farPoint.xyz / farPoint.w;
    if (distance <= 0.0)
    {
        return farPosition;
    }
    if (ParallelView())
    {
        return ParallelPosition(ndc, distance);
    }
    float3 direction = normalize(farPosition - CameraPosition.xyz);
    return CameraPosition.xyz + direction * distance;
}

float LinearDepth(float3 position)
{
    if (ParallelView())
    {
        return dot(position - CameraPosition.xyz, normalize(InverseViewProjection[2].xyz));
    }
    return dot(float4(position, 1.0), ViewDepthRow);
}

float3 ReconstructNormal(int2 pixel, float3 center)
{
    int2 last = (int2)Pass.yz - 1;
    float3 right = ViewPosition(min(pixel + int2(1, 0), last)) - center;
    float3 left = center - ViewPosition(max(pixel - int2(1, 0), 0));
    float3 down = ViewPosition(min(pixel + int2(0, 1), last)) - center;
    float3 up = center - ViewPosition(max(pixel - int2(0, 1), 0));
    float3 dx = dot(right, right) < dot(left, left) ? right : left;
    float3 dy = dot(down, down) < dot(up, up) ? down : up;
    float3 n = normalize(cross(dy, dx));
    float3 towardView = CameraPosition.xyz - center;
    if (ParallelView())
    {
        towardView = -InverseViewProjection[2].xyz;
    }
    return dot(n, towardView) < 0.0 ? -n : n;
}

float InterleavedGradientNoise(float2 pixel)
{
    return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
}

float ComputeObscurance(int2 pixel)
{
    float distance = PhysicalDistance(pixel);
    if (distance <= 0.0)
    {
        return 1.0;
    }
    float3 center = ViewPosition(pixel);
    float radius = AoParams.x;
    float radius2 = radius * radius;
    float screenRadius = AoParams.w * radius;
    if (!ParallelView())
    {
        screenRadius /= max(LinearDepth(center), 1e-3);
    }
    if (screenRadius < 1.0)
    {
        return 1.0;
    }
    float3 normal = ReconstructNormal(pixel, center);
    float angle = InterleavedGradientNoise((float2)pixel) * 6.2831853;
    float sum = 0.0;
    for (uint i = 0; i < SampleCount; i++)
    {
        float alpha = ((float)i + 0.5) / (float)SampleCount;
        float theta = alpha * SpiralTurns * 6.2831853 + angle;
        float2 offset = float2(cos(theta), sin(theta)) * (alpha * screenRadius);
        int2 samplePixel = clamp(pixel + (int2)round(offset), int2(0, 0), (int2)Pass.yz - 1);
        float3 v = ViewPosition(samplePixel) - center;
        float vv = dot(v, v);
        float vn = dot(v, normal);
        float f = max(radius2 - vv, 0.0);
        sum += f * f * f * max((vn - AoParams.y) / (0.01 + vv), 0.0);
    }
    float intensityDivR6 = AoParams.z / (radius2 * radius2 * radius2);
    return max(0.0, 1.0 - sum * intensityDivR6 * (5.0 / (float)SampleCount));
}

float Blur(int2 pixel, int2 direction)
{
    if (PhysicalDistance(pixel) <= 0.0)
    {
        return 1.0;
    }
    float centerDepth = LinearDepth(ViewPosition(pixel));
    float total = 0.0;
    float weightSum = 0.0;
    for (int k = -BlurRadius; k <= BlurRadius; k++)
    {
        int2 samplePixel = clamp(pixel + direction * k, int2(0, 0), (int2)Pass.yz - 1);
        float sampleDepth = LinearDepth(ViewPosition(samplePixel));
        float spatial = exp(-(float)(k * k) / 8.0);
        float range = exp(-abs(sampleDepth - centerDepth) / (0.05 * centerDepth + 0.01) * 4.0);
        float weight = spatial * range;
        total += BlurSource.Load(int3(samplePixel, 0)) * weight;
        weightSum += weight;
    }
    return total / max(weightSum, 1e-5);
}

[numthreads(8, 8, 1)]
void CSMain(uint3 dispatchThreadId : SV_DispatchThreadID)
{
    int2 pixel = (int2)dispatchThreadId.xy;
    if (any(dispatchThreadId.xy >= Pass.yz))
    {
        return;
    }
    if (Pass.x == 0u)
    {
        Output[pixel] = ComputeObscurance(pixel);
    }
    else if (Pass.x == 1u)
    {
        Output[pixel] = Blur(pixel, int2(1, 0));
    }
    else
    {
        Output[pixel] = Blur(pixel, int2(0, 1));
    }
}
