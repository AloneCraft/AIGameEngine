// 物理ベースの空の大気（ADR-0069）。Hillaire 2020「A Scalable and Production Ready
// Sky and Atmosphere Rendering Technique」に基づきます。大気の各 pass を1つの compute artifact にまとめ、
// host は AtmosphereCB.Pass.x で pass を選択します。共通の medium/LUT コードは一度だけ定義します。
// 大気内の距離は km 単位です。LUT の輝度値は単位上端大気太陽照度あたりであり、
// このファイルを離れるときに SunIlluminance でスケーリングします。
cbuffer AtmosphereCB : register(b0)
{
    float4 RayleighScattering;   // rgb = 1/km、w = 指数スケールの高さ km
    float4 MieScattering;        // rgb = 1/km、w = 指数スケールの高さ km
    float4 MieAbsorption;        // rgb = 1/km、w = 位相異方性 g
    float4 OzoneAbsorption;      // rgb = 1/km、w = tent の頂点高度 km
    float4 Planet;               // x = 底面半径 km、y = 上面半径 km、z = オゾン tent の幅 km、w = 多重散乱係数
    float4 GroundAlbedo;         // rgb = 線形 albedo、w = 惑星中心からカメラまでの距離 km
    float4 SunDirection;         // xyz = 太陽方向の単位ベクトル（エンジンの world）、w = 太陽円盤の角半径 rad
    float4 SunIlluminance;       // rgb = 上端大気の照度 lux、w = sky light の強度倍率
    float4 LowerHemisphere;      // rgb = sky light の下半球放射輝度、w = 露出スケール
    float4 FogParams;            // x = ray origin 項、y = メートルあたりの減衰率、z = 最小透過率、w = fog の有効状態
    float4 FogColor;             // rgb = inscattering 輝度、w = sky-atmosphere の ambient 寄与スケール
    row_major float4x4 InverseViewProjection; // カメラ相対 clip から world へ変換
    uint4 Pass;                  // x = pass、y = 出力幅、z = 出力高、w = 1 の場合は ExposureState（histogram auto exposure）の露出を使用
    // ADR-0078/M0110 の volumetric clouds（Hillaire 2016「Physically Based Sky, Atmosphere and Cloud Rendering in Frostbite」）。
    float4 CloudLayer;           // x = layer 下端半径 km、y = layer 上端半径 km、z = tracing 開始上限 km、w = tracing 上限 km
    float4 CloudShape;           // x = km あたりの消散、y = coverage、z = layout scale km、w = tracing 停止時の透過率
    float4 CloudAlbedo;          // rgb = albedo、w = sky light の下側 occlusion
    float4 CloudPhase;           // x = g、y = g2、z = blend、w = 1 なら空の上に雲を描画（sky light 内にも反映）、0 なら雲なし
    float4 CloudMultiScattering; // x = 寄与、y = occlusion、z = 偏心率、w = texel あたりの view sample 数
    float4 CloudPosition;        // xy = 惑星上空のカメラ位置 km（R, F）、zw = 風の offset km（R, F）
    uint4 CloudUpdate;           // x = phase 0-15、y = 1 なら全 texel、z = panorama の幅、w = panorama の高さ
    float4 SkySphere;            // xyz = 中心（render space m）、w = 半径 m（0 = sky sphere なし）
    float4 SkySphereDepth;       // x = depth mapping（0 standard、1 radial）、y = radial transition T m、z = G = log2(1 + rMax / T)、w = PassDistantScene が書く面の番号
    float4 CameraPosition;       // xyz = カメラ（render space m）、w = 1 なら sky light に遠くの物（DistantScene）を入れる
    float4 VolumetricFogParams;  // rgb = 体積の霧が光をはね返す割合、w = その距離 m（0 = 体積の霧なし）
    float4 AerialPerspective;    // x = 距離の倍率（0 = 空気遠近なし）、y = 始まる距離 km、z = 1 なら透過率と多重散乱を細かく計算、0 なら粗く計算
};
Texture2D<float4> TransmittanceLut : register(t0);
Texture2D<float4> MultiScatteringLut : register(t1);
Texture2D<float4> SkyViewLut : register(t2);
Texture2D<float> SceneDistance : register(t3);
Texture2D<float4> CloudPanorama : register(t5);
Texture3D<float> CloudNoise : register(t6);
Texture2D<float4> SceneColor : register(t7);
Texture2D<float4> DistantScene : register(t8); // 面を横に並べた、遠くの物の放射輝度。a = 物で覆われた割合（rgb は掛けた後の値）
Texture2D<float4> SceneColorCopy : register(t9); // 空気遠近を重ねる前の色（SceneColor は同じ dispatch で書くので、写しを読みます）
RWTexture2D<float4> OutputTexture : register(u0);
RWStructuredBuffer<float4> ShOutput : register(u1);
RWTexture3D<float> CloudNoiseOutput : register(u2);
StructuredBuffer<float4> ExposureState : register(t4);
SamplerState LinearClamp : register(s0);
SamplerState LinearWrap : register(s1);

static const float PI = 3.14159265359;
static const uint PassTransmittance = 0;
static const uint PassMultiScattering = 1;
static const uint PassSkyView = 2;
static const uint PassSkyLightSh = 3;
static const uint PassSkyBackground = 4;
static const uint PassCloudNoise = 5;
static const uint PassCloudPanorama = 6;
static const uint PassSkyRadianceMap = 7;
static const uint PassDistantScene = 8;
static const uint CloudNoiseSize = 32;
static const float2 TransmittanceLutSize = float2(256.0, 64.0);
static const float2 MultiScatteringLutSize = float2(32.0, 32.0);
static const float2 SkyViewLutSize = float2(192.0, 108.0);

float BottomRadius() { return Planet.x; }
float TopRadius() { return Planet.y; }

struct MediumSample
{
    float3 Scattering;
    float3 ScatteringRayleigh;
    float3 ScatteringMie;
    float3 Extinction;
};

MediumSample SampleMedium(float3 worldPos)
{
    float height = max(length(worldPos) - BottomRadius(), 0.0);
    float rayleighDensity = exp(-height / RayleighScattering.w);
    float mieDensity = exp(-height / MieScattering.w);
    float ozoneDensity = max(0.0, 1.0 - abs(height - OzoneAbsorption.w) / (Planet.z * 0.5));
    MediumSample s;
    s.ScatteringRayleigh = RayleighScattering.rgb * rayleighDensity;
    s.ScatteringMie = MieScattering.rgb * mieDensity;
    s.Scattering = s.ScatteringRayleigh + s.ScatteringMie;
    s.Extinction = s.Scattering + MieAbsorption.rgb * mieDensity + OzoneAbsorption.rgb * ozoneDensity;
    return s;
}

