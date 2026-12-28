// 画面の効果。主な描画と空と半透明が終わったシーン色（対数）へ、体積の霧、被写界深度、動きのぶれ、光のにじみ、色の仕上げを順に掛ける。
// ホストは StageScreenEffects。1 回の実行が 1 つの Pass で、入力と出力はホストが表で渡す。
// 色の画像はどれも対数で符号化したまま持ち、足し算と平均は必ず線形に戻してから行う。
// t0 = 入力の色、t1 = シーンの距離（半径方向、0 は空）、t2・t3 = Pass ごとの補助、u0 = 出力。
#include "Common/LogEncoding.hlsli"

cbuffer EffectsCB : register(b0)
{
    row_major float4x4 InverseViewProjection;
    row_major float4x4 PreviousClip;   // 今の描画空間の位置 → 前のフレームの clip
    float4 ViewDepthRow;               // clip w = dot(float4(p, 1), row)
    float4 CameraPosition;
    uint4 Pass;                        // x = 種類、yz = 出力の大きさ、w = フレーム番号
    float4 SourceSize;                 // xy = 入力の大きさ、zw = 逆数
    float4 A;
    float4 B;
    float4 C;
};
Texture2D<float4> Source : register(t0);
Texture2D<float> SceneDistance : register(t1);
Texture2D<float4> First : register(t2);
Texture2D<float4> Second : register(t3);
RWTexture2D<float4> Output : register(u0);
SamplerState LinearClamp : register(s0);

static const uint PassFog = 0u;
static const uint PassFocusGather = 1u;
static const uint PassFocusComposite = 2u;
static const uint PassVelocity = 3u;
static const uint PassVelocityTile = 4u;
static const uint PassMotionBlur = 5u;
static const uint PassBloomDown = 6u;
static const uint PassBloomUp = 7u;
static const uint PassFinish = 8u;
static const float FarAway = 1e6;

float4 Encode(float3 color)
{
    return float4(EncodeSceneColor3(color), 1.0);
}
float3 Decode(float3 encoded)
{
    return DecodeSceneColor(encoded);
}
float Luminance(float3 color)
{
    return dot(color, float3(0.2126, 0.7152, 0.0722));
}
float Noise(float2 pixel)
{
    return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
}
float3 RayThrough(float2 uv)
{
    float4 p = mul(float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.5, 1.0), InverseViewProjection);
    return normalize(p.xyz / p.w - CameraPosition.xyz);
}
int2 DistancePixel(float2 uv)
{
    uint2 size;
    SceneDistance.GetDimensions(size.x, size.y);
    return clamp(int2(uv * float2(size)), int2(0, 0), int2(size) - 1);
}
// 光軸に沿った深さ。空はとても遠い物として扱う。
float ViewDepth(float2 uv)
{
    float radial = SceneDistance.Load(int3(DistancePixel(uv), 0));
    if (radial <= 0.0)
    {
        return FarAway;
    }
    return max(dot(float4(CameraPosition.xyz + RayThrough(uv) * radial, 1.0), ViewDepthRow), 1e-3);
}

// 霧：半分の大きさの光の筋（rgb は対数、a は後ろの絵が残る割合）を、距離の近い所だけから集めて足す。
float4 Fog(float2 uv, int2 pixel)
{
    float3 scene = Decode(Source.Load(int3(pixel, 0)).rgb);
    float here = SceneDistance.Load(int3(pixel, 0));
    here = here <= 0.0 ? FarAway : here;
    uint2 size;
    First.GetDimensions(size.x, size.y);
    int2 centre = int2(uv * float2(size));
    float4 sum = 0.0;
    float weights = 0.0;
    for (int y = -2; y <= 2; y++)
    {
        for (int x = -2; x <= 2; x++)
        {
            int2 at = clamp(centre + int2(x, y), int2(0, 0), int2(size) - 1);
            float there = SceneDistance.Load(int3(DistancePixel((float2(at) + 0.5) / float2(size)), 0));
            there = there <= 0.0 ? FarAway : there;
            float weight = exp(-0.25 * float(x * x + y * y)) * (1e-4 + exp(-16.0 * abs(there - here) / min(there, here)));
            float4 value = First.Load(int3(at, 0));
            sum += float4(Decode(value.rgb), value.a) * weight;
            weights += weight;
        }
    }
    sum /= weights;
    return Encode(scene * sum.a + sum.rgb);
}

