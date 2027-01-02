// Lumen 風の動的 global illumination と反射（ADR-0078/M0111）。すべての値を現在のシーンから毎 frame 再計算し、何も
// ベイクしません。host（StageLumen）は、pass ごとの入口（ファイルの最後）を選びます。
//   0 card lighting       surface cache：各 card texel（mesh から取得した albedo、normal、emission）に太陽光（shadow map、または cascade 外では global distance field）、
//                         local light、pass 8 が集めた照り返しを当て、bounce を積み重ねます。
//   1 radiance cache      camera 周囲の clipmap にある world probe が global distance field を trace します。hit 時は surface cache、miss 時は空を読み取ります。
//   2 screen probe trace  数 pixel ごとの probe が画面を trace し、その近傍では distance field、遠方では radiance cache を読み取ります。
//   3 screen probe filter probe の radiance を隣接 probe とともに filter し、irradiance spherical harmonics に投影します。
//   4 integrate           各 pixel は probe の irradiance を補間し、前 frame の値（reproject 済み）と blend します。
//   5 reflection trace    pixel ごとに GGX sampling した ray を trace：画面、次に distance field（surface cache）、最後に空。rough lobe は
//                         probes instead.
//   6 reflection resolve  trace 結果を filter し、前 frame の結果と blend します。
//   7 visualize           デバッグ表示（Unreal の r.Lumen.Visualize）：diffuse irradiance、反射、または surface cache を frame に表示します。
//  10 occlusion trace     pixel の近くの遮り（probe の間隔より細かい物）を、画面の奥行きから調べます。遮りの割合と、開いている向きを書きます。
//  11 occlusion resolve   周りの pixel と前 frame までの値でならします。粗い反射には pass 9 が、間接光には Stage プログラムが掛けます。
//   8 card gather         pass 0 の前に実行します。card texel ごとに ray を1本飛ばし、当たった surface の cache（前 frame までの値）と空を集めて照度にします。
// Root signature（host が所有する StageLumen）：0 = root CBV b0 LumenCB、1 = root CBV b1（frame の Stage FrameCB）、2-14 = root SRV t0-t12、
// 15 = SRV table t13-t40、16 = UAV table u0-u12。s0 linear clamp、s1 linear wrap、s2 shadow comparison、s3 point clamp。
#include "Common/LogEncoding.hlsli"

struct DirectionalLightData
{
    float4 DirectionAndShadowBias;
    float4 ColorTimesIntensity;
};
struct LocalLightData
{
    float4 PositionAndRange;
    float4 DirectionAndInnerCos;
    float4 ColorAndOuterCos;
    float4 TypeAndPadding;
    float4 RightAndHalfWidth;
    float4 UpAndHalfHeight;
};
struct ShadowProjectionData
{
    row_major float4x4 ViewProjection;
    float4 UvScaleOffset;
};
// ライト、shadow cascade、sky light flag を読むための Stage program の FrameCB（stage-v14）。
cbuffer FrameCB : register(b1)
{
    row_major float4x4 ViewProjection;
    float4 CameraPositionWS;
    DirectionalLightData DirectionalLights[4];
    float4 AmbientColor;
    float4 FogParams0;
    float4 FogColor;
    float4 ExposureParams;
    int4 LightCounts;
    uint4 ForwardPlusGrid;
    row_major float4x4 StageInverseViewProjection;
    float4 ViewportSize;
    float4 SkyLightParams;
    float4 PhysicalFogParams;
    float4 PhysicalFogColor;
    row_major float4x4 CascadeViewProjection[4];
    float4 CascadeSpheres[4];
    float4 CascadeUvScaleOffsets[4];
    float4 CascadeDepthRanges;
    float4 GiGridOrigin;
    float4 GiGridSpacing;
    uint4 GiGridCounts;
    float4 GiAtlasSize;
    float4 AmbientOcclusionParams;
    float4 DepthEncoding0;
    float4 DepthEncoding1;
    float4 LumenParams;
    row_major float4x4 VirtualShadowProjection[16];
    float4 VirtualShadowParams;
    float4 DirectionalSoftShadowParams;
};
cbuffer LumenCB : register(b0)
{
    uint4 Pass;                          // x = pass、y = work item 数、z = frame number、w = flag（Flag*）
    uint4 Screen;                        // xy = screen size、zw = reflection trace size
    uint4 ProbeGrid;                     // xy = screen probe 数、z = probe あたりの pixel 数、w = reflection downsample（1または2）
    float4 Jitter;                       // xy = tile 内における今 frame の probe pixel、zw = 未使用
    row_major float4x4 CameraViewProjection;   // render space から clip へ（x、y、w はカメラの値）
    row_major float4x4 InverseViewProjection;  // clip から render space へ（pixel ray 用の有限 plane）
    row_major float4x4 PreviousViewProjection; // 今 frame の render space に、前 frame の view-projection を適用
    float4 Camera;                       // xyz = カメラ（render space）、w = シーン色履歴の露出（manual exposure）
    float4 PreviousCamera;               // xyz = 今 frame の render space における前 frame のカメラ位置
    float4 Trace;                        // x = 最大 trace 距離 m、y = 未使用、z = screen trace 距離 m、w = trace する最大 roughness
    float4 Surface;                      // x = atlas texel 数、y = 1 / atlas texel 数、z = diffuse 色の boost、w = skylight leaking
    float4 GridOrigin;                   // x、z = object grid の render-space corner、w = cell size m
    uint4 Grid;                          // x = 一辺あたりの cell 数、y = object 数
    float4 CacheScale[4];                // radiance cache level：x = probe 間隔 m、y = 一辺あたりの probe 数、z = 1 / 一辺あたりの probe 数
    float4 CacheOrigin[4];               // xyz = level の最下位 probe の render-space position
    uint4 CacheSlot[4];                  // xyz = 最下位 probe の slot（座標 mod 一辺あたりの probe 数）、w = level の最初の probe index
    uint4 Cache;                         // x = level 数、y = 一辺あたりの probe 数、z = atlas row あたりの probe 数、w = 未使用
    float4 ClipmapScale[4];              // global distance field（StageGlobalDistanceField.ClipmapConstants）
    float4 ClipmapOrigin[4];
    float4 ClipmapTexel[4];
    uint4 Clipmap;                       // x levels
    float4 Temporal;                     // x = diffuse と近くの遮りの、新規 sample weight の下限、y = 使わない、z = radiance cache の新規 sample weight、w = 今 frame の露出
    float4 AmbientLight;                 // rgb = 周りの景色に掛ける色、w = 景色の画像の段の数（0 = 無し）
    float4 AmbientSh[9];                 // 周りの景色が作る irradiance の SH 係数
};
struct LumenObject
{
    float4 WorldToLocal0;                // local = (dot(row.xyz, p) + row.w, ...)
    float4 WorldToLocal1;
    float4 WorldToLocal2;
    float4 LocalToWorld0;                // world = (dot(row.xyz, q) + row.w, ...)
    float4 LocalToWorld1;
    float4 LocalToWorld2;
    float4 BoundsMin;                    // xyz = mesh 空間における card の box、w = mesh record（asuint）
    float4 BoundsMax;                    // xyz、w = 距離スケール（object の最小スケール）
    uint4 Cards;                         // x = 最初の card、y = 準備済み face（face ごとに bit）、z = 直接光で数えた発光の割合と範囲（half 2 つ、0 = なし）、w = emissive scale（asuint）
};
struct MeshRecord
{
    float3 BoundsMin;
    float VoxelSize;
    uint3 Resolution;
    uint DataOffset;
};
// cell に入った物。遠い物は、大きい LumenObject を読まずに、この box だけで除きます。
struct CellObject
{
    float3 Low;                          // 距離場の box（BoxDistance と同じ箱）を、render-space の軸で囲んだもの
    uint Object;
    float3 High;
    float Reach;                         // LumenObjectGrid.BoxReach
};
StructuredBuffer<LumenObject> Objects : register(t0);
StructuredBuffer<uint4> Cards : register(t1);              // x、y = card tile の atlas texel、z = 幅、w = 高さ
StructuredBuffer<uint2> GridCells : register(t2);          // x = GridObjects の先頭 entry、y = 個数
StructuredBuffer<CellObject> GridObjects : register(t3);
StructuredBuffer<MeshRecord> Meshes : register(t4);
ByteAddressBuffer MeshDistances : register(t5);
StructuredBuffer<LocalLightData> LocalLights : register(t6);
StructuredBuffer<ShadowProjectionData> SpotShadowProjections : register(t7);
StructuredBuffer<ShadowProjectionData> PointShadowProjections : register(t8);
StructuredBuffer<float4> SkyIrradianceSh : register(t9);
StructuredBuffer<uint4> WorkItems : register(t10);
StructuredBuffer<float4> ExposureState : register(t11);
StructuredBuffer<uint> CacheValid : register(t12);         // probe ごと：clip に入って以降 tracing 済みなら1
Texture3D<float> ClipmapLevels[4] : register(t13);         // t13-t16
Texture2D<float4> CardAlbedo : register(t17);
Texture2D<float4> CardNormal : register(t18);
Texture2D<float4> CardEmissive : register(t19);
Texture2D<float> CardDepth : register(t20);
Texture2D<float4> CardRadiance : register(t21);
Texture2D<float> ShadowAtlas : register(t22);
Texture2D<float4> SkyRadiance : register(t23);
Texture2D<float4> CacheRadiance : register(t24);
StructuredBuffer<float4> CacheIrradiance : register(t25);
Texture2D<float4> SurfaceNormal : register(t26);
Texture2D<float> SurfaceDistance : register(t27);
Texture2D<float4> PreviousSurfaceNormal : register(t28);
Texture2D<float> PreviousSurfaceDistance : register(t29);
Texture2D<float4> SceneColorHistory : register(t30);
Texture2D<float4> ProbeRadiance : register(t31);
StructuredBuffer<float4> ProbeInfo : register(t32);        // screen probe ごと：position（w = 有効）、normal（w = 距離）
StructuredBuffer<float4> ProbeSh : register(t33);          // screen probe ごと：irradiance SH 係数9個
Texture2D<float4> DiffuseHistory : register(t34);
Texture2D<float4> ReflectionHistory : register(t35);
Texture2D<float4> ReflectionTrace : register(t36);
Texture2D<float4> AmbientImage : register(t38);            // 周りの景色（横 = 経度、縦 = 緯度）
Texture2D<float4> OcclusionTrace : register(t39);          // x = 開いている割合、yzw = 開いている向き
Texture2D<float4> OcclusionHistory : register(t40);
Texture2D<float> DiffuseFramesHistory : register(t41);     // 間接光を重ねたコマの数 / 255
StructuredBuffer<float4> HistoryExposureState : register(t37);  // シーン色の履歴を描画したときの auto exposure state
RWTexture2D<float4> CardRadianceOut : register(u0);
RWTexture2D<float4> CacheRadianceOut : register(u1);
RWStructuredBuffer<float4> CacheIrradianceOut : register(u2);
RWTexture2D<float4> ProbeRadianceOut : register(u3);
RWStructuredBuffer<float4> ProbeInfoOut : register(u4);
RWStructuredBuffer<float4> ProbeShOut : register(u5);
RWTexture2D<float4> DiffuseOut : register(u6);
RWTexture2D<float4> ReflectionTraceOut : register(u7);
RWTexture2D<float4> ReflectionOut : register(u8);
RWTexture2D<float4> VisualizeOut : register(u9);
RWTexture2D<float4> CardIndirectOut : register(u10);      // card texel ごと：まわりから受ける irradiance、w = 重ねた回数
RWTexture2D<float4> OcclusionTraceOut : register(u11);
RWTexture2D<float4> OcclusionOut : register(u12);
RWTexture2D<float> DiffuseFramesOut : register(u13);
SamplerState LinearClamp : register(s0);
SamplerState LinearWrap : register(s1);
SamplerComparisonState ShadowSampler : register(s2);
SamplerState PointClamp : register(s3);

static const float PI = 3.14159265359;
static const uint FreshCard = 0x100u;          // WorkItems の面の番号に付く印：場所を取ってから初めて照らす card
static const float MaximumCardFrames = 8.0;    // card の照り返しを重ねる回数の上限
static const uint FlagHistory = 1u;
static const uint FlagSkyMap = 2u;
static const uint FlagGatherScreenTraces = 4u;
static const uint FlagReflectionScreenTraces = 8u;
static const uint FlagAutoExposure = 16u;
static const uint FlagSceneColorHistory = 32u;
static const uint FlagDirectEmission = 64u;     // 直接光で数えた光る物がある
static const uint FlagAmbientAfterExposure = 128u;  // 景色の画像の値は、露出を掛けた後の明るさ
static const uint FlagOcclusion = 256u;         // 近くの遮りを調べる
static const uint OctahedronTexels = 8;
static const uint CacheTile = OctahedronTexels + 2;
static const uint MaximumCellObjects = 256;
// surface cache、probe、反射は radiance を half float で保持します。これより明るい値（または有限値でないもの）は clamp または破棄します。
static const float MaximumRadiance = 60000.0;

float3 Sanitize(float3 value, float maximum)
{
    return all(isfinite(value)) ? clamp(value, 0.0, maximum) : float3(0.0, 0.0, 0.0);
}

float Luminance(float3 value)
{
    return dot(value, float3(0.2126, 0.7152, 0.0722));
}

