namespace AIGameEngine.Contracts.ShaderArtifacts;

/// <summary>
/// DXC の前にすべての Stage 翻訳単位へ追加する、エンジン所有のプレゼンテーション用エントリー。Stage のリソースレイアウトを共有し、ハッシュ化された ABI の一部となる。実行時にこの
/// ソースをコンパイルすることはない。通常表示と編集用の表示では同じ画素エントリーを使い、描画定数で表示モードを切り替える。
/// Stage グラフがビュー深度と、頂点／ピクセル間の単一インターフェースを所有する（ADR-0084）。Lumen エントリー（M0111）は PSMain と同じマテリアル入力を使い、
/// サーフェス前処理とサーフェスキャッシュのカードを書き込む。
/// </summary>
public static class StagePresentationShaderSource {
    public const string SceneEncoding="""
float EncodeOrthographicDepth(float deviceDepth);
float ComputeLocalShadowPaged(float3 projected, float2 uv, float4 pageTable, float shadowBias);

float EncodeShadowDepth(float deviceDepth)
{
    float z = saturate(deviceDepth);
    return max(z, log2(1.0 + z));
}
float DecodeShadowDepth(float storedDepth)
{
    return exp2(storedDepth) - 1.0;
}

"""+ColorEncoding;
    public const string ColorEncoding="""
float4 EncodeSceneColor(float4 linearColor)
{
    return float4(log2(1.0 + 256.0 * max(0.0, linearColor.rgb)), linearColor.a);
}
float3 DecodeSceneColor(float3 encoded)
{
    return (exp2(encoded) - 1.0) / 256.0;
}
#line 1
""";
    public const string Source="""

float ComputeLocalShadowPaged(float3 projected, float2 uv, float4 pageTable, float shadowBias)
{
    const float2 pageUv = uv * pageTable.y;
    const uint2 page = uint2(pageUv);
    const float4 rect = SpotShadowProjections[uint(pageTable.z) + page.y * uint(pageTable.y) + page.x].UvScaleOffset;
    if (rect.x == 0.0) return 1.0;
    const float2 atlasUv = rect.zw + frac(pageUv) * rect.xy;
    uint width, height;
    ShadowAtlas.GetDimensions(width, height);
    const float2 texel = 1.0 / float2(width, height);
    const float depth = EncodeShadowDepth(projected.z - max(shadowBias, 0.0));
    float visibility = 0.0;
    [unroll] for (int y = -1; y <= 1; ++y)
    {
        [unroll] for (int x = -1; x <= 1; ++x)
        {
            visibility += ShadowAtlas.SampleCmpLevelZero(ShadowSampler, atlasUv + float2(x, y) * texel, depth);
        }
    }
    return visibility / 9.0;
}

float ShadowPSMain(noperspective centroid float4 position : SV_Position) : SV_DepthGreaterEqual
{
    return EncodeShadowDepth(position.z);
}

float EncodeOrthographicDepth(float deviceDepth)
{
    float z = saturate(deviceDepth);
    float encoded = RadialLog2OnePlus(z * DepthEncoding0.y) * DepthEncoding0.z;
    // The logarithmic curve lies above the depth chord. Preserve that guarantee at float rounding boundaries.
    return saturate(max(z, encoded));
}

struct OverlayVertexInput
{
    float3 Position : POSITION;
    float4 Color : COLOR;
};

struct OverlayVertexOutput
{
    float4 Position : SV_Position;
    float4 Color : COLOR;
};

static const float3 PreviewSelectionTint = float3(0.6, 0.35, 0.05);

float4 PreviewSurfaceColor(VertexOutput input, uint renderMode)
{
    MaterialData material = Materials[Instances[input.Instance].Material];
    if (renderMode == 1u)
    {
        float3 baseColor = MaterialTextures[NonUniformResourceIndex(material.Textures.x)].Sample(LinearSampler, input.Uv).rgb * material.BaseColorFactor.rgb;
        return float4(saturate(baseColor), 1.0);
    }
    float3 vertexNormal = normalize(input.Normal);
    float3 tangent = normalize(input.Tangent.xyz - vertexNormal * dot(vertexNormal, input.Tangent.xyz));
    float3 bitangent = cross(vertexNormal, tangent) * input.Tangent.w;
    float3x3 tbn = float3x3(tangent, bitangent, vertexNormal);
    float3 normalSampleTs = normalize(MaterialTextures[NonUniformResourceIndex(material.Textures.y)].Sample(LinearSampler, input.Uv).rgb * 2.0 - 1.0);
    float3 normalWs = normalize(mul(normalSampleTs, tbn));
    return float4(saturate(normalWs * 0.5 + 0.5), 1.0);
}

StagePixelOutput PreviewPSMain(VertexOutput input)
{
    const bool lightingOnly = (DrawFlags & 4u) != 0u;
    const uint renderMode = DrawPresentationMode;
    float4 surface;
    [branch] if (!lightingOnly && (renderMode == 1u || renderMode == 2u))
    {
        if (DepthEncoding0.x == 1.0 && IsBeyondRadialFarPlane(input.WorldPosition))
        {
            discard;
        }
        surface = PreviewSurfaceColor(input, renderMode);
    }
    else
    {
        StagePixelOutput lit = PSMain(input);
        [branch] if (lightingOnly) return lit;
        surface = float4(DecodeSceneColor(lit.Color.rgb), lit.Color.a);
    }
    // StageDrawFlags.SuppressSelectionTint is uniform for the whole draw.
    [branch] if ((DrawFlags & 2u) == 0u)
    {
        float selectionWeight = Instances[input.Instance].SelectionWeight;
        surface.rgb = saturate(surface.rgb + selectionWeight * PreviewSelectionTint);
    }
    return CompleteStageSurface(input, surface);
}

// 仮想ジオメトリ(ADR-0100 決定 3、M0130)。1 インスタンスが塊 1 つ、頂点の番号が塊の中の三角形の角。塊の三角形が 128 枚より少ないとき、余った頂点は塊の最後の頂点に
// 重ねるので、余りの三角形は面積が無く描かれない。頂点の取り出しの後は VSMain と同じ(物体は DrawInstance、画素シェーダーは今のまま)。
struct VirtualGeometryVertexData
{
    float3 Position;
    float3 Normal;
    float4 Tangent;
    float2 Uv;
};
struct VirtualGeometryClusterData
{
    uint FirstIndex;
    uint IndexCount;
    uint Group;
    int ParentGroup;
};
StructuredBuffer<VirtualGeometryVertexData> VirtualGeometryVertices : register(t22);
StructuredBuffer<uint> VirtualGeometryIndices : register(t23);
StructuredBuffer<VirtualGeometryClusterData> VirtualGeometryClusters : register(t24);
StructuredBuffer<uint> VirtualGeometryVisibleClusters : register(t25);

VertexInput VirtualGeometryVertexInput(uint vertexId, uint instanceId)
{
    VirtualGeometryClusterData cluster = VirtualGeometryClusters[VirtualGeometryVisibleClusters[instanceId]];
    uint corner = min(vertexId, cluster.IndexCount - 1u);
    VirtualGeometryVertexData vertex = VirtualGeometryVertices[VirtualGeometryIndices[cluster.FirstIndex + corner]];
    VertexInput input;
    input.Position = vertex.Position;
    input.Normal = vertex.Normal;
    input.Tangent = vertex.Tangent;
    input.Uv = vertex.Uv;
    return input;
}

VertexOutput VirtualGeometryVSMain(uint vertexId : SV_VertexID, uint instanceId : SV_InstanceID)
{
    return VSMain(VirtualGeometryVertexInput(vertexId, instanceId));
}

// 影の深さだけを描く版(M0130 単位 5)。影のルート署名でも t22〜t25 は同じレジスター。
float4 VirtualGeometryShadowVSMain(uint vertexId : SV_VertexID, uint instanceId : SV_InstanceID) : SV_Position
{
    return VSShadowMain(VirtualGeometryVertexInput(vertexId, instanceId));
}

VertexOutput ObserverVSMain(VertexInput input)
{
    VertexOutput output = VSMain(input);
    float3 fromCenter = output.WorldPosition - DepthEncoding1.xyz;
    float distanceMeters = RadialSafeLength(fromCenter);
    float3 mapped = distanceMeters > 0.0 ? fromCenter * (DepthEncoding0.y * RadialG(distanceMeters) / distanceMeters) : fromCenter;
    output.DepthPosition = mapped - (CameraPositionWS.xyz - DepthEncoding1.xyz);
    float4 clip = mul(float4(output.DepthPosition, 1.0), ViewProjection);
    output.Position = float4(clip.xy, 0.0, clip.w);
    output.ClipDistance = float2(clip.z, clip.w - clip.z);
    return output;
}

OverlayVertexOutput OverlayVSMain(OverlayVertexInput input)
{
    OverlayVertexOutput output;
    output.Position = mul(float4(input.Position, 1.0), ViewProjection);
    output.Color = input.Color;
    return output;
}

float4 OverlayPSMain(OverlayVertexOutput input) : SV_Target
{
    return input.Color;
}

struct ScreenVertexInput
{
    float2 Position : POSITION;
    float2 Uv : TEXCOORD0;
    float4 Color : COLOR;
};

struct ScreenVertexOutput
{
    float4 Position : SV_Position;
    float2 Uv : TEXCOORD0;
    float4 Color : COLOR;
};

// The screen layer (M0104): the game's UI over the tone-mapped frame. It uses the post-process root signature:
// t0 is the batch's texture, s0 a linear clamp sampler and b0 four root constants (x: 0 image, 1 distance field).
Texture2D ScreenTexture : register(t0);
SamplerState ScreenSampler : register(s0);
cbuffer ScreenCB : register(b0)
{
    float4 ScreenParams;
}

// The vertex positions arrive already in clip space: the renderer converts the layer's pixels when it receives them.
ScreenVertexOutput ScreenVSMain(ScreenVertexInput input)
{
    ScreenVertexOutput output;
    output.Position = float4(input.Position, 0.0, 1.0);
    output.Uv = input.Uv;
    output.Color = input.Color;
    return output;
}

float4 ScreenPSMain(ScreenVertexOutput input) : SV_Target
{
    float4 texel = ScreenTexture.Sample(ScreenSampler, input.Uv);
    if (ScreenParams.x > 0.5)
    {
        // Distance field: 0.5 is the outline. One pixel of the screen is fwidth(distance) of distance, so the edge is one pixel wide.
        float distance = texel.a;
        float edgeWidth = max(fwidth(distance), 1.0 / 255.0);
        float coverage = smoothstep(0.5 - edgeWidth, 0.5 + edgeWidth, distance);
        return float4(input.Color.rgb, input.Color.a * coverage);
    }
    return texel * input.Color;
}

// ADR-0078/M0111: the Lumen-like lighting's entries. Both draw with VSMain and the Stage root signature.
float3 LumenShadingNormal(VertexOutput input)
{
    MaterialData material = Materials[Instances[input.Instance].Material];
    float3 vertexNormal = normalize(input.Normal);
    float3 tangent = normalize(input.Tangent.xyz - vertexNormal * dot(vertexNormal, input.Tangent.xyz));
    float3 bitangent = cross(vertexNormal, tangent) * input.Tangent.w;
    float3x3 tbn = float3x3(tangent, bitangent, vertexNormal);
    float3 normalSampleTs = normalize(MaterialTextures[NonUniformResourceIndex(material.Textures.y)].Sample(LinearSampler, input.Uv).rgb * 2.0 - 1.0);
    return normalize(mul(normalSampleTs, tbn));
}

struct SurfacePrepassOutput
{
    float4 NormalRoughness : SV_Target0;
    float Distance : SV_Target1;
    float Depth : SV_Depth;
};

// The surface prepass the final gather and the reflections read: the shading normal and roughness PSMain uses and the distance from the camera
// (which PSMain compares with its own to know it shades the same surface).
SurfacePrepassOutput SurfacePrepassPSMain(VertexOutput input)
{
    if (DepthEncoding0.x == 1.0 && IsBeyondRadialFarPlane(input.WorldPosition))
    {
        discard;
    }
    MaterialData material = Materials[Instances[input.Instance].Material];
    float roughness = max(saturate(MaterialTextures[NonUniformResourceIndex(material.Textures.z)].Sample(LinearSampler, input.Uv).g * material.MaterialParams.x), 0.045);
    SurfacePrepassOutput output;
    output.NormalRoughness = float4(LumenShadingNormal(input), roughness);
    float3 depthPosition = DepthEncoding0.x == 2.0 ? input.DepthPosition : input.WorldPosition - CameraPositionWS.xyz;
    output.Distance = RadialSafeLength(depthPosition);
    output.Depth = DepthEncoding0.x == 0.0 ? EncodeOrthographicDepth(input.Position.z) : EncodeRadialDepth(depthPosition);
    return output;
}

struct LumenCardOutput
{
    float4 Albedo : SV_Target0;
    float4 Normal : SV_Target1;
    float4 Emissive : SV_Target2;
};

// The surface cache capture: one mesh in its own space (the host draws it with DrawFlagMeshSpace) through a card's orthographic projection. The
// albedo is the diffuse colour (a metal has none), the normal is in the mesh's space and the emission leaves out the object's run-time scale,
// which the card lighting applies.
LumenCardOutput LumenCardPSMain(VertexOutput input)
{
    MaterialData material = Materials[Instances[input.Instance].Material];
    float3 baseColor = MaterialTextures[NonUniformResourceIndex(material.Textures.x)].Sample(LinearSampler, input.Uv).rgb * material.BaseColorFactor.rgb;
    float metallic = saturate(MaterialTextures[NonUniformResourceIndex(material.Textures.z)].Sample(LinearSampler, input.Uv).b * material.MaterialParams.y);
    LumenCardOutput output;
    output.Albedo = float4(baseColor * (1.0 - metallic), 1.0);
    output.Normal = float4(LumenShadingNormal(input) * 0.5 + 0.5, 1.0);
    output.Emissive = float4(MaterialTextures[NonUniformResourceIndex(material.Textures.w)].Sample(LinearSampler, input.Uv).rgb * material.EmissiveNits.xyz, 1.0);
    return output;
}
""";
}