// 被写界深度。A = 焦点の距離、ぼけの直径の係数（画素×深さの比）、半径の上限（この画像の画素）。
// ぼけの半径は、焦点より手前が負、奥が正。
float FocusRadius(float depth)
{
    return clamp((depth - A.x) / depth * A.y, -A.z, A.z);
}
// 入力は、半分の大きさへなめらかに縮めた絵。渦の順に集める。広がった光は、そのぼけの半径より近い画素にだけ届く。奥の光は、手前のぼけより広がらない。
float4 FocusGather(float2 uv, float2 pixel)
{
    float centreDepth = ViewDepth(uv);
    float centre = FocusRadius(centreDepth);
    float3 sum = Decode(Source.SampleLevel(LinearClamp, uv, 0.0).rgb);
    float total = 1.0;
    float blurred = 0.0;
    float taken = 0.0;
    float angle = Noise(pixel) * 0.6;
    float reach = 1.0;
    [loop]
    while (reach < A.z)
    {
        float2 offset = float2(cos(angle), sin(angle)) * reach;
        float2 at = saturate(uv + offset / float2(Pass.yz));
        float depth = ViewDepth(at);
        float radius = FocusRadius(depth);
        float size = abs(radius);
        if (depth > centreDepth)
        {
            size = min(size, abs(centre) * 2.0);
        }
        float weight = smoothstep(reach - 0.5, reach + 0.5, size);
        // 強い光の点が渦の粒として残らないよう、明るさを均して混ぜる。
        sum += lerp(sum / total, Decode(Source.SampleLevel(LinearClamp, at, 0.0).rgb), weight);
        total += 1.0;
        blurred += weight * (radius < 0.0 ? 1.0 : 0.0);
        taken += radius < 0.0 && size > reach - 1.0 ? 1.0 : 0.0;
        angle += 2.39996323;
        reach += 1.4 / reach;
    }
    float spread = saturate(blurred / max(total * 0.25, 1.0));
    float own = smoothstep(0.4, 1.4, abs(centre));
    return float4(Encode(sum / total).rgb, max(own, spread));
}
float4 FocusComposite(float2 uv, int2 pixel)
{
    float3 sharp = Decode(Source.Load(int3(pixel, 0)).rgb);
    float2 texel;
    First.GetDimensions(texel.x, texel.y);
    texel = 1.0 / texel;
    float3 soft = 0.0;
    float amount = 0.0;
    for (int index = 0; index < 4; index++)
    {
        float4 value = First.SampleLevel(LinearClamp, uv + (float2(index & 1, index >> 1) - 0.5) * texel, 0.0);
        soft += Decode(value.rgb) * 0.25;
        amount += value.a * 0.25;
    }
    // ぼけない画素は、元の細かさのままにする。
    float own = smoothstep(0.4, 1.4, abs(FocusRadius(ViewDepth(uv))));
    return Encode(lerp(sharp, soft, max(own, amount * step(0.05, amount))));
}