// 原点中心の球との、最も近い正の交差距離を返します。交差がない場合は -1 です。
float RaySphereIntersectNearest(float3 origin, float3 direction, float radius)
{
    float b = dot(origin, direction);
    float c = dot(origin, origin) - radius * radius;
    float discriminant = b * b - c;
    if (discriminant < 0.0)
    {
        return -1.0;
    }
    float root = sqrt(discriminant);
    float t0 = -b - root;
    float t1 = -b + root;
    if (t0 < 0.0 && t1 < 0.0)
    {
        return -1.0;
    }
    if (t0 < 0.0)
    {
        return max(0.0, t1);
    }
    return max(0.0, t0);
}

float RayleighPhase(float cosTheta)
{
    return 3.0 / (16.0 * PI) * (1.0 + cosTheta * cosTheta);
}

float CornetteShanksMiePhase(float g, float cosTheta)
{
    float k = 3.0 / (8.0 * PI) * (1.0 - g * g) / (2.0 + g * g);
    return k * (1.0 + cosTheta * cosTheta) / pow(max(1.0 + g * g - 2.0 * g * cosTheta, 1e-4), 1.5);
}

float2 FromUnitToSubUvs(float2 uv, float2 size) { return (uv + 0.5 / size) * (size / (size + 1.0)); }
float2 FromSubUvsToUnit(float2 uv, float2 size) { return (uv - 0.5 / size) * (size / (size - 1.0)); }

float2 TransmittanceParamsToUv(float viewHeight, float viewZenithCosAngle)
{
    float h = sqrt(max(0.0, TopRadius() * TopRadius() - BottomRadius() * BottomRadius()));
    float rho = sqrt(max(0.0, viewHeight * viewHeight - BottomRadius() * BottomRadius()));
    float discriminant = viewHeight * viewHeight * (viewZenithCosAngle * viewZenithCosAngle - 1.0) + TopRadius() * TopRadius();
    float d = max(0.0, -viewHeight * viewZenithCosAngle + sqrt(max(discriminant, 0.0)));
    float dMin = TopRadius() - viewHeight;
    float dMax = rho + h;
    return float2((d - dMin) / max(dMax - dMin, 1e-6), rho / h);
}

void UvToTransmittanceParams(float2 uv, out float viewHeight, out float viewZenithCosAngle)
{
    float h = sqrt(TopRadius() * TopRadius() - BottomRadius() * BottomRadius());
    float rho = h * uv.y;
    viewHeight = sqrt(rho * rho + BottomRadius() * BottomRadius());
    float dMin = TopRadius() - viewHeight;
    float dMax = rho + h;
    float d = dMin + uv.x * (dMax - dMin);
    viewZenithCosAngle = d == 0.0 ? 1.0 : (h * h - rho * rho - d * d) / (2.0 * viewHeight * d);
    viewZenithCosAngle = clamp(viewZenithCosAngle, -1.0, 1.0);
}

float3 SampleTransmittance(float viewHeight, float viewZenithCosAngle)
{
    return TransmittanceLut.SampleLevel(LinearClamp, TransmittanceParamsToUv(viewHeight, viewZenithCosAngle), 0).rgb;
}

float3 SampleMultiScattering(float viewHeight, float sunZenithCosAngle)
{
    float2 uv = saturate(float2(sunZenithCosAngle * 0.5 + 0.5, (viewHeight - BottomRadius()) / (TopRadius() - BottomRadius())));
    uv = FromUnitToSubUvs(uv, MultiScatteringLutSize);
    return MultiScatteringLut.SampleLevel(LinearClamp, uv, 0).rgb;
}

struct IntegrationResult
{
    float3 Luminance;
    float3 MultiScatteringAs1;
    float3 Transmittance;
};

// 1本の ray に沿って単一散乱を積分します。有効時は多重散乱の近似も加えます。
IntegrationResult IntegrateScatteredLuminance(float3 worldPos, float3 worldDir, float3 sunDir, bool ground, uint sampleCount, bool miePhaseRayleighPhase, bool multiScattering, float tMaxLimit, bool denseNear = false)
{
    IntegrationResult result;
    result.Luminance = 0.0;
    result.MultiScatteringAs1 = 0.0;
    result.Transmittance = 1.0;
    float tBottom = RaySphereIntersectNearest(worldPos, worldDir, BottomRadius());
    float tTop = RaySphereIntersectNearest(worldPos, worldDir, TopRadius());
    float tMax = 0.0;
    if (tBottom < 0.0)
    {
        if (tTop < 0.0)
        {
            return result;
        }
        tMax = tTop;
    }
    else if (tTop > 0.0)
    {
        tMax = min(tTop, tBottom);
    }
    tMax = min(tMax, tMaxLimit);
    float cosTheta = dot(worldDir, sunDir);
    float miePhase = CornetteShanksMiePhase(MieAbsorption.w, cosTheta);
    float rayleighPhase = RayleighPhase(cosTheta);
    float uniformPhase = 1.0 / (4.0 * PI);
    float3 throughput = 1.0;
    float dt = tMax / (float)sampleCount;
    for (uint s = 0; s < sampleCount; s++)
    {
        float t = tMax * ((float)s + 0.3) / (float)sampleCount;
        if (denseNear)
        {
            // 地面の近くほど濃いので、手前ほど区間を短くします（区間の端は距離の2乗で並びます）。
            float start = (float)s / (float)sampleCount;
            float end = ((float)s + 1.0) / (float)sampleCount;
            dt = tMax * (end * end - start * start);
            t = tMax * start * start + dt * 0.3;
        }
        float3 p = worldPos + t * worldDir;
        MediumSample medium = SampleMedium(p);
        float3 sampleTransmittance = exp(-medium.Extinction * dt);
        float pHeight = length(p);
        float3 up = p / pHeight;
        float sunZenithCosAngle = dot(sunDir, up);
        float3 transmittanceToSun = SampleTransmittance(pHeight, sunZenithCosAngle);
        float3 phaseTimesScattering = miePhaseRayleighPhase
            ? medium.ScatteringMie * miePhase + medium.ScatteringRayleigh * rayleighPhase
            : medium.Scattering * uniformPhase;
        float tEarth = RaySphereIntersectNearest(p + up * 0.001, sunDir, BottomRadius());
        float earthShadow = tEarth >= 0.0 ? 0.0 : 1.0;
        float3 multiScatteredLuminance = multiScattering ? SampleMultiScattering(pHeight, sunZenithCosAngle) : 0.0;
        float3 inScattering = earthShadow * transmittanceToSun * phaseTimesScattering + multiScatteredLuminance * medium.Scattering;
        float3 safeExtinction = max(medium.Extinction, 1e-9);
        float3 msIntegral = (medium.Scattering - medium.Scattering * sampleTransmittance) / safeExtinction;
        result.MultiScatteringAs1 += throughput * msIntegral;
        float3 sIntegral = (inScattering - inScattering * sampleTransmittance) / safeExtinction;
        result.Luminance += throughput * sIntegral;
        throughput *= sampleTransmittance;
    }
    if (ground && tBottom >= 0.0 && tMax == tBottom)
    {
        float3 p = worldPos + tBottom * worldDir;
        float pHeight = length(p);
        float3 up = p / pHeight;
        float sunZenithCosAngle = dot(sunDir, up);
        float3 transmittanceToSun = SampleTransmittance(pHeight, sunZenithCosAngle);
        result.Luminance += transmittanceToSun * throughput * saturate(sunZenithCosAngle) * GroundAlbedo.rgb / PI;
    }
    result.Transmittance = throughput;
    return result;
}

