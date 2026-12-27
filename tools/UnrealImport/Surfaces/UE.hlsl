// UE の材質の図を計算に直した物（tools/UnrealImport）が使う、共通の関数。
// UE の図は、cm、X 前・Y 右・Z 上で書いてある。この中と図の計算ではその決まりのまま扱い、エンジンとの受け渡しだけで直す。
#define PI 3.14159265358979
#define MaterialFloat float
#define MaterialFloat2 float2
#define MaterialFloat3 float3
#define MaterialFloat4 float4
#define MaterialFloat3x3 float3x3
#define Texture2DSample(Tex, Sampler, Uv) (Tex).Sample(Sampler, Uv)
#define Texture2DSampleLevel(Tex, Sampler, Uv, Mip) (Tex).SampleLevel(Sampler, Uv, Mip)
#define Texture2DSampleBias(Tex, Sampler, Uv, Mip) (Tex).SampleBias(Sampler, Uv, Mip)
#define Texture2DSampleGrad(Tex, Sampler, Uv, Dx, Dy) (Tex).SampleGrad(Sampler, Uv, Dx, Dy)
#define LWCToFloat(Value) (Value)
#define ResolvedView View
#ifdef PROGRAM_SHADOW
#define SHADOW_DEPTH_SHADER 1
#else
#define SHADOW_DEPTH_SHADER 0
#endif
#define MATERIAL_TANGENTSPACENORMAL 1

float3 UeAxis(float3 v) { return float3(v.x, -v.z, v.y); }
float3 EngineAxis(float3 v) { return float3(v.x, v.z, -v.y); }
float3 UeSafe(float3 v, float3 other) { float size = dot(v, v); return size > 1e-12 ? v / sqrt(size) : other; }
float UeNormalize(float v) { return sign(v); }
float2 UeNormalize(float2 v) { return v / max(length(v), 1e-10); }
float3 UeNormalize(float3 v) { return v / max(length(v), 1e-10); }
float4 UeNormalize(float4 v) { return v / max(length(v), 1e-10); }
float UePow(float x, float y) { return pow(max(x, 0.0), y); }
float2 UePow(float2 x, float2 y) { return pow(max(x, 0.0), y); }
float3 UePow(float3 x, float3 y) { return pow(max(x, 0.0), y); }
float4 UePow(float4 x, float4 y) { return pow(max(x, 0.0), y); }
float Mod(float a, float b) { return a - b * trunc(a / b); }

