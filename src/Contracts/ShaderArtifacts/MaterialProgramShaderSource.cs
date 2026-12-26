namespace CSharpGameEngine.ShaderArtifacts;
/// <summary>
/// 材質の計算（<see cref="MaterialProgramDocument"/>）の前と後ろに置く HLSL。前は受け渡しの型、後ろは各パスの入口。
/// 光、影、霧、露出、対数の符号化は、基本のシェーダーの関数をそのまま使う。
/// 影の入口（<c>PROGRAM_SHADOW</c>）は b0 の中身が違うので、カメラの値を <c>ProgramRows</c> の共通の行から読む。
/// </summary>
internal static class MaterialProgramShaderSource {
    internal const string Inputs="""

StructuredBuffer<float4> ProgramRows : register(t30);
struct VertexExtraData
{
    float4 Color;
    float2 Uv1;
    float2 Uv2;
    float2 Uv3;
    uint VertexCount;       // 最初の 1 件だけに入っている。まとめて描く形では、頂点の番号が人数分くり返す
    float Padding;
};
StructuredBuffer<VertexExtraData> VertexExtras : register(t31);
static const uint DrawFlagVertexExtras = 2u;
static uint ProgramRowBase;
struct MaterialInputs
{
    float3 Position;        // 描画の座標[m]
    float3 WorldPosition;   // ゲームの世界の座標[m]
    float3 LocalPosition;   // 形の中の座標[m]
    float3 VertexNormal;    // 面の向き（世界）。裏から見ていれば裏返してある
    float3 Tangent;
    float3 Bitangent;
    float3 Normal;          // MaterialNormal の結果。頂点を動かす計算と MaterialNormal の中では VertexNormal と同じ
    float3 View;            // 見る人への向き
    float3 CameraPosition;  // 世界の座標[m]
    float3 CameraForward;
    float4 Color;
    float2 Uv0;
    float2 Uv1;
    float2 Uv2;
    float2 Uv3;
    float4x4 World;         // 形の座標を描画の座標へ直す行列（行ベクトル）
    float3 Origin;          // 描画の原点の、世界の座標
    float Time;             // 始まってからの秒
    float DeltaTime;
    bool FrontFace;
    float2 Pixel;
    float2 ScreenUv;
    float Depth;            // カメラの前方向への距離[m]
    float SceneDepth;       // 奥の絵の、同じ向きの距離[m]。重ねる材質だけで使える
};
struct MaterialOutputs
{
    float3 BaseColor;
    float Metallic;
    float Specular;
    float Roughness;
    float3 Emissive;
    float Opacity;
    float OpacityMask;
    float Occlusion;
    float3 Subsurface;
    float ClearCoat;
    float ClearCoatRoughness;
    float Refraction;       // 奥の絵をずらす強さ[m]
};

""";
    internal const string Entries="""

struct ProgramVertex
{
    VertexOutput Base;
    float3 LocalPosition : TEXCOORD5;
    float4 Color : TEXCOORD6;
    float4 Uv12 : TEXCOORD7;
    float2 Uv3 : TEXCOORD8;
};
float3x3 ProgramNormalMatrix(float4x4 world)
{
    float3x3 linearPart = (float3x3)world;
    float3 size = max(abs(linearPart[0]), max(abs(linearPart[1]), abs(linearPart[2])));
    linearPart = linearPart / max(size.x, max(size.y, max(size.z, 1e-30)));
    float3x3 cofactor = float3x3(cross(linearPart[1], linearPart[2]), cross(linearPart[2], linearPart[0]), cross(linearPart[0], linearPart[1]));
    return cofactor * (dot(linearPart[0], cofactor[0]) < 0.0 ? -1.0 : 1.0);
}
float4x4 ProgramIdentity()
{
    return float4x4(1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0);
}
void ProgramBegin(uint instance)
{
    ProgramRowBase = SurfaceExtras[Instances[instance].Material].ProgramRows;
}
MaterialInputs ProgramInputs(ProgramVertex vertex, bool frontFace)
{
    MaterialInputs m;
    float3 normal = normalize(vertex.Base.Normal + float3(0.0, 1e-20, 0.0));
    m.World = Instances[vertex.Base.Instance].World;
    m.Origin = ProgramRows[1].xyz;
    m.LocalPosition = vertex.LocalPosition;
    m.Position = vertex.Base.WorldPosition;
#ifndef PROGRAM_CARD
    float3 tangentAxis = vertex.Base.Tangent.xyz;
#else
    // カードは形の座標で描くので、材質には世界に置いた姿を渡す。
    m.Position = mul(float4(vertex.LocalPosition, 1.0), m.World).xyz;
    normal = normalize(mul(normal, ProgramNormalMatrix(m.World)));
    float3 tangentAxis = mul(vertex.Base.Tangent.xyz, (float3x3)m.World);
#endif
    m.VertexNormal = frontFace ? normal : -normal;
    m.Tangent = tangentAxis - normal * dot(normal, tangentAxis);
    float tangentLength = length(m.Tangent);
    m.Tangent = tangentLength > 1e-6 ? m.Tangent / tangentLength : normalize(cross(abs(normal.y) < 0.99 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0), normal));
    m.Bitangent = cross(normal, m.Tangent) * (vertex.Base.Tangent.w < 0.0 ? -1.0 : 1.0);
    m.Normal = m.VertexNormal;
    m.WorldPosition = m.Position + m.Origin;
#if defined(PROGRAM_SHADOW) || defined(PROGRAM_CARD)
    float3 camera = ProgramRows[2].xyz;
    m.CameraForward = ProgramRows[3].xyz;
    m.View = normalize(camera - m.Position + float3(0.0, 1e-20, 0.0));
#else
    float3 camera = CameraPositionWS.xyz;
    bool parallelView = all(float3(InverseViewProjection[0].w, InverseViewProjection[1].w, InverseViewProjection[2].w) == 0.0);
    m.CameraForward = parallelView ? normalize(InverseViewProjection[2].xyz) : normalize(float3(ViewProjection[0].w, ViewProjection[1].w, ViewProjection[2].w));
    m.View = SurfaceViewDirection(m.Position);
#endif
    m.CameraPosition = camera + m.Origin;
    m.Color = vertex.Color;
    m.Uv0 = vertex.Base.Uv;
    m.Uv1 = vertex.Uv12.xy;
    m.Uv2 = vertex.Uv12.zw;
    m.Uv3 = vertex.Uv3;
    m.Time = ProgramRows[0].x;
    m.DeltaTime = ProgramRows[0].y;
    m.FrontFace = frontFace;
    m.Pixel = vertex.Base.Position.xy;
#if defined(PROGRAM_SHADOW) || defined(PROGRAM_CARD)
    m.ScreenUv = m.Pixel * ProgramRows[0].zw;
#else
    m.ScreenUv = m.Pixel * ViewportSize.zw;
#endif
    m.Depth = dot(m.Position - camera, m.CameraForward);
    m.SceneDepth = m.Depth;
    return m;
}
MaterialOutputs ProgramEvaluate(inout MaterialInputs m)
{
    MaterialOutputs o;
    o.BaseColor = 0.0;
    o.Metallic = 0.0;
    o.Specular = 0.5;
    o.Roughness = 0.5;
    o.Emissive = 0.0;
    o.Opacity = 1.0;
    o.OpacityMask = 1.0;
    o.Occlusion = 1.0;
    o.Subsurface = 1.0;
    o.ClearCoat = 0.0;
    o.ClearCoatRoughness = 0.1;
    o.Refraction = 0.0;
#ifdef PROGRAM_NORMAL
    float3 normal = MaterialNormal(m);
    float size = length(normal);
    m.Normal = size > 1e-6 ? normal / size : m.VertexNormal;
#endif
    MaterialSurface(m, o);
    o.BaseColor = saturate(o.BaseColor);
    o.Metallic = saturate(o.Metallic);
    o.Roughness = max(saturate(o.Roughness), 0.045);
#if !defined(PROGRAM_CANVAS) || !defined(PROGRAM_SIGNED_CANVAS)
    o.Emissive = max(o.Emissive, 0.0);
#endif
    o.Emissive = all(isfinite(o.Emissive)) ? min(o.Emissive, 1e8) : 0.0;
    o.Opacity = saturate(o.Opacity);
    return o;
}
SurfaceData ProgramSurfaceData(MaterialInputs m, MaterialOutputs o, float emissiveScale)
{
    SurfaceData surface;
    surface.Position = m.Position;
    surface.BaseColor = o.BaseColor;
    surface.Metallic = o.Metallic;
    surface.Roughness = o.Roughness;
    surface.Normal = m.Normal;
    surface.VertexNormal = m.VertexNormal;
    surface.Emissive = o.Emissive * emissiveScale;
    surface.DielectricF0 = 0.08 * saturate(o.Specular);
    surface.Occlusion = saturate(o.Occlusion);
    return surface;
}
float3 ProgramLight(SurfaceData surface, MaterialOutputs o, SurfaceExtraData extra, float4 pixelPosition, out float3 fogOnly)
{
#if PROGRAM_LIGHTING == 1
    float exposure = SceneExposure();
    fogOnly = ApplySceneFog(float3(0.0, 0.0, 0.0), surface.Position) * exposure;
    return ApplySceneFog(surface.Emissive, surface.Position) * exposure;
#else
    extra.SubsurfaceWrap = 0.0;
#if PROGRAM_LIGHTING == 2
    extra.SubsurfaceWrap = 0.5;
    extra.SubsurfaceColor = saturate(o.Subsurface);
#endif
    extra.ClearCoat = saturate(o.ClearCoat);
    extra.ClearCoatRoughness = saturate(o.ClearCoatRoughness);
    return LightSpecialSurface(surface, extra, pixelPosition, fogOnly);
#endif
}
ProgramVertex ProgramTransform(VertexInput input, uint vertexId, float4x4 world)
{
    ProgramVertex vertex;
    float3 position = mul(float4(input.Position, 1.0), world).xyz;
    vertex.Base.Position = 0.0;
    vertex.Base.WorldPosition = position;
    vertex.Base.DepthPosition = 0.0;
    vertex.Base.ClipDistance = 1.0;
    vertex.Base.Normal = mul(input.Normal, ProgramNormalMatrix(world));
    vertex.Base.Tangent = float4(mul(input.Tangent.xyz, (float3x3)world), input.Tangent.w * (determinant((float3x3)world) < 0.0 ? -1.0 : 1.0));
    vertex.Base.Uv = input.Uv;
    vertex.Base.Instance = DrawInstance;
    vertex.LocalPosition = input.Position;
    vertex.Color = 1.0;
    vertex.Uv12 = input.Uv.xyxy;
    vertex.Uv3 = input.Uv;
    if ((DrawFlags & DrawFlagVertexExtras) != 0u)
    {
        VertexExtraData extra = VertexExtras[vertexId % max(VertexExtras[0].VertexCount, 1u)];
        vertex.Color = extra.Color;
        vertex.Uv12 = float4(extra.Uv1, extra.Uv2);
        vertex.Uv3 = extra.Uv3;
    }
    return vertex;
}

#ifdef PROGRAM_CANVAS
struct CanvasVertex
{
    float4 Position : SV_Position;
    float2 Uv : TEXCOORD0;
};
#ifdef PROGRAM_VERTEX
CanvasVertex ProgramCanvasVSMain(uint vertexId : SV_VertexID)
{
    // 四角形 1 つ。DrawInstance は材質の行の始まりで、置き方はその手前の行にある。
    float2 corner = float2(vertexId == 1u || vertexId >= 4u ? 1.0 : 0.0, vertexId == 2u || vertexId == 3u || vertexId == 5u ? 1.0 : 0.0);
    float4 axes = ProgramRows[DrawInstance - 2u];
    float4 uv = ProgramRows[DrawInstance - 1u];
    float2 place = ProgramRows[DrawInstance - 3u].xy + axes.xy * corner.x + axes.zw * corner.y;
    CanvasVertex vertex;
    vertex.Position = float4(place.x * 2.0 - 1.0, 1.0 - place.y * 2.0, 0.5, 1.0);
    vertex.Uv = uv.xy + uv.zw * corner;
    return vertex;
}
#else
float4 ProgramCanvasPSMain(CanvasVertex input) : SV_Target
{
    ProgramRowBase = DrawInstance;
    MaterialInputs m;
    m.Position = 0.0;
    m.WorldPosition = 0.0;
    m.LocalPosition = 0.0;
    m.VertexNormal = float3(0.0, 1.0, 0.0);
    m.Tangent = float3(1.0, 0.0, 0.0);
    m.Bitangent = float3(0.0, 0.0, 1.0);
    m.Normal = m.VertexNormal;
    m.View = m.VertexNormal;
    m.CameraPosition = m.VertexNormal;
    m.CameraForward = -m.VertexNormal;
    m.Color = 1.0;
    m.Uv0 = input.Uv;
    m.Uv1 = input.Uv;
    m.Uv2 = input.Uv;
    m.Uv3 = input.Uv;
    m.World = ProgramIdentity();
    m.Origin = 0.0;
    m.Time = ProgramRows[0].x;
    m.DeltaTime = ProgramRows[0].y;
    m.FrontFace = true;
    m.Pixel = input.Position.xy;
    m.ScreenUv = m.Pixel * ProgramRows[DrawInstance - 3u].zw;
    m.Depth = 1.0;
    m.SceneDepth = 1e7;
    MaterialOutputs o = ProgramEvaluate(m);
#if PROGRAM_BLEND == 1
    if (o.OpacityMask < 0.5)
    {
        discard;
    }
#endif
#if PROGRAM_BLEND <= 1
    return float4(o.Emissive, 1.0);
#else
    return float4(o.Emissive, o.Opacity);
#endif
}
#endif
#elif defined(PROGRAM_VERTEX)
#ifdef PROGRAM_OFFSET
float3 ProgramOffsetOf(ProgramVertex vertex)
{
    ProgramBegin(DrawInstance);
    float3 offset = MaterialOffset(ProgramInputs(vertex, true));
    return all(isfinite(offset)) ? offset : 0.0;
}
#endif
#ifndef PROGRAM_SHADOW
ProgramVertex ProgramVSMain(VertexInput input, uint vertexId : SV_VertexID)
{
    InstanceData instance = Instances[DrawInstance];
    bool meshSpace = (DrawFlags & DrawFlagMeshSpace) != 0u;
    float4x4 world = instance.World;
    if (meshSpace)
    {
        world = ProgramIdentity();
    }
    ProgramVertex vertex = ProgramTransform(input, vertexId, world);
#ifdef PROGRAM_OFFSET
    if (!meshSpace)
    {
        vertex.Base.WorldPosition += ProgramOffsetOf(vertex);
    }
#endif
    float4 clip = mul(float4(vertex.Base.WorldPosition, 1.0), ViewProjection);
    bool logarithmic = DepthEncoding0.x == 1.0;
    float rasterDepth = logarithmic ? DepthEncoding1.w * (instance.ConservativeRasterDepth.x * clip.w - instance.ConservativeRasterDepth.y) : clip.z;
#ifdef PROGRAM_OFFSET
    // 動いた頂点は、動く前の形から決めた深度の下限に収まらないので、いちばん手前にして画素ごとの深度に任せる。
    rasterDepth = logarithmic ? 0.0 : rasterDepth;
#endif
    vertex.Base.Position = float4(clip.xy, rasterDepth, clip.w);
    vertex.Base.DepthPosition = vertex.Base.WorldPosition - CameraPositionWS.xyz;
    vertex.Base.ClipDistance = float2(clip.z, clip.w - clip.z);
    return vertex;
}
#else
ProgramVertex ProgramShadowVSMain(VertexInput input, uint vertexId : SV_VertexID)
{
    ProgramVertex vertex = ProgramTransform(input, vertexId, Instances[DrawInstance].World);
#ifdef PROGRAM_OFFSET
    vertex.Base.WorldPosition += ProgramOffsetOf(vertex);
#endif
    vertex.Base.Position = mul(float4(vertex.Base.WorldPosition, 1.0), ShadowViewProjectionOnly);
    return vertex;
}
#endif
#elif defined(PROGRAM_SHADOW)
float ProgramShadowPSMain(ProgramVertex input) : SV_DepthGreaterEqual
{
#if PROGRAM_BLEND == 1
    ProgramBegin(input.Base.Instance);
    MaterialInputs m = ProgramInputs(input, true);
    MaterialOutputs o = ProgramEvaluate(m);
    if (o.OpacityMask < SurfaceExtras[Instances[input.Base.Instance].Material].MaskThreshold)
    {
        discard;
    }
#endif
    return EncodeShadowDepth(input.Base.Position.z);
}
#elif defined(PROGRAM_CARD)
LumenCardOutput ProgramCardPSMain(ProgramVertex input)
{
    ProgramBegin(input.Base.Instance);
    MaterialInputs m = ProgramInputs(input, true);
    MaterialOutputs o = ProgramEvaluate(m);
#if PROGRAM_BLEND == 1
    if (o.OpacityMask < SurfaceExtras[Instances[input.Base.Instance].Material].MaskThreshold)
    {
        discard;
    }
#endif
    LumenCardOutput output;
    output.Albedo = float4(o.BaseColor * (1.0 - o.Metallic), 1.0);
    output.Normal = float4(normalize(input.Base.Normal) * 0.5 + 0.5, 1.0);
    output.Emissive = float4(o.Emissive, 1.0);
    return output;
}
#elif PROGRAM_BLEND <= 1
MaterialOutputs ProgramOpaque(ProgramVertex input, out MaterialInputs m, out SurfaceExtraData extra)
{
    bool frontFace = SeesOuterSide(input.Base);
    ProgramBegin(input.Base.Instance);
    extra = SurfaceExtras[SurfaceMaterialIndex(input.Base)];
    m = ProgramInputs(input, frontFace);
    MaterialOutputs o = ProgramEvaluate(m);
    ClipSurface(input.Base, frontFace, extra);
#if PROGRAM_BLEND == 1
    if (o.OpacityMask < extra.MaskThreshold)
    {
        discard;
    }
#endif
    return o;
}
StagePixelOutput ProgramPSMain(ProgramVertex input)
{
    MaterialInputs m;
    SurfaceExtraData extra;
    MaterialOutputs o = ProgramOpaque(input, m, extra);
    if (LumenParams.x > 0.5)
    {
        float nearest = LumenDiffuseTexture.Load(int3(int2(input.Base.Position.xy), 0)).a;
        if (nearest > 0.0 && distance(input.Base.WorldPosition, CameraPositionWS.xyz) > nearest * 1.001 + 0.001)
        {
            discard;
        }
    }
    float3 fogOnly;
    float3 color = ProgramLight(ProgramSurfaceData(m, o, Instances[input.Base.Instance].EmissiveScale), o, extra, input.Base.Position, fogOnly);
    return CompleteStageSurface(input.Base, float4(color, 1.0));
}
SurfacePrepassOutput ProgramNormalPSMain(ProgramVertex input)
{
    MaterialInputs m;
    SurfaceExtraData extra;
    MaterialOutputs o = ProgramOpaque(input, m, extra);
    SurfacePrepassOutput output;
    output.NormalRoughness = float4(m.Normal, o.ClearCoat > 0.5 ? max(saturate(o.ClearCoatRoughness), 0.045) : o.Roughness);
    float3 depthPosition = DepthEncoding0.x == 2.0 ? input.Base.DepthPosition : input.Base.WorldPosition - CameraPositionWS.xyz;
    output.Distance = RadialSafeLength(depthPosition);
    output.Depth = DepthEncoding0.x == 0.0 ? EncodeOrthographicDepth(input.Base.Position.z) : EncodeRadialDepth(depthPosition);
    return output;
}
#else
void ProgramBlendPSMain(ProgramVertex input)
{
    bool frontFace = SeesOuterSide(input.Base);
    ProgramBegin(input.Base.Instance);
    SurfaceExtraData extra = SurfaceExtras[SurfaceMaterialIndex(input.Base)];
    uint2 pixel = uint2(input.Base.Position.xy);
    float sceneDistance = BlendDistance[pixel];
    float3 background = DecodeSceneColor(BlendTarget[pixel].rgb);
#if PROGRAM_BLEND == 3
    // 箱の奥の面だけを描き、箱の中にある表面へ貼る。箱の +U の側から下へ向けて写す。
    float3 position = ScenePosition(input.Base.WorldPosition, -SurfaceViewDirection(input.Base.WorldPosition), sceneDistance);
    float3 normal = normalize(cross(ddx(position), ddy(position)) + float3(0.0, 1e-12, 0.0));
    float4x4 world = Instances[input.Base.Instance].World;
    float3 row0 = world[0].xyz;
    float3 row1 = world[1].xyz;
    float3 row2 = world[2].xyz;
    float3 offset = position - world[3].xyz;
    float3 local = float3(dot(offset, cross(row1, row2)), dot(offset, cross(row2, row0)), dot(offset, cross(row0, row1))) / dot(row0, cross(row1, row2));
    normal = dot(normal, SurfaceViewDirection(position)) < 0.0 ? -normal : normal;
    ProgramVertex projected = input;
    projected.Base.WorldPosition = position;
    projected.Base.Normal = normal;
    projected.Base.Tangent = float4(normalize(row0), -1.0);
    projected.Base.Uv = float2(local.x + 0.5, 0.5 - local.z);
    projected.LocalPosition = local;
    MaterialInputs m = ProgramInputs(projected, true);
    MaterialOutputs o = ProgramEvaluate(m);
    if (frontFace || sceneDistance <= 0.0 || any(abs(local) > 0.5))
    {
        discard;
    }
#else
    MaterialInputs m = ProgramInputs(input, frontFace);
    if (sceneDistance > 0.0)
    {
        m.SceneDepth = sceneDistance * dot(-m.View, m.CameraForward);
    }
    else
    {
        m.SceneDepth = 1e7;
    }
    MaterialOutputs o = ProgramEvaluate(m);
    ClipSurface(input.Base, frontFace, extra);
    if (sceneDistance > 0.0 && distance(input.Base.WorldPosition, CameraPositionWS.xyz) > sceneDistance)
    {
        discard;
    }
#endif
    // 波や凹凸では、補間した法線が見る人の反対を向くことがある。見える側まで起こす。
    m.Normal = normalize(m.Normal + m.View * max(0.02 - dot(m.Normal, m.View), 0.0));
#ifdef PROGRAM_READS_SCENE
    if (o.Refraction != 0.0)
    {
        float4 bentClip = mul(float4(m.Position - m.Normal * o.Refraction, 1.0), ViewProjection);
        float4 hereClip = mul(float4(m.Position - m.VertexNormal * o.Refraction, 1.0), ViewProjection);
        float2 shift = (bentClip.xy / bentClip.w - hereClip.xy / hereClip.w) * float2(0.5, -0.5) * ViewportSize.xy;
        int2 target = clamp(int2(input.Base.Position.xy + shift), int2(0, 0), int2(ViewportSize.xy) - 1);
        float targetDistance = BlendDistance[target];
        if (targetDistance <= 0.0 || targetDistance > distance(input.Base.WorldPosition, CameraPositionWS.xyz))
        {
            background = DecodeSceneColor(BlendSceneCopy[target].rgb);
        }
    }
#endif
    float3 fogOnly;
    float3 lit = ProgramLight(ProgramSurfaceData(m, o, Instances[input.Base.Instance].EmissiveScale), o, extra, input.Base.Position, fogOnly);
#if PROGRAM_BLEND == 4
    float3 blended = background + max(lit - fogOnly, 0.0) * o.Opacity;
#elif PROGRAM_BLEND == 5
    float3 blended = background * saturate(o.Emissive);
#elif PROGRAM_BLEND == 6
    float3 blended = background * (1.0 - o.Opacity) + (lit - fogOnly) + fogOnly * o.Opacity;
#else
    float3 blended = lerp(background, lit, o.Opacity);
#endif
    BlendTarget[pixel] = float4(EncodeSceneColor(float4(max(blended, 0.0), 1.0)).rgb, 1.0);
}
#endif

""";
}