// ---- Directions --------------------------------------------------------------------------------------------------------------------------
// GI probe と sky radiance map と同じく、+Z を極とする octahedral mapping。
float2 OctahedralEncode(float3 direction)
{
    float3 n = direction / (abs(direction.x) + abs(direction.y) + abs(direction.z));
    float2 e = n.xy;
    if (n.z < 0.0)
    {
        e = (1.0 - abs(n.yx)) * select(n.xy >= 0.0, float2(1.0, 1.0), float2(-1.0, -1.0));
    }
    return e;
}
float3 OctahedralDecode(float2 e)
{
    float3 v = float3(e, 1.0 - abs(e.x) - abs(e.y));
    if (v.z < 0.0)
    {
        v.xy = (1.0 - abs(v.yx)) * select(v.xy >= 0.0, float2(1.0, 1.0), float2(-1.0, -1.0));
    }
    return normalize(v);
}
// size x size map における octahedral texel（x, y）の方向。jitter は [0, 1)^2 の範囲（0.5 は texel 中心）です。
float3 TexelDirection(uint2 texel, float2 jitter, float size)
{
    return OctahedralDecode(((float2)texel + jitter) / size * 2.0 - 1.0);
}
// octahedral texel の中の点 place（[0, 1)^2）における、立体角の密度（octahedron の点 v では 1 / |v|^3）。
float TexelDensity(uint2 texel, float2 place, float size)
{
    float2 e = ((float2)texel + place) / size * 2.0 - 1.0;
    float3 v = float3(e, 1.0 - abs(e.x) - abs(e.y));
    if (v.z < 0.0)
    {
        v.xy = (1.0 - abs(v.yx)) * select(v.xy >= 0.0, float2(1.0, 1.0), float2(-1.0, -1.0));
    }
    float lengthSquared = dot(v, v);
    return 1.0 / (lengthSquared * sqrt(lengthSquared));
}
// octahedral texel 中心の立体角 weight。呼び出し側で合計を正規化します。
float TexelSolidAngle(uint2 texel, float size)
{
    return TexelDensity(texel, float2(0.5, 0.5), size);
}
// octahedral の 1 texel を 4 つに分け、その 1 つの四隅の密度（xy = 上の左右、zw = 下の左右）。
float4 QuarterCorners(uint2 texel, float2 corner, float size)
{
    return float4(TexelDensity(texel, corner, size), TexelDensity(texel, corner + float2(0.5, 0.0), size),
        TexelDensity(texel, corner + float2(0.0, 0.5), size), TexelDensity(texel, corner + float2(0.5, 0.5), size));
}
// 4 つに分けた 1 つずつの立体角。密度は texel の中で 4 倍ほど変わるので、中心の値 1 つで代表させると、真上の小さな光を大きく外します。
float4 QuarterWeights(uint2 texel, float size)
{
    return float4(dot(QuarterCorners(texel, float2(0.0, 0.0), size), 0.25), dot(QuarterCorners(texel, float2(0.5, 0.0), size), 0.25),
        dot(QuarterCorners(texel, float2(0.0, 0.5), size), 0.25), dot(QuarterCorners(texel, float2(0.5, 0.5), size), 0.25));
}
// 密度が from から to へまっすぐ変わる区間で、立体角について一様に散る場所。u は [0, 1)。
float EvenPlace(float from, float to, float u)
{
    float slope = to - from;
    return abs(slope) < 1e-4 * (from + to) ? u : saturate((sqrt(from * from + u * (to * to - from * from)) - from) / slope);
}
// texel の中で、立体角について一様に散る場所。どの向きの光線も同じ重みで平均できるので、小さな光を、当たる場所しだいで多く数えたり少なく数えたりしません。
float2 EvenTexelPlace(uint2 texel, float2 u, float size)
{
    float4 weights = QuarterWeights(texel, size);
    float top = (weights.x + weights.y) / dot(weights, 1.0);
    bool lower = u.y >= top;
    u.y = lower ? (u.y - top) / (1.0 - top) : u.y / top;
    float2 pair = lower ? weights.zw : weights.xy;
    float left = pair.x / (pair.x + pair.y);
    bool right = u.x >= left;
    u.x = right ? (u.x - left) / (1.0 - left) : u.x / left;
    float2 corner = float2(right ? 0.5 : 0.0, lower ? 0.5 : 0.0);
    float4 corners = QuarterCorners(texel, corner, size);
    float y = EvenPlace(corners.x + corners.y, corners.z + corners.w, u.y);
    float2 row = lerp(corners.xy, corners.zw, y);
    return corner + 0.5 * float2(EvenPlace(row.x, row.y, u.x), y);
}
void TangentFrame(float3 n, out float3 t, out float3 b)
{
    float3 reference = abs(n.y) < 0.99 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
    t = normalize(cross(reference, n));
    b = cross(n, t);
}
uint Hash(uint value)
{
    value ^= value >> 16;
    value *= 0x7feb352du;
    value ^= value >> 15;
    value *= 0x846ca68bu;
    value ^= value >> 16;
    return value;
}
float2 Random2(uint2 pixel, uint frame)
{
    uint seed = Hash(pixel.x + Hash(pixel.y + Hash(frame)));
    return float2((float)(seed & 0xffffu) / 65536.0, (float)(Hash(seed) & 0xffffu) / 65536.0);
}
// 隣どうしが離れた値になる乱数。8 画素四方の中で 64 個の値がむらなく散り、同じ画素の続きの frame も離れた値になります。
// 白い乱数より、少ない数の平均で真の値に近づきます。
// 渡すのは画素ではなく、光線の番号（間引いた格子の番号）です。間引いて飛ばす画素の番号を渡すと、frame ごとに画素をずらす分と、値を進める分が
// 打ち消し合い、同じ向きの光線ばかりになります。
float2 SpreadRandom2(uint2 ray, uint frame)
{
    uint x = (ray.x ^ ray.y) & 7u;
    uint y = ray.y & 7u;
    uint order = ((x & 1u) << 5) | ((y & 1u) << 4) | ((x & 2u) << 2) | ((y & 2u) << 1) | ((x & 4u) >> 1) | ((y & 4u) >> 2);
    float2 place = (float2((float)order, (float)(reversebits(order) >> 26)) + 0.5) / 64.0;
    return frac(place + Random2(ray >> 3, 0u) + (float)(frame & 1023u) * float2(0.7548777, 0.5698403));
}
// probe の光線が、今 frame に octahedral の texel の中のどこを通るか。probe ごとに変える。全部の probe が同じ向きだと、外れ方が画面全体で
// そろい、隣の probe とならしても消えない。光線を飛ばす側と、その結果を向きごとに読む側（反射）が、同じ値を使う。
float2 ProbeRayPlace(uint2 probe)
{
    return SpreadRandom2(probe, Pass.z);
}

// ---- Spherical harmonics（sky light の規約：irradiance 係数を radiance basis で評価） --------------------------
void ShBasis(float3 d, out float basis[9])
{
    basis[0] = 0.282095;
    basis[1] = 0.488603 * d.y;
    basis[2] = 0.488603 * d.z;
    basis[3] = 0.488603 * d.x;
    basis[4] = 1.092548 * d.x * d.y;
    basis[5] = 1.092548 * d.y * d.z;
    basis[6] = 0.315392 * (3.0 * d.z * d.z - 1.0);
    basis[7] = 1.092548 * d.x * d.z;
    basis[8] = 0.546274 * (d.x * d.x - d.y * d.y);
}
static const float ShBandScale[9] = { PI, 2.0 * PI / 3.0, 2.0 * PI / 3.0, 2.0 * PI / 3.0, PI / 4.0, PI / 4.0, PI / 4.0, PI / 4.0, PI / 4.0 };
float3 EvaluateSkyIrradiance(float3 n)
{
    if (SkyLightParams.x <= 0.5)
    {
        return float3(0.0, 0.0, 0.0);
    }
    float basis[9];
    ShBasis(n, basis);
    float3 result = 0.0;
    [unroll] for (uint i = 0; i < 9; i++)
    {
        result += SkyIrradianceSh[i].rgb * basis[i];
    }
    return max(result, 0.0);
}
float CurrentExposure();
// 景色の画像に掛ける色。画像の値が露出の後の明るさなら、後で掛かる露出の分を先に割っておく。
float3 AmbientImageColor()
{
    return (Pass.w & FlagAmbientAfterExposure) != 0u ? AmbientLight.rgb / max(CurrentExposure(), 1e-6) : AmbientLight.rgb;
}
// 周りの景色の画像から、どの面にも一様に足す光（Unreal の Ambient Cubemap）。影は作らない。
float3 AmbientImageIrradiance(float3 n)
{
    float basis[9];
    ShBasis(n, basis);
    float3 result = 0.0;
    [unroll] for (uint i = 0; i < 9; i++)
    {
        result += AmbientSh[i].rgb * basis[i];
    }
    return max(result, 0.0) * AmbientImageColor();
}
// 反射の向きに見える景色。粗い面ほど、小さく縮めた段を読む。
float3 AmbientImageRadiance(float3 direction, float roughness)
{
    if (AmbientLight.w <= 0.5)
    {
        return float3(0.0, 0.0, 0.0);
    }
    float2 uv = float2(0.5 - atan2(direction.z, direction.x) / (2.0 * PI), acos(clamp(direction.y, -1.0, 1.0)) / PI);
    // 一番粗い面は、画面の半球の 1/8 ほどをまとめて見る。横 8 画素の段がそれに当たる。
    float level = max(AmbientLight.w - 4.0, 0.0) * sqrt(saturate(roughness));
    return AmbientImage.SampleLevel(LinearClamp, uv, level).rgb * AmbientImageColor();
}
float3 SkyRadianceAt(float3 direction)
{
    if ((Pass.w & FlagSkyMap) != 0u)
    {
        return SkyRadiance.SampleLevel(LinearClamp, OctahedralEncode(direction) * 0.5 + 0.5, 0).rgb;
    }
    return EvaluateSkyIrradiance(direction) / PI;
}

// ---- Global distance field（GlobalDistanceField.hlsl と同様） ----------------------------------------------------------------------------------
float SampleGlobalDistance(float3 position, out float voxelSize)
{
    uint levelCount = Clipmap.x;
    [loop] for (uint level = 0; level < levelCount; level++)
    {
        float3 grid = (position - ClipmapOrigin[level].xyz) / ClipmapScale[level].x;
        float resolution = ClipmapScale[level].z;
        if (all(grid >= 1.0) && all(grid <= resolution - 1.0))
        {
            voxelSize = ClipmapScale[level].x;
            float3 uvw = (ClipmapTexel[level].xyz + grid) * ClipmapScale[level].w;
            return ClipmapLevels[level].SampleLevel(LinearWrap, uvw, 0);
        }
    }
    voxelSize = ClipmapScale[levelCount - 1].x;
    return ClipmapScale[levelCount - 1].y;
}
float3 GlobalNormal(float3 position, float voxelSize)
{
    float h = voxelSize * 0.5;
    float unused;
    float3 gradient = float3(
        SampleGlobalDistance(position + float3(h, 0.0, 0.0), unused) - SampleGlobalDistance(position - float3(h, 0.0, 0.0), unused),
        SampleGlobalDistance(position + float3(0.0, h, 0.0), unused) - SampleGlobalDistance(position - float3(0.0, h, 0.0), unused),
        SampleGlobalDistance(position + float3(0.0, 0.0, h), unused) - SampleGlobalDistance(position - float3(0.0, 0.0, h), unused));
    float lengthSquared = dot(gradient, gradient);
    return lengthSquared > 1e-12 ? gradient * rsqrt(lengthSquared) : float3(0.0, 1.0, 0.0);
}
// tMin から tMax まで sphere tracing：x = hit までの距離（または tMax）、y = hit 地点の voxel size、z = hit 時に1、w = 歩数が尽きたら1（x はそこまでの距離）。hit は surface から半 voxel の位置です。
// voxel より薄い壁でも、周囲の voxel 中心間の距離はその値を大きく下回りません。TraceSurface が候補を
// object 自身の mesh distance field で確認します。
float4 TraceGlobal(float3 origin, float3 direction, float tMin, float tMax, uint maximumSteps)
{
    float t = tMin;
    [loop] for (uint stepIndex = 0; stepIndex < maximumSteps; stepIndex++)
    {
        float voxelSize;
        float fieldDistance = SampleGlobalDistance(origin + direction * t, voxelSize);
        if (fieldDistance < voxelSize * 0.5)
        {
            return float4(t, voxelSize, 1.0, 0.0);
        }
        t += max(fieldDistance, voxelSize * 0.25);
        if (t >= tMax)
        {
            return float4(tMax, 0.0, 0.0, 0.0);
        }
    }
    // 歩数を使い切った：surface のすぐ近くを長く進んだ ray で、空へ抜けたとは限りません。
    return float4(t, 0.0, 0.0, 1.0);
}

// ---- Mesh distance fields（GlobalDistanceField.hlsl と同様） ----------------------------------------------------------------------------------
float LoadMeshDistance(MeshRecord mesh, uint3 voxel)
{
    uint index = mesh.DataOffset + (voxel.z * mesh.Resolution.y + voxel.y) * mesh.Resolution.x + voxel.x;
    uint word = MeshDistances.Load((index >> 1) << 2);
    return f16tof32((index & 1u) != 0u ? (word >> 16) : (word & 0xffffu));
}
float MeshDistance(MeshRecord mesh, float3 local)
{
    float3 boundsMax = mesh.BoundsMin + float3(mesh.Resolution) * mesh.VoxelSize;
    float3 inside = clamp(local, mesh.BoundsMin, boundsMax);
    float outside = length(local - inside);
    float3 grid = clamp((inside - mesh.BoundsMin) / mesh.VoxelSize - 0.5, 0.0, float3(mesh.Resolution) - 1.0);
    float3 cell = floor(grid);
    uint3 g0 = (uint3)cell;
    uint3 g1 = min(g0 + 1u, mesh.Resolution - 1u);
    float3 f = grid - cell;
    float d00 = lerp(LoadMeshDistance(mesh, uint3(g0.x, g0.y, g0.z)), LoadMeshDistance(mesh, uint3(g1.x, g0.y, g0.z)), f.x);
    float d10 = lerp(LoadMeshDistance(mesh, uint3(g0.x, g1.y, g0.z)), LoadMeshDistance(mesh, uint3(g1.x, g1.y, g0.z)), f.x);
    float d01 = lerp(LoadMeshDistance(mesh, uint3(g0.x, g0.y, g1.z)), LoadMeshDistance(mesh, uint3(g1.x, g0.y, g1.z)), f.x);
    float d11 = lerp(LoadMeshDistance(mesh, uint3(g0.x, g1.y, g1.z)), LoadMeshDistance(mesh, uint3(g1.x, g1.y, g1.z)), f.x);
    return lerp(lerp(d00, d10, f.y), lerp(d01, d11, f.y), f.z) * mesh.VoxelSize + outside;
}
// 点から mesh の box までの world 距離の下限（GlobalDistanceField.hlsl と同じ）。
float BoxDistance(MeshRecord mesh, float3 row0, float3 row1, float3 row2, float3 local)
{
    float3 low = mesh.BoundsMin + 2.0 * mesh.VoxelSize;
    float3 high = mesh.BoundsMin + (float3(mesh.Resolution) - 2.0) * mesh.VoxelSize;
    float3 away = max(max(low - local, local - high), 0.0) / float3(length(row0), length(row1), length(row2));
    return max(away.x, max(away.y, away.z));
}
float3 MeshNormal(MeshRecord mesh, float3 local)
{
    float h = mesh.VoxelSize * 0.5;
    float3 gradient = float3(
        MeshDistance(mesh, local + float3(h, 0.0, 0.0)) - MeshDistance(mesh, local - float3(h, 0.0, 0.0)),
        MeshDistance(mesh, local + float3(0.0, h, 0.0)) - MeshDistance(mesh, local - float3(0.0, h, 0.0)),
        MeshDistance(mesh, local + float3(0.0, 0.0, h)) - MeshDistance(mesh, local - float3(0.0, 0.0, h)));
    float lengthSquared = dot(gradient, gradient);
    return lengthSquared > 1e-12 ? gradient * rsqrt(lengthSquared) : float3(0.0, 1.0, 0.0);
}