float3 IntegrateTransmittance(float viewHeight, float viewZenithCosAngle)
{
    float3 worldPos = float3(0.0, viewHeight, 0.0);
    float3 worldDir = float3(sqrt(max(0.0, 1.0 - viewZenithCosAngle * viewZenithCosAngle)), viewZenithCosAngle, 0.0);
    float tMax = RaySphereIntersectNearest(worldPos, worldDir, TopRadius());
    bool precise = AerialPerspective.z > 0.5;
    uint sampleCount = precise ? 40u : 10u;
    float offset = precise ? 0.5 : 0.3;
    float3 opticalDepth = 0.0;
    float dt = max(tMax, 0.0) / (float)sampleCount;
    for (uint s = 0; s < sampleCount; s++)
    {
        float t = ((float)s + offset) * dt;
        opticalDepth += SampleMedium(worldPos + t * worldDir).Extinction * dt;
    }
    return exp(-opticalDepth);
}

float3 ComputeMultiScattering(float viewHeight, float sunZenithCosAngle)
{
    float3 worldPos = float3(0.0, viewHeight, 0.0);
    float3 sunDir = normalize(float3(0.0, sunZenithCosAngle, -sqrt(saturate(1.0 - sunZenithCosAngle * sunZenithCosAngle))));
    if (AerialPerspective.z < 0.5)
    {
        // 粗い計算：真上と真下の2方向だけで球全体を見積もり、5回目の散乱で打ち切ります。
        IntegrationResult upward = IntegrateScatteredLuminance(worldPos, float3(0.0, 1.0, 0.0), sunDir, true, 15, false, false, 9000000.0);
        IntegrationResult downward = IntegrateScatteredLuminance(worldPos, float3(0.0, -1.0, 0.0), sunDir, true, 15, false, false, 9000000.0);
        float3 again = 0.5 * (upward.MultiScatteringAs1 + downward.MultiScatteringAs1);
        float3 events = 1.0 + again * (1.0 + again * (1.0 + again * (1.0 + again)));
        return Planet.w * 0.5 * (upward.Luminance + downward.Luminance) * events;
    }
    const uint sqrtSampleCount = 8;
    float3 multiScatteringAs1 = 0.0;
    float3 luminance = 0.0;
    for (uint i = 0; i < sqrtSampleCount; i++)
    {
        for (uint j = 0; j < sqrtSampleCount; j++)
        {
            float randA = ((float)i + 0.5) / (float)sqrtSampleCount;
            float randB = ((float)j + 0.5) / (float)sqrtSampleCount;
            float theta = 2.0 * PI * randA;
            float phi = acos(1.0 - 2.0 * randB);
            float3 worldDir = float3(cos(theta) * sin(phi), cos(phi), sin(theta) * sin(phi));
            IntegrationResult r = IntegrateScatteredLuminance(worldPos, worldDir, sunDir, true, 20, false, false, 9000000.0);
            multiScatteringAs1 += r.MultiScatteringAs1;
            luminance += r.Luminance;
        }
    }
    float sphereSolidAngle = 4.0 * PI;
    float isotropicPhase = 1.0 / sphereSolidAngle;
    float sampleWeight = sphereSolidAngle / (float)(sqrtSampleCount * sqrtSampleCount);
    multiScatteringAs1 *= sampleWeight * isotropicPhase;
    luminance *= sampleWeight * isotropicPhase;
    float3 sumOfAllEvents = 1.0 / (1.0 - min(multiScatteringAs1, 0.999));
    return Planet.w * luminance * sumOfAllEvents;
}

void UvToSkyViewParams(float2 uv, float viewHeight, out float viewZenithCosAngle, out float lightViewCosAngle)
{
    uv = FromSubUvsToUnit(uv, SkyViewLutSize);
    float vHorizon = sqrt(max(0.0, viewHeight * viewHeight - BottomRadius() * BottomRadius()));
    float cosBeta = vHorizon / viewHeight;
    float beta = acos(cosBeta);
    float zenithHorizonAngle = PI - beta;
    if (uv.y < 0.5)
    {
        float coord = 2.0 * uv.y;
        coord = 1.0 - coord;
        coord *= coord;
        coord = 1.0 - coord;
        viewZenithCosAngle = cos(zenithHorizonAngle * coord);
    }
    else
    {
        float coord = uv.y * 2.0 - 1.0;
        coord *= coord;
        viewZenithCosAngle = cos(zenithHorizonAngle + beta * coord);
    }
    float coordX = uv.x * uv.x;
    lightViewCosAngle = -(coordX * 2.0 - 1.0);
}

float2 SkyViewParamsToUv(bool intersectGround, float viewZenithCosAngle, float lightViewCosAngle, float viewHeight)
{
    float vHorizon = sqrt(max(0.0, viewHeight * viewHeight - BottomRadius() * BottomRadius()));
    float cosBeta = vHorizon / viewHeight;
    float beta = acos(cosBeta);
    float zenithHorizonAngle = PI - beta;
    float2 uv;
    if (!intersectGround)
    {
        float coord = acos(clamp(viewZenithCosAngle, -1.0, 1.0)) / zenithHorizonAngle;
        coord = 1.0 - coord;
        coord = sqrt(saturate(coord));
        coord = 1.0 - coord;
        uv.y = coord * 0.5;
    }
    else
    {
        float coord = (acos(clamp(viewZenithCosAngle, -1.0, 1.0)) - zenithHorizonAngle) / beta;
        coord = sqrt(saturate(coord));
        uv.y = coord * 0.5 + 0.5;
    }
    uv.x = sqrt(saturate(-lightViewCosAngle * 0.5 + 0.5));
    return FromUnitToSubUvs(uv, SkyViewLutSize);
}

float3 ComputeSkyView(float2 uv)
{
    float viewHeight = GroundAlbedo.w;
    float viewZenithCosAngle;
    float lightViewCosAngle;
    UvToSkyViewParams(uv, viewHeight, viewZenithCosAngle, lightViewCosAngle);
    float3 worldPos = float3(0.0, viewHeight, 0.0);
    float3 upVector = float3(0.0, 1.0, 0.0);
    float sunZenithCosAngle = dot(upVector, SunDirection.xyz);
    float3 sunDir = normalize(float3(sqrt(saturate(1.0 - sunZenithCosAngle * sunZenithCosAngle)), sunZenithCosAngle, 0.0));
    float viewZenithSinAngle = sqrt(saturate(1.0 - viewZenithCosAngle * viewZenithCosAngle));
    float3 worldDir = float3(viewZenithSinAngle * lightViewCosAngle, viewZenithCosAngle, viewZenithSinAngle * sqrt(saturate(1.0 - lightViewCosAngle * lightViewCosAngle)));
    IntegrationResult r = IntegrateScatteredLuminance(worldPos, worldDir, sunDir, false, 48, true, true, 9000000.0, true);
    return r.Luminance;
}

