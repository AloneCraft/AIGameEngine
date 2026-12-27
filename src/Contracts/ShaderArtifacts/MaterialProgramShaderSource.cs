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
    uint VertexCount;       // 最初の 1 件だけに入っている。まとめて描く形では、頂点の番号が人数分くり返す。1 個ごとの値では、色などが渡されていれば 1
    float Random;           // 0～1。1 個ごとの値
    float4 Values;          // 1 個ごとの値
};
StructuredBuffer<VertexExtraData> VertexExtras : register(t31);
static const uint DrawFlagVertexExtras = 2u;
static const uint DrawFlagVertexPieces = 4u;    // 頂点の追加の値に、1 個ごとの値も入っている（1 個ずつ頂点を作る粒など）
static const uint DrawFlagInstancePieces = 8u;  // 頂点の分の後ろに、まとめて描く 1 個ごとの、値、置き方、残りの値が 1 件ずつ並んでいる
static const uint DrawFlagMorePieceValues = 16u; // 頂点の分の後ろに、頂点ごとの残りの値（2～4 組目）が並んでいる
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
    bool HasPiece;          // 1 個ごとの値が渡されているか。無ければ、下の 3 つは白、0、0.5
    bool PieceInVertices;   // その値が、まとめて描く 1 個ごとではなく、頂点ごとの物か
    float4 PieceColor;
    float4 PieceValues;
    int PieceValueSets;     // 渡されている値の組の数。無ければ 0、PieceValues だけなら 1、PieceMore もあれば 4
#if PROGRAM_PIECE_MORE > 0
    float4 PieceMore[PROGRAM_PIECE_MORE];   // 2 組目からの値
#endif
    float PieceRandom;
    float2 Uv0;
    float2 Uv1;
    float2 Uv2;
    float2 Uv3;
    float4x4 World;         // 形の座標を描画の座標へ直す行列（行ベクトル）。まとめて描く形では、1 個ごとに違う
    float4x4 ObjectWorld;   // 物体の座標を描画の座標へ直す行列。まとめて描く形では、群れ全体で同じ。それ以外では World と同じ
#if PROGRAM_INTERPOLANTS > 0
    float4 Interpolated[PROGRAM_INTERPOLANTS];  // MaterialInterpolate が頂点で決めた値。面の中では、なめらかにつないである
#endif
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
    float3 Extinction;      // 体積（Volume）だけ。1 m 進む間に光を失う量
};

""";
    /// <summary>重ねる材質が、手前の物に隠れる所を描かない文。奥行きを比べない材質では、<see cref="Entries"/> から抜く。</summary>
    internal const string HiddenByScene="""
    if (sceneDistance > 0.0 && distance(input.Base.WorldPosition, CameraPositionWS.xyz) > sceneDistance)
    {
        discard;
    }

""";
    internal const string Entries="""

struct ProgramVertex
{
    VertexOutput Base;
    float3 LocalPosition : TEXCOORD5;
    float4 Color : TEXCOORD6;
    float4 Uv12 : TEXCOORD7;
    float4 Uv3 : TEXCOORD8;     // z は 1 個ごとの乱数、w は 0 なら値が無い、1 ならまとめて描く 1 個ごと、2 なら頂点ごと。残りの値もあれば 4 を足す
    float4 PieceColor : TEXCOORD9;
    float4 PieceValues : TEXCOORD10;
    nointerpolation uint Placement : TEXCOORD11;    // まとめて描く 1 個の置き方がある、VertexExtras の番号。無ければ 0
#if PROGRAM_INTERPOLANTS > 0
    float4 Interpolated[PROGRAM_INTERPOLANTS] : TEXCOORD12;
#endif
#if PROGRAM_PIECE_MORE > 0
    float4 PieceMore[PROGRAM_PIECE_MORE] : TEXCOORD16;
#endif
};
// まとめて描く 1 個の置き方。置き場の 1 件に、3 列ずつの 4 行を詰めてある。
float4x4 ProgramPlacement(uint index)
{
    VertexExtraData row = VertexExtras[index];
    return float4x4(row.Color.xyz, 0.0, row.Color.w, row.Uv1, 0.0, row.Uv2, row.Uv3.x, 0.0, row.Values.xyz, 1.0);
}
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
    m.ObjectWorld = Instances[vertex.Base.Instance].World;
    m.World = m.ObjectWorld;
    if (vertex.Placement != 0u)
    {
        m.World = mul(ProgramPlacement(vertex.Placement), m.ObjectWorld);
    }