// ---- オブジェクトと対応するカード --------------------------------------------------------------------------------------------------------------
// object の card f は、axis CardAxis[f] 側からその box を見ます（CardU、CardV は card の面を張り、CardU x CardV = CardAxis）。
static const float3 CardAxis[6] = { float3(1.0, 0.0, 0.0), float3(-1.0, 0.0, 0.0), float3(0.0, 1.0, 0.0), float3(0.0, -1.0, 0.0), float3(0.0, 0.0, 1.0), float3(0.0, 0.0, -1.0) };
static const float3 CardU[6] = { float3(0.0, 0.0, -1.0), float3(0.0, 0.0, 1.0), float3(1.0, 0.0, 0.0), float3(1.0, 0.0, 0.0), float3(1.0, 0.0, 0.0), float3(-1.0, 0.0, 0.0) };
static const float3 CardV[6] = { float3(0.0, 1.0, 0.0), float3(0.0, 1.0, 0.0), float3(0.0, 0.0, -1.0), float3(0.0, 0.0, 1.0), float3(0.0, 1.0, 0.0), float3(0.0, 1.0, 0.0) };
float3 ToLocal(LumenObject item, float3 p)
{
    return float3(dot(item.WorldToLocal0.xyz, p) + item.WorldToLocal0.w, dot(item.WorldToLocal1.xyz, p) + item.WorldToLocal1.w, dot(item.WorldToLocal2.xyz, p) + item.WorldToLocal2.w);
}
float3 ToLocalDirection(LumenObject item, float3 d)
{
    return float3(dot(item.WorldToLocal0.xyz, d), dot(item.WorldToLocal1.xyz, d), dot(item.WorldToLocal2.xyz, d));
}
float3 ToWorld(LumenObject item, float3 q)
{
    return float3(dot(item.LocalToWorld0.xyz, q) + item.LocalToWorld0.w, dot(item.LocalToWorld1.xyz, q) + item.LocalToWorld1.w, dot(item.LocalToWorld2.xyz, q) + item.LocalToWorld2.w);
}
// normal は inverse transpose を通して mesh 空間から world へ変換します。WorldToLocal の各行に normal の成分を重み付けします。
float3 ToWorldNormal(LumenObject item, float3 n)
{
    return normalize(item.WorldToLocal0.xyz * n.x + item.WorldToLocal1.xyz * n.y + item.WorldToLocal2.xyz * n.z);
}
float3 ToLocalNormal(LumenObject item, float3 n)
{
    return normalize(item.LocalToWorld0.xyz * n.x + item.LocalToWorld1.xyz * n.y + item.LocalToWorld2.xyz * n.z);
}
// mesh 空間の単位距離あたりのメートル数。その空間の方向に沿った object のスケールです。
float WorldScale(LumenObject item, float3 axis)
{
    return length(float3(dot(item.LocalToWorld0.xyz, axis), dot(item.LocalToWorld1.xyz, axis), dot(item.LocalToWorld2.xyz, axis)));
}
// mesh 空間の点が card f に投影される位置：card 上の xy は [-1, 1]（y は上方向）、z は card 面からの深度 [0, 1]。
float3 CardCoordinates(LumenObject item, uint face, float3 q, out float depthExtent)
{
    float3 centre = (item.BoundsMin.xyz + item.BoundsMax.xyz) * 0.5;
    float3 halfSize = max((item.BoundsMax.xyz - item.BoundsMin.xyz) * 0.5, 1e-5);
    float hu = dot(abs(CardU[face]), halfSize);
    float hv = dot(abs(CardV[face]), halfSize);
    float hn = dot(abs(CardAxis[face]), halfSize);
    float3 offset = q - centre;
    depthExtent = 2.0 * hn;
    return float3(dot(offset, CardU[face]) / hu, dot(offset, CardV[face]) / hv, (hn - dot(offset, CardAxis[face])) / (2.0 * hn));
}
float3 CardPoint(LumenObject item, uint face, float2 clip, float depth)
{
    float3 centre = (item.BoundsMin.xyz + item.BoundsMax.xyz) * 0.5;
    float3 halfSize = max((item.BoundsMax.xyz - item.BoundsMin.xyz) * 0.5, 1e-5);
    float hu = dot(abs(CardU[face]), halfSize);
    float hv = dot(abs(CardV[face]), halfSize);
    float hn = dot(abs(CardAxis[face]), halfSize);
    return centre + CardU[face] * (clip.x * hu) + CardV[face] * (clip.y * hv) + CardAxis[face] * (hn - depth * 2.0 * hn);
}
// 届く範囲の端で、なめらかに 0 にする。
float RangeWindow(float distance, float range)
{
    float ratio = (distance * distance) / max(range * range, 1e-4);
    float windowed = saturate(1.0 - ratio * ratio);
    return windowed * windowed;
}
// 光る物を distance だけ離れて見る拡散の光線が、数えてよい発光の割合。残りは直接光（面の光）が数えている。
// 直接光は範囲の端で弱まるので、その分は間接光が数える。
float IndirectEmission(LumenObject item, float distance)
{
    return item.Cards.z == 0u ? 1.0 : 1.0 - f16tof32(item.Cards.z) * RangeWindow(distance, f16tof32(item.Cards.z >> 16));
}
// 指定された normal を持つ mesh 空間上の点における surface cache の radiance。点を向く card のみを使い、capture 済みの
// depth がその点の深度と一致する場合に限ります（card 自身の mesh に隠れた部分は見えません）。w は合計 weight（0 = 見た card なし）。
float4 SampleCards(LumenObject item, float3 q, float3 localNormal, out float3 emission)
{
    emission = 0.0;
    float3 total = 0.0;
    float weightSum = 0.0;
    [loop] for (uint face = 0; face < 6; face++)
    {
        if ((item.Cards.y & (1u << face)) == 0u)
        {
            continue;
        }
        float facing = dot(localNormal, CardAxis[face]);
        if (facing <= 0.1)
        {
            continue;
        }
        float depthExtent;
        float3 coordinates = CardCoordinates(item, face, q, depthExtent);
        if (any(abs(coordinates.xy) > 1.02))
        {
            continue;
        }
        uint4 card = Cards[item.Cards.x + face];
        float2 size = float2(card.zw);
        float2 texel = (float2)card.xy + float2(coordinates.x * 0.5 + 0.5, 0.5 - coordinates.y * 0.5) * size;
        texel = clamp(texel, (float2)card.xy + 0.5, (float2)card.xy + size - 0.5);
        int3 nearest = int3(int2(texel), 0);
        if (CardAlbedo.Load(nearest).a < 0.5)
        {
            continue;
        }
        // capture 済み depth は、この点の depth と一致する必要があります。許容誤差は3 texel 分（メートル単位）および box depth の2 %です。
        float3 halfSize = (item.BoundsMax.xyz - item.BoundsMin.xyz) * 0.5;
        float texelMeters = max(2.0 * dot(abs(CardU[face]), halfSize) * WorldScale(item, CardU[face]) / size.x,
            2.0 * dot(abs(CardV[face]), halfSize) * WorldScale(item, CardV[face]) / size.y);
        float depthMeters = depthExtent * WorldScale(item, CardAxis[face]);
        float tolerance = max(0.15, 3.0 * texelMeters) + 0.02 * depthMeters;
        if (abs(CardDepth.Load(nearest) - coordinates.z) * depthMeters > tolerance)
        {
            continue;
        }
        float weight = facing * facing;
        total += CardRadiance.SampleLevel(LinearClamp, texel * Surface.y, 0).rgb * weight;
        emission += CardEmissive.SampleLevel(LinearClamp, texel * Surface.y, 0).rgb * weight;
        weightSum += weight;
    }
    emission *= asfloat(item.Cards.w) / max(weightSum, 1e-6);
    return weightSum > 0.0 ? float4(total / weightSum, weightSum) : float4(0.0, 0.0, 0.0, 0.0);
}
// render-space の点に最も近い surface を持つ object（object grid の column から検索）と、その空間上の点。
bool FindObject(float3 p, float accept, out uint found, out float3 foundLocal)
{
    found = 0u;
    foundLocal = 0.0;
    int2 cell = int2(floor((p.xz - GridOrigin.xz) / GridOrigin.w));
    if (any(cell < 0) || any(cell >= (int)Grid.x))
    {
        return false;
    }
    uint2 range = GridCells[(uint)cell.y * Grid.x + (uint)cell.x];
    float best = accept;
    bool hasFound = false;
    [loop] for (uint i = 0; i < min(range.y, MaximumCellObjects); i++)
    {
        CellObject entry = GridObjects[range.x + i];
        float3 away = max(entry.Low - p, p - entry.High);
        // 下の BoxDistance が best 以上になると分かる物だけを除くので、選ばれる物は変わりません。
        if (max(away.x, max(away.y, away.z)) >= best * entry.Reach)
        {
            continue;
        }
        uint index = entry.Object;
        LumenObject item = Objects[index];
        float3 q = ToLocal(item, p);
        float scale = item.BoundsMax.w;
        float3 margin = (accept / max(scale, 1e-4)) + (item.BoundsMax.xyz - item.BoundsMin.xyz) * 0.02;
        if (any(q < item.BoundsMin.xyz - margin) || any(q > item.BoundsMax.xyz + margin))
        {
            continue;
        }
        MeshRecord mesh = Meshes[asuint(item.BoundsMin.w)];
        // どちらも本当の距離の下限なので、軽い box の方で今の候補より遠いと分かれば、距離場は読みません。
        float box = BoxDistance(mesh, item.WorldToLocal0.xyz, item.WorldToLocal1.xyz, item.WorldToLocal2.xyz, q);
        if (box >= best)
        {
            continue;
        }
        float d = max(abs(MeshDistance(mesh, q)) * scale, box);
        if (d < best)
        {
            best = d;
            found = index;
            foundLocal = q;
            hasFound = true;
        }
    }
    return hasFound;
}
struct SurfaceHit
{
    float Distance;     // ray 上の距離（hit しなかった場合は trace の終点）
    float VoxelSize;    // global field で hit した voxel
    bool Hit;
    bool HasObject;     // そこに surface cache object があるか（ない場合は cache にない mesh）
    uint Object;
    float3 Local;       // object 空間上での hit 点
};
// 光線の通る直線が、mesh を囲む箱を通るか。通らない光線は、どんな形の mesh にも当たりません。
bool CrossesBox(MeshRecord mesh, float3 q, float3 localDirection)
{
    float3 low = mesh.BoundsMin + 2.0 * mesh.VoxelSize;
    float3 high = mesh.BoundsMin + (float3(mesh.Resolution) - 2.0) * mesh.VoxelSize;
    float3 step = select(abs(localDirection) < 1e-6, 1e-6, localDirection);
    float3 a = (low - q) / step;
    float3 b = (high - q) / step;
    float3 enter = min(a, b);
    float3 leave = max(a, b);
    return max(enter.x, max(enter.y, enter.z)) <= min(leave.x, min(leave.y, leave.z));
}
// mesh 空間で d だけ離れた q を、当たりとしてよいか。d は、一番縮んだ軸の縮尺で小さく見積もってあるので、薄く伸ばした物では、
// 横へ大きく外れた光線も近く見えます。面の向きの縮尺で測り直し、面の横を通り過ぎて離れていく光線も除きます。物の内側へ入った点は、
// 光漏れを防ぐため必ず当たりとします。
bool Touches(LumenObject item, MeshRecord mesh, float3 q, float d, float3 localDirection)
{
    // 下の許しは距離場の目盛りほどの幅があるので、それだけでは物が一回り大きく見え、遠い光ほど明るく数えすぎます。
    if (d > 0.0 && !CrossesBox(mesh, q, localDirection))
    {
        return false;
    }
    if (abs(d) <= mesh.VoxelSize * 0.25)
    {
        return true;
    }
    // 最小スケールで縮めても遠ければ、本当の距離はそれより遠い。
    if (abs(d) * item.BoundsMax.w > max(0.03, mesh.VoxelSize * item.BoundsMax.w))
    {
        return false;
    }
    float3 normal = MeshNormal(mesh, q);
    float scale = 1.0 / max(length(item.WorldToLocal0.xyz * normal.x + item.WorldToLocal1.xyz * normal.y + item.WorldToLocal2.xyz * normal.z), 1e-6);
    return abs(d) * scale <= max(0.03, mesh.VoxelSize * scale) && (d <= 0.0 || dot(normal, localDirection) <= 0.0);
}
// global distance field 内の sphere tracing。検出した各候補（surface から半 voxel の位置）は、最も近い object 自身の
// mesh distance field で確認します。これははるかに高解像度です。surface の近くだけを通る ray は先へ進み、voxel より薄い壁にも hit します。
// surface cache object のない候補（cache の表示距離より遠い mesh）は、card がなくても hit とします。
SurfaceHit TraceSurface(float3 origin, float3 direction, float tMin, float tMax, uint maximumSteps)
{
    SurfaceHit result;
    result.Distance = tMax;
    result.VoxelSize = 0.0;
    result.Hit = false;
    result.HasObject = false;
    result.Object = 0u;
    result.Local = 0.0;
    float t = tMin;
    [loop] for (uint attempt = 0; attempt < 16; attempt++)
    {
        float4 candidate = TraceGlobal(origin, direction, t, tMax, maximumSteps);
        if (candidate.z <= 0.5)
        {
            // 歩数が尽きた ray は、空ではなく、何も分からない surface に当たったとみなします。
            if (candidate.w > 0.5)
            {
                result.Distance = candidate.x;
                result.Hit = true;
            }
            return result;
        }
        uint index;
        float3 q;
        if (!FindObject(origin + direction * candidate.x, max(candidate.y * 1.5, 0.3), index, q))
        {
            result.Distance = candidate.x;
            result.VoxelSize = candidate.y;
            result.Hit = true;
            return result;
        }
        LumenObject item = Objects[index];
        MeshRecord mesh = Meshes[asuint(item.BoundsMin.w)];
        float3 localStep = ToLocalDirection(item, direction);
        float localPerWorld = max(length(localStep), 1e-6);
        float3 localDirection = localStep / localPerWorld;
        float travelled = 0.0;
        float d = MeshDistance(mesh, q);
        [loop] for (uint refine = 0; refine < 8 && abs(d) > mesh.VoxelSize * 0.25; refine++)
        {
            q += localDirection * d;
            travelled += d;
            d = MeshDistance(mesh, q);
        }
        if (Touches(item, mesh, q, d, localDirection))
        {
            result.Distance = candidate.x + travelled / localPerWorld;
            result.VoxelSize = candidate.y;
            result.Hit = true;
            result.HasObject = true;
            result.Object = index;
            result.Local = q;
            return result;
        }
        t = candidate.x + candidate.y * 0.5;
        if (t >= tMax)
        {
            return result;
        }
    }
    result.Distance = t;
    result.Hit = true;
    return result;
}
// surface の上の点 p から出る光線を、p の surface 自身に当たらない高さから始める点。光線の上から始めるので、見える向きはずれません。
// 真上へ持ち上げるだけでは、近くの物が実際より近く、大きく見えます。光線がその高さへ届くまでの横の道に物があれば、その手前から始めます。
float3 RayStart(float3 p, float3 n, float3 direction, out float voxelSize)
{
    SampleGlobalDistance(p, voxelSize);
    float lift = voxelSize * 0.75;
    float3 above = p + n * lift;
    float up = dot(direction, n);
    float3 along = direction - n * up;
    float side = length(along);
    float reach = lift * min(side / max(up, 1e-4), 4.0);
    if (reach <= 1e-3)
    {
        return above;
    }
    float4 path = TraceGlobal(above, along / side, 0.0, reach, 8);
    float open = min(path.x, reach);
    if (path.z > 0.5)
    {
        open = max(open - voxelSize * 0.25, 0.0);
    }
    return above + along * (open / side);
}
// ray が hit した surface から出る光：hit した object の card。点を見た card がない（または保持する object がない）場合は found = false。
// diffuse なら、直接光で数えた発光を除く（distance は、光を受ける面からの距離）。反射は、映る物をそのまま見せるので除かない。
// removed は、除いた発光の明るさ。
float3 SurfaceRadiance(SurfaceHit hit, float distance, bool diffuse, out bool found, out float removed)
{
    removed = 0.0;
    found = false;
    if (!hit.HasObject)
    {
        return 0.0;
    }
    LumenObject item = Objects[hit.Object];
    float3 emission;
    float4 cards = SampleCards(item, hit.Local, MeshNormal(Meshes[asuint(item.BoundsMin.w)], hit.Local), emission);
    found = cards.a > 0.0;
    float kept = diffuse ? IndirectEmission(item, distance) : 1.0;
    removed = Luminance(emission) * (1.0 - kept);
    return cards.rgb + emission * kept;
}
float3 SurfaceRadiance(SurfaceHit hit, float distance, bool diffuse, out bool found)
{
    float removed;
    return SurfaceRadiance(hit, distance, diffuse, found, removed);
}

// surface の上の点 p から見た、p の surface 自身の明るさ。card が無ければ 0。
float3 OwnRadiance(float3 p, float3 n)
{
    uint index;
    float3 q;
    if (!FindObject(p, 0.1, index, q))
    {
        return 0.0;
    }
    LumenObject item = Objects[index];
    float3 emission;
    return SampleCards(item, q, ToLocalNormal(item, n), emission).rgb;
}

// 当たった物の発光の色（明るさ 1）。点を最もよく向く card の一番近い texel を読む。
float3 EmissionTint(SurfaceHit hit)
{
    if (!hit.HasObject)
    {
        return 1.0;
    }
    LumenObject item = Objects[hit.Object];
    float3 localNormal = MeshNormal(Meshes[asuint(item.BoundsMin.w)], hit.Local);
    float best = 0.0;
    uint chosen = 6u;
    [unroll] for (uint face = 0; face < 6; face++)
    {
        float facing = dot(localNormal, CardAxis[face]);
        if ((item.Cards.y & (1u << face)) != 0u && facing > best)
        {
            best = facing;
            chosen = face;
        }
    }
    if (chosen == 6u)
    {
        return 1.0;
    }
    float depthExtent;
    float2 coordinates = CardCoordinates(item, chosen, hit.Local, depthExtent).xy;
    uint4 card = Cards[item.Cards.x + chosen];
    float2 size = float2(card.zw);
    float2 texel = clamp(float2(coordinates.x * 0.5 + 0.5, 0.5 - coordinates.y * 0.5) * size, 0.5, size - 0.5) + (float2)card.xy;
    float3 emission = CardEmissive.Load(int3(int2(texel), 0)).rgb;
    float level = Luminance(emission);
    return level > 0.0 ? emission / level : 1.0;
}