// 図の計算が読む、画素（頂点を動かすときは頂点）の値。
struct UeParameters
{
    MaterialInputs Input;
    float3 WorldPosition;       // cm
    float3 CameraPosition;
    float3 CameraVector;        // 見る人への向き
    float3 WorldNormal;         // 材質が決めた面の向き
    float3 VertexNormal;
    float3 Tangent;             // U が増える向き
    float3 Bitangent;           // V が増える向き
    float3 LocalPosition;
    float3 LocalOrigin;         // 形の原点の場所
    float3x3 LocalToWorld;      // 行が、形の X・Y・Z の向き（大きさ込み）。まとめて描く形では 1 個ごとに違う
    float3 ObjectPosition;
    float3x3 ObjectToWorld;     // 物体の向き。まとめて描く形では全体で同じ
    float TwoSidedSign;
    float4 VertexColor;
    float4 SvPosition;
    float PixelDepth;
    float Time;
};
struct UePrimitive
{
    float3 LocalObjectBoundsMin;
    float3 LocalObjectBoundsMax;
    float3 ObjectBounds;
    float ObjectRadius;
};
struct UeView
{
    float3 ViewForward;
    float3 ViewRight;
    float3 ViewUp;
    float4 ViewSizeAndInvSize;
    float4 BufferSizeAndInvSize;
    float GameTime;
    float RealTime;
    float DeltaTime;
    uint StateFrameIndexMod8;
    float2 CotanHalfFieldOfView;
    float4x4 WorldToClip;
};
static UeView View;
UeParameters UeBegin(MaterialInputs m)
{
    UeParameters p;
    p.Input = m;
    p.WorldPosition = UeAxis(m.WorldPosition) * 100.0;
    p.CameraPosition = UeAxis(m.CameraPosition) * 100.0;
    p.CameraVector = UeAxis(m.View);
    p.WorldNormal = UeAxis(m.Normal);
    p.VertexNormal = UeAxis(m.VertexNormal);
    p.Tangent = UeAxis(m.Tangent);
    p.Bitangent = -UeAxis(m.Bitangent);
    p.LocalPosition = UeAxis(m.LocalPosition) * 100.0;
    p.LocalOrigin = UeAxis(m.World[3].xyz + m.Origin) * 100.0;
    p.ObjectPosition = UeAxis(m.ObjectWorld[3].xyz + m.Origin) * 100.0;
    p.ObjectToWorld = float3x3(UeAxis(m.ObjectWorld[0].xyz), -UeAxis(m.ObjectWorld[2].xyz), UeAxis(m.ObjectWorld[1].xyz));
    p.LocalToWorld = float3x3(UeAxis(m.World[0].xyz), -UeAxis(m.World[2].xyz), UeAxis(m.World[1].xyz));
    p.TwoSidedSign = m.FrontFace ? 1.0 : -1.0;
    p.VertexColor = m.Color;
    p.SvPosition = float4(m.Pixel, 0.0, 1.0);
    p.PixelDepth = m.Depth * 100.0;
    p.Time = m.Time;
    View.ViewForward = UeAxis(m.CameraForward);
    View.ViewRight = UeSafe(cross(float3(0.0, 0.0, 1.0), View.ViewForward), float3(0.0, 1.0, 0.0));
    View.ViewUp = cross(View.ViewForward, View.ViewRight);
    float2 size = 1.0 / max(ProgramRows[0].zw, 1e-6);
    View.ViewSizeAndInvSize = float4(size, 1.0 / size);
    View.BufferSizeAndInvSize = View.ViewSizeAndInvSize;
    View.GameTime = m.Time;
    View.RealTime = m.Time;
    View.DeltaTime = m.DeltaTime;
    View.StateFrameIndexMod8 = uint(m.Time * 60.0) & 7u;
    View.CotanHalfFieldOfView = float2(1.0, size.x / size.y);
    View.WorldToClip = float4x4(1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0);
    return p;
}
float2 GetCotanHalfFieldOfView() { return View.CotanHalfFieldOfView; }
// 形の大きさは材質へ渡っていない。UE の基本の形（1 辺 100 cm）とみなす。
UePrimitive GetPrimitiveData(UeParameters p)
{
    UePrimitive o;
    o.LocalObjectBoundsMin = -50.0;
    o.LocalObjectBoundsMax = 50.0;
    o.ObjectBounds = 50.0 * (abs(p.LocalToWorld[0]) + abs(p.LocalToWorld[1]) + abs(p.LocalToWorld[2]));
    o.ObjectRadius = length(o.ObjectBounds);
    return o;
}
// 粒子などの、1 個ごとの値。無ければ材質の値（given）のまま。
// 板の粒は、頂点の追加の UV に、次のこま（Uv1）、混ぜる割合（Uv2.x）、粒の中心（Uv2.y, Uv3.xy）を入れてある。
bool UePlate(UeParameters p) { return p.Input.HasPiece && p.Input.PieceInVertices; }
float4 UePieceColor(UeParameters p, float4 given) { return p.Input.HasPiece ? p.Input.PieceColor : given; }
float4 UePieceValues(UeParameters p, float4 given) { return p.Input.HasPiece && p.Input.PieceValues.x > -1e29 ? p.Input.PieceValues : given; }
#if PROGRAM_PIECE_MORE > 0
float4 UePieceMore(UeParameters p, int set, float4 given) { return p.Input.PieceValueSets > 1 && p.Input.PieceMore[set].x > -1e29 ? p.Input.PieceMore[set] : given; }
float4 UePieceValues1(UeParameters p, float4 given) { return UePieceMore(p, 0, given); }
#endif
#if PROGRAM_PIECE_MORE > 1
float4 UePieceValues2(UeParameters p, float4 given) { return UePieceMore(p, 1, given); }
#endif
#if PROGRAM_PIECE_MORE > 2
float4 UePieceValues3(UeParameters p, float4 given) { return UePieceMore(p, 2, given); }
#endif
float UePieceRandom(UeParameters p, float given) { return p.Input.HasPiece ? p.Input.PieceRandom : given; }
float2 UePieceFrame(UeParameters p, float2 uv) { return UePlate(p) ? p.Input.Uv0 : uv; }
float2 UePieceNextFrame(UeParameters p, float2 uv) { return UePlate(p) ? p.Input.Uv1 : uv; }
float UePieceFrameBlend(UeParameters p) { return UePlate(p) ? p.Input.Uv2.x : 0.0; }
float3 UePiecePosition(UeParameters p)
{
    if (!UePlate(p))
    {
        return p.LocalOrigin;
    }
    float4 middle = float4(p.Input.Uv2.y, p.Input.Uv3, 1.0);
    return UeAxis(mul(middle, p.Input.World).xyz + p.Input.Origin) * 100.0;
}
float3 UeLocalToWorld(UeParameters p, float3 v) { return mul(v, p.LocalToWorld); }
float3 UeObjectToWorld(UeParameters p, float3 v) { return mul(v, p.ObjectToWorld); }
float3 UeWorldTo(float3x3 axes, float3 v)
{
    float3 a = axes[0];
    float3 b = axes[1];
    float3 c = axes[2];
    float volume = dot(a, cross(b, c));
    volume = abs(volume) > 1e-20 ? volume : 1e-20;
    return float3(dot(v, cross(b, c)), dot(v, cross(c, a)), dot(v, cross(a, b))) / volume;
}
float3 UeWorldToLocal(UeParameters p, float3 v) { return UeWorldTo(p.LocalToWorld, v); }
float3 UeWorldToObject(UeParameters p, float3 v) { return UeWorldTo(p.ObjectToWorld, v); }
float3 UeTangentToWorld(UeParameters p, float3 v) { return v.x * p.Tangent + v.y * p.Bitangent + v.z * p.VertexNormal; }
float3 UeWorldToTangent(UeParameters p, float3 v) { return float3(dot(v, p.Tangent), dot(v, p.Bitangent), dot(v, p.VertexNormal)); }
float3 UeViewToWorld(float3 v) { return v.x * View.ViewRight + v.y * View.ViewUp + v.z * View.ViewForward; }
float3 UeWorldToView(float3 v) { return float3(dot(v, View.ViewRight), dot(v, View.ViewUp), dot(v, View.ViewForward)); }