#if PROGRAM_INTERPOLANTS > 0
    m.Interpolated = vertex.Interpolated;
#endif
    m.Origin = ProgramRows[1].xyz;
    m.LocalPosition = vertex.LocalPosition;
    m.Position = vertex.Base.WorldPosition;
#ifndef PROGRAM_CARD
    float3 tangentAxis = vertex.Base.Tangent.xyz;
#else
    // カードは形の座標で描くので、材質には世界に置いた姿を渡す。
    m.Position = mul(float4(vertex.LocalPosition, 1.0), m.World).xyz;
    normal = normalize(mul(normal, ProgramNormalMatrix(m.ObjectWorld)));
    float3 tangentAxis = mul(vertex.Base.Tangent.xyz, (float3x3)m.ObjectWorld);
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
    m.Uv3 = vertex.Uv3.xy;
    float pieceKind = vertex.Uv3.w > 3.5 ? vertex.Uv3.w - 4.0 : vertex.Uv3.w;
    m.HasPiece = pieceKind > 0.5;
    m.PieceInVertices = pieceKind > 1.5;
    m.PieceValueSets = m.HasPiece ? (vertex.Uv3.w > 3.5 ? 4 : 1) : 0;
#if PROGRAM_PIECE_MORE > 0
    m.PieceMore = vertex.PieceMore;
#endif
    m.PieceRandom = vertex.Uv3.z;
    m.PieceColor = vertex.PieceColor;
    m.PieceValues = vertex.PieceValues;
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
    o.Extinction = 0.0;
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
    surface.UnderCoat = 0.0;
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
    vertex.Uv3 = float4(input.Uv, 0.5, 0.0);
    vertex.PieceColor = 1.0;
    vertex.PieceValues = 0.0;
    vertex.Placement = 0u;
#if PROGRAM_INTERPOLANTS > 0
    vertex.Interpolated = (float4[PROGRAM_INTERPOLANTS])0;
#endif
#if PROGRAM_PIECE_MORE > 0
    vertex.PieceMore = (float4[PROGRAM_PIECE_MORE])0;
#endif
    if ((DrawFlags & DrawFlagVertexExtras) != 0u)
    {
        uint vertexCount = max(VertexExtras[0].VertexCount, 1u);
        VertexExtraData extra = VertexExtras[vertexId % vertexCount];
        vertex.Color = extra.Color;
        vertex.Uv12 = float4(extra.Uv1, extra.Uv2);
        vertex.Uv3.xy = extra.Uv3;
        if ((DrawFlags & (DrawFlagVertexPieces | DrawFlagInstancePieces)) != 0u)
        {
            float kind = 2.0;
            uint more = (DrawFlags & DrawFlagMorePieceValues) != 0u ? vertexCount + vertexId : 0u;
            if ((DrawFlags & DrawFlagInstancePieces) != 0u)
            {
                uint piece = vertexCount + vertexId / vertexCount * 3u;
                extra = VertexExtras[piece];
                kind = extra.VertexCount != 0u ? 1.0 : 0.0;
                more = piece + 2u;
                // 頂点は群れの座標で並んでいる。材質には、その 1 個から見た場所を渡す。
                vertex.Placement = piece + 1u;
                float4x4 placement = ProgramPlacement(vertex.Placement);
                float3 from = input.Position - placement[3].xyz;
                [unroll]
                for (uint axis = 0u; axis < 3u; axis++)
                {
                    vertex.LocalPosition[axis] = dot(from, placement[axis].xyz) / max(dot(placement[axis].xyz, placement[axis].xyz), 1e-30);
                }
            }
            if (kind > 0.5)
            {
                vertex.Uv3.zw = float2(extra.Random, kind);
                vertex.PieceColor = extra.Color;
                vertex.PieceValues = extra.Values;
                if (more != 0u)
                {
                    vertex.Uv3.w += 4.0;
#if PROGRAM_PIECE_MORE > 0
                    extra = VertexExtras[more];
                    float4 sets[3] = { extra.Color, float4(extra.Uv1, extra.Uv2), extra.Values };
                    [unroll]
                    for (int set = 0; set < PROGRAM_PIECE_MORE; set++)
                    {
                        vertex.PieceMore[set] = sets[set];
                    }
#endif
                }
            }
        }
    }
    return vertex;
}
#if PROGRAM_INTERPOLANTS > 0
// 頂点で決める値。動かす前の頂点で計算する。
void ProgramInterpolate(inout ProgramVertex vertex, ProgramVertex placed)
{
    MaterialInterpolate(ProgramInputs(placed, true), vertex.Interpolated);
}
#endif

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
    m.HasPiece = false;
    m.PieceInVertices = false;
    m.PieceColor = 1.0;
    m.PieceValues = 0.0;
    m.PieceValueSets = 0;