// ---- Radiance cache --------------------------------------------------------------------------------------------------------------------
uint CacheProbe(uint level, int3 local)
{
    uint resolution = Cache.y;
    uint3 slot = ((uint3)local + CacheSlot[level].xyz) % resolution;
    return CacheSlot[level].w + (slot.z * resolution + slot.y) * resolution + slot.x;
}
float2 CacheAtlasUv(uint probe, float3 direction)
{
    uint row = Cache.z;
    float2 origin = float2((float)(probe % row), (float)(probe / row)) * (float)CacheTile;
    float2 texel = origin + 1.0 + (OctahedralEncode(direction) * 0.5 + 0.5) * (float)OctahedronTexels;
    uint width;
    uint height;
    CacheRadiance.GetDimensions(width, height);
    return texel / float2(width, height);
}
// p を囲む probe のうち最も細かい level で trilinear 補間します。Mode 0 = n 方向の irradiance、1 = n 方向に沿う radiance。見つかった場合 w = 1。
// p から見えない probe（壁の向こう側など）は混ぜません。混ぜると、屋外の明るさが薄い壁を抜けて室内へ漏れます。
// removed は、直接光で数えたために probe が除いた発光の明るさ（Mode 1 だけ）。反射はこれを足し戻す。
float4 CacheLookup(float3 p, float3 n, uint mode, out float removed)
{
    removed = 0.0;
    float voxelSize;
    float clear = SampleGlobalDistance(p, voxelSize);
    // Mode 0 の p は surface の上なので、surface 自身に当たらない所から見通しを調べます。
    float3 eye = p;
    if (mode == 0u)
    {
        eye += n * (voxelSize * 0.75);
        clear = SampleGlobalDistance(eye, voxelSize);
    }
    [loop] for (uint level = 0; level < Cache.x; level++)
    {
        float spacing = CacheScale[level].x;
        float3 grid = (p - CacheOrigin[level].xyz) / spacing;
        float last = CacheScale[level].y - 1.0;
        if (any(grid < 0.0) || any(grid > last))
        {
            continue;
        }
        float3 base = min(floor(grid), last - 1.0);
        float3 alpha = saturate(grid - base);
        float4 total = 0.0;
        float weightSum = 0.0;
        [unroll] for (uint corner = 0; corner < 8; corner++)
        {
            int3 offset = int3(corner & 1u, (corner >> 1) & 1u, (corner >> 2) & 1u);
            int3 local = int3(base) + offset;
            uint probe = CacheProbe(level, local);
            if (CacheValid[probe] == 0u || CacheIrradiance[probe * 9].w <= 0.0)
            {
                continue;
            }
            float3 trilinear = lerp(1.0 - alpha, alpha, (float3)offset);
            float weight = trilinear.x * trilinear.y * trilinear.z;
            float3 probePosition = CacheOrigin[level].xyz + (float3)local * spacing;
            float3 towardProbe = probePosition - p;
            float towardLength = length(towardProbe);
            float3 sight = probePosition - eye;
            float sightLength = length(sight);
            if (weight <= 1e-4 || (sightLength > clear
                && TraceGlobal(eye, sight / sightLength, voxelSize * 0.5, sightLength - voxelSize * 0.75, 12).z > 0.5))
            {
                continue;
            }
            if (mode == 0u && towardLength > 1e-4)
            {
                float wrap = (dot(towardProbe / towardLength, n) + 1.0) * 0.5;
                weight *= wrap * wrap + 0.05;
            }
            float4 value;
            if (mode == 0u)
            {
                float basis[9];
                ShBasis(n, basis);
                value = 0.0;
                [unroll] for (uint i = 0; i < 9; i++)
                {
                    value.rgb += CacheIrradiance[probe * 9 + i].rgb * basis[i];
                }
                value = max(value, 0.0);
            }
            else
            {
                value = CacheRadiance.SampleLevel(LinearClamp, CacheAtlasUv(probe, n), 0);
            }
            total += value * weight;
            weightSum += weight;
        }
        if (weightSum > 1e-4)
        {
            removed = total.a / weightSum;
            return float4(total.rgb / weightSum, 1.0);
        }
    }
    return float4(0.0, 0.0, 0.0, 0.0);
}
float4 CacheLookup(float3 p, float3 n, uint mode)
{
    float removed;
    return CacheLookup(p, n, mode, removed);
}

// 使える probe がない所の、空からの irradiance。n の先が何かに塞がれていれば 0 です。
float3 OpenSkyIrradiance(float3 p, float3 n)
{
    if (SkyLightParams.x <= 0.5)
    {
        return 0.0;
    }
    float voxelSize;
    SampleGlobalDistance(p, voxelSize);
    float4 roof = TraceGlobal(p + n * voxelSize, n, voxelSize * 0.5, 100.0, 24);
    return roof.z > 0.5 ? 0.0 : EvaluateSkyIrradiance(n);
}
// ---- Screen ------------------------------------------------------------------------------------------------------------------------------
float3 PixelRay(float2 pixel)
{
    float2 ndc = float2((pixel.x + 0.5) / (float)Screen.x * 2.0 - 1.0, 1.0 - (pixel.y + 0.5) / (float)Screen.y * 2.0);
    float4 nearPoint = mul(float4(ndc, 0.0, 1.0), InverseViewProjection);
    float4 farPoint = mul(float4(ndc, 1.0, 1.0), InverseViewProjection);
    return normalize(farPoint.xyz / farPoint.w - nearPoint.xyz / nearPoint.w);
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
    float3 offset = nearPoint.xyz / nearPoint.w - Camera.xyz;
    float3 lateral = offset - forward * dot(offset, forward);
    return Camera.xyz + lateral + forward * sqrt(max(distance * distance - dot(lateral, lateral), 0.0));
}
float3 SurfacePosition(uint2 pixel, float distance)
{
    if (ParallelView())
    {
        return ParallelPosition(float2((pixel.x + 0.5) / (float)Screen.x * 2.0 - 1.0, 1.0 - (pixel.y + 0.5) / (float)Screen.y * 2.0), distance);
    }
    return Camera.xyz + PixelRay((float2)pixel) * distance;
}
// surface から見る側への向き。
float3 TowardView(float3 position)
{
    if (ParallelView())
    {
        return -normalize(InverseViewProjection[2].xyz);
    }
    return normalize(Camera.xyz - position);
}
float CurrentExposure()
{
    return (Pass.w & FlagAutoExposure) != 0u ? ExposureState[0].y : Temporal.w;
}
// 光線 1 本の、露出を掛けた明るさに上限を設けます。
float3 LimitRay(float3 radiance, float maximum)
{
    float brightness = max(radiance.r, max(radiance.g, radiance.b)) * CurrentExposure();
    return brightness > maximum ? radiance * (maximum / brightness) : radiance;
}
float HistoryExposure()
{
    return (Pass.w & FlagAutoExposure) != 0u ? HistoryExposureState[0].y : Camera.w;
}
// render-space の点があった位置における、前 frame の照明済み色（exposure を除去済み）。画面外または履歴なしの場合は w = 0。
float4 HistoryColor(float3 p)
{
    if ((Pass.w & FlagSceneColorHistory) == 0u)
    {
        return float4(0.0, 0.0, 0.0, 0.0);
    }
    float4 clip = mul(float4(p, 1.0), PreviousViewProjection);
    if (clip.w <= 1e-4)
    {
        return float4(0.0, 0.0, 0.0, 0.0);
    }
    float2 uv = float2(clip.x / clip.w * 0.5 + 0.5, 0.5 - clip.y / clip.w * 0.5);
    if (any(uv <= 0.0) || any(uv >= 1.0))
    {
        return float4(0.0, 0.0, 0.0, 0.0);
    }
    float exposure = HistoryExposure();
    uint width, height;
    SceneColorHistory.GetDimensions(width, height);
    float2 texel = uv * float2(width, height) - 0.5;
    int2 basePixel = (int2)floor(texel);
    int2 last = int2(width, height) - 1;
    float2 weight = frac(texel);
    // Radiance must interpolate in linear light, including at the edge of the history.
    float3 a = exp2(SceneColorHistory.Load(int3(clamp(basePixel, 0, last), 0)).rgb);
    float3 b = exp2(SceneColorHistory.Load(int3(clamp(basePixel + int2(1, 0), 0, last), 0)).rgb);
    float3 c = exp2(SceneColorHistory.Load(int3(clamp(basePixel + int2(0, 1), 0, last), 0)).rgb);
    float3 d = exp2(SceneColorHistory.Load(int3(clamp(basePixel + 1, 0, last), 0)).rgb);
    float3 color = (lerp(lerp(a, b, weight.x), lerp(c, d, weight.x), weight.y) - 1.0) / AIGE_SCENE_COLOR_LOG_SCALE;
    if (!(exposure > 0.0) || any(!isfinite(color)))
    {
        return float4(0.0, 0.0, 0.0, 0.0);
    }
    return float4(Sanitize(color / exposure, MaximumRadiance), 1.0);
}
// ray 上の点が投影される場所で画面上の surface よりどれだけ後方にあるか：x = その深度（surface より前方なら負）、y = surface の
// 距離（0 = 空）。z = 点が画面外、またはカメラの後方にある場合は0。
float3 ScreenDepth(float3 q)
{
    float4 clip = mul(float4(q, 1.0), CameraViewProjection);
    if (clip.w <= 1e-4)
    {
        return float3(0.0, 0.0, 0.0);
    }
    float2 uv = float2(clip.x / clip.w * 0.5 + 0.5, 0.5 - clip.y / clip.w * 0.5);
    if (any(uv <= 0.0) || any(uv >= 1.0))
    {
        return float3(0.0, 0.0, 0.0);
    }
    float sceneDistance = SurfaceDistance.Load(int3(int2(uv * (float2)Screen.xy), 0));
    return float3(length(q - Camera.xyz) - sceneDistance, sceneDistance, 1.0);
}
// 今 frame の surface prepass の depth を ray に沿って march します。step が画面上の surface の前方から後方へ移ると crossing を
// 二分探索します。ray が surface のすぐ後ろにある場合だけ hit とします（object の裏側を通る ray は hit ではありません）。
// 直接光で数えた光る物の面か。画面の色には発光も混ざっているので、拡散の光線はこの面を画面から拾わず、card で調べ直す。
bool OnDirectEmitter(float3 p)
{
    uint index;
    float3 q;
    return FindObject(p, 0.3, index, q) && Objects[index].Cards.z != 0u;
}
bool ScreenTrace(float3 origin, float3 direction, float maximumDistance, uint steps, float jitter, bool diffuse, out float3 radiance, out float reached)
{
    radiance = 0.0;
    reached = 0.0;
    float previous = 0.0;
    [loop] for (uint i = 0; i < steps; i++)
    {
        float fraction = ((float)i + jitter) / (float)steps;
        float t = maximumDistance * fraction * fraction + 0.02;
        float3 depth = ScreenDepth(origin + direction * t);
        if (depth.z <= 0.0)
        {
            return false;
        }
        if (depth.y > 0.0 && depth.x > 0.0)
        {
            float low = previous;
            float high = t;
            [unroll] for (uint refine = 0; refine < 6; refine++)
            {
                float middle = (low + high) * 0.5;
                float3 middleDepth = ScreenDepth(origin + direction * middle);
                if (middleDepth.y > 0.0 && middleDepth.x > 0.0)
                {
                    high = middle;
                }
                else
                {
                    low = middle;
                }
            }
            float3 crossing = ScreenDepth(origin + direction * high);
            if (crossing.y > 0.0 && crossing.x < 0.05 + 0.01 * crossing.y + 0.5 * (high - low))
            {
                float4 history = HistoryColor(origin + direction * high);
                if (history.w <= 0.0 || (diffuse && (Pass.w & FlagDirectEmission) != 0u && OnDirectEmitter(origin + direction * high)))
                {
                    return false;
                }
                radiance = history.rgb;
                reached = high;
                return true;
            }
        }
        previous = t;
    }
    return false;
}