float4 UeNormalSample(float4 v)
{
    float2 xy = v.xy * 2.0 - 1.0;
    return float4(xy, sqrt(saturate(1.0 - dot(xy, xy))), 1.0);
}
// 縦横比 2:1 の、周り全部の絵を向きで読むための場所。
// 奥行きのある画像。断面を grid のとおりに並べた 1 枚から、前後の 2 枚を読んで間を取る。
float4 UeVolume(Texture2D<float4> image, float3 at, float2 grid, float depth)
{
    uint width, height;
    image.GetDimensions(width, height);
    at = frac(at);
    float2 margin = 0.5 * grid / float2(width, height);
    float2 uv = clamp(at.xy, margin, 1.0 - margin);
    float z = at.z * depth - 0.5;
    float2 slices = frac(float2(floor(z), floor(z) + 1.0) / depth + 0.001 / depth) * depth;
    slices = floor(slices);
    float4 a = image.SampleLevel(LinearSampler, (float2(fmod(slices.x, grid.x), floor(slices.x / grid.x)) + uv) / grid, 0.0);
    float4 b = image.SampleLevel(LinearSampler, (float2(fmod(slices.y, grid.x), floor(slices.y / grid.x)) + uv) / grid, 0.0);
    return lerp(a, b, frac(z));
}
float2 UeCubeUv(float3 v)
{
    v = UeSafe(v, float3(1.0, 0.0, 0.0));
    return float2(atan2(v.y, v.x) / (2.0 * PI) + 0.5, acos(clamp(v.z, -1.0, 1.0)) / PI);
}
float3 UeBumpUv(UeParameters p, float2 uv, float height, float ratio, float plane) { return float3(uv + UeWorldToTangent(p, p.CameraVector).xy * (ratio * height - plane * ratio), 0.0); }
float UeFresnel(float3 normal, float3 view, float exponent, float base) { return pow(max(abs(1.0 - max(dot(normal, view), 0.0)), 1e-4), exponent) * (1.0 - base) + base; }
float2 UeRotate(float2 uv, float2 center, float angle)
{
    float s, c;
    sincos(angle, s, c);
    uv -= center;
    return float2(c * uv.x - s * uv.y, s * uv.x + c * uv.y) + center;
}
// 軸の周りに回した後の位置と、元の位置との差。
float3 UeRotateAboutAxis(float3 axis, float angle, float3 pivot, float3 position)
{
    float s, c;
    sincos(angle, s, c);
    float3 along = pivot + axis * dot(axis, position - pivot);
    float3 u = position - along;
    float3 v = cross(axis, u);
    return along + u * c + v * s - position;
}
float3 UeRgbToHsv(float3 c)
{
    float high = max(c.r, max(c.g, c.b));
    float range = high - min(c.r, min(c.g, c.b));
    float hue = 0.0;
    if (range > 1e-6)
    {
        hue = high == c.r ? (c.g - c.b) / range : high == c.g ? 2.0 + (c.b - c.r) / range : 4.0 + (c.r - c.g) / range;
    }
    return float3(frac(hue / 6.0), high > 1e-6 ? range / high : 0.0, high);
}
float3 UeHsvToRgb(float3 c)
{
    float3 ramp = saturate(abs(frac(c.x + float3(0.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0) - 1.0);
    return c.z * lerp(1.0, ramp, c.y);
}
// 黒体の色。色度は Krystek の近似式。
float3 UeBlackBody(float t)
{
    float u = (0.860117757 + 1.54118254e-4 * t + 1.28641212e-7 * t * t) / (1.0 + 8.42420235e-4 * t + 7.08145163e-7 * t * t);
    float v = (0.317398726 + 4.22806245e-5 * t + 4.20481691e-8 * t * t) / (1.0 - 2.89741816e-5 * t + 1.61456053e-7 * t * t);
    float2 xy = float2(3.0 * u, 2.0 * v) / (2.0 * u - 8.0 * v + 4.0);
    float3 xyz = float3(xy.x, xy.y, 1.0 - xy.x - xy.y) / xy.y;
    float3 rgb = float3(dot(xyz, float3(3.2404542, -1.5371385, -0.4985314)), dot(xyz, float3(-0.9692660, 1.8760108, 0.0415560)), dot(xyz, float3(0.0556434, -0.2040259, 1.0572252)));
    return max(rgb, 0.0) * pow(max(0.0004 * t, 0.0), 4.0);
}
float DielectricIorToF0(float ior) { float r = (ior - 1.0) / (ior + 1.0); return r * r; }
float2 RayIntersectSphere(float3 origin, float3 direction, float4 sphere)
{
    float3 o = origin - sphere.xyz;
    float a = dot(direction, direction);
    float b = 2.0 * dot(direction, o);
    float d = b * b - 4.0 * a * (dot(o, o) - sphere.w * sphere.w);
    return d >= 0.0 ? (float2(-1.0, 1.0) * sqrt(d) - b) / (2.0 * a) : -1.0;
}

uint3 UeHash3(int3 cell)
{
    uint3 v = uint3(cell) * 1664525u + 1013904223u;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    v ^= v >> 16u;
    v.x += v.y * v.z;
    v.y += v.z * v.x;
    v.z += v.x * v.y;
    return v;
}
float3 UeRandom3(int3 cell) { return float3(UeHash3(cell) >> 8u) / 16777216.0; }
float UeGradientNoise(float3 v)
{
    int3 cell = int3(floor(v));
    float3 f = v - floor(v);
    float3 s = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float sum = 0.0;
    for (int i = 0; i < 8; i++)
    {
        int3 corner = int3(i & 1, i >> 1 & 1, i >> 2);
        float3 gradient = UeRandom3(cell + corner) * 2.0 - 1.0;
        float3 weight = select(corner == 1, s, 1.0 - s);
        sum += dot(gradient, f - float3(corner)) * weight.x * weight.y * weight.z;
    }
    return sum * 1.2;
}
float UeValueNoise(float3 v)
{
    int3 cell = int3(floor(v));
    float3 f = v - floor(v);
    float3 s = f * f * (3.0 - 2.0 * f);
    float sum = 0.0;
    for (int i = 0; i < 8; i++)
    {
        int3 corner = int3(i & 1, i >> 1 & 1, i >> 2);
        float3 weight = select(corner == 1, s, 1.0 - s);
        sum += UeRandom3(cell + corner).x * weight.x * weight.y * weight.z;
    }
    return sum * 2.0 - 1.0;
}
// 近い粒までのずれ（xyz）と距離（w）。
float4 UeVoronoi(float3 v)
{
    int3 cell = int3(floor(v));
    float3 f = v - floor(v);
    float4 best = float4(0.0, 0.0, 0.0, 100.0);
    for (int z = -1; z <= 1; z++)
    {
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                int3 side = int3(x, y, z);
                float3 offset = float3(side) + UeRandom3(cell + side) - f;
                float size = length(offset);
                best = size < best.w ? float4(offset, size) : best;
            }
        }
    }
    return best;
}
float UeNoise(float3 position, float scale, int kind, bool turbulence, int levels, float low, float high, float levelScale)
{
    position *= scale;
    float sum = 0.0;
    float weight = 1.0;
    float total = 0.0;
    for (int i = 0; i < clamp(levels, 1, 10); i++)
    {
        float value = kind == 0 ? UeGradientNoise(position) : kind == 1 ? UeValueNoise(position) : UeVoronoi(position).w * 2.0 - 1.0;
        sum += (turbulence ? abs(value) : value) * weight;
        total += weight;
        position *= levelScale;
        weight /= levelScale;
    }
    sum /= total;
    return lerp(low, high, turbulence ? sum : sum * 0.5 + 0.5);
}