// カメラから見た、エンジン world の方向ごとの太陽照度単位あたりの空の輝度。
float3 SampleSkyLuminance(float3 worldDir)
{
    float viewHeight = GroundAlbedo.w;
    float3 worldPos = float3(0.0, viewHeight, 0.0);
    float viewZenithCosAngle = worldDir.y;
    float2 horizontalView = worldDir.xz;
    float2 horizontalSun = SunDirection.xz;
    float horizontalViewLength = length(horizontalView);
    float horizontalSunLength = length(horizontalSun);
    float lightViewCosAngle = horizontalViewLength > 1e-5 && horizontalSunLength > 1e-5
        ? dot(horizontalView / horizontalViewLength, horizontalSun / horizontalSunLength)
        : 1.0;
    bool intersectGround = RaySphereIntersectNearest(worldPos, worldDir, BottomRadius()) >= 0.0;
    float2 uv = SkyViewParamsToUv(intersectGround, viewZenithCosAngle, lightViewCosAngle, viewHeight);
    return SkyViewLut.SampleLevel(LinearClamp, uv, 0).rgb;
}

// ---- Volumetric clouds (ADR-0078/M0110) ----
// 雲はカメラ周囲の上半球 panorama に向けて ray tracing します（u = +F からの方位角、v = sqrt(elevation / 90 deg)。地平線付近の
// 行数を増やします）。各 texel は rgb = 雲の輝度（手前の空気による減衰を適用済み）、a = 背後の空に残る係数です。
// sky composite と sky light は方向を使ってこれを読み取ります。
uint CloudHash(uint3 v)
{
    v = v * 1664525u + 1013904223u;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    v ^= v >> 16u;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    return v.x ^ v.y ^ v.z;
}

float CloudHash01(uint3 v)
{
    return (float)(CloudHash(v) >> 8) * (1.0 / 16777216.0);
}

float3 CloudGradient(int3 cell, int period)
{
    uint3 wrapped = (uint3)((cell % period + period) % period);
    uint h = CloudHash(wrapped);
    return float3((float)(h & 1023u), (float)((h >> 10) & 1023u), (float)((h >> 20) & 1023u)) / 511.5 - 1.0;
}

// `period` セルごとにタイルし、約 -1 から 1 を返す gradient noise。
float CloudPerlin(float3 x, int period)
{
    float3 cell = floor(x);
    int3 i = (int3)cell;
    float3 f = x - cell;
    float3 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float n000 = dot(CloudGradient(i + int3(0, 0, 0), period), f - float3(0.0, 0.0, 0.0));
    float n100 = dot(CloudGradient(i + int3(1, 0, 0), period), f - float3(1.0, 0.0, 0.0));
    float n010 = dot(CloudGradient(i + int3(0, 1, 0), period), f - float3(0.0, 1.0, 0.0));
    float n110 = dot(CloudGradient(i + int3(1, 1, 0), period), f - float3(1.0, 1.0, 0.0));
    float n001 = dot(CloudGradient(i + int3(0, 0, 1), period), f - float3(0.0, 0.0, 1.0));
    float n101 = dot(CloudGradient(i + int3(1, 0, 1), period), f - float3(1.0, 0.0, 1.0));
    float n011 = dot(CloudGradient(i + int3(0, 1, 1), period), f - float3(0.0, 1.0, 1.0));
    float n111 = dot(CloudGradient(i + int3(1, 1, 1), period), f - float3(1.0, 1.0, 1.0));
    float nx00 = lerp(n000, n100, u.x);
    float nx10 = lerp(n010, n110, u.x);
    float nx01 = lerp(n001, n101, u.x);
    float nx11 = lerp(n011, n111, u.x);
    return lerp(lerp(nx00, nx10, u.y), lerp(nx01, nx11, u.y), u.z);
}

// 各セルに1つある feature point までの距離を1から引いた値。`cells` セルごとにタイルし、点では1、点の間では約0です。
float CloudWorley(float3 x, int cells)
{
    float3 cell = floor(x);
    int3 i = (int3)cell;
    float3 f = x - cell;
    float nearest = 1.0;
    [unroll] for (int z = -1; z <= 1; z++)
    {
        [unroll] for (int y = -1; y <= 1; y++)
        {
            [unroll] for (int xOffset = -1; xOffset <= 1; xOffset++)
            {
                int3 neighbour = i + int3(xOffset, y, z);
                uint3 wrapped = (uint3)((neighbour % cells + cells) % cells);
                float3 feature = float3(CloudHash01(wrapped), CloudHash01(wrapped + 97u), CloudHash01(wrapped + 389u));
                float3 offset = float3(xOffset, y, z) + feature - f;
                nearest = min(nearest, dot(offset, offset));
            }
        }
    }
    return 1.0 - saturate(sqrt(nearest));
}

// 雲形状用のタイル可能な Perlin-Worley noise（Schneider の Nubis）：膨らむ Perlin noise を Worley cell に向けて侵食します。
float CloudPerlinWorley(float3 uvw)
{
    float perlin = 0.5 * CloudPerlin(uvw * 4.0, 4) + 0.25 * CloudPerlin(uvw * 8.0, 8) + 0.125 * CloudPerlin(uvw * 16.0, 16);
    perlin = saturate(0.5 + 0.5 * perlin / 0.875);
    float worley = 0.625 * CloudWorley(uvw * 4.0, 4) + 0.25 * CloudWorley(uvw * 8.0, 8) + 0.125 * CloudWorley(uvw * 16.0, 16);
    float perlinWorley = (perlin - (worley - 1.0)) / (2.0 - worley);
    // 生の値は約0.58から0.75に集まります（volume 内で測定した5 %点と95 %点）。coverage の閾値が指定どおり機能するよう、
    // 値を0..1の範囲に広げます。
    return saturate((perlinWorley - 0.585) / (0.746 - 0.585));
}

float CloudRemap(float value, float low, float high)
{
    return saturate((value - low) / max(high - low, 1e-4));
}