// ---- サーフェスキャッシュへの直接光 ----------------------------------------------------------------------------------------------------
float ComputeAtlasShadowProjected(float3 projected, float2 tileUv, float4 uvScaleOffset, float shadowBias)
{
    float2 atlasUv = tileUv * uvScaleOffset.xy + uvScaleOffset.zw;
    float bias = max(shadowBias, 0.0);
    // The Stage shadow pixel shader stores log depth. Apply the bias in projected depth first.
    float z = saturate(projected.z - bias);
    float comparisonDepth = EncodeComparisonDepth(z);
    // 幅は 4096。枠は正方形なので、高さは枠の UV の比から求まる（Stage の ShadowAtlasExtent と同じ）。
    float2 texel = 1.0 / float2(4096.0, round(4096.0 * uvScaleOffset.x / uvScaleOffset.y));
    float2 tileMin = uvScaleOffset.zw + texel * 0.5;
    float2 tileMax = uvScaleOffset.zw + uvScaleOffset.xy - texel * 0.5;
    float visibility = 0.0;
    [unroll] for (int x = -1; x <= 1; x++)
    {
        [unroll] for (int y = -1; y <= 1; y++)
        {
            visibility += ShadowAtlas.SampleCmpLevelZero(ShadowSampler, clamp(atlasUv + float2(x, y) * texel, tileMin, tileMax), comparisonDepth);
        }
    }
    return visibility / 9.0;
}
// 太陽が cascade から見えるか（Stage program と同様）。cascade の外では -1。
float CascadedShadow(float3 worldPosition, float3 normal, float biasMeters)
{
    [unroll] for (int cascade = 0; cascade < 4; cascade++)
    {
        float4 sphere = CascadeSpheres[cascade];
        float3 offset = worldPosition - sphere.xyz;
        if (dot(offset, offset) < sphere.w * sphere.w * 0.96)
        {
            float texelWorld = 2.0 * sphere.w / (4096.0 * CascadeUvScaleOffsets[cascade].x);
            float4 shadowPosition = mul(float4(worldPosition + normal * (texelWorld * 1.5), 1.0), CascadeViewProjection[cascade]);
            float3 projected = shadowPosition.xyz / max(shadowPosition.w, 1e-5);
            float2 tileUv = projected.xy * float2(0.5, -0.5) + 0.5;
            if (any(tileUv <= 0.0) || any(tileUv >= 1.0) || projected.z <= 0.0 || projected.z >= 1.0)
            {
                return -1.0;
            }
            float depthBias = (max(biasMeters, 0.0) + texelWorld) / CascadeDepthRanges[cascade];
            return ComputeAtlasShadowProjected(projected, tileUv, CascadeUvScaleOffsets[cascade], depthBias);
        }
    }
    return -1.0;
}
float SunVisibility(float3 p, float3 n, float3 l, float biasMeters)
{
    float cascaded = CascadedShadow(p, n, biasMeters);
    if (cascaded >= 0.0)
    {
        return cascaded;
    }
    float voxelSize;
    SampleGlobalDistance(p, voxelSize);
    float4 hit = TraceGlobal(p + n * (voxelSize * 1.5), l, voxelSize * 0.5, 200.0, 64);
    return hit.z > 0.5 ? 0.0 : 1.0;
}
float ProjectedShadow(StructuredBuffer<ShadowProjectionData> projections, int index, float3 p, float bias)
{
    ShadowProjectionData projection = projections[index];
    float4 shadowPosition = mul(float4(p, 1.0), projection.ViewProjection);
    float3 projected = shadowPosition.xyz / max(shadowPosition.w, 1e-5);
    float2 tileUv = projected.xy * float2(0.5, -0.5) + 0.5;
    if (any(tileUv <= 0.0) || any(tileUv >= 1.0) || projected.z <= 0.0 || projected.z >= 1.0)
    {
        return 1.0;
    }
    return ComputeAtlasShadowProjected(projected, tileUv, projection.UvScaleOffset, bias);
}
// Stage の図にある同じ名前の関数と、同じ式にする。弱まり方の値が 0 なら距離の 2 乗、0 より大きければ範囲の端までなだらかに弱まる。
float DistanceAttenuation(LocalLightData light, float distance, float inverseSquare)
{
    float distSq = distance * distance;
    float rangeSq = max(light.PositionAndRange.w * light.PositionAndRange.w, 1e-4);
    float power = light.RightAndHalfWidth.y;
    if (power > 0.0)
    {
        return pow(saturate(1.0 - distSq / rangeSq), power);
    }
    float windowed = saturate(1.0 - distSq * distSq / (rangeSq * rangeSq));
    return windowed * windowed * inverseSquare;
}
// Stage の図にある同じ名前の関数と、同じ式にする。
// 長方形の光が点を照らす向き（xyz）と、余弦つき立体角（w。最大 π）。光の裏側では 0。
float4 RectangleIrradiance(LocalLightData light, float3 position)
{
    float3 center = light.PositionAndRange.xyz - position;
    float3 forward = light.DirectionAndInnerCos.xyz;
    if (dot(center, forward) >= -1e-5)
    {
        return float4(0.0, 0.0, 0.0, 0.0);
    }
    float3 right = light.RightAndHalfWidth.xyz * max(light.RightAndHalfWidth.w, 0.0);
    float3 up = light.UpAndHalfHeight.xyz * max(light.UpAndHalfHeight.w, 0.0);
    float3 a = normalize(center - right - up);
    float3 b = normalize(center + right - up);
    float3 c = normalize(center + right + up);
    float3 d = normalize(center - right + up);
    float4 cosines = float4(dot(a, b), dot(b, c), dot(c, d), dot(d, a));
    float4 weights = (1.5708 - 0.175 * cosines) * rsqrt(max(cosines + 1.0, 1e-4));
    float3 sum = weights.x * cross(a, b) + weights.y * cross(b, c) + weights.z * cross(c, d) + weights.w * cross(d, a);
    float amount = length(sum);
    if (amount <= 1e-9)
    {
        return float4(0.0, 0.0, 0.0, 0.0);
    }
    return float4(sum * ((dot(sum, forward) > 0.0 ? -1.0 : 1.0) / amount), min(0.5 * amount, PI));
}
// 広い光の一部が地平線に隠れるときの、面の向きによる明るさ。
float HorizonCosine(float cosine, float projectedSolidAngle)
{
    float sine = sqrt(max(projectedSolidAngle, 1e-9) / PI);
    if (cosine >= sine)
    {
        return cosine;
    }
    float lifted = max(cosine, -sine) + sine;
    return lifted * lifted / (4.0 * sine);
}
// frame 内のすべての light による surface point 上の irradiance（Lambert）。card は view に依存する光を保持しません。
float3 DirectIrradiance(float3 p, float3 n)
{
    float3 irradiance = 0.0;
    for (int k = 0; k < LightCounts.z; k++)
    {
        DirectionalLightData light = DirectionalLights[k];
        float3 l = normalize(light.DirectionAndShadowBias.xyz);
        float nDotL = saturate(dot(n, l));
        if (nDotL <= 0.0)
        {
            continue;
        }
        float visibility = LightCounts.y == k ? SunVisibility(p, n, l, light.DirectionAndShadowBias.w) : 1.0;
        irradiance += light.ColorTimesIntensity.xyz * nDotL * visibility;
    }
    uint localCount = (uint)min(max(LightCounts.x, 0), 128);
    [loop] for (uint i = 0; i < localCount; i++)
    {
        LocalLightData light = LocalLights[i];
        float3 toLight = light.PositionAndRange.xyz - p;
        float distance = length(toLight);
        float range = light.PositionAndRange.w;
        if (distance >= range || distance <= 1e-5)
        {
            continue;
        }
        float type = light.TypeAndPadding.x;
        if (type >= 1.5)
        {
            float4 rectangle = RectangleIrradiance(light, p);
            irradiance += light.ColorAndOuterCos.xyz * (rectangle.w * HorizonCosine(dot(n, rectangle.xyz), rectangle.w) * RangeWindow(distance, range));
            continue;
        }
        float3 l = toLight / distance;
        float nDotL = saturate(dot(n, l));
        if (nDotL <= 0.0)
        {
            continue;
        }
        float shadow = 1.0;
        float cone = 1.0;
        int projection = (int)light.TypeAndPadding.y;
        if (type < 0.5)
        {
            if (projection >= 0)
            {
                float3 toReceiver = -toLight;
                float3 a = abs(toReceiver);
                int face = a.x >= a.y && a.x >= a.z ? (toReceiver.x >= 0.0 ? 0 : 1) : (a.y >= a.z ? (toReceiver.y >= 0.0 ? 2 : 3) : (toReceiver.z >= 0.0 ? 4 : 5));
                if (projection + face < 6)
                {
                    shadow = ProjectedShadow(PointShadowProjections, projection + face, p, light.TypeAndPadding.z);
                }
            }
        }
        else
        {
            float cosAngle = dot(-l, light.DirectionAndInnerCos.xyz);
            cone = saturate((cosAngle - light.ColorAndOuterCos.w) / max(light.DirectionAndInnerCos.w - light.ColorAndOuterCos.w, 1e-4));
            cone *= cone;
            if (cone <= 0.0)
            {
                continue;
            }
            if (projection >= 0 && projection < LightCounts.w)
            {
                shadow = ProjectedShadow(SpotShadowProjections, projection, p, light.TypeAndPadding.z);
            }
        }
        irradiance += light.ColorAndOuterCos.xyz * nDotL * DistanceAttenuation(light, distance, 1.0 / max(distance * distance, 1e-4)) * cone * shadow;
    }
    return irradiance;
}

// ---- Passes ------------------------------------------------------------------------------------------------------------------------------
groupshared float3 SharedRadiance[64];
groupshared float SharedWeight[64];

// SharedRadiance に保持した64方向（thread ごとに1方向、octahedral）を irradiance SH に投影します。thread c < 9 は係数 c を返します。
float3 ProjectSharedToIrradiance(uint coefficient)
{
    float3 total = 0.0;
    float weightSum = 0.0;
    for (uint t = 0; t < 64; t++)
    {
        uint2 texel = uint2(t % OctahedronTexels, t / OctahedronTexels);
        float basis[9];
        ShBasis(TexelDirection(texel, float2(0.5, 0.5), (float)OctahedronTexels), basis);
        float weight = SharedWeight[t];
        total += SharedRadiance[t] * basis[coefficient] * weight;
        weightSum += weight;
    }
    return total * (4.0 * PI / max(weightSum, 1e-6)) * ShBandScale[coefficient];
}

// 9 個の係数でまとめた irradiance は、狭い範囲から届く光では、その正面で最大 1.0625 倍になります。向き n で、64 方向から直接求めた値に合わせる倍率です。
float3 IrradianceCorrection(float3 n)
{
    float3 exact = 0.0;
    float3 projected = 0.0;
    for (uint t = 0; t < 64; t++)
    {
        float facing = dot(TexelDirection(uint2(t % OctahedronTexels, t / OctahedronTexels), float2(0.5, 0.5), (float)OctahedronTexels), n);
        float3 light = SharedRadiance[t] * SharedWeight[t];
        exact += light * max(facing, 0.0);
        projected += light * (0.09375 + 0.5 * facing + 0.46875 * facing * facing);
    }
    return clamp(exact / max(projected, 1e-6), 0.5, 2.0);
}

// card texel の位置と normal。覆われていない texel なら false です。
bool CardSurface(uint4 item, uint4 card, uint2 inCard, out uint2 texel, out float3 p, out float3 n)
{
    texel = card.xy + inCard;
    p = 0.0;
    n = 0.0;
    if (any(inCard >= card.zw) || CardAlbedo.Load(int3(texel, 0)).a < 0.5)
    {
        return false;
    }
    LumenObject owner = Objects[item.z];
    float2 clip = float2(((float)inCard.x + 0.5) / (float)card.z * 2.0 - 1.0, 1.0 - ((float)inCard.y + 0.5) / (float)card.w * 2.0);
    p = ToWorld(owner, CardPoint(owner, item.w & 0xffu, clip, CardDepth.Load(int3(texel, 0))));
    n = ToWorldNormal(owner, CardNormal.Load(int3(texel, 0)).xyz * 2.0 - 1.0);
    return true;
}
groupshared float3 SharedNormal[64];
// surface cache の照り返し（Unreal の Radiosity に相当）。probe の補間ではなく surface 自身から ray を飛ばすので、薄い壁の向こうの光が漏れません。
// 8 x 8 texel が1本ずつ、4 x 4 の層に分けた cosine 分布の ray を担当し、同じ tile の結果を近さと向きで重み付けして共有します。
void CardGather(uint3 groupId, uint3 groupThread, uint groupIndex)
{
    uint4 item = WorkItems[groupId.x];
    uint4 card = Cards[item.x];
    uint2 inCard = uint2(item.y & 0xffffu, item.y >> 16) * 8u + groupThread.xy;
    uint2 texel;
    float3 p;
    float3 n;
    bool covered = CardSurface(item, card, inCard, texel, p, n);
    float3 radiance = 0.0;
    if (covered)
    {
        float2 u = ((float2)(groupThread.xy & 3u) + Random2(texel, Pass.z)) * 0.25;
        float radius = sqrt(u.x);
        float angle = 2.0 * PI * u.y;
        float3 t;
        float3 b;
        TangentFrame(n, t, b);
        float3 direction = normalize(t * (radius * cos(angle)) + b * (radius * sin(angle)) + n * sqrt(max(1.0 - u.x, 1e-4)));
        float voxelSize;
        float3 start = RayStart(p, n, direction, voxelSize);
        SurfaceHit hit = TraceSurface(start, direction, voxelSize * 0.25, Trace.x, 64);
        if (hit.Hit)
        {
            bool found;
            radiance = SurfaceRadiance(hit, dot(start - p, direction) + hit.Distance, true, found);
            if (!found)
            {
                float3 at = start + direction * hit.Distance;
                radiance = 0.18 * OpenSkyIrradiance(at, GlobalNormal(at, hit.VoxelSize)) / PI;
            }
        }
        else
        {
            radiance = SkyRadianceAt(direction);
        }
    }
    SharedRadiance[groupIndex] = Sanitize(radiance, MaximumRadiance);
    SharedNormal[groupIndex] = n;
    SharedWeight[groupIndex] = covered ? 1.0 : 0.0;
    GroupMemoryBarrierWithGroupSync();
    if (any(inCard >= card.zw))
    {
        return;
    }
    if (!covered)
    {
        CardIndirectOut[texel] = float4(0.0, 0.0, 0.0, 0.0);
        return;
    }
    float3 total = 0.0;
    float weightSum = 0.0;
    for (uint other = 0; other < 64u; other++)
    {
        float2 away = float2(other & 7u, other >> 3) - (float2)groupThread.xy;
        float alike = saturate(dot(SharedNormal[other], n));
        float weight = SharedWeight[other] * exp(-dot(away, away) / 18.0) * alike * alike * alike * alike;
        total += SharedRadiance[other] * weight;
        weightSum += weight;
    }
    float3 irradiance = PI * total / max(weightSum, 1e-6);
    float4 history = (item.w & FreshCard) != 0u ? float4(0.0, 0.0, 0.0, 0.0) : CardIndirectOut[texel];
    float frames = min(history.w + 1.0, MaximumCardFrames);
    CardIndirectOut[texel] = float4(Sanitize(lerp(history.rgb, irradiance, 1.0 / frames), MaximumRadiance), frames);
}

void CardLighting(uint3 groupId, uint3 groupThread)
{
    uint4 item = WorkItems[groupId.x];
    uint4 card = Cards[item.x];
    uint2 inCard = uint2(item.y & 0xffffu, item.y >> 16) * 8u + groupThread.xy;
    if (any(inCard >= card.zw))
    {
        return;
    }
    uint2 texel;
    float3 p;
    float3 n;
    if (!CardSurface(item, card, inCard, texel, p, n))
    {
        CardRadianceOut[texel] = float4(0.0, 0.0, 0.0, 0.0);
        return;
    }
    float4 albedo = CardAlbedo.Load(int3(texel, 0));
    float3 direct = DirectIrradiance(p, n);
    float3 bounce = CardIndirectOut[texel].rgb;
    float3 diffuse = saturate(albedo.rgb * Surface.z);
    // 発光は混ぜない。数える割合が光線ごとに違うので、SampleCards が読むときに足す。
    float3 radiance = diffuse * (direct + bounce) / PI;
    CardRadianceOut[texel] = float4(Sanitize(radiance, MaximumRadiance), 1.0);
}

void RadianceCacheTrace(uint3 groupId, uint3 groupThread, uint groupIndex)
{
    uint4 item = WorkItems[groupId.x];
    uint level = item.x;
    uint probe = item.y;
    int3 local = int3(item.w & 0xffu, (item.w >> 8) & 0xffu, (item.w >> 16) & 0xffu);
    float spacing = CacheScale[level].x;
    float3 p = CacheOrigin[level].xyz + (float3)local * spacing;
    float voxelSize;
    float fieldDistance = SampleGlobalDistance(p, voxelSize);
    bool active = true;
    float clearance = min(0.3 * spacing, voxelSize * 2.0);
    if (fieldDistance < clearance)
    {
        // geometry 内または接触位置にある probe を field の勾配に沿って外へ移動します（最大で spacing の半分）。まだ内部なら無効です。
        p += GlobalNormal(p, voxelSize) * min(clearance - fieldDistance, 0.5 * spacing);
        active = SampleGlobalDistance(p, voxelSize) > 0.0;
    }
    // cache の probe は毎回 texel 中心を trace します。以後、その radiance が変わるのはシーンが変化したときだけです。
    float3 direction = TexelDirection(groupThread.xy, float2(0.5, 0.5), (float)OctahedronTexels);
    float3 radiance = 0.0;
    float removed = 0.0;               // 直接光で数えたために除いた発光。反射が足し戻すので、アトラスの a に残す
    if (active)
    {
        SurfaceHit hit = TraceSurface(p, direction, voxelSize * 0.25, Trace.x, 96);
        if (hit.Hit)
        {
            bool found;
            radiance = SurfaceRadiance(hit, hit.Distance, true, found, removed);
            if (!found)
            {
                // card が見ていない surface：灰色の surface とみなします。
                float3 at = p + direction * hit.Distance;
                radiance = 0.18 * OpenSkyIrradiance(at, GlobalNormal(at, hit.VoxelSize)) / PI;
            }
        }
        else
        {
            radiance = SkyRadianceAt(direction);
        }
    }
    uint row = Cache.z;
    uint2 origin = uint2(probe % row, probe / row) * CacheTile;
    uint2 interior = origin + 1u + groupThread.xy;
    radiance = Sanitize(radiance, MaximumRadiance);
    removed = min(removed, MaximumRadiance);
    if (item.z != 0u && active)
    {
        float4 before = CacheRadianceOut[interior];
        radiance = lerp(Sanitize(before.rgb, MaximumRadiance), radiance, Temporal.z);
        removed = lerp(Sanitize(before.aaa, MaximumRadiance).x, removed, Temporal.z);
    }
    float4 stored = float4(radiance, removed);
    CacheRadianceOut[interior] = stored;
    // octahedral border は反転した edge を繰り返し、bilinear read を probe の内側に保ちます。
    uint last = OctahedronTexels - 1u;
    uint2 t = groupThread.xy;
    if (t.y == 0u) { CacheRadianceOut[origin + uint2(1u + last - t.x, 0u)] = stored; }
    if (t.y == last) { CacheRadianceOut[origin + uint2(1u + last - t.x, OctahedronTexels + 1u)] = stored; }
    if (t.x == 0u) { CacheRadianceOut[origin + uint2(0u, 1u + last - t.y)] = stored; }
    if (t.x == last) { CacheRadianceOut[origin + uint2(OctahedronTexels + 1u, 1u + last - t.y)] = stored; }
    if (t.x == 0u && t.y == 0u) { CacheRadianceOut[origin + uint2(OctahedronTexels + 1u, OctahedronTexels + 1u)] = stored; }
    if (t.x == last && t.y == 0u) { CacheRadianceOut[origin + uint2(0u, OctahedronTexels + 1u)] = stored; }
    if (t.x == 0u && t.y == last) { CacheRadianceOut[origin + uint2(OctahedronTexels + 1u, 0u)] = stored; }
    if (t.x == last && t.y == last) { CacheRadianceOut[origin] = stored; }
    SharedRadiance[groupIndex] = radiance;
    SharedWeight[groupIndex] = TexelSolidAngle(groupThread.xy, (float)OctahedronTexels);
    GroupMemoryBarrierWithGroupSync();
    if (groupIndex < 9u)
    {
        CacheIrradianceOut[probe * 9u + groupIndex] = float4(ProjectSharedToIrradiance(groupIndex), active ? 1.0 : 0.0);
    }
}