// メラニンと赤みから、髪の色を求める。染めた色は最後に掛ける。
float3 UeHairColor(float melanin, float redness, float3 dye)
{
    melanin = -log(max(1.0 - melanin, 0.0001));
    float dark = melanin * (1.0 - redness);
    float red = melanin * redness;
    float3 absorption = dark * float3(0.506, 0.841, 1.653) + red * float3(0.343, 0.733, 1.924);
    return exp(-sqrt(max(absorption, 0.0)) * 1.2) * dye;
}
float UeExposure()
{
#if defined(PROGRAM_VERTEX) || defined(PROGRAM_CARD) || defined(PROGRAM_SHADOW)
    return 1.0;
#else
    return max(SceneExposure(), 1e-12);
#endif
}
// 空の光を、向きを決めて読む。エンジンの空の表はなめらかなので、つやのある映り込み（粗さが小さい）もぼけて見える。
float3 UeSkyLight(float3 direction)
{
#if defined(PROGRAM_VERTEX) || defined(PROGRAM_CARD) || defined(PROGRAM_SHADOW) || defined(PROGRAM_CANVAS)
    return 0.0;
#else
    float size = length(direction);
    if (SkyLightParams.x <= 0.5 || size < 1e-6)
    {
        return 0.0;
    }
    // UE の向きは X が前、Y が右、Z が上。
    float3 to = direction / size;
    return max(EvaluateSkyIrradiance(float3(to.x, to.z, -to.y)), 0.0) / 3.14159265;
#endif
}
float3 UeSceneColor(UeParameters p, float2 uv)
{
#if defined(PROGRAM_READS_SCENE) && PROGRAM_BLEND >= 2 && !defined(PROGRAM_VERTEX) && !defined(PROGRAM_CARD) && !defined(PROGRAM_SHADOW)
    int2 pixel = clamp(int2(uv * ViewportSize.xy), int2(0, 0), int2(ViewportSize.xy) - 1);
    return DecodeSceneColor(BlendSceneCopy[pixel].rgb) / UeExposure();
#else
    return 0.0;
#endif
}
float UeSceneDepth(UeParameters p) { return p.Input.SceneDepth * 100.0; }
// 画面のほかの所の奥行き[cm]。何も無い所は、とても遠い。
float UeSceneDepthAt(UeParameters p, float2 uv)
{
#if PROGRAM_BLEND >= 2 && !defined(PROGRAM_VERTEX) && !defined(PROGRAM_SHADOW) && !defined(PROGRAM_CANVAS)
    int2 pixel = clamp(int2(uv * ViewportSize.xy), int2(0, 0), int2(ViewportSize.xy) - 1);
    float away = BlendDistance[pixel];
    float2 at = (float2(pixel) + 0.5) * ViewportSize.zw;
    float4 middle = mul(float4(at.x * 2.0 - 1.0, 1.0 - at.y * 2.0, 0.5, 1.0), InverseViewProjection);
    float3 through = middle.xyz / middle.w;
    float3 there = ScenePosition(through, -SurfaceViewDirection(through), away > 0.0 ? away : 1e5);
    return dot(there - CameraPositionWS.xyz, p.Input.CameraForward) * 100.0;
#else
    return UeSceneDepth(p);
#endif
}