// 惑星中心基準の位置（km）における雲の km あたりの消散量。field は world（惑星上のカメラ位置）に固定され、
// 風とともに移動します。
float CloudExtinction(float3 p, out float heightFraction)
{
    float radius = length(p);
    heightFraction = saturate((radius - CloudLayer.x) / (CloudLayer.y - CloudLayer.x));
    float2 world = CloudPosition.xy + float2(p.x, p.z) - CloudPosition.zw;
    float layout = CloudNoise.SampleLevel(LinearWrap, float3(world / (CloudShape.z * 0.125), 0.5), 0);
    // Unreal の Cloud_GlobalCoverage は coverage を0.5付近でシフトします。-0.2 では、まばらな積雲のある青空になります。
    float coverage = saturate(0.5 * layout + 0.18 + 0.5 * CloudShape.y);
    // 積雲：平らな底面、10 km 層の中で1〜2 kmほど上に伸びる頂部、さらに高い場所では疎になります。
    float profile = saturate(heightFraction * 50.0) * saturate((0.22 - heightFraction) / 0.14);
    float altitude = radius - CloudLayer.x;
    float3 q = float3(world.x, altitude, world.y);
    float base = CloudNoise.SampleLevel(LinearWrap, q / 12.0, 0);
    float cover = coverage * profile;
    float shape = CloudRemap(base, 1.0 - cover, 1.0);
    if (shape <= 0.0)
    {
        return 0.0;
    }
    float detail = CloudNoise.SampleLevel(LinearWrap, q / 2.0 + 0.37, 0);
    shape = CloudRemap(shape, (1.0 - detail) * 0.35, 1.0);
    return shape * CloudShape.x;
}

float HenyeyGreenstein(float g, float cosTheta)
{
    float denominator = max(1.0 + g * g - 2.0 * g * cosTheta, 1e-4);
    return (1.0 - g * g) / (4.0 * PI * denominator * sqrt(denominator));
}

float CloudPhaseFunction(float cosTheta, float eccentricityScale)
{
    return lerp(HenyeyGreenstein(CloudPhase.x * eccentricityScale, cosTheta), HenyeyGreenstein(CloudPhase.y * eccentricityScale, cosTheta), CloudPhase.z);
}

// 雲の sample から太陽までの光学的厚さ。6つの segment を使い、最大4.32 kmまで二次関数的に長くします。
float CloudOpticalDepthToSun(float3 p, float3 sunDir)
{
    float tau = 0.0;
    float previous = 0.0;
    [loop] for (uint i = 1; i <= 6; i++)
    {
        float t = 0.12 * (float)(i * i);
        float heightFraction;
        tau += CloudExtinction(p + sunDir * (0.5 * (t + previous)), heightFraction) * (t - previous);
        previous = t;
    }
    return tau;
}

float3 CloudPanoramaDirection(float2 uv)
{
    float elevation = uv.y * uv.y * (0.5 * PI);
    float azimuth = (uv.x - 0.5) * 2.0 * PI;
    float horizontal = cos(elevation);
    return float3(sin(azimuth) * horizontal, sin(elevation), cos(azimuth) * horizontal);
}

float2 CloudPanoramaUv(float3 worldDir)
{
    float elevation = asin(saturate(worldDir.y));
    return float2(atan2(worldDir.x, worldDir.z) / (2.0 * PI) + 0.5, sqrt(elevation / (0.5 * PI)));
}

float4 SampleCloudPanoramaTexel(float2 uv)
{
    float2 size = float2(CloudUpdate.zw);
    uv.y = clamp(uv.y, 0.5 / size.y, 1.0 - 0.5 / size.y);
    return CloudPanorama.SampleLevel(LinearWrap, uv, 0);
}

// sky light の粗いサンプリング用の bilinear read。
float4 SampleCloudPanorama(float3 worldDir)
{
    if (worldDir.y <= 0.0)
    {
        return float4(0.0, 0.0, 0.0, 1.0);
    }
    return SampleCloudPanoramaTexel(CloudPanoramaUv(worldDir));
}

// カメラが見る空向けの、4つの bilinear tap による cubic B-spline read（Sigg と Hadwiger）。panorama は数倍に拡大されるため、
// bilinear read では雲の縁に texel の格子が見えてしまいます。
float4 SampleCloudPanoramaSmooth(float3 worldDir)
{
    if (worldDir.y <= 0.0)
    {
        return float4(0.0, 0.0, 0.0, 1.0);
    }
    float2 size = float2(CloudUpdate.zw);
    float2 position = CloudPanoramaUv(worldDir) * size - 0.5;
    float2 cell = floor(position);
    float2 f = position - cell;
    float2 f2 = f * f;
    float2 f3 = f2 * f;
    float2 w0 = (1.0 / 6.0) * (-f3 + 3.0 * f2 - 3.0 * f + 1.0);
    float2 w1 = (1.0 / 6.0) * (3.0 * f3 - 6.0 * f2 + 4.0);
    float2 w2 = (1.0 / 6.0) * (-3.0 * f3 + 3.0 * f2 + 3.0 * f + 1.0);
    float2 w3 = (1.0 / 6.0) * f3;
    float2 g0 = w0 + w1;
    float2 g1 = w2 + w3;
    float2 h0 = (cell + 0.5 + w1 / g0 - 1.0) / size;
    float2 h1 = (cell + 0.5 + w3 / g1 + 1.0) / size;
    return g0.x * (g0.y * SampleCloudPanoramaTexel(float2(h0.x, h0.y)) + g1.y * SampleCloudPanoramaTexel(float2(h0.x, h1.y)))
        + g1.x * (g0.y * SampleCloudPanoramaTexel(float2(h1.x, h0.y)) + g1.y * SampleCloudPanoramaTexel(float2(h1.x, h1.y)));
}