// 動き：画面の上で 1 フレームに動いた量（画素）。動いた物は First に入っている（a = 1）。ほかはカメラの動きから求める。
float2 Velocity(int2 pixel, float2 uv)
{
    float4 drawn = First.Load(int3(pixel, 0));
    float2 moved = drawn.xy;
    if (drawn.a < 0.5)
    {
        float radial = SceneDistance.Load(int3(pixel, 0));
        float3 position = CameraPosition.xyz + RayThrough(uv) * (radial <= 0.0 ? FarAway : radial);
        float4 before = mul(float4(position, 1.0), PreviousClip);
        if (before.w <= 1e-4)
        {
            return 0.0;
        }
        moved = (uv - (before.xy / before.w * float2(0.5, -0.5) + 0.5)) * SourceSize.xy;
    }
    moved *= A.x;
    float speed = length(moved);
    return speed > A.y ? moved * (A.y / speed) : moved;
}
// 四角い区切り（一辺 A.z 画素。ぶれの長さの半分以上）の中の、いちばん速い動き。周りの 1 枚分も見るので、速い物の外側までぼかせる。
float4 VelocityTile(int2 tile)
{
    int size = int(A.z);
    float2 fastest = 0.0;
    if (any(tile * size >= int2(SourceSize.xy)))
    {
        return 0.0;
    }
    int skip = max(size / 14, 2);
    for (int y = -size; y < size * 2; y += skip)
    {
        for (int x = -size; x < size * 2; x += skip)
        {
            int2 at = tile * size + int2(x, y);
            if (any(at < 0) || any(at >= int2(SourceSize.xy)))
            {
                continue;
            }
            float2 value = First.Load(int3(at, 0)).xy;
            fastest = dot(value, value) > dot(fastest, fastest) ? value : fastest;
        }
    }
    return float4(fastest, 0.0, 1.0);
}
float4 MotionBlur(float2 uv, int2 pixel)
{
    float4 here = Source.Load(int3(pixel, 0));
    // 区切りの境が見えないよう、引く区切りを画素ごとに少しずらす。
    float jitter = Noise(float2(pixel)) - 0.5;
    float2 shaken = float2(pixel) + (float2(jitter, Noise(float2(pixel.yx) + 17.0) - 0.5)) * A.z * 0.8;
    float2 fastest = Second.Load(int3(int2(clamp(shaken, 0.0, SourceSize.xy - 1.0)) / int(A.z), 0)).xy;
    float fastestSpeed = length(fastest);
    if (fastestSpeed < 0.75)
    {
        return here;
    }
    float centreDepth = ViewDepth(uv);
    float2 centreMotion = First.Load(int3(pixel, 0)).xy;
    float centreSpeed = length(centreMotion);
    const int count = 24;
    float weights = 1.0 / max(centreSpeed, 1.0);
    float3 sum = Decode(here.rgb) * weights;
    for (int index = 0; index < count; index++)
    {
        float t = lerp(-0.5, 0.5, (float(index) + jitter + 1.0) / float(count + 1));
        // 回る物のように場所ごとに向きが違う所のため、半分は自分の動きに沿って集める。
        float2 offset = ((index & 1) != 0 && centreSpeed > 0.75 ? centreMotion : fastest) * t;
        int2 at = clamp(int2(float2(pixel) + 0.5 + offset), int2(0, 0), int2(SourceSize.xy) - 1);
        float reach = length(offset);
        float2 atUv = (float2(at) + 0.5) * SourceSize.zw;
        float depth = ViewDepth(atUv);
        float speed = length(First.Load(int3(at, 0)).xy);
        float band = 0.02 * min(depth, centreDepth) + 0.02;
        float front = saturate(1.0 - (depth - centreDepth) / band);
        float back = saturate(1.0 - (centreDepth - depth) / band);
        float weight = front * saturate(1.0 - reach / max(speed, 1e-3))
            + back * saturate(1.0 - reach / max(centreSpeed, 1e-3))
            + (1.0 - smoothstep(0.95 * speed, 1.05 * speed + 0.01, reach)) * (1.0 - smoothstep(0.95 * centreSpeed, 1.05 * centreSpeed + 0.01, reach)) * 2.0;
        sum += Decode(Source.Load(int3(at, 0)).rgb) * weight;
        weights += weight;
    }
    return Encode(sum / weights);
}