// 材質の出力。面の向きは、材質が決めた接線の向き（Normal）のまま運ぶ。
struct UeSurface
{
    float3 BaseColor;
    float Metallic;
    float Specular;
    float Roughness;
    float Anisotropy;
    float3 EmissiveColor;
    float Opacity;
    float OpacityMask;
    float3 Normal;
    float3 Tangent;
    float3 WorldPositionOffset;
    float3 SubsurfaceColor;
    float ClearCoat;
    float ClearCoatRoughness;
    float AmbientOcclusion;
    float3 Refraction;
    float PixelDepthOffset;
    float2 CustomizedUV0;
    float2 CustomizedUV1;
    float2 CustomizedUV2;
    float2 CustomizedUV3;
};
UeSurface UeDefaults(UeParameters p)
{
    UeSurface s;
    s.BaseColor = 0.0;
    s.Metallic = 0.0;
    s.Specular = 0.5;
    s.Roughness = 0.5;
    s.Anisotropy = 0.0;
    s.EmissiveColor = 0.0;
    s.Opacity = 1.0;
    s.OpacityMask = 1.0;
    s.Normal = float3(0.0, 0.0, 1.0);
    s.Tangent = float3(1.0, 0.0, 0.0);
    s.WorldPositionOffset = 0.0;
    s.SubsurfaceColor = 1.0;
    s.ClearCoat = 1.0;
    s.ClearCoatRoughness = 0.1;
    s.AmbientOcclusion = 1.0;
    s.Refraction = 1.0;
    s.PixelDepthOffset = 0.0;
    s.CustomizedUV0 = p.Input.Uv0;
    s.CustomizedUV1 = p.Input.Uv1;
    s.CustomizedUV2 = p.Input.Uv2;
    s.CustomizedUV3 = p.Input.Uv3;
    return s;
}
UeSurface UeBlend(UeSurface a, UeSurface b, float t)
{
    UeSurface s;
    s.BaseColor = lerp(a.BaseColor, b.BaseColor, t);
    s.Metallic = lerp(a.Metallic, b.Metallic, t);
    s.Specular = lerp(a.Specular, b.Specular, t);
    s.Roughness = lerp(a.Roughness, b.Roughness, t);
    s.Anisotropy = lerp(a.Anisotropy, b.Anisotropy, t);
    s.EmissiveColor = lerp(a.EmissiveColor, b.EmissiveColor, t);
    s.Opacity = lerp(a.Opacity, b.Opacity, t);
    s.OpacityMask = lerp(a.OpacityMask, b.OpacityMask, t);
    s.Normal = lerp(a.Normal, b.Normal, t);
    s.Tangent = lerp(a.Tangent, b.Tangent, t);
    s.WorldPositionOffset = lerp(a.WorldPositionOffset, b.WorldPositionOffset, t);
    s.SubsurfaceColor = lerp(a.SubsurfaceColor, b.SubsurfaceColor, t);
    s.ClearCoat = lerp(a.ClearCoat, b.ClearCoat, t);
    s.ClearCoatRoughness = lerp(a.ClearCoatRoughness, b.ClearCoatRoughness, t);
    s.AmbientOcclusion = lerp(a.AmbientOcclusion, b.AmbientOcclusion, t);
    s.Refraction = lerp(a.Refraction, b.Refraction, t);
    s.PixelDepthOffset = lerp(a.PixelDepthOffset, b.PixelDepthOffset, t);
    s.CustomizedUV0 = lerp(a.CustomizedUV0, b.CustomizedUV0, t);
    s.CustomizedUV1 = lerp(a.CustomizedUV1, b.CustomizedUV1, t);
    s.CustomizedUV2 = lerp(a.CustomizedUV2, b.CustomizedUV2, t);
    s.CustomizedUV3 = lerp(a.CustomizedUV3, b.CustomizedUV3, t);
    return s;
}