// 画面の点 1 つから出す光線は 64 本しかないので、小さくて明るい物に当たった 1 本が、周りの面を白く飛ばします。
// 画面で白く飛ぶ明るさを十分に超えた分は、数えません。下げすぎると、遠くの強い光が届かなくなります（25 m 先の 4 m 四方、1 万 cd/m² の面は、
// 露出 EV100 7 で明るさ 65 になり、10 で止めると 2 割も届かない）。面の明るさは、64 本の全部と周りの probe でならすので、64 でも斑点は目立ちません。
static const float MaximumGatheredBrightness = 64.0;
// 粗い面の反射は、1 画素で 4 本しか読まないので、同じ上限だと視点を動かした直後につやのある床がまだらになります。読むときに、もっと低い所で止めます。
static const float MaximumGatheredSpecularBrightness = 10.0;
void ScreenProbeTrace(uint3 groupId, uint3 groupThread, uint groupIndex)
{
    uint2 probe = groupId.xy;
    uint probeIndex = probe.y * ProbeGrid.x + probe.x;
    uint2 pixel = min(probe * ProbeGrid.z + uint2(Jitter.xy), Screen.xy - 1u);
    float distance = SurfaceDistance.Load(int3(pixel, 0));
    float3 n = normalize(SurfaceNormal.Load(int3(pixel, 0)).xyz);
    bool valid = distance > 0.0;
    float3 p = SurfacePosition(pixel, distance);
    if (groupIndex == 0u)
    {
        ProbeInfoOut[probeIndex * 2u] = float4(p, valid ? 1.0 : 0.0);
        ProbeInfoOut[probeIndex * 2u + 1u] = float4(n, distance);
    }
    float3 direction = TexelDirection(groupThread.xy, EvenTexelPlace(groupThread.xy, ProbeRayPlace(probe), (float)OctahedronTexels), (float)OctahedronTexels);
    float3 radiance = 0.0;
    if (valid)
    {
        if (dot(direction, n) <= 0.0)
        {
            // surface の下に見えるのは、surface 自身です。ここへ近くの probe の光を入れると、probe にだけ見える物（箱の上の面など）の
            // 明るさが harmonics に混ざり、上から届く光まで変わります。
            radiance = OwnRadiance(p, n);
        }
        else
        {
            bool done = false;
            float3 origin = p + n * (0.01 + 0.002 * distance);
            if ((Pass.w & FlagGatherScreenTraces) != 0u)
            {
                float reached;
                done = ScreenTrace(origin, direction, Trace.z, 12, Random2(pixel + groupThread.xy * 37u, Pass.z).x, true, radiance, reached);
            }
            if (!done)
            {
                // 途中から radiance cache に任せず、最後まで trace します。cache の probe は間隔が広く、方向も 64 しかないので、
                // 小さな光る物を、probe の場所しだいで何倍にも数えたり、見落としたりします。
                float voxelSize;
                float3 start = RayStart(p, n, direction, voxelSize);
                SurfaceHit hit = TraceSurface(start, direction, voxelSize * 0.25, Trace.x, 64);
                if (hit.Hit)
                {
                    bool found;
                    radiance = SurfaceRadiance(hit, dot(start - p, direction) + hit.Distance, true, found);
                    if (!found)
                    {
                        float4 cached = CacheLookup(start + direction * max(hit.Distance - hit.VoxelSize, 0.0), direction, 1u);
                        radiance = cached.w > 0.0 ? cached.rgb : 0.18 * OpenSkyIrradiance(start + direction * hit.Distance, -direction) / PI;
                    }
                }
                else
                {
                    radiance = SkyRadianceAt(direction);
                }
            }
        }
    }
    ProbeRadianceOut[probe * OctahedronTexels + groupThread.xy] = float4(LimitRay(Sanitize(radiance, MaximumRadiance), MaximumGatheredBrightness), valid ? 1.0 : 0.0);
}

void ScreenProbeFilter(uint3 groupId, uint3 groupThread, uint groupIndex)
{
    uint2 probe = groupId.xy;
    uint probeIndex = probe.y * ProbeGrid.x + probe.x;
    float4 centre = ProbeInfo[probeIndex * 2u];
    float4 centreNormal = ProbeInfo[probeIndex * 2u + 1u];
    float3 total = 0.0;
    float weightSum = 0.0;
    if (centre.w > 0.0)
    {
        float3 centreValue = ProbeRadiance.Load(int3(probe * OctahedronTexels + groupThread.xy, 0)).rgb;
        // 5x5 のバイラテラル空間フィルターで、角や段差への光漏れを抑えつつ低周波の斑点を均します。
        // 隣の明るい光線を、中心の明るさに合わせて抑えてはいけません。probe ごとに向きが違うので、明るいのは本物の光で、抑えた分だけ暗くなります。
        // 1 本ごとの上限は、光線を飛ばすときに LimitRay で掛けてあります。
        [unroll] for (int dy = -2; dy <= 2; dy++)
        {
            [unroll] for (int dx = -2; dx <= 2; dx++)
            {
                int2 neighbour = int2(probe) + int2(dx, dy);
                if (any(neighbour < 0) || any(neighbour >= int2(ProbeGrid.xy)))
                {
                    continue;
                }
                uint neighbourIndex = (uint)neighbour.y * ProbeGrid.x + (uint)neighbour.x;
                float4 position = ProbeInfo[neighbourIndex * 2u];
                float4 normal = ProbeInfo[neighbourIndex * 2u + 1u];
                if (position.w <= 0.0)
                {
                    continue;
                }
                float3 sampleValue = ProbeRadiance.Load(int3(neighbour * (int)OctahedronTexels + (int2)groupThread.xy, 0)).rgb;
                float weight = 1.0;
                if (dx != 0 || dy != 0)
                {
                    float plane = abs(dot(position.xyz - centre.xyz, centreNormal.xyz));
                    float planeWeight = saturate(1.0 - plane / (0.03 * centreNormal.w + 0.06));
                    float normalWeight = pow(saturate(dot(normal.xyz, centreNormal.xyz)), 12.0);
                    float spatialWeight = exp(-(float)(dx * dx + dy * dy) * 0.35);
                    weight = 0.7 * spatialWeight * planeWeight * normalWeight;
                }
                total += sampleValue * weight;
                weightSum += weight;
            }
        }
        SharedRadiance[groupIndex] = weightSum > 0.0 ? total / weightSum : centreValue;
    }
    else
    {
        SharedRadiance[groupIndex] = 0.0;
    }
    SharedWeight[groupIndex] = dot(QuarterWeights(groupThread.xy, (float)OctahedronTexels), 0.25);
    GroupMemoryBarrierWithGroupSync();
    if (groupIndex < 9u)
    {
        ProbeShOut[probeIndex * 9u + groupIndex] = float4(ProjectSharedToIrradiance(groupIndex) * IrradianceCorrection(centreNormal.xyz), centre.w);
    }
}

// pixel における screen probe の n 方向 irradiance。周囲の4 probe を、それぞれの plane と normal の適合度で重み付けします。w = weight。
float4 ProbeIrradiance(float2 pixel, float3 p, float3 n, float distance, float3 direction)
{
    float2 f = (pixel - Jitter.xy) / (float)ProbeGrid.z;
    int2 base = int2(floor(f));
    float2 alpha = saturate(f - (float2)base);
    float3 total = 0.0;
    float weightSum = 0.0;
    [unroll] for (uint corner = 0; corner < 4; corner++)
    {
        int2 offset = int2(corner & 1u, corner >> 1);
        int2 probe = clamp(base + offset, int2(0, 0), int2(ProbeGrid.xy) - 1);
        uint index = (uint)probe.y * ProbeGrid.x + (uint)probe.x;
        float4 position = ProbeInfo[index * 2u];
        if (position.w <= 0.0)
        {
            continue;
        }
        float4 normal = ProbeInfo[index * 2u + 1u];
        float2 bilinear = lerp(1.0 - alpha, alpha, (float2)offset);
        float plane = dot(position.xyz - p, n) / (0.02 * distance + 0.04);
        float nDot = saturate(dot(normal.xyz, n));
        float weight = bilinear.x * bilinear.y * exp(-plane * plane) * (nDot * nDot) + 1e-6;
        float basis[9];
        ShBasis(direction, basis);
        float3 value = 0.0;
        [unroll] for (uint i = 0; i < 9; i++)
        {
            value += ProbeSh[index * 9u + i].rgb * basis[i];
        }
        total += max(value, 0.0) * weight;
        weightSum += weight;
    }
    return weightSum > 1e-3 ? float4(total / weightSum, weightSum) : float4(0.0, 0.0, 0.0, 0.0);
}
// この pixel の surface が、前 frame の画面のどこにあったか。surface が別の場所だった（disocclusion）か画面外なら false。
bool PreviousPlace(float3 p, float3 n, out float2 uv)
{
    uv = 0.0;
    if ((Pass.w & FlagHistory) == 0u)
    {
        return false;
    }
    float4 clip = mul(float4(p, 1.0), PreviousViewProjection);
    if (clip.w <= 1e-4)
    {
        return false;
    }
    uv = float2(clip.x / clip.w * 0.5 + 0.5, 0.5 - clip.y / clip.w * 0.5);
    if (any(uv <= 0.0) || any(uv >= 1.0))
    {
        return false;
    }
    float expected = length(p - PreviousCamera.xyz);
    float previous = PreviousSurfaceDistance.SampleLevel(PointClamp, uv, 0);
    float3 previousNormal = PreviousSurfaceNormal.SampleLevel(PointClamp, uv, 0).xyz;
    return abs(previous - expected) <= 0.02 * expected + 0.03 && dot(previousNormal, n) >= 0.9;
}

// pixel の周り、probe 4 つ分までの 8 か所でも調べた平均。別の面の probe は、ProbeIrradiance が重みで除く。
float3 WideIrradiance(uint2 pixel, float3 p, float3 n, float distance, float4 centre)
{
    float3 total = centre.rgb * centre.w;
    float weightSum = centre.w;
    [loop] for (uint index = 0u; index < 8u; index++)
    {
        float angle = 2.0 * PI * ((float)index + 0.5) / 8.0;
        float radius = (index & 1u) != 0u ? 4.0 : 2.0;
        float2 place = (float2)pixel + float2(cos(angle), sin(angle)) * (radius * (float)ProbeGrid.z);
        if (any(place < 0.0) || any(place >= (float2)Screen.xy))
        {
            continue;
        }
        float4 value = ProbeIrradiance(place, p, n, distance, n);
        float weight = value.w * ((index & 1u) != 0u ? 0.5 : 0.8);
        total += value.rgb * weight;
        weightSum += weight;
    }
    return total / max(weightSum, 1e-6);
}
void Integrate(uint2 pixel)
{
    if (any(pixel >= Screen.xy))
    {
        return;
    }
    float distance = SurfaceDistance.Load(int3(pixel, 0));
    if (distance <= 0.0)
    {
        DiffuseOut[pixel] = float4(0.0, 0.0, 0.0, 0.0);
        DiffuseFramesOut[pixel] = 0.0;
        return;
    }
    float3 n = normalize(SurfaceNormal.Load(int3(pixel, 0)).xyz);
    float3 p = SurfacePosition(pixel, distance);
    float4 probes = ProbeIrradiance(pixel, p, n, distance, n);
    float3 irradiance;
    if (probes.w > 0.0)
    {
        irradiance = probes.rgb;
    }
    else
    {
        float4 cached = CacheLookup(p + n * 0.1, n, 0u);
        irradiance = cached.w > 0.0 ? cached.rgb : OpenSkyIrradiance(p, n);
    }
    irradiance += AmbientImageIrradiance(n);
    // 新しく見えた画素は、重ねた数で平均する。初めから小さい割合で混ぜると、最初の 1 コマの粗い値が長く残り、カメラを動かした縁に筋が出る。
    float frames = 1.0;
    float2 previousUv;
    if (!PreviousPlace(p, n, previousUv))
    {
        // ならす相手の履歴が無いので、代わりに広い範囲の probe とならす。1 コマの光線だけでは、大きなまだらになる。
        irradiance = probes.w > 0.0 ? WideIrradiance(pixel, p, n, distance, probes) + AmbientImageIrradiance(n) : irradiance;
    }
    else
    {
        frames = min(DiffuseFramesHistory.SampleLevel(PointClamp, previousUv, 0) * 255.0 + 1.0, 255.0);
        irradiance = lerp(DiffuseHistory.SampleLevel(LinearClamp, previousUv, 0).rgb, irradiance, max(1.0 / frames, Temporal.x));
    }
    DiffuseFramesOut[pixel] = frames / 255.0;
    // Unreal の Skylight Leaking：開けた空の irradiance のうち、少なくともこの割合を残します。
    irradiance = max(irradiance, Surface.w * EvaluateSkyIrradiance(n));
    DiffuseOut[pixel] = float4(Sanitize(irradiance, 1e9), distance);
}

// normal が +Z となる tangent frame 内での GGX visible normal sampling（Heitz 2018）。
float3 SampleGgxVisibleNormal(float3 view, float alpha, float2 u)
{
    float3 vh = normalize(float3(alpha * view.x, alpha * view.y, view.z));
    float lengthSquared = vh.x * vh.x + vh.y * vh.y;
    float3 t1 = lengthSquared > 0.0 ? float3(-vh.y, vh.x, 0.0) * rsqrt(lengthSquared) : float3(1.0, 0.0, 0.0);
    float3 t2 = cross(vh, t1);
    float r = sqrt(u.x);
    float phi = 2.0 * PI * u.y;
    float a = r * cos(phi);
    float b = r * sin(phi);
    float s = 0.5 * (1.0 + vh.z);
    b = (1.0 - s) * sqrt(saturate(1.0 - a * a)) + s * b;
    float3 nh = a * t1 + b * t2 + sqrt(saturate(1.0 - a * a - b * b)) * vh;
    return normalize(float3(alpha * nh.x, alpha * nh.y, max(nh.z, 1e-6)));
}
// rough lobe が見る specular light：反射方向周辺の screen probe irradiance を平均 radiance として扱います。
float3 RoughSpecular(uint2 pixel, float3 p, float3 n, float distance, float3 reflected)
{
    float4 probes = ProbeIrradiance(pixel, p, n, distance, reflected);
    if (probes.w > 0.0)
    {
        return probes.rgb / PI;
    }
    float4 cached = CacheLookup(p + n * 0.1, reflected, 0u);
    return (cached.w > 0.0 ? cached.rgb : OpenSkyIrradiance(p, reflected)) / PI;
}