// 1本の view ray を雲層内で march します（Hillaire のエネルギー保存型積分）。
float4 TraceCloud(float3 dir, float jitter)
{
    float viewRadius = GroundAlbedo.w;
    float3 origin = float3(0.0, viewRadius, 0.0);
    float tBottom = RaySphereIntersectNearest(origin, dir, CloudLayer.x);
    float tTop = RaySphereIntersectNearest(origin, dir, CloudLayer.y);
    float tEnter;
    float tExit;
    if (viewRadius < CloudLayer.x)
    {
        if (tBottom < 0.0 || tTop < 0.0)
        {
            return float4(0.0, 0.0, 0.0, 1.0);
        }
        tEnter = tBottom;
        tExit = tTop;
    }
    else if (viewRadius < CloudLayer.y)
    {
        tEnter = 0.0;
        tExit = tBottom >= 0.0 ? tBottom : max(tTop, 0.0);
    }
    else
    {
        if (tTop < 0.0)
        {
            return float4(0.0, 0.0, 0.0, 1.0);
        }
        tEnter = tTop;
        tExit = tTop + CloudLayer.w;
    }
    if (tEnter > CloudLayer.z || tExit <= tEnter)
    {
        return float4(0.0, 0.0, 0.0, 1.0);
    }
    tExit = min(tExit, tEnter + CloudLayer.w);
    uint sampleCount = max((uint)CloudMultiScattering.w, 1u);
    // 雲に当たる sky light は、上半球における晴天の平均放射輝度（天頂と、仰角30度の4方向）です。
    // sky view LUT から読み取ります。雲自体は見ないため、panorama が自身へフィードバックすることはありません。
    float3 skyAmbient = SampleSkyLuminance(float3(0.0, 1.0, 0.0)) * 0.5;
    skyAmbient += SampleSkyLuminance(float3(0.866025, 0.5, 0.0)) * 0.125;
    skyAmbient += SampleSkyLuminance(float3(-0.866025, 0.5, 0.0)) * 0.125;
    skyAmbient += SampleSkyLuminance(float3(0.0, 0.5, 0.866025)) * 0.125;
    skyAmbient += SampleSkyLuminance(float3(0.0, 0.5, -0.866025)) * 0.125;
    skyAmbient *= SunIlluminance.rgb * SunIlluminance.w;
    float dt = (tExit - tEnter) / (float)sampleCount;
    float3 sunDir = SunDirection.xyz;
    float cosTheta = dot(dir, sunDir);
    float3 luminance = 0.0;
    float transmittance = 1.0;
    float weightSum = 0.0;
    float distanceSum = 0.0;
    [loop] for (uint s = 0; s < sampleCount; s++)
    {
        float t = tEnter + ((float)s + jitter) * dt;
        float3 p = origin + dir * t;
        float heightFraction;
        float extinction = CloudExtinction(p, heightFraction);
        if (extinction <= 0.0)
        {
            continue;
        }
        float pRadius = length(p);
        float3 up = p / pRadius;
        float3 sunLuminance = SunIlluminance.rgb * SampleTransmittance(pRadius, dot(sunDir, up));
        float tauSun = CloudOpticalDepthToSun(p, sunDir);
        float sunTerm = 0.0;
        float contribution = 1.0;
        float occlusion = 1.0;
        float eccentricity = 1.0;
        [unroll] for (uint octave = 0; octave < 3; octave++)
        {
            sunTerm += contribution * CloudPhaseFunction(cosTheta, eccentricity) * exp(-tauSun * occlusion);
            contribution *= CloudMultiScattering.x;
            occlusion *= CloudMultiScattering.y;
            eccentricity *= CloudMultiScattering.z;
        }
        float3 ambient = skyAmbient * lerp(1.0 - CloudAlbedo.w, 1.0, heightFraction);
        float3 source = extinction * CloudAlbedo.rgb * (sunLuminance * sunTerm + ambient);
        float sampleTransmittance = exp(-extinction * dt);
        float3 integrated = (source - source * sampleTransmittance) / extinction;
        luminance += transmittance * integrated;
        float weight = transmittance * (1.0 - sampleTransmittance);
        weightSum += weight;
        distanceSum += weight * t;
        transmittance *= sampleTransmittance;
        if (transmittance < CloudShape.w)
        {
            break;
        }
    }
    if (weightSum <= 0.0)
    {
        return float4(0.0, 0.0, 0.0, 1.0);
    }
    // カメラと雲の間にある空気。輝度で重み付けした雲の深さまでの透過率で雲を暗くし、
    // 手前には空の in-scattering の同じ割合を残します。
    float3 cloudPoint = origin + dir * (distanceSum / weightSum);
    float cloudRadius = length(cloudPoint);
    float3 toTop = SampleTransmittance(viewRadius, dir.y);
    float3 cloudToTop = SampleTransmittance(cloudRadius, dot(dir, cloudPoint / cloudRadius));
    float3 aerial = saturate(toTop / max(cloudToTop, 1e-4));
    float skyKept = transmittance + (1.0 - transmittance) * (1.0 - dot(aerial, 1.0 / 3.0));
    return float4(luminance * aerial, skyKept);
}

// 遠くの物の絵から、方向 direction の放射輝度を読む。面の並びと向きは StageRenderer.DistantScene.cs と同じ：+X、-X、+Y、+Z、-Z。
// 地平線より下は設定された色を使うので、-Y の面はありません。
static const float DistantSceneFaces = 5.0;
float4 SampleDistantScene(float3 direction)
{
    float3 size = abs(direction);
    float face;
    float2 plane;
    if (size.y >= size.x && size.y >= size.z)
    {
        face = 2.0;
        plane = float2(direction.x, -direction.z) / size.y;
    }
    else if (size.x >= size.z)
    {
        face = direction.x > 0.0 ? 0.0 : 1.0;
        plane = float2(direction.x > 0.0 ? -direction.z : direction.z, direction.y) / size.x;
    }
    else
    {
        face = direction.z > 0.0 ? 3.0 : 4.0;
        plane = float2(direction.z > 0.0 ? direction.x : -direction.x, direction.y) / size.z;
    }
    float2 atlas;
    DistantScene.GetDimensions(atlas.x, atlas.y);
    float2 uv = clamp(plane * float2(0.5, -0.5) + 0.5, 0.5 / atlas.y, 1.0 - 0.5 / atlas.y);
    return DistantScene.SampleLevel(LinearClamp, float2((face + uv.x) / DistantSceneFaces, uv.y), 0.0);
}

// 遠くの物の絵の、面 face の位置 plane（-1 ～ 1）が見る方向。SampleDistantScene の逆です。
float3 DistantSceneDirection(uint face, float2 plane)
{
    float3 direction;
    switch (face)
    {
        case 0u: direction = float3(1.0, plane.y, -plane.x); break;
        case 1u: direction = float3(-1.0, plane.y, plane.x); break;
        case 2u: direction = float3(plane.x, 1.0, -plane.y); break;
        case 3u: direction = float3(plane.x, plane.y, 1.0); break;
        default: direction = float3(-plane.x, plane.y, -1.0); break;
    }
    return normalize(direction);
}

// sky light が見る放射輝度：地平線より上は大気（と雲、遠くの物）、下は設定された色です。
float3 SkyLightRadiance(float3 worldDir)
{
    if (worldDir.y < 0.0)
    {
        return LowerHemisphere.rgb;
    }
    float3 sky = SampleSkyLuminance(worldDir) * SunIlluminance.rgb;
    if (CloudPhase.w > 0.0)
    {
        float4 cloud = SampleCloudPanorama(worldDir);
        sky = sky * cloud.a + cloud.rgb;
    }
    if (CameraPosition.w > 0.0)
    {
        float4 distant = SampleDistantScene(worldDir);
        sky = sky * (1.0 - distant.a) + distant.rgb;
    }
    return sky;
}

// 空気遠近：カメラから distance m 離れた物の輝度が、間の空気で弱まり、散った光が重なります。露出を外した輝度で計算します。
float3 ApplyAerialPerspective(float3 luminance, float3 worldDir, float distance)
{
    float lengthKm = distance * 0.001 - AerialPerspective.y;
    if (AerialPerspective.x <= 0.0 || lengthKm <= 0.0)
    {
        return luminance;
    }
    lengthKm *= AerialPerspective.x;
    float3 start = float3(0.0, GroundAlbedo.w, 0.0) + worldDir * AerialPerspective.y;
    uint samples = (uint)lerp(4.0, 16.0, saturate(lengthKm / 32.0));
    IntegrationResult air = IntegrateScatteredLuminance(start, worldDir, SunDirection.xyz, false, samples, true, true, lengthKm);
    return luminance * air.Transmittance + air.Luminance * SunIlluminance.rgb;
}