// にじみ：明るい所を半分ずつ縮めて広げ、細かい段へ戻しながら重ねる。A.x = 1 なら最初の段（明るい所だけを取り出す）、A.y = 上の段の重み。
float4 BloomDown(float2 uv)
{
    const float2 offsets[13] = {
        float2(-1, -1), float2(1, -1), float2(-1, 1), float2(1, 1), float2(-2, -2), float2(0, -2), float2(2, -2),
        float2(-2, 0), float2(0, 0), float2(2, 0), float2(-2, 2), float2(0, 2), float2(2, 2) };
    const float weights[13] = { 0.125, 0.125, 0.125, 0.125, 0.03125, 0.0625, 0.03125, 0.0625, 0.125, 0.0625, 0.03125, 0.0625, 0.03125 };
    float3 sum = 0.0;
    float total = 0.0;
    for (int index = 0; index < 13; index++)
    {
        float3 color = Decode(Source.SampleLevel(LinearClamp, uv + offsets[index] * SourceSize.zw, 0.0).rgb);
        float weight = weights[index];
        if (A.x > 0.5)
        {
            // 1 画素だけの強い光がちらつかないよう、明るいほど重みを下げる。
            color = max(color - 1.0, 0.0);
            weight /= 1.0 + Luminance(color) * 0.02;
        }
        sum += color * weight;
        total += weight;
    }
    return Encode(sum / total);
}
float4 BloomUp(float2 uv, int2 pixel)
{
    float3 fine = Decode(Source.Load(int3(pixel, 0)).rgb);
    float2 texel;
    First.GetDimensions(texel.x, texel.y);
    texel = 1.0 / texel;
    float3 wide = 0.0;
    for (int y = -1; y <= 1; y++)
    {
        for (int x = -1; x <= 1; x++)
        {
            float weight = (2.0 - abs(float(x))) * (2.0 - abs(float(y))) / 16.0;
            wide += Decode(First.SampleLevel(LinearClamp, uv + float2(x, y) * texel, 0.0).rgb) * weight;
        }
    }
    return Encode(lerp(fine, wide, A.y));
}

// 仕上げ：A = にじみの強さ、周りの暗さ、色のずれ、粒。B = 彩度、明暗の差。C = 色の掛け算。
float4 Finish(float2 uv, float2 pixel)
{
    float2 centred = uv * 2.0 - 1.0;
    float3 color;
    if (A.z > 0.0)
    {
        float2 shift = centred * dot(centred, centred) * A.z * 0.01;
        color.r = Decode(Source.SampleLevel(LinearClamp, uv - shift, 0.0).rgb).r;
        color.g = Decode(Source.SampleLevel(LinearClamp, uv, 0.0).rgb).g;
        color.b = Decode(Source.SampleLevel(LinearClamp, uv + shift, 0.0).rgb).b;
    }
    else
    {
        color = Decode(Source.Load(int3(int2(pixel), 0)).rgb);
    }
    if (A.x > 0.0)
    {
        color += Decode(First.SampleLevel(LinearClamp, uv, 0.0).rgb) * A.x;
    }
    float aspect = SourceSize.x * SourceSize.w;
    float2 round = centred * float2(aspect, 1.0) / sqrt(1.0 + aspect * aspect);
    float fall = 1.0 / (1.0 + dot(round, round) * A.y * 2.0);
    color *= fall * fall * C.rgb;
    color = max(lerp(Luminance(color).xxx, color, B.x), 0.0);
    // 中くらいの明るさ（0.18）を変えずに、明暗の差を変える。
    color = 0.18 * pow(max(color, 1e-6) / 0.18, B.y);
    if (A.w > 0.0)
    {
        float grain = Noise(pixel + float2(5.588238, 3.17) * float(Pass.w & 63u)) - 0.5;
        color *= exp2(grain * A.w);
    }
    return Encode(color);
}

[numthreads(8, 8, 1)]
void CSMain(uint3 id : SV_DispatchThreadID)
{
    if (any(id.xy >= Pass.yz))
    {
        return;
    }
    float2 uv = (float2(id.xy) + 0.5) / float2(Pass.yz);
    int2 pixel = int2(id.xy);
    float4 result = 0.0;
    switch (Pass.x)
    {
        case PassFog: result = Fog(uv, pixel); break;
        case PassFocusGather: result = FocusGather(uv, float2(pixel)); break;
        case PassFocusComposite: result = FocusComposite(uv, pixel); break;
        case PassVelocity: result = float4(Velocity(pixel, uv), 0.0, 1.0); break;
        case PassVelocityTile: result = VelocityTile(pixel); break;
        case PassMotionBlur: result = MotionBlur(uv, pixel); break;
        case PassBloomDown: result = BloomDown(uv); break;
        case PassBloomUp: result = BloomUp(uv, pixel); break;
        default: result = Finish(uv, float2(pixel)); break;
    }
    Output[id.xy] = result;
}
