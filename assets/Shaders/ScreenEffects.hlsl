// 画面の効果。主な描画と空と半透明が終わったシーン色（対数）へ、体積の霧、被写界深度、動きのぶれ、光のにじみ、色の仕上げを順に掛ける。
// ホストは StageScreenEffects。1 回の実行が 1 つの Pass で、入力と出力はホストが表で渡す。
// 色の画像はどれも対数で符号化したまま持ち、足し算と平均は必ず線形に戻してから行う。
// 波の計算（Wave で始まる Pass）の途中の画像だけは、線形の値を 32 ビット小数で持つ。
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
    float4 D;
    float4 Grade[16];                  // 色の補正（ColorGrading.Write）。暗い所・中間・明るい所の 5 行ずつと、境目の輝度。最後の行の w = 1 なら使う
};
static const uint GradeLimits = 15u;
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
static const uint PassDisplayBlur = 9u;
static const uint PassDisplayEncode = 10u;
static const uint PassGlowDown = 11u;
static const uint PassGlowBlur = 12u;
static const uint PassFlareBright = 13u;
static const uint PassFlareSpread = 14u;
static const uint PassFlareAdd = 15u;
static const uint PassDisplayGrade = 16u;
static const uint PassDisplayAntialias = 17u;
static const uint PassWaveLoad = 18u;
static const uint PassWaveKernel = 19u;
static const uint PassWave = 20u;
static const uint PassWaveMultiply = 21u;
static const uint PassWaveStore = 22u;
static const uint PassTemporal = 23u;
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
// 前のコマから、画面の上を動いた量（画素）。前のコマの視点の後ろなら、とても大きい値。
float2 ScreenMotion(int2 pixel, float2 uv)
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
            return FarAway;
        }
        moved = (uv - (before.xy / before.w * float2(0.5, -0.5) + 0.5)) * SourceSize.xy;
    }
    return moved;
}
float2 Velocity(int2 pixel, float2 uv)
{
    float2 moved = ScreenMotion(pixel, uv);
    if (moved.x >= FarAway)
    {
        return 0.0;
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

// 重ねるにじみ：4x4 画素の平均で半分に縮める。A.x = 1 なら、明るさ A.y から先だけを、2 段の幅でなだらかに取り出す（Unreal の BloomThreshold）。
float4 GlowDown(int2 pixel)
{
    int2 last = int2(SourceSize.xy) - 1;
    float3 sum = 0.0;
    for (int y = -1; y <= 2; y++)
    {
        for (int x = -1; x <= 2; x++)
        {
            float3 color = Decode(Source.Load(int3(clamp(pixel * 2 + int2(x, y), int2(0, 0), last), 0)).rgb);
            if (A.x > 0.5)
            {
                color *= saturate((Luminance(color) - A.y) * 0.5);
            }
            sum += color;
        }
    }
    return Encode(sum / 16.0);
}
// 重ねるにじみ：1 つの向きにぼかす。A.xy = 向き、A.z = 半径（画素）。B.rgb = 掛ける色、B.w = 1 なら、粗い段までの合計（First）を足す。
float4 GlowBlur(float2 uv, int2 pixel)
{
    int2 last = int2(SourceSize.xy) - 1;
    int reach = max(int(ceil(A.z)), 1);
    float3 sum = 0.0;
    float total = 0.0;
    for (int at = -reach; at <= reach; at++)
    {
        float away = float(at) / A.z;
        // 半径の所で消える、Unreal と同じ釣り鐘の形。
        float weight = exp(-16.7 * away * away);
        sum += Decode(Source.Load(int3(clamp(pixel + int2(A.xy) * at, int2(0, 0), last), 0)).rgb) * weight;
        total += weight;
    }
    float3 color = sum / total * B.rgb;
    if (B.w > 0.5)
    {
        color += Decode(First.SampleLevel(LinearClamp, uv, 0.0).rgb);
    }
    return Encode(color);
}

// 画像の形で広げるにじみ。絵と形を波に分けて（FFT）掛け算する。1 画素に、2 つの複素数（xy と zw）が入る。値は線形のまま。
// 波 1：絵を半分に縮めて置く。まわりは黒い余白。明るさ A.x を超えた分を A.z 倍に強める（上限 A.y）。
float4 WaveLoad(int2 pixel)
{
    int2 last = int2(SourceSize.xy) - 1;
    if (any(pixel * 2 > last))
    {
        return 0.0;
    }
    float3 sum = 0.0;
    for (int index = 0; index < 4; index++)
    {
        float3 color = Decode(Source.Load(int3(min(pixel * 2 + int2(index & 1, index >> 1), last), 0)).rgb);
        float luminance = dot(color, float3(0.299, 0.587, 0.114));
        if (luminance > A.x)
        {
            color *= min((luminance - A.x) * A.z + A.x, A.y) / luminance;
        }
        sum += color * 0.25;
    }
    return float4(sum, 0.0);
}
// 波 2：形の画像（Source）を、中心（A.xy）が左上の角に来るように置く。はみ出す所は反対の端へ回す。1 画素は、画像の A.z 画素ぶんの合計。A.w = 1 画素の上限。
float4 WaveKernel(int2 pixel)
{
    int2 size = int2(Pass.yz);
    int2 away = pixel - int2(pixel * 2 >= size) * size;
    float2 from = A.xy + 0.5 + (float2(away) - 0.5) * A.z;
    float2 to = from + A.z;
    int2 first = max(int2(floor(from)), 0);
    int2 last = min(int2(ceil(to)), int2(SourceSize.xy)) - 1;
    float3 sum = 0.0;
    for (int y = first.y; y <= last.y; y++)
    {
        for (int x = first.x; x <= last.x; x++)
        {
            float2 covered = min(to, float2(x, y) + 1.0) - max(from, float2(x, y));
            sum += clamp(Source.Load(int3(x, y, 0)).rgb, 0.0, A.w) * (max(covered.x, 0.0) * max(covered.y, 0.0));
        }
    }
    return float4(sum * B.rgb, 0.0);
}
float2 Times(float2 left, float2 right)
{
    return float2(left.x * right.x - left.y * right.y, left.x * right.y + left.y * right.x);
}
// 波 3：1 辺（A.x = 0 なら横、1 なら縦）の変換の、1 回分。A.y = 済んだ長さ、A.z = 今回まとめる数、A.w = 1 なら波に分け、-1 なら絵に戻す。
float4 Wave(int2 pixel)
{
    bool down = A.x > 0.5;
    int size = down ? int(Pass.z) : int(Pass.y);
    int at = down ? pixel.y : pixel.x;
    int done = int(A.y);
    int count = int(A.z);
    int span = done * count;
    int start = at / span * done + at % done;
    int turn = at % span;
    float4 sum = 0.0;
    for (int index = 0; index < count; index++)
    {
        int place = start + index * (size / count);
        float4 value = Source.Load(int3(down ? int2(pixel.x, place) : int2(place, pixel.y), 0));
        float2 wave;
        sincos(-6.28318530718 * A.w * float(index * turn % span) / float(span), wave.y, wave.x);
        sum += float4(Times(value.xy, wave), Times(value.zw, wave));
    }
    return sum;
}
// 波 4：絵の波（Source）と形の波（First）を掛ける。xy には赤と緑が一緒に入っているので、反対の番号の波を使って分ける。
float4 WaveMultiply(int2 pixel)
{
    int2 size = int2(Pass.yz);
    int2 other = (size - pixel) % size;
    float4 image = Source.Load(int3(pixel, 0));
    float4 shape = First.Load(int3(pixel, 0));
    float2 imageOther = Source.Load(int3(other, 0)).xy * float2(1.0, -1.0);
    float2 shapeOther = First.Load(int3(other, 0)).xy * float2(1.0, -1.0);
    float2 red = Times(image.xy + imageOther, shape.xy + shapeOther) * 0.25;
    // 緑は (値 − 反対) / 2i。2 つを掛けると -1/4 倍になり、赤の 90 度先に置く（i を掛ける）。
    float2 green = Times(image.xy - imageOther, shape.xy - shapeOther) * -0.25;
    return float4(red + float2(-green.y, green.x), Times(image.zw, shape.zw));
}

// レンズの光。画面の中心からの位置（端が 1）で、円く弱まる覆い。
float RoundMask(float2 place)
{
    float inside = saturate(1.0 - dot(place, place));
    return inside * inside;
}
// レンズの光 1：半分の大きさに縮め、赤・緑・青の合計が A.x 以上の所だけを残す。画面の端ほど弱い。
float4 FlareBright(float2 uv)
{
    float3 color = Decode(Source.SampleLevel(LinearClamp, uv, 0.0).rgb) * RoundMask(uv - 0.5);
    return Encode(dot(color, 1.0) < A.x ? 0.0 : color);
}
// レンズの光 2：1 画素の光を、一辺 A.x 画素の形（First。A.y = 0 なら丸）に広げる。出力は、画面の 2 倍の範囲（縦横とも）を写す。
float4 FlareSpread(float2 uv)
{
    float2 at = (uv * 2.0 - 0.5) * SourceSize.xy;
    int2 from = max(int2(ceil(at - A.x * 0.5 - 0.5)), 0);
    int2 to = min(int2(floor(at + A.x * 0.5 - 0.5)), int2(SourceSize.xy) - 1);
    float2 shapeSize;
    First.GetDimensions(shapeSize.x, shapeSize.y);
    float level = max(log2(max(shapeSize.x, 1.0) / A.x), 0.0);
    float3 sum = 0.0;
    for (int y = from.y; y <= to.y; y++)
    {
        for (int x = from.x; x <= to.x; x++)
        {
            float3 color = Decode(Source.Load(int3(x, y, 0)).rgb);
            if (any(color > 0.0))
            {
                float2 inside = (at - (float2(x, y) + 0.5)) / A.x;
                // 形の画像は、上下を逆にして使う（Unreal と同じ）。
                float3 shape = A.y > 0.5 ? First.SampleLevel(LinearClamp, 0.5 + inside * float2(1.0, -1.0), level).rgb : (float3)smoothstep(0.5, 0.42, length(inside));
                sum += color * shape;
            }
        }
    }
    return Encode(sum / (A.x * A.x));
}
// レンズの光 3：広げた絵（Source）を 8 通りの大きさと色で重ね、にじみ（First）に足す。B.rgb = 掛ける色。負の倍率は、中心をはさんで反対側に写す。
float4 FlareAdd(float2 uv)
{
    const float4 flares[8] = {
        float4(1.0, 0.8, 0.4, 0.6), float4(1.0, 1.0, 0.6, 0.53), float4(0.8, 0.8, 1.0, 0.46), float4(0.5, 1.0, 0.4, 0.39),
        float4(0.5, 0.8, 1.0, 0.31), float4(0.9, 1.0, 0.8, 0.27), float4(1.0, 0.8, 0.4, 0.22), float4(0.9, 0.7, 0.7, 0.15) };
    float2 place = uv * 2.0 - 1.0;
    float3 sum = 0.0;
    for (int index = 0; index < 8; index++)
    {
        float2 from = place / (flares[index].a * 7.0 - 3.5) * 0.25 + 0.5;
        if (all(from == saturate(from)))
        {
            sum += Decode(Source.SampleLevel(LinearClamp, from, 0.0).rgb) * flares[index].rgb;
        }
    }
    sum *= B.rgb * (RoundMask(place) * RoundMask(place * 0.8));
    return Encode(Decode(First.SampleLevel(LinearClamp, uv, 0.0).rgb) + sum);
}

// 1 つの場所の色の補正。row から順に、鮮やかさ・明暗の差・ガンマ・掛ける色・足す色。
float3 GradeArea(float3 color, float luminance, uint row)
{
    color = max(lerp(luminance.xxx, color, Grade[row].rgb), 0.0);
    color = 0.18 * pow(color / 0.18, Grade[row + 1u].rgb);
    color = pow(color, 1.0 / Grade[row + 2u].rgb);
    return color * Grade[row + 3u].rgb + Grade[row + 4u].rgb;
}
// 明るさの場所ごとの色の補正（ColorGrading）。広い色域（ACEScg）で、暗い所・中間・明るい所の結果を輝度で混ぜる。
float3 GradeColor(float3 color)
{
    const float3x3 toWide = {
        0.613097, 0.339523, 0.047379,
        0.070194, 0.916354, 0.013452,
        0.020616, 0.109570, 0.869815 };
    const float3x3 toUsual = {
        1.704859, -0.621715, -0.083299,
        -0.130078, 1.140734, -0.010560,
        -0.023964, -0.128975, 1.153013 };
    float3 wide = max(mul(toWide, color), 1e-7);
    float luminance = dot(wide, float3(0.272229, 0.674082, 0.053689));
    float3 limits = Grade[GradeLimits].xyz;
    float dark = 1.0 - smoothstep(0.0, limits.x, luminance);
    float bright = smoothstep(limits.y, limits.z, luminance);
    float3 result = GradeArea(wide, luminance, 0u) * dark + GradeArea(wide, luminance, 5u) * (1.0 - dark - bright) + GradeArea(wide, luminance, 10u) * bright;
    return max(mul(toUsual, result), 0.0);
}

// 仕上げ：D.w = 1 なら、にじみの強さにレンズの汚れ（Second）×D.rgb を足す。A = にじみの強さ、周りの暗さ、色のずれ、粒。B = 彩度、明暗の差。C = 色の掛け算。
float4 Finish(float2 uv, float2 pixel)
{
    float2 centred = uv * 2.0 - 1.0;
    float3 color;
    if (A.z > 0.0)
    {
        // 1 枚のレンズの色のずれは、波長の差（赤 611.3・緑 549.1・青 464.3 nm）にほぼ比例する。青を動かさず、赤と緑を中心寄りから読む。
        float2 shift = centred * 0.5 * A.z * 0.01 * 0.007;
        color.r = Decode(Source.SampleLevel(LinearClamp, uv - shift * (611.3 - 464.3), 0.0).rgb).r;
        color.g = Decode(Source.SampleLevel(LinearClamp, uv - shift * (549.1 - 464.3), 0.0).rgb).g;
        color.b = Decode(Source.SampleLevel(LinearClamp, uv, 0.0).rgb).b;
    }
    else
    {
        color = Decode(Source.Load(int3(int2(pixel), 0)).rgb);
    }
    // 掛ける色は、にじみには掛けない（Unreal と同じ）。
    color *= C.rgb;
    if (A.x > 0.0)
    {
        float3 strength = A.x;
        if (D.w > 0.5)
        {
            strength += Second.SampleLevel(LinearClamp, uv, 0.0).rgb * D.rgb;
        }
        color += Decode(First.SampleLevel(LinearClamp, uv, 0.0).rgb) * strength;
    }
    float aspect = SourceSize.x * SourceSize.w;
    float2 round = centred * float2(aspect, 1.0) / sqrt(1.0 + aspect * aspect);
    // Unreal と同じ、レンズの cos^4 の落ち方。round の長さは画面の角で 1。
    float fall = 1.0 / (1.0 + dot(round, round) * A.y * A.y * 2.0);
    color *= fall * fall;
    color = max(lerp(Luminance(color).xxx, color, B.x), 0.0);
    // 中くらいの明るさ（0.18）を変えずに、明暗の差を変える。
    color = 0.18 * pow(max(color, 1e-6) / 0.18, B.y);
    if (Grade[GradeLimits].w > 0.5)
    {
        color = GradeColor(color);
    }
    if (A.w > 0.0)
    {
        float grain = Noise(pixel + float2(5.588238, 3.17) * float(Pass.w & 63u)) - 0.5;
        color *= exp2(grain * A.w);
    }
    return Encode(color);
}

// 完成した絵を、画面 UI のためにぼかす。値は表示用（sRGB）のまま。A.xy = 1 画素ぶんの向き、A.z = 標準偏差、A.w = 届く幅（画素）。
float4 DisplayBlur(float2 uv)
{
    float3 sum = Source.SampleLevel(LinearClamp, uv, 0.0).rgb;
    float total = 1.0;
    float stride = max(1.0, A.w / 48.0);
    for (float at = stride; at <= A.w; at += stride)
    {
        float weight = exp(-0.5 * at * at / (A.z * A.z));
        sum += (Source.SampleLevel(LinearClamp, uv + A.xy * at, 0.0).rgb + Source.SampleLevel(LinearClamp, uv - A.xy * at, 0.0).rgb) * weight;
        total += weight * 2.0;
    }
    return float4(sum / total, 1.0);
}
// 色の表を引く。表は、赤を横、緑を縦、青を枚数にした絵を横に並べた物。間の色は、となりの 2 枚を混ぜる。
float3 LookUp(Texture2D<float4> table, float3 color)
{
    float2 size;
    table.GetDimensions(size.x, size.y);
    float3 at = (color * (size.y - 1.0) + 0.5) / size.y;
    float slice = floor(color.b * (size.y - 1.0));
    float next = min(slice + 1.0, size.y - 1.0);
    float3 low = table.SampleLevel(LinearClamp, float2((at.r + slice) / size.y, at.g), 0.0).rgb;
    float3 high = table.SampleLevel(LinearClamp, float2((at.r + next) / size.y, at.g), 0.0).rgb;
    return lerp(low, high, color.b * (size.y - 1.0) - slice);
}
// 完成した絵の色を、表で置き換える。値は表示用（sRGB）のまま。A.x・A.y = First・Second の重み。残りは元の色。
float4 DisplayGrade(int2 pixel)
{
    float4 color = saturate(Source.Load(int3(pixel, 0)));
    float3 result = color.rgb * (1.0 - A.x - A.y);
    if (A.x > 0.0)
    {
        result += LookUp(First, color.rgb) * A.x;
    }
    if (A.y > 0.0)
    {
        result += LookUp(Second, color.rgb) * A.y;
    }
    return float4(result, color.a);
}
// 輪郭のならし（FXAA）。入力は完成した絵（表示用の値）。明るさの差が大きい画素だけ、輪郭の向きを調べて端までたどり、
// 端の位置から求めた分だけ輪郭の向こう側へずらして読む。1 画素だけの点は、周りとの平均で薄める。
static const float EdgeThreshold = 0.125;
static const float EdgeThresholdLowest = 0.0312;
static const float SubpixelAmount = 0.75;
static const uint EdgeSteps = 10u;
static const float EdgeStepLength[EdgeSteps] = { 1.0, 1.0, 1.0, 1.0, 1.0, 1.5, 2.0, 2.0, 4.0, 8.0 };
float Luma(float3 color)
{
    return dot(color, float3(0.299, 0.587, 0.114));
}
float LumaAtPixel(int2 pixel)
{
    return Luma(Source.Load(int3(clamp(pixel, int2(0, 0), int2(Pass.yz) - 1), 0)).rgb);
}
float LumaAtUv(float2 uv)
{
    return Luma(Source.SampleLevel(LinearClamp, uv, 0).rgb);
}
float4 DisplayAntialias(int2 pixel, float2 uv)
{
    float4 color = Source.Load(int3(pixel, 0));
    float middle = Luma(color.rgb);
    float north = LumaAtPixel(pixel + int2(0, -1));
    float south = LumaAtPixel(pixel + int2(0, 1));
    float west = LumaAtPixel(pixel + int2(-1, 0));
    float east = LumaAtPixel(pixel + int2(1, 0));
    float highest = max(middle, max(max(north, south), max(west, east)));
    float lowest = min(middle, min(min(north, south), min(west, east)));
    float range = highest - lowest;
    if (range < max(EdgeThresholdLowest, highest * EdgeThreshold))
    {
        return color;
    }
    float northWest = LumaAtPixel(pixel + int2(-1, -1));
    float northEast = LumaAtPixel(pixel + int2(1, -1));
    float southWest = LumaAtPixel(pixel + int2(-1, 1));
    float southEast = LumaAtPixel(pixel + int2(1, 1));
    float acrossRows = abs(northWest + southWest - 2.0 * west) + 2.0 * abs(north + south - 2.0 * middle) + abs(northEast + southEast - 2.0 * east);
    float acrossColumns = abs(northWest + northEast - 2.0 * north) + 2.0 * abs(west + east - 2.0 * middle) + abs(southWest + southEast - 2.0 * south);
    bool horizontal = acrossRows >= acrossColumns;
    float first = horizontal ? north : west;
    float second = horizontal ? south : east;
    float firstStep = abs(first - middle);
    float secondStep = abs(second - middle);
    bool towardFirst = firstStep >= secondStep;
    float2 texel = SourceSize.zw;
    float2 across = horizontal ? float2(0.0, texel.y) : float2(texel.x, 0.0);
    float2 along = horizontal ? float2(texel.x, 0.0) : float2(0.0, texel.y);
    if (towardFirst)
    {
        across = -across;
    }
    float border = 0.5 * (middle + (towardFirst ? first : second));
    float enough = 0.25 * max(firstStep, secondStep);
    // 輪郭の上を両側へたどり、明るさが境目の値から離れた所を端とする。
    float2 start = uv + across * 0.5;
    float2 back = start - along;
    float2 ahead = start + along;
    float backDifference = LumaAtUv(back) - border;
    float aheadDifference = LumaAtUv(ahead) - border;
    bool backDone = abs(backDifference) >= enough;
    bool aheadDone = abs(aheadDifference) >= enough;
    for (uint index = 1u; index < EdgeSteps && !(backDone && aheadDone); index++)
    {
        if (!backDone)
        {
            back -= along * EdgeStepLength[index];
            backDifference = LumaAtUv(back) - border;
            backDone = abs(backDifference) >= enough;
        }
        if (!aheadDone)
        {
            ahead += along * EdgeStepLength[index];
            aheadDifference = LumaAtUv(ahead) - border;
            aheadDone = abs(aheadDifference) >= enough;
        }
    }
    float backDistance = horizontal ? (uv.x - back.x) : (uv.y - back.y);
    float aheadDistance = horizontal ? (ahead.x - uv.x) : (ahead.y - uv.y);
    bool backNearer = backDistance < aheadDistance;
    float nearer = min(backDistance, aheadDistance);
    float nearerDifference = backNearer ? backDifference : aheadDifference;
    // 近い方の端で明るさが反対側へ変わるときだけずらす。そうでない画素は、輪郭の階段の外側にある。
    bool shifts = (nearerDifference < 0.0) != (middle - border < 0.0);
    float alongEdge = shifts ? 0.5 - nearer / (backDistance + aheadDistance) : 0.0;
    float around = (2.0 * (north + south + west + east) + northWest + northEast + southWest + southEast) / 12.0;
    float point_ = saturate(abs(around - middle) / range);
    point_ = point_ * point_ * (3.0 - 2.0 * point_);
    float shift = max(alongEdge, point_ * point_ * SubpixelAmount);
    return float4(Source.SampleLevel(LinearClamp, uv + across * shift, 0).rgb, color.a);
}
// 画面 UI の材質が書いた線形の色を、表示用の値にする。
float4 DisplayEncode(int2 pixel)
{
    float4 color = saturate(Source.Load(int3(pixel, 0)));
    color.rgb = lerp(1.055 * pow(max(color.rgb, 1e-6), 1.0 / 2.4) - 0.055, color.rgb * 12.92, step(color.rgb, 0.0031308));
    return color;
}

// 続くコマを重ねて、輪郭をならす。Source = このコマの色、First = 動いた物の画面上の動き、Second = 前のコマまでを重ねた絵（a = 明るさのずれの平均。動いていた画素は MovedMark）。
// A.x = 止まっている所で新しい絵を混ぜる割合（1 なら前の絵を使わない）、A.y = 動いている所の割合、A.z = コマの番号（64 で繰り返す）。
// 明るい 1 点が輪郭の平均を独り占めしないよう、線形の色を 0～1 に縮めてから平均し、最後に戻す。
static const float MovedMark = 4.0;   // ずれの平均は -1～1 なので、重ならない。
float3 Compress(float3 color)
{
    return color / (1.0 + Luminance(color));
}
float3 Expand(float3 color)
{
    return color / max(1.0 - Luminance(color), 1e-4);
}
float3 ToLumaChroma(float3 c)
{
    return float3(dot(c, float3(0.25, 0.5, 0.25)), 0.5 * (c.r - c.b), dot(c, float3(-0.25, 0.5, -0.25)));
}
float3 FromLumaChroma(float3 c)
{
    return float3(c.x + c.y - c.z, c.x + c.z, c.x - c.y - c.z);
}
float4 EarlierAt(int2 pixel)
{
    float4 value = Second.Load(int3(clamp(pixel, int2(0, 0), int2(Pass.yz) - 1), 0));
    return float4(ToLumaChroma(Compress(Decode(value.rgb))), value.a);
}
// 画素の間を読むと絵が少しずつぼけるので、なめらかで鈍らない重み（Catmull-Rom）で 16 点から求める。
float4 EarlierBetween(float2 place)
{
    float2 corner = floor(place - 0.5);
    float2 f = place - 0.5 - corner;
    float2 weights[4];
    weights[0] = f * (-0.5 + f * (1.0 - 0.5 * f));
    weights[1] = 1.0 + f * f * (-2.5 + 1.5 * f);
    weights[2] = f * (0.5 + f * (2.0 - 1.5 * f));
    weights[3] = f * f * (-0.5 + 0.5 * f);
    float4 sum = 0.0;
    for (int y = 0; y < 4; y++)
    {
        for (int x = 0; x < 4; x++)
        {
            sum += EarlierAt(int2(corner) + int2(x, y) - 1) * (weights[x].x * weights[y].y);
        }
    }
    return sum;
}
// 重ねた絵は 16 ビットの小数で残す。書き込みの丸めに任せると、1 コマに混ぜる分が小さいので、同じ向きの端数が積もり、平らな面まで数 % 暗くなる。
// 端数の大きさに応じた確率で切り上げ、平均した誤差を 0 にする。value は 0 以上。
float3 RoundToHalf(float3 value, int2 pixel)
{
    float2 place = float2(pixel) + float2(5.588238, 3.17) * A.z;
    float3 chance = float3(Noise(place), Noise(place + float2(17.3, 47.1)), Noise(place + float2(59.8, 23.4)));
    // 32 ビットの小数の仮数は、16 ビットの小数より 13 ビット長い。
    return asfloat((asuint(value) + uint3(chance * 8192.0)) & ~0x1fffu);
}
float4 Temporal(int2 pixel, float2 uv)
{
    float3 here = 0.0;
    float3 mean = 0.0;
    float3 squares = 0.0;
    float3 low = 1e6;
    float3 high = -1e6;
    int2 nearest = pixel;
    float nearestDistance = FarAway;
    int2 last = int2(Pass.yz) - 1;
    for (int y = -1; y <= 1; y++)
    {
        for (int x = -1; x <= 1; x++)
        {
            int2 at = clamp(pixel + int2(x, y), int2(0, 0), last);
            float3 value = ToLumaChroma(Compress(Decode(Source.Load(int3(at, 0)).rgb)));
            if (x == 0 && y == 0)
            {
                here = value;
            }
            mean += value;
            squares += value * value;
            low = min(low, value);
            high = max(high, value);
            float there = SceneDistance.Load(int3(at, 0));
            if (there > 0.0 && there < nearestDistance)
            {
                nearestDistance = there;
                nearest = at;
            }
        }
    }
    if (A.x >= 1.0)
    {
        return float4(Source.Load(int3(pixel, 0)).rgb, 0.0);
    }
    mean /= 9.0;
    float3 spread = sqrt(max(squares / 9.0 - mean * mean, 0.0));
    // 輪郭の画素は、手前の物の動きに合わせる。
    float2 moved = ScreenMotion(nearest, (float2(nearest) + 0.5) * SourceSize.zw);
    float2 place = float2(pixel) + 0.5 - moved;
    if (any(place < 0.0) || any(place >= float2(Pass.yz)))
    {
        return float4(Source.Load(int3(pixel, 0)).rgb, 0.0);
    }
    bool still = dot(moved, moved) < 0.05 * 0.05;
    float4 earlier = still ? EarlierAt(pixel) : EarlierBetween(place);
    // 別の物の色が残らないよう、前の絵を、このコマの周りの色の範囲へ寄せる。
    low = max(low, mean - 1.25 * spread);
    high = min(high, mean + 1.25 * spread);
    float3 centre = 0.5 * (low + high);
    float3 away = earlier.xyz - centre;
    float3 ratio = abs(away) / max(0.5 * (high - low), 1e-4);
    float most = max(max(ratio.x, ratio.y), max(ratio.z, 1.0));
    float3 kept = centre + away / most;
    float offset = MovedMark;
    float share = A.y;
    if (still && earlier.a > 0.5 * MovedMark)
    {
        // 前のコマは動く物が写っていた。その色を捨てないと、物が通り過ぎた跡に帯が残る。
        offset = 0.0;
    }
    else if (still)
    {
        // 1 画素より細い線は、写らないコマがある。範囲へ寄せると線が点滅するので、明るさのずれが続くとき（光や物が変わったとき）だけ寄せる。
        offset = lerp(earlier.a, here.x - earlier.x, 0.125);
        float changed = smoothstep(0.2, 0.45, abs(offset) / max(max(earlier.x, here.x), 0.02));
        kept = lerp(earlier.xyz, kept, changed);
        share = lerp(A.x, A.y, changed);
    }
    float3 blended = lerp(kept, here, share);
    return float4(RoundToHalf(Encode(max(Expand(max(FromLumaChroma(blended), 0.0)), 0.0)).rgb, pixel), offset);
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
        case PassGlowDown: result = GlowDown(pixel); break;
        case PassGlowBlur: result = GlowBlur(uv, pixel); break;
        case PassFlareBright: result = FlareBright(uv); break;
        case PassFlareSpread: result = FlareSpread(uv); break;
        case PassFlareAdd: result = FlareAdd(uv); break;
        case PassWaveLoad: result = WaveLoad(pixel); break;
        case PassWaveKernel: result = WaveKernel(pixel); break;
        case PassWave: result = Wave(pixel); break;
        case PassWaveMultiply: result = WaveMultiply(pixel); break;
        case PassWaveStore: result = Encode(Source.Load(int3(pixel, 0)).rgb * B.rgb); break;
        case PassTemporal: result = Temporal(pixel, uv); break;
        case PassDisplayGrade: result = DisplayGrade(pixel); break;
        case PassDisplayAntialias: result = DisplayAntialias(pixel, uv); break;
        case PassDisplayBlur: result = DisplayBlur(uv); break;
        case PassDisplayEncode: result = DisplayEncode(pixel); break;
        default: result = Finish(uv, float2(pixel)); break;
    }
    Output[id.xy] = result;
}