// 層の材質（Substrate）は、光る量と色が近い 1 層の材質に直す。
UeSurface UeSlab(UeParameters p, float3 diffuse, float3 f0, float3 f90, float roughness, float3 normal, float3 emissive, float3 mfp, float secondRoughness, float secondWeight, float fuzz, float3 fuzzColor)
{
    UeSurface s = UeDefaults(p);
    float high = max(f0.r, max(f0.g, f0.b));
    s.Metallic = saturate((high - 0.08) / 0.12);
    s.BaseColor = lerp(diffuse, f0, s.Metallic);
    s.Specular = saturate(high / 0.08);
    s.Roughness = lerp(roughness, secondRoughness, saturate(secondWeight) * 0.5);
    s.Normal = normal;
    float edge = pow(1.0 - saturate(dot(p.WorldNormal, p.CameraVector)), 3.0);
    s.BaseColor = lerp(s.BaseColor, saturate(fuzzColor), saturate(fuzz) * edge);
    s.EmissiveColor = emissive;
    s.SubsurfaceColor = any(mfp > 0.0) ? saturate(mfp / max(max(mfp.r, max(mfp.g, mfp.b)), 1e-6)) * diffuse : 0.0;
    s.ClearCoat = 0.0;
    return s;
}
UeSurface UeSlabVertical(UeSurface top, UeSurface base)
{
    // 上の層が薄い所は、下の層が見える。つやのある上の層は、透明な塗りとして残す。
    float coat = saturate((1.0 - top.Opacity) * (1.0 - top.Metallic));
    UeSurface s = UeBlend(base, top, saturate(top.Opacity));
    s.ClearCoat = max(coat, s.ClearCoat);
    s.ClearCoatRoughness = coat > 0.0 ? top.Roughness : s.ClearCoatRoughness;
    s.EmissiveColor = base.EmissiveColor * (1.0 - top.Opacity) + top.EmissiveColor;
    s.Opacity = 1.0 - (1.0 - top.Opacity) * (1.0 - base.Opacity);
    return s;
}
UeSurface UeSlabAdd(UeSurface a, UeSurface b)
{
    UeSurface s = UeBlend(a, b, 0.5);
    s.BaseColor = saturate(a.BaseColor + b.BaseColor);
    s.EmissiveColor = a.EmissiveColor + b.EmissiveColor;
    s.Opacity = saturate(a.Opacity + b.Opacity);
    return s;
}