// 明るい粒が平均を引っ張らないよう、明るいほど縮めた値で平均し、後で戻します。
static const float ReflectionBlendRange = 10.0;
float3 Compress(float3 radiance, float scale)
{
    return radiance / (1.0 + scale * Luminance(radiance));
}
float3 Expand(float3 compressed, float scale)
{
    return compressed / max(1.0 - scale * Luminance(compressed), 1e-3);
}
// octahedral の texel 番号が端を越えたとき、つながっている向かい側の texel に直します。
int2 WrapOctahedral(int2 texel)
{
    int last = (int)OctahedronTexels - 1;
    if (texel.x < 0 || texel.x > last)
    {
        texel = int2(clamp(texel.x, 0, last), last - texel.y);
    }
    if (texel.y < 0 || texel.y > last)
    {
        texel = int2(last - texel.x, clamp(texel.y, 0, last));
    }
    return texel;
}
// 反射の光線を飛ばさない粗い面の反射。周りの screen probe の光線から、粗さに合う向きの物を 4 本読みます。irradiance から求めた明るさ（smooth）は
// 半球全体の平均に近いので、粗さ 0.6 までは使わず、0.8 で入れ替わります。向きと probe は画素とフレームごとに変え、粒は後の段でならします。
// 考え方と境目の値は、Unreal の Lumen と同じです。
float3 GatheredSpecular(uint2 pixel, uint2 ray, float3 p, float3 n, float distance, float3 v, float roughness, float3 smooth)
{
    float wide = saturate((roughness - 0.6) / 0.2);
    if (wide >= 1.0)
    {
        return smooth;
    }
    float3 t;
    float3 b;
    TangentFrame(n, t, b);
    float alpha = max(roughness * roughness, 0.04);
    float3 localView = float3(dot(v, t), dot(v, b), max(dot(v, n), 1e-4));
    float2 grid = ((float2)pixel - Jitter.xy) / (float)ProbeGrid.z;
    float scale = CurrentExposure() / ReflectionBlendRange;
    float3 total = 0.0;
    float weightSum = 0.0;
    [loop] for (uint index = 0u; index < 4u; index++)
    {
        uint turn = Pass.z * 5u + index;   // 続く frame と同じ値を使わないよう、読む数より大きく進める
        // 規則正しく散る SpreadRandom2 は使いません。続く frame を重ねるとき、動いている間は同じ場所を違う pixel で読むので、規則どうしが
        // 干渉し、動き出してから数 frame でうろこ状の波が出ます。
        float3 h = SampleGgxVisibleNormal(localView, alpha, Random2(ray, turn));
        float3 direction = reflect(-v, normalize(t * h.x + b * h.y + n * h.z));
        int2 probe = clamp(int2(floor(grid + Random2(pixel, turn + 101u) * 2.0 - 0.5)), int2(0, 0), int2(ProbeGrid.xy) - 1);
        uint probeIndex = (uint)probe.y * ProbeGrid.x + (uint)probe.x;
        float4 position = ProbeInfo[probeIndex * 2u];
        float3 normal = ProbeInfo[probeIndex * 2u + 1u].xyz;
        int2 texel = WrapOctahedral(int2(floor((OctahedralEncode(direction) * 0.5 + 0.5) * (float)OctahedronTexels + Random2(pixel, turn + 211u) - 0.5)));
        float3 traced = TexelDirection(uint2(texel), EvenTexelPlace(uint2(texel), ProbeRayPlace(uint2(probe)), (float)OctahedronTexels), (float)OctahedronTexels);
        // 面の下の向きには、その面自身の明るさが入っている（ScreenProbeTrace）。
        if (position.w <= 0.0 || dot(traced, n) <= 0.0 || dot(traced, normal) <= 0.0)
        {
            continue;
        }
        float plane = dot(position.xyz - p, n) / (0.03 * distance + 0.05);
        float weight = exp(-plane * plane) * saturate(dot(normal, n));
        float3 radiance = LimitRay(ProbeRadiance.Load(int3(probe * (int)OctahedronTexels + texel, 0)).rgb, MaximumGatheredSpecularBrightness);
        total += Compress(radiance, scale) * weight;
        weightSum += weight;
    }
    if (weightSum <= 1e-2)
    {
        return smooth;
    }
    return lerp(Expand(total / weightSum, scale), smooth, wide);
}

// 1 pixel に 1 本しかない反射の光線が、たまたま小さくて明るい物に当たると、白い粒のちらつきになります。露出を掛けた明るさに上限を設け、
// 周りとならす間は、明るいほど縮めた値で平均します。周りがそろって明るい所の明るさは変わりません。Unreal の Lumen と同じ考え方です。
static const float MaximumReflectedBrightness = 40.0;
// 動かない面の反射は、この数の frame までためて平均します。鏡に近い面は光線の向きがそろい、ならす必要がないので、短くします。
static const float MaximumReflectionFrames = 12.0;
static const float MirrorReflectionFrames = 2.0;
// 周りの光線を集める範囲の、いちばん広い半径（画素）。粗さ 0.125 でここまで広がります。
static const float MaximumReflectionRadius = 8.0;
// 光線の向きを選ぶとき、面から大きく外れる向き（割合にしてこの分）は選びません。めったに選ばれない向きは、平均に粒を残すだけです。
static const float ReflectionLobeTrim = 0.1;
float ReflectionRadius(float roughness)
{
    return roughness > 0.05 ? MaximumReflectionRadius * saturate(roughness * 8.0) : 0.0;
}
// 反射のうち、光線を飛ばさずに probe から集める割合。粗さが上限（Trace.w）の 3/4 から増え、上限で全部になります。
float GatheredShare(float roughness)
{
    return saturate((roughness - 0.75 * Trace.w) / max(0.25 * Trace.w, 1e-4));
}
// ReflectionTraceMain と ReflectionResolve が共有する、間引き時のサブピクセル標本位置。
static const uint2 ReflectionPhases[4] = { uint2(0, 0), uint2(1, 1), uint2(1, 0), uint2(0, 1) };
// ReflectionTraceOut の a は、光線が当たった所までの長さ。0 なら、その場所に面が無い。
void ReflectionTraceMain(uint2 tracePixel)
{
    if (any(tracePixel >= Screen.zw))
    {
        return;
    }
    uint downsample = ProbeGrid.w;
    uint2 pixel = min(tracePixel * downsample + (downsample > 1u ? ReflectionPhases[Pass.z & 3u] : uint2(0, 0)), Screen.xy - 1u);
    float distance = SurfaceDistance.Load(int3(pixel, 0));
    if (distance <= 0.0)
    {
        ReflectionTraceOut[tracePixel] = float4(0.0, 0.0, 0.0, 0.0);
        return;
    }
    float4 surface = SurfaceNormal.Load(int3(pixel, 0));
    float3 n = normalize(surface.xyz);
    float roughness = abs(surface.w);
    float3 p = SurfacePosition(pixel, distance);
    float3 v = TowardView(p);
    float3 mirror = reflect(-v, n);
    float3 rough = 0.0;
    if (GatheredShare(roughness) > 0.0)
    {
        rough = GatheredSpecular(pixel, tracePixel, p, n, distance, v, roughness, RoughSpecular(pixel, p, n, distance, mirror));
    }
    if (GatheredShare(roughness) >= 1.0)
    {
        ReflectionTraceOut[tracePixel] = float4(rough, 1e4);
        return;
    }
    float3 t;
    float3 b;
    TangentFrame(n, t, b);
    float alpha = roughness * roughness;
    float3 localView = float3(dot(v, t), dot(v, b), max(dot(v, n), 1e-4));
    // 白い乱数を使う理由は、GatheredSpecular と同じです。
    float3 h = SampleGgxVisibleNormal(localView, alpha, Random2(tracePixel, Pass.z) * float2(1.0 - ReflectionLobeTrim, 1.0));
    float3 halfVector = normalize(t * h.x + b * h.y + n * h.z);
    float3 direction = reflect(-v, halfVector);
    if (dot(direction, n) <= 0.0)
    {
        direction = mirror;
    }
    float3 radiance = 0.0;
    float reached = 1e4;
    bool done = false;
    float3 origin = p + n * (0.01 + 0.002 * distance);
    if ((Pass.w & FlagReflectionScreenTraces) != 0u)
    {
        done = ScreenTrace(origin, direction, Trace.z * 4.0, 24, Random2(pixel, Pass.z + 7u).x, false, radiance, reached);
    }
    if (!done)
    {
        float voxelSize;
        float3 start = RayStart(p, n, direction, voxelSize);
        SurfaceHit hit = TraceSurface(start, direction, voxelSize * 0.25, Trace.x, 96);
        reached = hit.Hit ? hit.Distance : 1e4;
        if (hit.Hit)
        {
            bool found;
            radiance = SurfaceRadiance(hit, hit.Distance, false, found);
            if (!found)
            {
                float removed;
                float4 cached = CacheLookup(start + direction * max(hit.Distance - hit.VoxelSize, 0.0), direction, 1u, removed);
                radiance = cached.w > 0.0 ? cached.rgb : 0.18 * OpenSkyIrradiance(start + direction * hit.Distance, -direction) / PI;
                if (removed > 0.0)
                {
                    radiance += removed * EmissionTint(hit);
                }
            }
        }
        else
        {
            radiance = SkyRadianceAt(direction);
        }
    }
    radiance = lerp(radiance, rough, GatheredShare(roughness));
    ReflectionTraceOut[tracePixel] = float4(LimitRay(Sanitize(radiance, MaximumRadiance), MaximumReflectedBrightness), max(reached, 1e-3));
}

void ReflectionResolve(uint2 pixel)
{
    if (any(pixel >= Screen.xy))
    {
        return;
    }
    float distance = SurfaceDistance.Load(int3(pixel, 0));
    if (distance <= 0.0)
    {
        ReflectionOut[pixel] = float4(0.0, 0.0, 0.0, 0.0);
        return;
    }
    float4 surface = SurfaceNormal.Load(int3(pixel, 0));
    float3 n = normalize(surface.xyz);
    float roughness = abs(surface.w);
    float3 p = SurfacePosition(pixel, distance);
    uint downsample = ProbeGrid.w;
    int2 centre = int2(pixel / downsample);
    float scale = roughness > 0.05 ? CurrentExposure() / ReflectionBlendRange : 0.0;
    // 映る物が近いほど、狭い範囲だけを集めます。広く集めると、物と床が触れる所の映り込みまでぼけます。
    float reached = ReflectionTrace.Load(int3(centre, 0)).a;
    float pixelAngle = length(SurfacePosition(pixel + uint2(1, 0), distance) - p) / distance;
    float seen = 2.0 * roughness * roughness * reached / (distance + reached) / max(pixelAngle, 1e-6);
    float reach = min(ReflectionRadius(roughness), max(seen, 1.0)) / (float)downsample;
    // 同じ広さを 25 か所で読みます。残る粒は、履歴と ReflectionFilter がならします。
    int radius = roughness > 0.05 ? 2 : (downsample > 1u ? 1 : 0);
    float spacing = max(reach / 2.0, 1.0);
    // 集める場所を画素ごとにずらします。同じ形で集めると、明るい光線 1 本が四角い模様になります。
    float2 shift = spacing > 1.0 ? (Random2(pixel, Pass.z + 13u) - 0.5) * spacing : 0.0;
    // trace が実際に標本を取ったサブピクセル位置（phase）を基準に距離を計算する。
    // ここを (0,0) 固定にすると、視点移動直後に 2x2 のギザギザや段差がそのまま出る。
    uint2 phase = downsample > 1u ? ReflectionPhases[Pass.z & 3u] : uint2(0, 0);
    float falloff = radius == 1 ? 0.5 : 1.4 / max(reach * reach, 1.0);
    float3 total = 0.0;
    float weightSum = 0.0;
    float3 squares = 0.0;
    [loop] for (int dy = -radius; dy <= radius; dy++)
    {
        [loop] for (int dx = -radius; dx <= radius; dx++)
        {
            float2 offset = float2(dx, dy) * spacing + ((dx | dy) == 0 ? 0.0 : shift);
            int2 tap = clamp(centre + int2(round(offset)), int2(0, 0), int2(Screen.zw) - 1);
            float4 trace = ReflectionTrace.Load(int3(tap, 0));
            if (trace.w <= 0.0)
            {
                continue;
            }
            uint2 tapPixel = min(uint2(tap) * downsample + phase, Screen.xy - 1u);
            float3 tapNormal = SurfaceNormal.Load(int3(tapPixel, 0)).xyz;
            float tapDistance = SurfaceDistance.Load(int3(tapPixel, 0));
            float away = abs(dot(SurfacePosition(tapPixel, tapDistance) - p, n));
            float2 sampleDelta = (float2(tapPixel) - float2(pixel)) / (float)max(downsample, 1u);
            float weight = saturate(1.0 - away / (0.01 * distance + 0.02)) * pow(saturate(dot(tapNormal, n)), 8.0) * exp(-dot(sampleDelta, sampleDelta) * falloff);
            if (weight <= 1e-4)
            {
                continue;
            }
            float3 compressed = Compress(trace.rgb, scale);
            total += compressed * weight;
            squares += compressed * compressed * weight;
            weightSum += weight;
        }
    }
    float3 radiance;
    float3 mean;
    float3 spread = 0.0;
    if (weightSum > 0.0)
    {
        mean = total / weightSum;
        spread = sqrt(max(squares / weightSum - mean * mean, 0.0));
        radiance = Expand(mean, scale);
    }
    else
    {
        radiance = RoughSpecular(pixel, p, n, distance, reflect(-TowardView(p), n));
        mean = Compress(radiance, scale);
    }
    float3 ambient = AmbientImageRadiance(reflect(-TowardView(p), n), roughness);
    float frames = 1.0;
    float2 previousUv;
    if (PreviousPlace(p, n, previousUv))
    {
        float3 before = ReflectionHistory.SampleLevel(LinearClamp, previousUv, 0).rgb;
        // pixel 周辺で今 frame の trace が観測した平均とばらつき（少し余裕を加えた値）に履歴を clamp し、動く反射がにじまないようにします。
        // 最大と最小で挟むと、明るい trace が 1 本入った範囲だけが四角く見えます。
        float3 slack = spread * 2.0 + 0.05 * mean;
        float3 kept = Compress(max(before - ambient, 0.0), scale);
        // 粗い面が probe から集めた分は、周りの pixel も同じ光線を読むので、周りのばらつきからは揺れの大きさが分かりません。間接光と同じく、
        // 挟まずに平均します。
        float3 clamped = lerp(clamp(kept, max(mean - slack, 0.0), mean + slack), kept, GatheredShare(roughness));
        // 履歴が範囲から外れているほど、映る物が変わったとみて、ためた数を減らします。
        float3 outside = abs(clamped - kept) / max(slack, 1e-4);
        float trust = saturate(1.0 - max(outside.x, max(outside.y, outside.z)));
        float longest = lerp(MirrorReflectionFrames, MaximumReflectionFrames, saturate(roughness / 0.05));
        // 見る角度が変わると、同じ点にも別の物が映ります。角度の変化が、粗さで決まる映り込みの広がりに比べて大きいほど、ためる数を減らします。
        // 減らさないと、近くの面へ歩くとき、古い映り込みを残した pixel と捨てた pixel が隣り合い、まだらになります。
        if (!ParallelView())
        {
            float turned = length(normalize(p - Camera.xyz) - normalize(p - PreviousCamera.xyz));
            longest = min(longest, lerp(MirrorReflectionFrames, 1.0, saturate(roughness / 0.05)) + 0.5 * roughness * roughness / max(turned, 1e-5));
        }
        frames = min(ReflectionHistory.SampleLevel(PointClamp, previousUv, 0).a * trust + 1.0, longest);
        radiance = Expand(lerp(clamped, mean, 1.0 / frames), scale);
    }
    radiance += ambient;
    ReflectionOut[pixel] = float4(Sanitize(radiance, MaximumRadiance), frames);
}