#if PROGRAM_PIECE_MORE > 0
    m.PieceMore = (float4[PROGRAM_PIECE_MORE])0;
#endif
    m.PieceRandom = 0.5;
    m.Uv0 = input.Uv;
    m.Uv1 = input.Uv;
    m.Uv2 = input.Uv;
    m.Uv3 = input.Uv;
    m.World = ProgramIdentity();
    m.ObjectWorld = m.World;
    m.Origin = 0.0;
    m.Time = ProgramRows[0].x;
    m.DeltaTime = ProgramRows[0].y;
    m.FrontFace = true;
    m.Pixel = input.Position.xy;
    m.ScreenUv = m.Pixel * ProgramRows[DrawInstance - 3u].zw;
    m.Depth = 1.0;
    m.SceneDepth = 1e7;
#if PROGRAM_INTERPOLANTS > 0
    // 四角形 1 つなので、頂点で決める値も画素ごとに求める。
    m.Interpolated = (float4[PROGRAM_INTERPOLANTS])0;
    MaterialInterpolate(m, m.Interpolated);
#endif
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
#elif PROGRAM_BLEND == 7
// 煙や霧のような体積。物体の形は描かず、形の外接箱の奥の面だけを描いて、視線が箱の中を通る間をたどる。
// VertexExtras の 1 件目の Color と Values が、箱の小さい側と大きい側の角（形の座標）。
struct VolumeVertex
{
    noperspective centroid float4 Position : SV_Position;
    float3 WorldPosition : TEXCOORD0;
    nointerpolation float3 Outward : TEXCOORD1;
};
float3 ProgramVolumeSize()
{
    return max(VertexExtras[0].Values.xyz - VertexExtras[0].Color.xyz, 1e-6);
}
#ifdef PROGRAM_VERTEX
VolumeVertex VolumeFace(uint vertexId)
{
    uint face = vertexId / 6u;
    uint corner = vertexId % 6u;
    float2 at = float2(corner == 1u || corner == 2u || corner == 4u ? 1.0 : 0.0, corner == 2u || corner == 4u || corner == 5u ? 1.0 : 0.0);
    uint axis = face / 2u;
    float side = (face & 1u) != 0u ? 1.0 : 0.0;
    float3 inBox = axis == 0u ? float3(side, at) : axis == 1u ? float3(at.x, side, at.y) : float3(at, side);
    float3 outward = float3(axis == 0u, axis == 1u, axis == 2u) * (side * 2.0 - 1.0);
    float4x4 world = Instances[DrawInstance].World;
    VolumeVertex vertex;
    vertex.WorldPosition = mul(float4(VertexExtras[0].Color.xyz + ProgramVolumeSize() * inBox, 1.0), world).xyz;
    vertex.Outward = mul(outward, ProgramNormalMatrix(world));
    return vertex;
}
#ifndef PROGRAM_SHADOW
VolumeVertex ProgramVSMain(uint vertexId : SV_VertexID)
{
    VolumeVertex vertex = VolumeFace(vertexId);
    vertex.Position = mul(float4(vertex.WorldPosition, 1.0), ViewProjection);
    vertex.Position.z = vertex.Position.w * 0.5;
    return vertex;
}
#else
VolumeVertex ProgramShadowVSMain(uint vertexId : SV_VertexID)
{
    VolumeVertex vertex = VolumeFace(vertexId);
    vertex.Position = mul(float4(vertex.WorldPosition, 1.0), ShadowViewProjectionOnly);
    return vertex;
}
#endif
#else
static const int VolumeSteps = 96;
static const int VolumeShadowSteps = 12;
// 世界の向きを、箱の中（どの辺も 0～1）の向きへ直す行。
struct VolumeBox
{
    float3 Corner;
    float3 X;
    float3 Y;
    float3 Z;
};
VolumeBox ProgramVolumeBox(float4x4 world)
{
    float3 size = ProgramVolumeSize();
    float3 row0 = world[0].xyz * size.x;
    float3 row1 = world[1].xyz * size.y;
    float3 row2 = world[2].xyz * size.z;
    float inverse = 1.0 / dot(row0, cross(row1, row2));
    VolumeBox box;
    box.Corner = mul(float4(VertexExtras[0].Color.xyz, 1.0), world).xyz;
    box.X = cross(row1, row2) * inverse;
    box.Y = cross(row2, row0) * inverse;
    box.Z = cross(row0, row1) * inverse;
    return box;
}
float3 ToVolumeBox(VolumeBox box, float3 direction)
{
    return float3(dot(direction, box.X), dot(direction, box.Y), dot(direction, box.Z));
}
// 箱の中の点から、その向きに箱を出るまでの長さ。
float VolumeLeave(float3 inBox, float3 along)
{
    float3 inverse = 1.0 / select(abs(along) < 1e-7, 1e-7, along);
    float3 leave = max(-inBox * inverse, (1.0 - inBox) * inverse);
    return max(min(leave.x, min(leave.y, leave.z)), 0.0);
}
MaterialOutputs ProgramVolumeAt(inout MaterialInputs m, VolumeBox box, float3 position)
{
    m.Position = position;
    m.WorldPosition = position + m.Origin;
    m.LocalPosition = VertexExtras[0].Color.xyz + ProgramVolumeSize() * ToVolumeBox(box, position - box.Corner);
    m.Depth = dot(m.WorldPosition - m.CameraPosition, m.CameraForward);
#if PROGRAM_INTERPOLANTS > 0
    MaterialInterpolate(m, m.Interpolated);
#endif
    MaterialOutputs o = ProgramEvaluate(m);
    o.Extinction = all(isfinite(o.Extinction)) ? clamp(o.Extinction, 0.0, 1e6) : 0.0;
    return o;
}
// 光が、体積の中を通って点へ届く割合。
float3 ProgramVolumeShadow(MaterialInputs m, VolumeBox box, float3 position, float3 toLight, float reach, float noise)
{
    float span = min(VolumeLeave(ToVolumeBox(box, position - box.Corner), ToVolumeBox(box, toLight)), reach);
    float width = span / VolumeShadowSteps;
    float3 optical = 0.0;
    for (int index = 0; index < VolumeShadowSteps; index++)
    {
        optical += ProgramVolumeAt(m, box, position + toLight * ((float(index) + noise) * width)).Extinction * width;
        if (min(optical.x, min(optical.y, optical.z)) > 6.0)
        {
            break;
        }
    }
    return exp(-optical);
}
ProgramVertex ProgramVolumeStart(VolumeVertex input, float3 ray, float4x4 world)
{
    ProgramVertex vertex = (ProgramVertex)0;
    vertex.Base.Position = input.Position;
    vertex.Base.WorldPosition = input.WorldPosition;
    vertex.Base.Normal = -ray;
    vertex.Base.Tangent = float4(normalize(world[0].xyz), 1.0);
    vertex.Base.Instance = DrawInstance;
    vertex.Color = 1.0;
    vertex.PieceColor = 1.0;
    vertex.Uv3.z = 0.5;
    return vertex;
}
#ifdef PROGRAM_SHADOW
// 体積の影。光が箱を出る面を描き、そこまでに失う光の割合だけ画素を残す。影の地図を読む側がならすので、薄い所は薄い影になる。
// 残す深さは箱を出る所なので、体積そのものには落ちない（体積の中の影は、体積を描くときに求める）。
float ProgramShadowPSMain(VolumeVertex input) : SV_DepthGreaterEqual
{
    float4 clip = mul(float4(input.WorldPosition, 1.0), ShadowViewProjectionOnly);
    float3 across = float3(ShadowViewProjectionOnly[0].x, ShadowViewProjectionOnly[1].x, ShadowViewProjectionOnly[2].x);
    float3 upward = float3(ShadowViewProjectionOnly[0].y, ShadowViewProjectionOnly[1].y, ShadowViewProjectionOnly[2].y);
    float3 deeper = float3(ShadowViewProjectionOnly[0].z, ShadowViewProjectionOnly[1].z, ShadowViewProjectionOnly[2].z);
    float3 ahead = float3(ShadowViewProjectionOnly[0].w, ShadowViewProjectionOnly[1].w, ShadowViewProjectionOnly[2].w);
    // 画面の場所が変わらない向きが、光の進む向き。
    float3 ray = normalize(cross(across - ahead * (clip.x / clip.w), upward - ahead * (clip.y / clip.w)));
    ray *= dot(ray, deeper - ahead * (clip.z / clip.w)) < 0.0 ? -1.0 : 1.0;
    if (dot(ray, input.Outward) <= 0.0)
    {
        discard;
    }
    ProgramBegin(DrawInstance);
    float4x4 world = Instances[DrawInstance].World;
    VolumeBox box = ProgramVolumeBox(world);
    float span = VolumeLeave(ToVolumeBox(box, input.WorldPosition - box.Corner), ToVolumeBox(box, -ray));
    float closing = dot(ahead, ray);
    span = closing > 1e-9 ? min(span, clip.w / closing) : span;
    MaterialInputs m = ProgramInputs(ProgramVolumeStart(input, ray, world), true);
    uint2 cell = uint2(input.Position.xy) & 3u;
    uint swapped = cell.x ^ cell.y;
    // 4×4 の並びで、0～1 を 16 段に分ける。
    float threshold = (float(((swapped & 1u) << 3u) | ((cell.y & 1u) << 2u) | (swapped & 2u) | ((cell.y & 2u) >> 1u)) + 0.5) / 16.0;
    float3 passes = ProgramVolumeShadow(m, box, input.WorldPosition, -ray, span, 0.5);
    if (1.0 - dot(passes, 1.0 / 3.0) <= threshold)
    {
        discard;
    }
    return EncodeShadowDepth(input.Position.z);
}
#else
// 点へ届く光のうち、見る人の向きへ散る分。どの向きにも同じだけ散らす。
float3 ProgramVolumeLight(MaterialInputs m, VolumeBox box, float3 position, float3 ray, float noise)
{
    float3 light = 0.0;
    for (int sun = 0; sun < LightCounts.z; sun++)
    {
        float shadow = LightCounts.y == sun ? VolumeSunShadow(position) : 1.0;
        float3 arriving = DirectionalLights[sun].ColorTimesIntensity.xyz * (shadow / (4.0 * PI));
        if (any(arriving > 0.0))
        {
            light += arriving * ProgramVolumeShadow(m, box, position, normalize(DirectionalLights[sun].DirectionAndShadowBias.xyz), 1e9, noise);
        }
    }
    int count = min(max(LightCounts.x, 0), 24);
    for (int local = 0; local < count; local++)
    {
        float3 arriving = VolumeLocalLight(LocalLights[local], position, ray, 0.0);
        if (any(arriving > 0.0))
        {
            float3 toLight = LocalLights[local].PositionAndRange.xyz - position;
            float away = max(length(toLight), 1e-4);
            light += arriving * ProgramVolumeShadow(m, box, position, toLight / away, away, noise);
        }
    }
    return light;
}
void ProgramBlendPSMain(VolumeVertex input)
{
    float3 ray = -SurfaceViewDirection(input.WorldPosition);
    if (dot(ray, input.Outward) <= 0.0)
    {
        discard;
    }
    ProgramBegin(DrawInstance);
    float4x4 world = Instances[DrawInstance].World;
    VolumeBox box = ProgramVolumeBox(world);
    // 奥の面から手前へ戻る長さで数える。平行投影でも同じ式になる。
    float span = VolumeLeave(ToVolumeBox(box, input.WorldPosition - box.Corner), ToVolumeBox(box, -ray));
    bool parallelView = all(float3(InverseViewProjection[0].w, InverseViewProjection[1].w, InverseViewProjection[2].w) == 0.0);
    span = parallelView ? span : min(span, dot(input.WorldPosition - CameraPositionWS.xyz, ray));
    uint2 pixel = uint2(input.Position.xy);
    float sceneDistance = BlendDistance[pixel];
    float first = 0.0;
    if (sceneDistance > 0.0)
    {
        first = max(dot(input.WorldPosition - ScenePosition(input.WorldPosition, ray, sceneDistance), ray), 0.0);
    }
    if (span <= first)
    {
        discard;
    }
    MaterialInputs m = ProgramInputs(ProgramVolumeStart(input, ray, world), true);
    m.SceneDepth = sceneDistance > 0.0 ? sceneDistance * dot(ray, m.CameraForward) : 1e7;
    float width = (span - first) / VolumeSteps;
    float noise = frac(52.9829189 * frac(dot(input.Position.xy, float2(0.06711056, 0.00583715))));
    float3 sky = SkyLightParams.x > 0.5 ? float3(SkyIrradianceSh[0].w, SkyIrradianceSh[1].w, SkyIrradianceSh[2].w) : float3(0.0, 0.0, 0.0);
    float3 sum = 0.0;
    float3 kept = 1.0;
    float3 light = 0.0;
    int lit = -100;
    float2 middle = 0.0;
    // 手前から奥へたどる。光は変わり方がゆるやかなので、4 歩ごとに求める。
    for (int index = 0; index < VolumeSteps; index++)
    {
        float from = span - (float(index) + noise) * width;
        float3 position = input.WorldPosition - ray * from;
        MaterialOutputs o = ProgramVolumeAt(m, box, position);
        if (!any(o.Extinction > 0.0) && !any(o.Emissive > 0.0))
        {
            continue;
        }
        float3 passes = exp(-o.Extinction * width);
        // 1 歩の中で弱まる分も含めた、効く長さ。
        float3 reach = select(o.Extinction * width > 1e-4, (1.0 - passes) / max(o.Extinction, 1e-20), width.xxx);
#if PROGRAM_LIGHTING != 1
        if (index - lit >= 4 && any(o.Extinction * o.BaseColor > 0.0))
        {
            lit = index;
            light = ProgramVolumeLight(m, box, position, ray, noise);
        }
#endif
        float3 scattered = o.BaseColor * o.Extinction * (light + (AmbientColor.xyz + sky) * saturate(o.Occlusion));
        float3 added = kept * reach * (scattered + o.Emissive * Instances[DrawInstance].EmissiveScale);
        float weight = dot(added, 1.0) + 1e-12;
        middle += float2(from * weight, weight);
        sum += added;
        kept *= passes;
        if (max(kept.x, max(kept.y, kept.z)) < 0.01)
        {
            break;
        }
    }
    if (middle.y <= 0.0)
    {
        return;
    }
    float3 centre = input.WorldPosition - ray * (middle.x / middle.y);
    float exposure = SceneExposure();
    float3 fogOnly = ApplySceneFog(float3(0.0, 0.0, 0.0), centre) * exposure;
    float3 lightOnly = ApplySceneFog(sum, centre) * exposure - fogOnly;
    float3 background = DecodeSceneColor(BlendTarget[pixel].rgb);
    float3 blended = background * kept + lightOnly + fogOnly * (1.0 - kept);
    BlendTarget[pixel] = float4(EncodeSceneColor(float4(max(blended, 0.0), 1.0)).rgb, 1.0);
}
#endif
#endif
#elif PROGRAM_BLEND == 8
// 画面全体を置き換える材質。DrawInstance は材質の行の始まり。
#ifdef PROGRAM_VERTEX
float4 ProgramVSMain(uint vertexId : SV_VertexID) : SV_Position
{
    return float4(vertexId == 1u ? 3.0 : -1.0, vertexId == 2u ? -3.0 : 1.0, 0.5, 1.0);
}
#else
void ProgramBlendPSMain(float4 at : SV_Position)
{
    ProgramRowBase = DrawInstance;
    uint2 pixel = uint2(at.xy);
    float2 uv = at.xy * ViewportSize.zw;
    float4 middle = mul(float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.5, 1.0), InverseViewProjection);
    float3 through = middle.xyz / middle.w;
    float3 view = SurfaceViewDirection(through);
    // 何も無い所は、とても遠い面として渡す。
    float sceneDistance = BlendDistance[pixel];
    float3 position = ScenePosition(through, -view, sceneDistance > 0.0 ? sceneDistance : 1e5);
    MaterialInputs m;
    m.Position = position;
    m.Origin = ProgramRows[1].xyz;
    m.WorldPosition = position + m.Origin;
    m.LocalPosition = position;
    m.VertexNormal = view;
    m.Normal = view;
    m.View = view;
    m.Tangent = normalize(InverseViewProjection[0].xyz);
    m.Bitangent = cross(view, m.Tangent);
    m.CameraPosition = CameraPositionWS.xyz + m.Origin;
    m.CameraForward = ProgramRows[3].xyz;
    m.Color = 1.0;
    m.HasPiece = false;
    m.PieceInVertices = false;
    m.PieceColor = 1.0;
    m.PieceValues = 0.0;
    m.PieceValueSets = 0;