float3 ApplyHeightFog(float3 color, float3 cameraToReceiver, float3 skyAmbientLuminance)
{
    if (FogParams.w <= 0.0)
    {
        return color;
    }
    float rayLength = length(cameraToReceiver);
    float falloff = max(-127.0, FogParams.y * cameraToReceiver.y);
    float lineIntegral = abs(falloff) > 1e-4
        ? FogParams.x * (1.0 - exp2(-falloff)) / falloff
        : FogParams.x * 0.6931471805599453;
    lineIntegral *= rayLength;
    float transmittance = max(saturate(exp2(-lineIntegral)), FogParams.z);
    float3 inscattering = FogColor.rgb + skyAmbientLuminance * FogColor.w;
    // 体積の霧の範囲では、散らす光に霧の色を掛けます。Stage の ApplyPhysicalHeightFog と同じ式です。
    float nearLength = min(rayLength, VolumetricFogParams.w);
    float nearFalloff = rayLength > 0.0 ? falloff * (nearLength / rayLength) : 0.0;
    float nearIntegral = abs(nearFalloff) > 1e-4
        ? FogParams.x * (1.0 - exp2(-nearFalloff)) / nearFalloff
        : FogParams.x * 0.6931471805599453;
    float nearTransmittance = max(saturate(exp2(-nearIntegral * nearLength)), transmittance);
    float3 scattered = VolumetricFogParams.rgb * (1.0 - nearTransmittance) + (nearTransmittance - transmittance);
    return color * transmittance + inscattering * scattered;
}

groupshared float3 ShPartial[64][9];
groupshared float3 FogAmbientSamples[64];

// Height fog scatters the mean radiance of the surrounding atmosphere.
float3 SampleFogAmbient(uint index)
{
    // Fibonacci sphere: each ray represents the same solid angle.
    float up = 1.0 - 2.0 * ((float)index + 0.5) / 64.0;
    float radius = sqrt(saturate(1.0 - up * up));
    float azimuth = (float)index * 2.39996323;
    float3 direction = float3(radius * cos(azimuth), up, radius * sin(azimuth));
    const float fogSampleAltitudeKm = 6.0;
    float altitude = min(fogSampleAltitudeKm, (TopRadius() - BottomRadius()) * 0.5);
    float3 position = float3(0.0, BottomRadius() + altitude, 0.0);
    return IntegrateScatteredLuminance(position, direction, SunDirection.xyz, false, 16,
        false, true, 9000000.0).Luminance * SunIlluminance.rgb;
}

void ProjectSh(float3 direction, float3 radiance, float weight, inout float3 coefficients[9])
{
    float x = direction.x;
    float y = direction.y;
    float z = direction.z;
    float basis[9] = {
        0.282095,
        0.488603 * y,
        0.488603 * z,
        0.488603 * x,
        1.092548 * x * y,
        1.092548 * y * z,
        0.315392 * (3.0 * z * z - 1.0),
        1.092548 * x * z,
        0.546274 * (x * x - y * y),
    };
    [unroll] for (uint i = 0; i < 9; i++)
    {
        coefficients[i] += radiance * basis[i] * weight;
    }
}

