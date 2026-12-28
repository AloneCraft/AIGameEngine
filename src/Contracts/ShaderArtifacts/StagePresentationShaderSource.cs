namespace CSharpGameEngine.ShaderArtifacts;

/// <summary>
/// DXC の前にすべての Stage 翻訳単位へ追加する、エンジン所有のプレゼンテーション用エントリー。Stage のリソースレイアウトを共有し、ハッシュ化された ABI の一部となる。実行時にこの
/// ソースをコンパイルすることはない。表示モードは描画ごとの定数 DrawPresentationMode、選択ウェイトは物体の表の SelectionWeight にある。出荷用 Stage エントリーでは、この2つを意図的に
/// 無視する。Stage グラフがビュー深度と、頂点／ピクセル間の単一インターフェースを所有する（ADR-0084）。Lumen エントリー（M0111）は PSMain と同じマテリアル入力を使い、
/// サーフェス前処理とサーフェスキャッシュのカードを書き込む。
/// </summary>
public static class StagePresentationShaderSource {
    public const string SceneEncoding="""
float EncodeOrthographicDepth(float deviceDepth);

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
    public const string Source=Presentation+StageSurfaceShaderSource.Source;
    private const string Presentation="""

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

float4 PreviewSurfacePSMain(VertexOutput input)
{
    MaterialData material = Materials[Instances[input.Instance].Material];
    float renderMode = float(DrawPresentationMode);
    if (renderMode > 0.5 && renderMode < 1.5)
    {
        float3 baseColor = MaterialTextures[NonUniformResourceIndex(material.Textures.x)].Sample(LinearSampler, input.Uv).rgb * material.BaseColorFactor.rgb;
        return float4(saturate(baseColor), 1.0);
    }
    if (renderMode >= 1.5 && renderMode < 2.5)
    {
        float3 vertexNormal = normalize(input.Normal);
        float3 tangent = normalize(input.Tangent.xyz - vertexNormal * dot(vertexNormal, input.Tangent.xyz));
        float3 bitangent = cross(vertexNormal, tangent) * input.Tangent.w;
        float3x3 tbn = float3x3(tangent, bitangent, vertexNormal);
        float3 normalSampleTs = normalize(MaterialTextures[NonUniformResourceIndex(material.Textures.y)].Sample(LinearSampler, input.Uv).rgb * (255.0 / 127.0) - 128.0 / 127.0);
        float3 normalWs = normalize(mul(normalSampleTs, tbn));
        return float4(saturate(normalWs * 0.5 + 0.5), 1.0);
    }
    float4 encoded = PSMain(input).Color;
    return float4(DecodeSceneColor(encoded.rgb), encoded.a);
}

StagePixelOutput PreviewPSMain(VertexOutput input)
{
    if (DepthEncoding0.x == 1.0 && IsBeyondRadialFarPlane(input.WorldPosition))
    {
        discard;
    }
    float4 surface = PreviewSurfacePSMain(input);
    float selectionWeight = Instances[input.Instance].SelectionWeight;
    return CompleteStageSurface(input, float4(saturate(surface.rgb + selectionWeight * PreviewSelectionTint), surface.a));
}

StagePixelOutput PreviewCleanPSMain(VertexOutput input)
{
    if (DepthEncoding0.x == 1.0 && IsBeyondRadialFarPlane(input.WorldPosition))
    {
        discard;
    }
    return CompleteStageSurface(input, PreviewSurfacePSMain(input));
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
// t0 is the batch's texture, s0 a linear clamp sampler and b0 four root constants (x: 0 image, 1 distance field,
// 2 unfiltered image, 3 distance field snapped to the dot grid of y pixels per dot starting at zw, 7 UI sheet,
// 8 the frame behind, whose saturation is y, 9 the UI sheet snapped to the same dot grid as 3).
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
    if (ScreenParams.x > 8.5)
    {
        // The UI sheet on a dot grid: like 7, but everything is read at the centre of the dot, so a whole dot has one colour.
        float2 centreOfDot = ScreenParams.zw + (floor((input.Position.xy - ScreenParams.zw) / ScreenParams.y) + 0.5) * ScreenParams.y;
        float2 toCentre = centreOfDot - input.Position.xy;
        float2 uvAcross = ddx(input.Uv);
        float2 uvDown = ddy(input.Uv);
        float2 sheetUv = input.Uv + uvAcross * toCentre.x + uvDown * toCentre.y;
        float dotWay = floor(input.Color.r);
        float4 dotColor = float4((input.Color.r - dotWay) * 2.0 - 0.5, input.Color.gba);
        uint sheetWidth, sheetHeight;
        ScreenTexture.GetDimensions(sheetWidth, sheetHeight);
        if (dotWay < 0.5)
        {
            int2 sheetAt = clamp(int2(floor(sheetUv * float2(sheetWidth, sheetHeight))), int2(0, 0), int2(sheetWidth, sheetHeight) - 1);
            return ScreenTexture.Load(int3(sheetAt, 0)) * dotColor;
        }
        // The mesh puts the centres of the dots on steps of 1/1024 texel, half a step in. Rounding back to them drops the error of the
        // interpolation, so every pixel of the dot reads the same place and a level near the edge cannot split a dot.
        float2 fine = float2(sheetWidth, sheetHeight) * 1024.0;
        float2 nextAcross = round(uvAcross * ScreenParams.y * fine) / fine;
        float2 nextDown = round(uvDown * ScreenParams.y * fine) / fine;
        sheetUv = input.Uv + (nextAcross * toCentre.x + nextDown * toCentre.y) / ScreenParams.y;
        sheetUv = (floor(sheetUv * fine) + 0.5) / fine;
        // The same rule for thin strokes as 3, with the outline's own level instead of 0.5.
        uint dotCode = (uint)(dotWay + 0.5) - 1;
        float hereInside = ScreenTexture.SampleLevel(ScreenSampler, sheetUv, 0)[dotCode & 3];
        float acrossInside = ScreenTexture.SampleLevel(ScreenSampler, sheetUv + nextAcross, 0)[dotCode & 3];
        float downInside = ScreenTexture.SampleLevel(ScreenSampler, sheetUv + nextDown, 0)[dotCode & 3];
        float changePerDot = max(abs(acrossInside - hereInside), abs(downInside - hereInside));
        return float4(dotColor.rgb, dotColor.a * step((dotCode >> 2) / 256.0 - 0.25 * min(changePerDot, 0.3), hereInside));
    }
    if (ScreenParams.x > 7.5)
    {
        // The frame behind, in display values: pull it towards grey first and tint it after, so the tint survives.
        float3 behind = ScreenTexture.Load(int3(int2(input.Position.xy), 0)).rgb;
        float grey = dot(behind, float3(0.2126, 0.7152, 0.0722));
        return float4(saturate(lerp(grey.xxx, behind, ScreenParams.y) * input.Color.rgb), input.Color.a);
    }
    if (ScreenParams.x > 6.5)
    {
        // The UI sheet: glyph distances, a white dot and small pictures in one texture. The whole part of red says how to draw.
        float way = floor(input.Color.r);
        float4 color = float4((input.Color.r - way) * 2.0 - 0.5, input.Color.gba);
        float4 dot = ScreenTexture.Sample(ScreenSampler, input.Uv);
        if (way < 0.5)
        {
            return dot * color;
        }
        uint code = (uint)(way + 0.5) - 1;
        float inside = dot[code & 3];
        float edge = (code >> 2) / 256.0;
        float width = max(fwidth(inside), 1.0 / 255.0);
        return float4(color.rgb, color.a * smoothstep(edge - width, edge + width, inside));
    }
    if (ScreenParams.x > 2.5)
    {
        // Read the distance once at the centre of the dot this pixel belongs to, so a whole dot is on or off.
        float2 dotCentre = ScreenParams.zw + (floor((input.Position.xy - ScreenParams.zw) / ScreenParams.y) + 0.5) * ScreenParams.y;
        float2 delta = dotCentre - input.Position.xy;
        float2 uv = input.Uv + ddx(input.Uv) * delta.x + ddy(input.Uv) * delta.y;
        // A stroke thinner than a dot would vanish between two centres, so a dot is also on when the outline is up to a quarter dot away.
        // Both neighbours are read one dot away from the same centre, so every pixel of the dot gets the same answer.
        float centre = ScreenTexture.SampleLevel(ScreenSampler, uv, 0).a;
        float across = ScreenTexture.SampleLevel(ScreenSampler, uv + ddx(input.Uv) * ScreenParams.y, 0).a;
        float down = ScreenTexture.SampleLevel(ScreenSampler, uv + ddy(input.Uv) * ScreenParams.y, 0).a;
        float perDot = max(abs(across - centre), abs(down - centre));
        float inside = step(0.5 - 0.25 * min(perDot, 0.3), centre);
        return float4(input.Color.rgb, input.Color.a * inside);
    }
    if (ScreenParams.x > 1.5)
    {
        uint width, height;
        ScreenTexture.GetDimensions(width, height);
        int2 at = clamp(int2(input.Uv * float2(width, height)), int2(0, 0), int2(width, height) - 1);
        return ScreenTexture.Load(int3(at, 0)) * input.Color;
    }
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
    float3 normalSampleTs = normalize(MaterialTextures[NonUniformResourceIndex(material.Textures.y)].Sample(LinearSampler, input.Uv).rgb * (255.0 / 127.0) - 128.0 / 127.0);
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

// 見える面の、材質の値（GpuSurfaces）。色は、暗い所の細かさを残すために平方根で入れる。3 枚目は、見る向きに沿った奥行き（メートル）。
struct SurfaceValuesOutput
{
    float4 ColorMetallic : SV_Target0;
    float4 NormalRoughness : SV_Target1;
    float ViewDepth : SV_Target2;
    float Depth : SV_Depth;
};

SurfaceValuesOutput SurfaceValues(SurfacePrepassOutput surface, float3 baseColor, float metallic, float3 worldPosition)
{
    SurfaceValuesOutput output;
    output.ColorMetallic = float4(sqrt(saturate(baseColor)), saturate(metallic));
    output.NormalRoughness = float4(normalize(surface.NormalRoughness.xyz) * 0.5 + 0.5, surface.NormalRoughness.a);
    output.ViewDepth = mul(float4(worldPosition, 1.0), ViewProjection).w;
    output.Depth = surface.Depth;
    return output;
}

SurfaceValuesOutput ValuesPSMain(VertexOutput input)
{
    MaterialData material = Materials[Instances[input.Instance].Material];
    float3 baseColor = MaterialTextures[NonUniformResourceIndex(material.Textures.x)].Sample(LinearSampler, input.Uv).rgb * material.BaseColorFactor.rgb;
    float metallic = MaterialTextures[NonUniformResourceIndex(material.Textures.z)].Sample(LinearSampler, input.Uv).b * material.MaterialParams.y;
    return SurfaceValues(SurfacePrepassPSMain(input), baseColor, metallic, input.WorldPosition);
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