#if PROGRAM_PIECE_MORE > 0
    m.PieceMore = (float4[PROGRAM_PIECE_MORE])0;
#endif
    m.PieceRandom = 0.5;
    m.Uv0 = uv;
    m.Uv1 = uv;
    m.Uv2 = uv;
    m.Uv3 = uv;
    m.World = ProgramIdentity();
    m.ObjectWorld = m.World;
    m.Time = ProgramRows[0].x;
    m.DeltaTime = ProgramRows[0].y;
    m.FrontFace = true;
    m.Pixel = at.xy;
    m.ScreenUv = uv;
    m.Depth = dot(position - CameraPositionWS.xyz, m.CameraForward);
    m.SceneDepth = m.Depth;
#if PROGRAM_INTERPOLANTS > 0
    m.Interpolated = (float4[PROGRAM_INTERPOLANTS])0;
    MaterialInterpolate(m, m.Interpolated);
#endif
    MaterialOutputs o = ProgramEvaluate(m);
    BlendTarget[pixel] = float4(EncodeSceneColor(float4(o.Emissive * SceneExposure(), 1.0)).rgb, 1.0);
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
#if PROGRAM_INTERPOLANTS > 0
    ProgramBegin(DrawInstance);
    ProgramInterpolate(vertex, ProgramTransform(input, vertexId, instance.World));