[numthreads(8, 8, 1)]
void CSMain(uint3 dispatchThreadId : SV_DispatchThreadID, uint groupIndex : SV_GroupIndex)
{
    uint pass = Pass.x;
    if (pass == PassSkyLightSh)
    {
        // 64 threads x 32 directions で全球を層化します（緯度帯32 x 方位角64）。
        float3 coefficients[9];
        [unroll] for (uint c = 0; c < 9; c++)
        {
            coefficients[c] = 0.0;
        }
        const uint latitudeBands = 32;
        const uint azimuthSteps = 64;
        for (uint k = 0; k < 32; k++)
        {
            uint sampleIndex = groupIndex * 32 + k;
            uint band = sampleIndex / azimuthSteps;
            uint step = sampleIndex % azimuthSteps;
            float cosTheta = 1.0 - 2.0 * ((float)band + 0.5) / (float)latitudeBands;
            float sinTheta = sqrt(saturate(1.0 - cosTheta * cosTheta));
            float phi = 2.0 * PI * ((float)step + 0.5) / (float)azimuthSteps;
            float3 direction = float3(sinTheta * cos(phi), cosTheta, sinTheta * sin(phi));
            float weight = 4.0 * PI / (float)(latitudeBands * azimuthSteps);
            ProjectSh(direction, SkyLightRadiance(direction) * SunIlluminance.w, weight, coefficients);
        }
        [unroll] for (uint c2 = 0; c2 < 9; c2++)
        {
            ShPartial[groupIndex][c2] = coefficients[c2];
        }
        FogAmbientSamples[groupIndex] = SampleFogAmbient(groupIndex);
        GroupMemoryBarrierWithGroupSync();
        if (groupIndex == 0)
        {
            float3 fogAmbient = 0.0;
            for (uint sample = 0; sample < 64; sample++)
            {
                fogAmbient += FogAmbientSamples[sample];
            }
            fogAmbient /= 64.0;
            // 放射輝度 SH の irradiance convolution：A0 = pi、A1 = 2pi/3、A2 = pi/4。
            static const float bandScale[9] = { PI, 2.0 * PI / 3.0, 2.0 * PI / 3.0, 2.0 * PI / 3.0, PI / 4.0, PI / 4.0, PI / 4.0, PI / 4.0, PI / 4.0 };
            for (uint i = 0; i < 9; i++)
            {
                float3 total = 0.0;
                for (uint t = 0; t < 64; t++)
                {
                    total += ShPartial[t][i];
                }
                // The first three spare components store the RGB of the isotropic fog illumination.
                ShOutput[i] = float4(total * bandScale[i], i < 3 ? fogAmbient[min(i, 2)] : 0.0);
            }
        }
        return;
    }
    if (pass == PassCloudNoise)
    {
        uint3 voxel = dispatchThreadId;
        if (voxel.x >= CloudNoiseSize || voxel.y >= CloudNoiseSize || voxel.z >= CloudNoiseSize)
        {
            return;
        }
        CloudNoiseOutput[voxel] = CloudPerlinWorley(((float3)voxel + 0.5) / (float)CloudNoiseSize);
        return;
    }
    if (pass == PassCloudPanorama)
    {
        // すべての texel、または Bayer 順の4 x 4 block ごとに1 texelを処理します。16 frame で panorama 全体を更新します。
        static const uint2 bayerOffsets[16] = {
            uint2(0, 0), uint2(2, 2), uint2(2, 0), uint2(0, 2), uint2(1, 1), uint2(3, 3), uint2(3, 1), uint2(1, 3),
            uint2(1, 0), uint2(3, 2), uint2(3, 0), uint2(1, 2), uint2(0, 1), uint2(2, 3), uint2(2, 1), uint2(0, 3) };
        uint2 texel = CloudUpdate.y != 0u ? dispatchThreadId.xy : dispatchThreadId.xy * 4u + bayerOffsets[CloudUpdate.x & 15u];
        if (texel.x >= CloudUpdate.z || texel.y >= CloudUpdate.w)
        {
            return;
        }
        float2 panoramaUv = ((float2)texel + 0.5) / float2(CloudUpdate.zw);
        // texel ごとに固定した開始 offset。入力が同じなら、更新のたびに同じ panorama になります。
        OutputTexture[texel] = TraceCloud(CloudPanoramaDirection(panoramaUv), CloudHash01(uint3(texel, 7u)));
        return;
    }
    uint2 pixel = dispatchThreadId.xy;
    if (pixel.x >= Pass.y || pixel.y >= Pass.z)
    {
        return;
    }
    float2 size = float2(Pass.y, Pass.z);
    float2 uv = ((float2)pixel + 0.5) / size;
    if (pass == PassTransmittance)
    {
        float viewHeight;
        float viewZenithCosAngle;
        UvToTransmittanceParams(uv, viewHeight, viewZenithCosAngle);
        OutputTexture[pixel] = float4(IntegrateTransmittance(viewHeight, viewZenithCosAngle), 1.0);
        return;
    }
    if (pass == PassMultiScattering)
    {
        float2 unitUv = FromSubUvsToUnit(uv, MultiScatteringLutSize);
        float sunZenithCosAngle = unitUv.x * 2.0 - 1.0;
        float viewHeight = BottomRadius() + saturate(unitUv.y) * (TopRadius() - BottomRadius() - 0.01) + 0.005;
        OutputTexture[pixel] = float4(ComputeMultiScattering(viewHeight, sunZenithCosAngle), 1.0);
        return;
    }
    if (pass == PassSkyView)
    {
        OutputTexture[pixel] = float4(ComputeSkyView(uv), 1.0);
        return;
    }
    if (pass == PassSkyRadianceMap)
    {
        // ADR-0078/M0111：方向ごとの sky light 放射輝度（大気と雲。太陽円盤は含めない）。GI probe と同じく +Z を極とする octahedral mapping を使います。
        // シーンから出る Lumen 風 ray に使用し、sky light SH の更新時に更新されます。
        float2 e = uv * 2.0 - 1.0;
        float3 direction = float3(e, 1.0 - abs(e.x) - abs(e.y));
        if (direction.z < 0.0)
        {
            direction.xy = (1.0 - abs(direction.yx)) * select(direction.xy >= 0.0, float2(1.0, 1.0), float2(-1.0, -1.0));
        }
        OutputTexture[pixel] = float4(SkyLightRadiance(normalize(direction)) * SunIlluminance.w, 1.0);
        return;
    }
    if (pass == PassDistantScene)
    {
        // 物を描いた対数の色を、露出を外した放射輝度に戻して、面の並びへ写します。
        bool covered = SceneDistance.Load(int3(pixel, 0)) > 0.0;
        float exposure = Pass.w != 0u ? ExposureState[0].y : LowerHemisphere.w;
        float3 radiance = max(exp2(SceneColor.Load(int3(pixel, 0)).rgb) - 1.0, 0.0) / (256.0 * max(exposure, 1e-12));
        float2 plane = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
        radiance = ApplyAerialPerspective(radiance, DistantSceneDirection((uint)SkySphereDepth.w, plane), SceneDistance.Load(int3(pixel, 0)));
        OutputTexture[pixel + uint2((uint)SkySphereDepth.w * Pass.y, 0u)] = covered ? float4(min(radiance, 65000.0), 1.0) : 0.0;
        return;
    }
    if (pass == PassSkyBackground)
    {
        float distance = SceneDistance.Load(int3(pixel, 0));
        float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
        float exposure = Pass.w != 0u ? ExposureState[0].y : LowerHemisphere.w;
        if (distance > 0.0)
        {
            // M0110：sky sphere（Unreal の SM_SkySphere と Is Sky material）がある場合、球より遠い geometry は空で覆われます。
            if (SkySphere.w <= 0.0 && AerialPerspective.x <= 0.0)
            {
                return;
            }
            float4 farRay = mul(float4(ndc, 1.0, 1.0), InverseViewProjection);
            float4 nearRay = mul(float4(ndc, 0.0, 1.0), InverseViewProjection);
            float3 rayDir = normalize(farRay.xyz / farRay.w - nearRay.xyz / nearRay.w);
            float3 surface = CameraPosition.xyz + rayDir * distance;
            if (all(float3(InverseViewProjection[0].w, InverseViewProjection[1].w, InverseViewProjection[2].w) == 0.0))
            {
                float3 offset = nearRay.xyz / nearRay.w - CameraPosition.xyz;
                float3 lateral = offset - rayDir * dot(offset, rayDir);
                float3 relative = lateral / distance;
                float forwardDistance = distance * sqrt(max(1.0 - dot(relative, relative), 0.0));
                surface = CameraPosition.xyz + lateral + rayDir * forwardDistance;
            }
            if (SkySphere.w <= 0.0 || length(surface - SkySphere.xyz) <= SkySphere.w)
            {
                if (AerialPerspective.x > 0.0 && distance * 0.001 > AerialPerspective.y)
                {
                    float3 seen = max(exp2(SceneColorCopy.Load(int3(pixel, 0)).rgb) - 1.0, 0.0) / (256.0 * max(exposure, 1e-12));
                    seen = ApplyAerialPerspective(seen, rayDir, distance);
                    OutputTexture[pixel] = float4(log2(1.0 + 256.0 * max(0.0, seen * exposure)), 1.0);
                }
                return;
            }
        }
        float4 farPoint = mul(float4(ndc, 1.0, 1.0), InverseViewProjection);
        float4 nearPoint = mul(float4(ndc, 0.0, 1.0), InverseViewProjection);
        float3 worldDir = normalize(farPoint.xyz / farPoint.w - nearPoint.xyz / nearPoint.w);
        float3 luminance = SampleSkyLuminance(worldDir) * SunIlluminance.rgb;
        float sunCos = dot(worldDir, SunDirection.xyz);
        float sunRadius = SunDirection.w;
        if (sunCos > cos(sunRadius))
        {
            float3 worldPos = float3(0.0, GroundAlbedo.w, 0.0);
            bool blocked = RaySphereIntersectNearest(worldPos, worldDir, BottomRadius()) >= 0.0;
            if (!blocked)
            {
                float solidAngle = 2.0 * PI * (1.0 - cos(sunRadius));
                float3 transmittance = SampleTransmittance(GroundAlbedo.w, worldDir.y);
                luminance += SunIlluminance.rgb / solidAngle * transmittance;
            }
        }
        if (CloudPhase.w > 0.0)
        {
            // M0110：空（と太陽円盤）の手前にある雲。
            float4 cloud = SampleCloudPanoramaSmooth(worldDir);
            luminance = luminance * cloud.a + cloud.rgb;
        }
        float3 skyAmbient = float3(ShOutput[0].w, ShOutput[1].w, ShOutput[2].w);
        luminance = ApplyHeightFog(luminance, worldDir * 1000000.0, skyAmbient);
        OutputTexture[pixel] = float4(log2(1.0 + 256.0 * max(0.0, luminance * exposure)), 1.0);
        return;
    }
}