// ---- 近くの遮り ------------------------------------------------------------------------------------------------------------
// probe は数十画素ごとにしか無いので、probe の間隔より細かいすき間や隅の暗さは、probe の光線からは分かりません。pixel の周り、probe 2 つ分の
// 範囲の奥行きを調べて補います（Unreal の Lumen の Short Range AO と同じ役目）。
// 計算は、視線を含む平面ごとに両側の地平線の角度を探し、その間から届く光を積分する方式です（Jimenez ほか 2016）。
static const uint OcclusionSlices = 2u;
static const uint OcclusionSteps = 3u;
static const float OcclusionReject = 0.3;    // 奥行きがこの割合だけ離れた物は、手前や奥の別の物とみて、遮りに数えない
static const float OcclusionFloor = 0.03;
float3 PointAlong(float2 pixel, float distance)
{
    if (ParallelView())
    {
        return ParallelPosition(float2((pixel.x + 0.5) / (float)Screen.x * 2.0 - 1.0, 1.0 - (pixel.y + 0.5) / (float)Screen.y * 2.0), distance);
    }
    return Camera.xyz + PixelRay(pixel) * distance;
}
void OcclusionTraceMain(uint2 pixel)
{
    if (any(pixel >= Screen.xy))
    {
        return;
    }
    float distance = SurfaceDistance.Load(int3(pixel, 0));
    if (distance <= 0.0)
    {
        OcclusionTraceOut[pixel] = float4(1.0, 0.0, 0.0, 0.0);
        return;
    }
    float3 n = normalize(SurfaceNormal.Load(int3(pixel, 0)).xyz);
    float3 p = PointAlong((float2)pixel, distance);
    float3 v = TowardView(p);
    float3 forward = ParallelView() ? -v : PixelRay((float2)Screen.xy * 0.5 - 0.5);
    float reject = 1.0 / (OcclusionReject * max(dot(p - Camera.xyz, forward), 1e-3));
    float radius = 2.0 * (float)ProbeGrid.z;
    float2 random = SpreadRandom2(pixel, Pass.z);
    float open = 0.0;
    float whole = 0.0;
    float3 toward = 0.0;
    [loop] for (uint slice = 0u; slice < OcclusionSlices; slice++)
    {
        float turn = ((float)slice + random.x) / (float)OcclusionSlices * PI;
        float2 across = float2(cos(turn), sin(turn));
        // 視線と、画面の上で across へ進む向きを含む平面。side はその中で視線と直角の向き、角度は視線から side へ測る。
        float3 side = PointAlong((float2)pixel + across * 8.0, distance) - p;
        side = normalize(side - v * dot(side, v));
        float3 axis = cross(side, v);
        float3 within = n - axis * dot(n, axis);
        float share = length(within);
        float tilt = atan2(dot(within, side), max(dot(within, v), 0.0));
        float2 slope = float2(cos(tilt), sin(tilt));
        // 遮る物が無いときの、両側の地平線（面そのもの）の余弦。
        float2 level = float2(-slope.y, slope.y);
        float2 horizon = level;
        [loop] for (uint index = 0u; index < OcclusionSteps; index++)
        {
            float step = ((float)index + random.y) / (float)OcclusionSteps;
            float2 offset = across * (step * step * radius + 1.0);
            [unroll] for (uint way = 0u; way < 2u; way++)
            {
                int2 tap = int2(floor((float2)pixel + 0.5 + (way == 0u ? offset : -offset)));
                if (any(tap < 0) || any(tap >= int2(Screen.xy)) || all(tap == int2(pixel)))
                {
                    continue;
                }
                float tapDistance = SurfaceDistance.Load(int3(tap, 0));
                if (tapDistance <= 0.0)
                {
                    continue;
                }
                float3 delta = PointAlong((float2)tap, tapDistance) - p;
                float cosine = dot(delta, v) / max(length(delta), 1e-6);
                cosine = lerp(cosine, level[way], saturate(abs(dot(delta, forward)) * reject));
                horizon[way] = max(horizon[way], cosine);
            }
        }
        // side の側の角度 angle.x と、反対側の角度 angle.y（どちらも正）。
        float2 c = clamp(horizon, -1.0, 1.0);
        float2 angle = acos(c);
        float2 s = sin(angle);
        float2 cube = c * c * c;
        float2 sineCube = s * s * s;
        open += share * 0.25 * (2.0 * slope.x + 2.0 * (angle.x - angle.y) * slope.y - cos(2.0 * angle.x - tilt) - cos(2.0 * angle.y + tilt));
        whole += share * (slope.x + tilt * slope.y);
        // 届く光の向きの平均。視線の成分と、side の成分を別に積分する。
        float alongView = slope.x * (2.0 - cube.x - cube.y) + slope.y * (sineCube.x - sineCube.y);
        float alongSide = slope.x * (sineCube.x - sineCube.y) + slope.y * (4.0 - 3.0 * (c.x + c.y) + cube.x + cube.y);
        toward += share * (v * alongView + side * alongSide);
    }
    float visible = clamp(open / max(whole, 1e-4), OcclusionFloor, 1.0);
    float size = length(toward);
    OcclusionTraceOut[pixel] = float4(visible, size > 1e-4 ? toward / size : n);
}
void OcclusionResolve(uint2 pixel)
{
    if (any(pixel >= Screen.xy))
    {
        return;
    }
    float distance = SurfaceDistance.Load(int3(pixel, 0));
    if (distance <= 0.0)
    {
        OcclusionOut[pixel] = float4(1.0, 0.0, 0.0, 0.0);
        return;
    }
    float3 n = normalize(SurfaceNormal.Load(int3(pixel, 0)).xyz);
    float3 p = SurfacePosition(pixel, distance);
    float4 total = 0.0;
    float weightSum = 0.0;
    float square = 0.0;
    [loop] for (int dy = -1; dy <= 1; dy++)
    {
        [loop] for (int dx = -1; dx <= 1; dx++)
        {
            int2 tap = clamp(int2(pixel) + int2(dx, dy), int2(0, 0), int2(Screen.xy) - 1);
            float tapDistance = SurfaceDistance.Load(int3(tap, 0));
            if (tapDistance <= 0.0)
            {
                continue;
            }
            float away = abs(dot(SurfacePosition(uint2(tap), tapDistance) - p, n));
            float weight = saturate(1.0 - away / (0.01 * distance + 0.02)) * pow(saturate(dot(normalize(SurfaceNormal.Load(int3(tap, 0)).xyz), n)), 8.0);
            float4 value = OcclusionTrace.Load(int3(tap, 0));
            total += value * weight;
            square += value.x * value.x * weight;
            weightSum += weight;
        }
    }
    float4 mean = weightSum > 1e-3 ? total / weightSum : OcclusionTrace.Load(int3(pixel, 0));
    float spread = weightSum > 1e-3 ? sqrt(max(square / weightSum - mean.x * mean.x, 0.0)) : 0.0;
    float2 previousUv;
    if (PreviousPlace(p, n, previousUv))
    {
        // 遮る物が動いたら、今 frame の周りの値から外れるので、履歴をその範囲へ寄せる。
        float4 before = OcclusionHistory.SampleLevel(LinearClamp, previousUv, 0);
        before.x = clamp(before.x, mean.x - spread - 0.02, mean.x + spread + 0.02);
        // この時点の DiffuseFramesHistory は、今 frame までの数。
        mean = lerp(before, mean, max(1.0 / max(DiffuseFramesHistory.Load(int3(pixel, 0)) * 255.0, 1.0), Temporal.x));
    }
    float size = length(mean.yzw);
    OcclusionOut[pixel] = float4(clamp(mean.x, OcclusionFloor, 1.0), size > 1e-4 ? mean.yzw / size : n);
}
// 反射の向きに広がる円すいと、遮られていない円すいの重なり（Oat・Sander 2007）。円すいの広さは、粗さと、開いている割合で決める。
float SpecularOcclusion(uint2 pixel, float3 n, float3 v, float roughness)
{
    if ((Pass.w & FlagOcclusion) == 0u)
    {
        return 1.0;
    }
    float4 occlusion = OcclusionHistory.Load(int3(pixel, 0));
    float reflected = max(roughness, 0.1) * PI;
    float unblocked = occlusion.x * PI;
    float between = acos(clamp(dot(occlusion.yzw, reflect(-v, n)), -1.0, 1.0));
    float inside = abs(reflected - unblocked);
    float overlap = smoothstep(0.0, 1.0, 1.0 - saturate((between - inside) / max(reflected + unblocked - inside, 1e-4)));
    // ほとんど塞がれた所では、開いている向きが当てにならないので、暗くする。
    return overlap * saturate((unblocked - 0.1) / 0.2);
}

// ためた反射（この時点の ReflectionHistory）に残ったばらつきを、周りとならします。結果は履歴に戻さないので、ぼけは積み重なりません。
// 周りとの明るさの違いが、その場所のばらつきより大きい所は、映っている物の形とみて混ぜません。
void ReflectionFilter(uint2 pixel)
{
    if (any(pixel >= Screen.xy))
    {
        return;
    }
    float distance = SurfaceDistance.Load(int3(pixel, 0));
    float4 here = ReflectionHistory.Load(int3(pixel, 0));
    float4 surface = SurfaceNormal.Load(int3(pixel, 0));
    if (distance <= 0.0)
    {
        ReflectionOut[pixel] = 0.0;
        return;
    }
    float3 n = normalize(surface.xyz);
    float3 p = SurfacePosition(pixel, distance);
    float roughness = abs(surface.w);
    // 粗さが負の面には、膜がある。膜の下の面のために、粗い反射の明るさを a に入れる。色は、読む側が間接光の色を使う。
    float under = surface.w < 0.0 ? max(Luminance(RoughSpecular(pixel, p, n, distance, reflect(-TowardView(p), n))) * SpecularOcclusion(pixel, n, TowardView(p), 0.6), 1e-6) : 0.0;
    // 光線を飛ばした反射は、近くの物にも当たるので、probe から集めた分だけを暗くする。
    float shade = lerp(1.0, SpecularOcclusion(pixel, n, TowardView(p), roughness), GatheredShare(roughness));
    // ためた数が少ない間（視点移動直後）は間引き trace のギザギザが出るため、鏡面に近い床でも軽くエッジ保持スムージングをかける。
    // 粗い面では、probe や光線の粒が 20 画素ほどの大きさで残るので、それより広い範囲とならします。鏡に近い面は 2 frame しかためないので、
    // 同じ数え方をすると、止まっていてもぼけます。
    float fresh = 1.0 - saturate((here.a - 1.0) / lerp(2.5, 5.0, saturate(roughness / 0.05)));
    float reach = max(ReflectionRadius(roughness) * lerp(1.0, 3.0, fresh), (float)ProbeGrid.w * 1.5 * fresh);
    if (reach <= 1.0)
    {
        ReflectionOut[pixel] = float4(here.rgb * shade, under);
        return;
    }
    float scale = CurrentExposure() / ReflectionBlendRange;
    float3 centre = Compress(here.rgb, scale);
    float light = Luminance(centre);
    float2 sums = float2(light, light * light);
    [unroll] for (int side = 0; side < 8; side++)
    {
        static const int2 around[8] = { int2(-2, 0), int2(2, 0), int2(0, -2), int2(0, 2), int2(-1, -1), int2(1, -1), int2(-1, 1), int2(1, 1) };
        int2 tap = clamp(int2(pixel) + around[side], int2(0, 0), int2(Screen.xy) - 1);
        float value = Luminance(Compress(ReflectionHistory.Load(int3(tap, 0)).rgb, scale));
        sums += float2(value, value * value);
    }
    float mean = sums.x / 9.0;
    float spread = sqrt(max(sums.y / 9.0 - mean * mean, 0.0));
    float turn = Random2(pixel, Pass.z + 29u).x * 2.0 * PI;
    float3 total = centre;
    float weightSum = 1.0;
    // 離れた点を読むほど GPU は遅くなります。広くならす間は数を減らし、足りない分は続く frame の重ね合わせに任せます。
    uint count = roughness > 0.05 && fresh > 0.0 ? 8u : 12u;
    [loop] for (uint index = 0u; index < count; index++)
    {
        float angle = turn + 2.399963 * (float)index;
        float2 offset = float2(cos(angle), sin(angle)) * reach * sqrt(((float)index + 0.5) / (float)count);
        int2 tap = clamp(int2(pixel) + int2(round(offset)), int2(0, 0), int2(Screen.xy) - 1);
        float tapDistance = SurfaceDistance.Load(int3(tap, 0));
        if (tapDistance <= 0.0)
        {
            continue;
        }
        float4 tapSurface = SurfaceNormal.Load(int3(tap, 0));
        float away = abs(dot(SurfacePosition(uint2(tap), tapDistance) - p, n));
        float3 value = Compress(ReflectionHistory.Load(int3(tap, 0)).rgb, scale);
        float similar = exp2(-abs(Luminance(value) - light) / max(spread, 1e-4));
        float weight = saturate(1.0 - away / (0.01 * distance + 0.02)) * pow(saturate(dot(tapSurface.xyz, n)), 32.0) * saturate(1.0 - 4.0 * abs(abs(tapSurface.w) - roughness)) * lerp(similar, 1.0, fresh);
        total += value * weight;
        weightSum += weight;
    }
    ReflectionOut[pixel] = float4(Expand(total / weightSum, scale) * shade, under);
}

// Unreal の r.Lumen.Visualize：Pass.y 1 = 白い surface 上の diffuse irradiance、2 = 反射、3 = pixel の
// surface の位置における surface cache（card が見ていない部分は黒）。すべて今 frame の露出を適用します。
void Visualize(uint2 pixel)
{
    if (any(pixel >= Screen.xy))
    {
        return;
    }
    float distance = SurfaceDistance.Load(int3(pixel, 0));
    if (distance <= 0.0)
    {
        return;
    }
    float3 value = 0.0;
    if (Pass.y == 1u)
    {
        value = DiffuseHistory.Load(int3(pixel, 0)).rgb / PI;
    }
    else if (Pass.y == 2u)
    {
        value = ReflectionHistory.Load(int3(pixel, 0)).rgb;
    }
    else if (Pass.y == 4u)
    {
        value = OcclusionHistory.Load(int3(pixel, 0)).x / max(CurrentExposure(), 1e-20);
    }
    else
    {
        float3 n = normalize(SurfaceNormal.Load(int3(pixel, 0)).xyz);
        float3 p = SurfacePosition(pixel, distance);
        uint index;
        float3 q;
        if (FindObject(p, 0.3, index, q))
        {
            LumenObject item = Objects[index];
            float3 emission;
            value = SampleCards(item, q, ToLocalNormal(item, n), emission).rgb;
            value += emission;
        }
    }
    VisualizeOut[pixel] = float4(EncodeSceneColor3(value * CurrentExposure()), 1.0);
}

// pass ごとの入口。1 つの入口の中で pass を選ぶと、軽い pass も、一番重い pass と同じ数の register を取り、同時に動ける数が減ります。
// 名前は StageLumen.PassEntries と同じです。
//@kernel PassCardLightingCS
[numthreads(8, 8, 1)]
void PassCardLightingCS(uint3 groupId : SV_GroupID, uint3 groupThread : SV_GroupThreadID)
{
    CardLighting(groupId, groupThread);
}
//@kernel PassRadianceCacheCS
[numthreads(8, 8, 1)]
void PassRadianceCacheCS(uint3 groupId : SV_GroupID, uint3 groupThread : SV_GroupThreadID, uint groupIndex : SV_GroupIndex)
{
    RadianceCacheTrace(groupId, groupThread, groupIndex);
}
//@kernel PassScreenProbeTraceCS
[numthreads(8, 8, 1)]
void PassScreenProbeTraceCS(uint3 groupId : SV_GroupID, uint3 groupThread : SV_GroupThreadID, uint groupIndex : SV_GroupIndex)
{
    ScreenProbeTrace(groupId, groupThread, groupIndex);
}
//@kernel PassScreenProbeFilterCS
[numthreads(8, 8, 1)]
void PassScreenProbeFilterCS(uint3 groupId : SV_GroupID, uint3 groupThread : SV_GroupThreadID, uint groupIndex : SV_GroupIndex)
{
    ScreenProbeFilter(groupId, groupThread, groupIndex);
}
//@kernel PassIntegrateCS
[numthreads(8, 8, 1)]
void PassIntegrateCS(uint3 dispatchThreadId : SV_DispatchThreadID)
{
    Integrate(dispatchThreadId.xy);
}
//@kernel PassReflectionTraceCS
[numthreads(8, 8, 1)]
void PassReflectionTraceCS(uint3 dispatchThreadId : SV_DispatchThreadID)
{
    ReflectionTraceMain(dispatchThreadId.xy);
}
//@kernel PassReflectionResolveCS
[numthreads(8, 8, 1)]
void PassReflectionResolveCS(uint3 dispatchThreadId : SV_DispatchThreadID)
{
    ReflectionResolve(dispatchThreadId.xy);
}
//@kernel PassReflectionFilterCS
[numthreads(8, 8, 1)]
void PassReflectionFilterCS(uint3 dispatchThreadId : SV_DispatchThreadID)
{
    ReflectionFilter(dispatchThreadId.xy);
}
//@kernel PassOcclusionTraceCS
[numthreads(8, 8, 1)]
void PassOcclusionTraceCS(uint3 dispatchThreadId : SV_DispatchThreadID)
{
    OcclusionTraceMain(dispatchThreadId.xy);
}
//@kernel PassOcclusionResolveCS
[numthreads(8, 8, 1)]
void PassOcclusionResolveCS(uint3 dispatchThreadId : SV_DispatchThreadID)
{
    OcclusionResolve(dispatchThreadId.xy);
}
//@kernel PassVisualizeCS
[numthreads(8, 8, 1)]
void PassVisualizeCS(uint3 dispatchThreadId : SV_DispatchThreadID)
{
    Visualize(dispatchThreadId.xy);
}
//@kernel PassCardGatherCS
[numthreads(8, 8, 1)]
void PassCardGatherCS(uint3 groupId : SV_GroupID, uint3 groupThread : SV_GroupThreadID, uint groupIndex : SV_GroupIndex)
{
    CardGather(groupId, groupThread, groupIndex);
}