#endif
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
#if PROGRAM_INTERPOLANTS > 0
    ProgramBegin(DrawInstance);
    ProgramInterpolate(vertex, vertex);
#endif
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
    output.NormalRoughness = float4(m.Normal, o.ClearCoat > 0.5 ? -max(saturate(o.ClearCoatRoughness), 0.045) : o.Roughness);
    float3 depthPosition = DepthEncoding0.x == 2.0 ? input.Base.DepthPosition : input.Base.WorldPosition - CameraPositionWS.xyz;
    output.Distance = RadialSafeLength(depthPosition);
    output.Depth = DepthEncoding0.x == 0.0 ? EncodeOrthographicDepth(input.Base.Position.z) : EncodeRadialDepth(depthPosition);
    return output;
}
SurfaceValuesOutput ProgramValuesPSMain(ProgramVertex input)
{
    MaterialInputs m;
    SurfaceExtraData extra;
    MaterialOutputs o = ProgramOpaque(input, m, extra);
    return SurfaceValues(ProgramNormalPSMain(input), o.BaseColor, o.Metallic, input.Base.WorldPosition);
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
#if PROGRAM_INTERPOLANTS > 0
    // 貼る絵の頂点は箱の角なので、画素ごとに求める。
    ProgramInterpolate(projected, projected);
#endif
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
