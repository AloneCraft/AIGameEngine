namespace CSharpGameEngine.ShaderArtifacts;
/// <summary>
/// 特別な表面（抜き・視差・皮膚・クリアコート・層・半透明・デカール）の Stage のエントリー。基本のシェーダーの後ろへ足す。
/// 光の計算は <c>EvaluateSurfaceLighting</c> をそのまま使い、霧と露出は 1 回だけ掛かるようにする。
/// 半透明とデカールは、対数で符号化した HDR 色を順序つきの読み書き（ROV）で読み、線形に戻して混ぜてから、符号化して書く。
/// 固定の合成では、対数のまま混ざって誤った色になる。
/// </summary>
internal static class StageSurfaceShaderSource {
    internal const string Source="""

struct SurfaceExtraData
{
    uint Blend;
    uint Flags;
    uint HeightTexture;
    uint LayerTexture;
    float Opacity;
    float MaskThreshold;
    float Refraction;
    float ParallaxDepth;
    float ClearCoat;
    float ClearCoatRoughness;
    float SubsurfaceWrap;
    float LayerAmount;
    float3 SubsurfaceColor;
    float LayerSlope;
    float3 LayerColor;
    float LayerSoftness;
    float LayerRoughness;
    float LayerMetallic;
    float2 UvScale;
    float2 UvOffset;
    // 材質の計算が読む、ProgramRows の行の始まり。
    uint ProgramRows;
    float Padding;
    // トゥーンの影。w は、影の境目、濃い影の境目（-1 なら無し）、縁の光の幅。
    float4 ToonShadow;
    float4 ToonDeep;
    float4 ToonRim;
    float ToonBlur;
    float ShadowReach;
    float OutlineWidth;
    float OutlineMaximumPixels;
    float3 OutlineColor;
    float OutlinePadding;
};
StructuredBuffer<SurfaceExtraData> SurfaceExtras : register(t26);
Texture2D<float> BlendDistance : register(t27);
Texture2D<float4> BlendSceneCopy : register(t28);
RasterizerOrderedTexture2D<float4> BlendTarget : register(u0);
static const uint SurfaceBlendMasked = 1u;
static const uint SurfaceBlendDecal = 3u;
static const uint SurfaceTwoSided = 1u;
static const uint SurfaceToon = 2u;

// 表の側を見ているか。三角形の頂点の並びは形や鏡映しの大きさで変わるので使わず、面の向きを頂点の法線にそろえて決める。
bool SeesOuterSide(VertexOutput input)
{
    float3 face = cross(ddx(input.WorldPosition), ddy(input.WorldPosition));
    bool parallelView = all(float3(InverseViewProjection[0].w, InverseViewProjection[1].w, InverseViewProjection[2].w) == 0.0);
    float3 view = parallelView ? -InverseViewProjection[2].xyz : CameraPositionWS.xyz - input.WorldPosition;
    return dot(face, input.Normal) * dot(face, view) >= 0.0;
}

uint SurfaceMaterialIndex(VertexOutput input)
{
    return Instances[input.Instance].Material;
}

float3 ApplySceneFog(float3 color, float3 position)
{
    if (SkyLightParams.y > 0.5)
    {
        return ApplyPhysicalHeightFog(color, position - CameraPositionWS.xyz);
    }
    bool parallelView = all(float3(InverseViewProjection[0].w, InverseViewProjection[1].w, InverseViewProjection[2].w) == 0.0);
    float viewDistance = parallelView ? dot(normalize(InverseViewProjection[2].xyz), position - CameraPositionWS.xyz) : length(CameraPositionWS.xyz - position);
    float heightTerm = exp(-FogParams0.y * max(position.y + FogParams0.z, 0.0));
    return lerp(color, FogColor.xyz, saturate(1.0 - exp(-FogParams0.x * heightTerm * viewDistance)));
}

float SceneExposure()
{
    return ExposureParams.z > 0.5 ? ExposureState[0].y : ExposureParams.x;
}

float3 SurfaceViewDirection(float3 position)
{
    bool parallelView = all(float3(InverseViewProjection[0].w, InverseViewProjection[1].w, InverseViewProjection[2].w) == 0.0);
    return parallelView ? -normalize(InverseViewProjection[2].xyz) : normalize(CameraPositionWS.xyz - position);
}

// 高さの画像を視線に沿ってたどり、見える所の UV を返す。深さは m。世界の位置と UV の変化から向きを求めるので、UV の向きや大きさに依らない。
float2 ParallaxUv(SurfaceExtraData extra, float3 position, float3 normal, float2 uv)
{
    if (extra.ParallaxDepth <= 0.0)
    {
        return uv;
    }
    float3 dx = ddx(position);
    float3 dy = ddy(position);
    float2 ux = ddx(uv);
    float2 uy = ddy(uv);
    Texture2D heights = MaterialTextures[NonUniformResourceIndex(extra.HeightTexture)];
    float level = heights.CalculateLevelOfDetail(LinearSampler, uv);
    float3 yPerp = cross(dy, normal);
    float3 xPerp = cross(normal, dx);
    float scale = dot(dx, yPerp);
    if (abs(scale) < 1e-20)
    {
        return uv;
    }
    float3 gradientU = (yPerp * ux.x + xPerp * uy.x) / scale;
    float3 gradientV = (yPerp * ux.y + xPerp * uy.y) / scale;
    float3 view = SurfaceViewDirection(position);
    float facing = max(dot(view, normal), 0.12);
    float3 along = -(view - normal * dot(view, normal)) / facing * extra.ParallaxDepth;
    float2 whole = float2(dot(along, gradientU), dot(along, gradientV));
    const int steps = 28;
    float previousDepth = 0.0;
    float previousGap = 1.0 - heights.SampleLevel(LinearSampler, uv, level).r;
    for (int index = 1; index <= steps; index++)
    {
        float depth = float(index) / float(steps);
        float gap = (1.0 - heights.SampleLevel(LinearSampler, uv + whole * depth, level).r) - depth;
        if (gap <= 0.0)
        {
            float weight = previousGap / max(previousGap - gap, 1e-5);
            return uv + whole * lerp(previousDepth, depth, weight);
        }
        previousDepth = depth;
        previousGap = gap;
    }
    return uv + whole;
}

VertexOutput PrepareSurface(VertexOutput input, bool frontFace, SurfaceExtraData extra)
{
    if (!frontFace)
    {
        input.Normal = -input.Normal;
    }
    input.Uv = ParallaxUv(extra, input.WorldPosition, normalize(input.Normal), input.Uv * extra.UvScale + extra.UvOffset);
    return input;
}

float SurfaceAlpha(uint materialIndex, float2 uv)
{
    MaterialData material = Materials[materialIndex];
    return MaterialTextures[NonUniformResourceIndex(material.Textures.x)].Sample(LinearSampler, uv).a * material.BaseColorFactor.a;
}

// 2 つ目の層をのせる。量は画像の明るさと、上を向いた度合いで決まる（雪・砂ぼこり・こけなど）。
SurfaceData ApplySurfaceLayer(SurfaceData surface, SurfaceExtraData extra, float2 uv)
{
    if (extra.LayerAmount <= 0.0)
    {
        return surface;
    }
    float weight = MaterialTextures[NonUniformResourceIndex(extra.LayerTexture)].Sample(LinearSampler, uv).r;
    float softness = max(extra.LayerSoftness, 1e-3);
    if (extra.LayerSlope > 0.0)
    {
        float edge = 1.0 - extra.LayerSlope;
        weight *= smoothstep(edge - softness, edge + softness, surface.Normal.y);
    }
    float threshold = 1.0 - extra.LayerAmount;
    float cover = extra.LayerAmount >= 1.0 ? weight : smoothstep(threshold - softness, threshold + softness, weight);
    surface.BaseColor = lerp(surface.BaseColor, extra.LayerColor, cover);
    surface.Roughness = lerp(surface.Roughness, max(extra.LayerRoughness, 0.045), cover);
    surface.Metallic = lerp(surface.Metallic, extra.LayerMetallic, cover);
    surface.Normal = normalize(lerp(surface.Normal, surface.VertexNormal, cover * 0.7));
    return surface;
}

// 皮膚やろうのように、光が中へ入って明暗の境から回り込む分。境の幅だけを足すので、正面の明るさは変わらない。
float3 SubsurfaceLighting(SurfaceData surface, SurfaceExtraData extra, float4 pixelPosition)
{
    float3 n = surface.Normal;
    float3 v = SurfaceViewDirection(surface.Position);
    float3 wrap = saturate(extra.SubsurfaceWrap * (0.25 + 0.75 * extra.SubsurfaceColor));
    float3 tint = surface.BaseColor * extra.SubsurfaceColor;
    float3 sum = 0.0;
    for (int index = 0; index < LightCounts.z; index++)
    {
        DirectionalLightData light = DirectionalLights[index];
        float3 l = normalize(light.DirectionAndShadowBias.xyz);
        float facing = dot(n, l);
        float3 spread = max(saturate((facing + wrap) / ((1.0 + wrap) * (1.0 + wrap))) - saturate(facing), 0.0);
        float3 lifted = surface.Position + surface.VertexNormal * 0.02 + l * 0.05 * extra.SubsurfaceWrap;
        float shadow = LightCounts.y == index ? ComputeVirtualDirectionalShadow(lifted, l, light.DirectionAndShadowBias.w) : 1.0;
        sum += tint / PI * spread * light.ColorTimesIntensity.xyz * shadow;
    }
    uint tileEdge = max(ForwardPlusGrid.z, 1u);
    uint tileX = min((uint)(pixelPosition.x / (float)tileEdge), ForwardPlusGrid.x - 1u);
    uint tileY = min((uint)(pixelPosition.y / (float)tileEdge), ForwardPlusGrid.y - 1u);
    uint record = (tileY * ForwardPlusGrid.x + tileX) * 65u;
    uint count = min(ForwardPlusTileLightIndices[record], 64u);
    for (uint slot = 0u; slot < count; slot++)
    {
        uint lightIndex = ForwardPlusTileLightIndices[record + slot + 1u];
        if (lightIndex >= (uint)max(LightCounts.x, 0))
        {
            continue;
        }
        LocalLightData light = LocalLights[lightIndex];
        float3 l = normalize(light.PositionAndRange.xyz - surface.Position);
        float3 bent = normalize(n + l * extra.SubsurfaceWrap);
        float3 wide = ComputeLocalLightContribution(light, surface.Position + l * 0.03, bent, v, tint, 1.0, 0.0, float3(0.0, 0.0, 0.0));
        float3 narrow = ComputeLocalLightContribution(light, surface.Position, n, v, tint, 1.0, 0.0, float3(0.0, 0.0, 0.0));
        sum += max(wide - narrow, 0.0) * wrap;
    }
    return sum;
}

float ToonStep(float value, float edge, float blur)
{
    float width = max(blur, 1e-4);
    return smoothstep(edge - width, edge + width, value);
}

// 光の色に掛ける、段の色。facing は面と光の向きの内積、near は表面に届く光の割合（影の中なら 0）。
float3 ToonTone(SurfaceExtraData extra, float facing, float near)
{
    float3 shade = extra.ToonShadow.rgb;
    if (extra.ToonDeep.w > -1.0)
    {
        shade = lerp(extra.ToonDeep.rgb, shade, ToonStep(facing, extra.ToonDeep.w, extra.ToonBlur));
    }
    return lerp(shade, float3(1.0, 1.0, 1.0), ToonStep(facing, extra.ToonShadow.w, extra.ToonBlur) * ToonStep(near, 0.5, extra.ToonBlur));
}

float ToonLocalShadow(LocalLightData light, float3 position)
{
    int projection = (int)light.TypeAndPadding.y;
    if (light.TypeAndPadding.x >= 1.5)
    {
        return ComputeAreaShadow(position, projection, light.TypeAndPadding.z);
    }
    if (light.TypeAndPadding.x < 0.5)
    {
        return ComputePointShadow(position, light.PositionAndRange.xyz, projection, light.TypeAndPadding.z);
    }
    return ComputeSpotShadow(position, projection, light.TypeAndPadding.z);
}

// 影を調べる場所。0 は表面。1 は光の側へ reach だけ進んだ所、2〜5 はその周り。
// 棒のような細い物なら、どこかに光が届く。屋根の下では、どこにも届かない。
float3 ToonProbe(float3 position, float3 l, float reach, int index)
{
    if (index == 0)
    {
        return position;
    }
    float3 side = normalize(cross(l, abs(l.y) < 0.9 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0)));
    float3 across = cross(l, side);
    float3 aside = index == 1 ? float3(0.0, 0.0, 0.0) : (index <= 3 ? side : across) * ((index & 1) != 0 ? 0.5 : -0.5);
    return position + (l + aside) * reach;
}

// 白い表面に正面から当たる光の合計。toned は段の色を掛けた値、open は面の向きを見ない値。
// 表面が影の中でも、光の側へ ShadowReach だけ進んだ辺りに光が届いていれば、影の色で塗る。どこにも届かなければ、屋根の下のような暗い所として扱う。
void ToonLight(SurfaceExtraData extra, float3 position, float3 normal, float3 vertexNormal, float4 pixelPosition, out float3 toned, out float3 open)
{
    toned = 0.0;
    open = 0.0;
    float litEdge = extra.ToonShadow.w - max(extra.ToonBlur, 1e-4);
    for (int index = 0; index < LightCounts.z; index++)
    {
        DirectionalLightData light = DirectionalLights[index];
        float3 l = normalize(light.DirectionAndShadowBias.xyz);
        float facing = dot(normal, l);
        float near = 1.0;
        float reached = 1.0;
        if (LightCounts.y == index)
        {
            near = 0.0;
            reached = 0.0;
            // 影の側を向く面では、表面の影を調べない。
            [loop] for (int probe = facing > litEdge ? 0 : 1; probe < 6 && reached < 0.99; probe++)
            {
                float lit = ComputeVirtualDirectionalShadow(ToonProbe(position, l, extra.ShadowReach, probe), probe == 0 ? vertexNormal : l, light.DirectionAndShadowBias.w);
                near = probe == 0 ? lit : near;
                reached = max(reached, lit);
            }
        }
        float3 arriving = light.ColorTimesIntensity.xyz / PI * ToonStep(reached, 0.5, extra.ToonBlur);
        toned += arriving * ToonTone(extra, facing, near);
        open += arriving;
    }
    uint tileEdge = max(ForwardPlusGrid.z, 1u);
    uint tileX = min((uint)(pixelPosition.x / (float)tileEdge), ForwardPlusGrid.x - 1u);
    uint tileY = min((uint)(pixelPosition.y / (float)tileEdge), ForwardPlusGrid.y - 1u);
    uint record = (tileY * ForwardPlusGrid.x + tileX) * 65u;
    uint count = min(ForwardPlusTileLightIndices[record], 64u);
    for (uint slot = 0u; slot < count; slot++)
    {
        uint lightIndex = ForwardPlusTileLightIndices[record + slot + 1u];
        if (lightIndex >= (uint)max(LightCounts.x, 0))
        {
            continue;
        }
        LocalLightData light = LocalLights[lightIndex];
        float3 toLight = light.PositionAndRange.xyz - position;
        float toLightLength = max(length(toLight), 1e-5);
        float3 l = toLight / toLightLength;
        LocalLightData unshadowed = light;
        unshadowed.TypeAndPadding.y = -1.0;
        // 面も見る人も光の正面に向けると、鏡のような反射が消え、届く光を π で割った値だけが残る。
        float3 arriving = ComputeLocalLightContribution(unshadowed, position, l, l, float3(1.0, 1.0, 1.0), 1.0, 0.0, float3(0.0, 0.0, 0.0));
        if (all(arriving <= 0.0))
        {
            continue;
        }
        float facing = dot(normal, l);
        float near = 0.0;
        float reached = 0.0;
        [loop] for (int probe = facing > litEdge ? 0 : 1; probe < 6 && reached < 0.99; probe++)
        {
            float lit = ToonLocalShadow(light, ToonProbe(position, l, min(extra.ShadowReach, toLightLength * 0.5), probe));
            near = probe == 0 ? lit : near;
            reached = max(reached, lit);
        }
        arriving *= ToonStep(reached, 0.5, extra.ToonBlur);
        toned += arriving * ToonTone(extra, facing, near);
        open += arriving;
    }
}

// 周りから届く光を、面の向きを見ずに平均した値。向きで変えると、段の中に濃淡ができる。
float3 ToonAmbient(float3 position, float4 pixelPosition)
{
    float3 irradiance = 0.0;
    if (SkyLightParams.x > 0.5)
    {
        irradiance = max(SkyIrradianceSh[0].rgb * 0.282095, 0.0);
    }
    if (GiGridCounts.w != 0u)
    {
        float3 view = SurfaceViewDirection(position);
        float4 probes = SampleGlobalIllumination(position, view, view);
        irradiance = lerp(irradiance, probes.rgb, probes.a);
    }
    if (LumenParams.x > 0.5)
    {
        float4 lumen = SampleLumenDiffuse(pixelPosition, position);
        irradiance = lumen.a > 0.0 ? lumen.rgb : irradiance;
    }
    return AmbientColor.xyz + irradiance / PI;
}

float3 ToonLighting(SurfaceData surface, SurfaceExtraData extra, float4 pixelPosition)
{
    float3 toned;
    float3 open;
    ToonLight(extra, surface.Position, surface.Normal, surface.VertexNormal, pixelPosition, toned, open);
    float3 ambient = ToonAmbient(surface.Position, pixelPosition);
    float3 color = surface.BaseColor * (toned + ambient) + surface.Emissive;
    if (extra.ToonRim.w > 0.0)
    {
        float away = 1.0 - dot(surface.Normal, SurfaceViewDirection(surface.Position));
        color += extra.ToonRim.rgb * (open + ambient) * ToonStep(away, 1.0 - extra.ToonRim.w, extra.ToonBlur);
    }
    return color;
}

// 光を当てた色。霧と露出まで掛かっている。fogOnly には、黒い表面でも霧だけで見える色が入る。
float3 LightSpecialSurface(SurfaceData surface, SurfaceExtraData extra, float4 pixelPosition, out float3 fogOnly)
{
    float exposure = SceneExposure();
    fogOnly = ApplySceneFog(float3(0.0, 0.0, 0.0), surface.Position) * exposure;
    if ((extra.Flags & SurfaceToon) != 0u)
    {
        return ApplySceneFog(ToonLighting(surface, extra, pixelPosition), surface.Position) * exposure;
    }
    // 膜のある面では、追った反射は膜の物。その下の面は、粗い反射（SurfaceNormalPSMain を参照）で照らす。
    surface.UnderCoat = extra.ClearCoat > 0.5 ? 1.0 : 0.0;
    float3 color = EvaluateSurfaceLighting(surface, pixelPosition);
    if (extra.SubsurfaceWrap > 0.0)
    {
        color += ApplySceneFog(SubsurfaceLighting(surface, extra, pixelPosition), surface.Position) * exposure - fogOnly;
    }
    if (extra.ClearCoat > 0.0)
    {
        SurfaceData coat = surface;
        coat.BaseColor = 0.0;
        coat.Metallic = 0.0;
        coat.Roughness = max(extra.ClearCoatRoughness, 0.045);
        coat.Normal = surface.VertexNormal;
        coat.Emissive = 0.0;
        coat.DielectricF0 = 0.04;
        coat.UnderCoat = 0.0;
        float facing = saturate(dot(coat.Normal, SurfaceViewDirection(surface.Position)));
        float reflected = (0.04 + 0.96 * pow(1.0 - facing, 5.0)) * extra.ClearCoat;
        color = lerp(color, fogOnly, reflected) + (EvaluateSurfaceLighting(coat, pixelPosition) - fogOnly) * extra.ClearCoat;
    }
    return color;
}

void ClipSurface(VertexOutput input, bool frontFace, SurfaceExtraData extra)
{
    if (!frontFace && (extra.Flags & SurfaceTwoSided) == 0u)
    {
        discard;
    }
    if (DepthEncoding0.x == 1.0 && IsBeyondRadialFarPlane(input.WorldPosition))
    {
        discard;
    }
}

StagePixelOutput SurfacePSMain(VertexOutput input)
{
    bool frontFace = SeesOuterSide(input);
    uint materialIndex = SurfaceMaterialIndex(input);
    SurfaceExtraData extra = SurfaceExtras[materialIndex];
    VertexOutput prepared = PrepareSurface(input, frontFace, extra);
    float alpha = SurfaceAlpha(materialIndex, prepared.Uv);
    SurfaceData surface = ApplySurfaceLayer(EvaluateSurface(prepared), extra, prepared.Uv);
    ClipSurface(input, frontFace, extra);
    if (extra.Blend == SurfaceBlendMasked && alpha < extra.MaskThreshold)
    {
        discard;
    }
    if (LumenParams.x > 0.5)
    {
        float nearest = LumenDiffuseTexture.Load(int3(int2(input.Position.xy), 0)).a;
        if (nearest > 0.0 && distance(input.WorldPosition, CameraPositionWS.xyz) > nearest * 1.001 + 0.001)
        {
            discard;
        }
    }
    float3 fogOnly;
    return CompleteStageSurface(input, float4(LightSpecialSurface(surface, extra, input.Position, fogOnly), 1.0));
}

// 輪郭線。形を法線の向きに膨らませ、裏の面だけを描く。形と同じ頂点を使うので、骨で動いてもずれない。
VertexOutput OutlineVSMain(VertexInput input)
{
    VertexOutput output = VSMain(input);
    SurfaceExtraData extra = SurfaceExtras[Instances[DrawInstance].Material];
    // この深さで、画面の 1 画素に当たる長さ[m]。
    float upright = length(float3(ViewProjection[0].y, ViewProjection[1].y, ViewProjection[2].y));
    float pixelMeters = 2.0 * abs(output.Position.w) / max(ViewportSize.y * upright, 1e-20);
    float width = min(extra.OutlineWidth, extra.OutlineMaximumPixels * pixelMeters);
    output.WorldPosition += normalize(output.Normal) * width;
    float4 clip = mul(float4(output.WorldPosition, 1.0), ViewProjection);
    // 膨らませた頂点は、元の形から決めた深度の下限に収まらないので、いちばん手前にして画素ごとの深度に任せる。
    output.Position = float4(clip.xy, DepthEncoding0.x == 1.0 ? 0.0 : clip.z, clip.w);
    output.DepthPosition = output.WorldPosition - CameraPositionWS.xyz;
    output.ClipDistance = float2(clip.z, clip.w - clip.z);
    return output;
}

StagePixelOutput OutlinePSMain(VertexOutput input)
{
    bool frontFace = SeesOuterSide(input);
    uint materialIndex = SurfaceMaterialIndex(input);
    SurfaceExtraData extra = SurfaceExtras[materialIndex];
    float alpha = SurfaceAlpha(materialIndex, input.Uv * extra.UvScale + extra.UvOffset);
    if (frontFace || (extra.Blend == SurfaceBlendMasked && alpha < extra.MaskThreshold))
    {
        discard;
    }
    if (DepthEncoding0.x == 1.0 && IsBeyondRadialFarPlane(input.WorldPosition))
    {
        discard;
    }
    float3 toned;
    float3 open;
    float3 normal = normalize(input.Normal);
    ToonLight(extra, input.WorldPosition, normal, normal, input.Position, toned, open);
    float3 color = extra.OutlineColor * (open + ToonAmbient(input.WorldPosition, input.Position));
    return CompleteStageSurface(input, float4(ApplySceneFog(color, input.WorldPosition) * SceneExposure(), 1.0));
}

SurfacePrepassOutput SurfaceNormalPSMain(VertexOutput input)
{
    bool frontFace = SeesOuterSide(input);
    uint materialIndex = SurfaceMaterialIndex(input);
    SurfaceExtraData extra = SurfaceExtras[materialIndex];
    VertexOutput prepared = PrepareSurface(input, frontFace, extra);
    float alpha = SurfaceAlpha(materialIndex, prepared.Uv);
    ClipSurface(input, frontFace, extra);
    if (extra.Blend == SurfaceBlendMasked && alpha < extra.MaskThreshold)
    {
        discard;
    }
    SurfacePrepassOutput output = SurfacePrepassPSMain(prepared);
    if (extra.ClearCoat > 0.5)
    {
        // 負の粗さは「膜の粗さ」。Lumen は膜の反射を追い、膜の下の面のために、粗い反射の明るさも a に入れて返す。
        output.NormalRoughness.a = -max(extra.ClearCoatRoughness, 0.045);
    }
    return output;
}

SurfaceValuesOutput SurfaceValuesPSMain(VertexOutput input)
{
    bool frontFace = SeesOuterSide(input);
    uint materialIndex = SurfaceMaterialIndex(input);
    VertexOutput prepared = PrepareSurface(input, frontFace, SurfaceExtras[materialIndex]);
    SurfaceValuesOutput output = ValuesPSMain(prepared);
    output.NormalRoughness.a = SurfaceNormalPSMain(input).NormalRoughness.a;
    return output;
}

struct SurfaceShadowVertex
{
    noperspective centroid float4 Position : SV_Position;
    float2 Uv : TEXCOORD0;
    nointerpolation uint Material : TEXCOORD1;
};

SurfaceShadowVertex SurfaceShadowVSMain(VertexInput input)
{
    SurfaceShadowVertex output;
    output.Position = VSShadowMain(input);
    output.Material = Instances[DrawInstance].Material;
    output.Uv = input.Uv;
    return output;
}

float SurfaceShadowPSMain(SurfaceShadowVertex input) : SV_DepthGreaterEqual
{
    SurfaceExtraData extra = SurfaceExtras[input.Material];
    if (SurfaceAlpha(input.Material, input.Uv * extra.UvScale + extra.UvOffset) < extra.MaskThreshold)
    {
        discard;
    }
    return EncodeShadowDepth(input.Position.z);
}

// 体積の霧の光。DrawCB の 4 つの値（小数として読む）は、たどる距離、前への散りやすさ、濃さの倍率、フレーム番号。
// 視線の上の点ごとに、太陽と局所光の影を調べて、散ってくる光を足す。空と周りの光は、高さの霧の式がもう足している。
// 行列は構造体に入れる。StructuredBuffer の型に直接書いた row_major は働かず、行と列が入れ替わって読まれる。
struct MovedObject
{
    row_major float4x4 ToBefore;
};
StructuredBuffer<MovedObject> MovedObjects : register(t29);
float VolumeTile(float3 projected, float4 uvScaleOffset, float bias)
{
    float2 tileUv = projected.xy * float2(0.5, -0.5) + 0.5;
    if (any(tileUv <= 0.0) || any(tileUv >= 1.0) || projected.z <= 0.0 || projected.z >= 1.0)
    {
        return 1.0;
    }
    return ShadowAtlas.SampleCmpLevelZero(ShadowSampler, tileUv * uvScaleOffset.xy + uvScaleOffset.zw, EncodeShadowDepth(projected.z - bias));
}
float VolumeSunShadow(float3 position)
{
    for (int cascade = 0; cascade < 4; cascade++)
    {
        float3 offset = position - CascadeSpheres[cascade].xyz;
        if (dot(offset, offset) < CascadeSpheres[cascade].w * CascadeSpheres[cascade].w * 0.96)
        {
            float4 shadowPosition = mul(float4(position, 1.0), CascadeViewProjection[cascade]);
            return VolumeTile(shadowPosition.xyz / max(shadowPosition.w, 1e-5), CascadeUvScaleOffsets[cascade], 0.02 / CascadeDepthRanges[cascade]);
        }
    }
    return 1.0;
}
float VolumePhase(float cosine, float g)
{
    float base = max(1.0 + g * g - 2.0 * g * cosine, 1e-3);
    return (1.0 - g * g) / (4.0 * PI * base * sqrt(base));
}
float3 VolumeLocalLight(LocalLightData light, float3 position, float3 along, float g)
{
    float3 toLight = light.PositionAndRange.xyz - position;
    float range = light.PositionAndRange.w;
    float squared = dot(toLight, toLight);
    if (squared >= range * range)
    {
        return 0.0;
    }
    float distanceToLight = sqrt(max(squared, 1e-6));
    float3 l = toLight / distanceToLight;
    float amount = DistanceAttenuation(light, distanceToLight, 1.0 / max(squared, 0.01));
    if (light.TypeAndPadding.x >= 1.5)
    {
        float4 rectangle = RectangleIrradiance(light, position);
        l = rectangle.xyz;
        amount = rectangle.w * RangeWindow(distanceToLight, range);
        amount *= amount > 0.0 ? ComputeAreaShadow(position, int(light.TypeAndPadding.y), light.TypeAndPadding.z) : 0.0;
    }
    else if (light.TypeAndPadding.x < 0.5)
    {
        amount *= ComputePointShadow(position, light.PositionAndRange.xyz, int(light.TypeAndPadding.y), light.TypeAndPadding.z);
    }
    else
    {
        float cone = saturate((dot(-l, light.DirectionAndInnerCos.xyz) - light.ColorAndOuterCos.w) / max(light.DirectionAndInnerCos.w - light.ColorAndOuterCos.w, 1e-4));
        amount *= cone * cone;
        amount *= amount > 0.0 ? ComputeSpotShadow(position, int(light.TypeAndPadding.y), light.TypeAndPadding.z) : 0.0;
    }
    return light.ColorAndOuterCos.xyz * amount * VolumePhase(dot(along, l), g);
}
float4 VolumetricFogPSMain(PostProcessVertexOutput input) : SV_Target
{
    float reach = asfloat(DrawInstance);
    float g = asfloat(DrawPresentationMode);
    float scale = asfloat(DrawFlags);
    float2 ndc = float2(input.Uv.x * 2.0 - 1.0, 1.0 - input.Uv.y * 2.0);
    float4 middle = mul(float4(ndc, 0.5, 1.0), InverseViewProjection);
    float3 through = middle.xyz / middle.w;
    float3 ray = -SurfaceViewDirection(through);
    float3 origin = CameraPositionWS.xyz;
    if (all(float3(InverseViewProjection[0].w, InverseViewProjection[1].w, InverseViewProjection[2].w) == 0.0))
    {
        origin = through - ray * dot(through - origin, ray);
    }
    uint2 size;
    BlendDistance.GetDimensions(size.x, size.y);
    float sceneDistance = BlendDistance.Load(int3(int2(input.Uv * float2(size)), 0));
    float limit = sceneDistance > 0.0 ? min(sceneDistance, reach) : reach;
    const int steps = 56;
    float noise = frac(52.9829189 * frac(dot(input.Position.xy, float2(0.06711056, 0.00583715))));
    float3 sum = 0.0;
    float optical = 0.0;
    float before = 0.0;
    for (int index = 0; index < steps; index++)
    {
        // 近くほど細かくたどる。
        float edge = float(index + 1) / float(steps);
        float after = limit * edge * lerp(edge, 1.0, 0.35);
        float width = after - before;
        float3 position = origin + ray * (before + width * noise);
        before = after;
        float density = PhysicalFogParams.x * exp2(-PhysicalFogParams.y * (position.y - CameraPositionWS.y)) * scale * 0.6931472;
        float transmittance = exp(-(optical + density * width * 0.5));
        optical += density * width;
        float3 light = 0.0;
        for (int sun = 0; sun < LightCounts.z; sun++)
        {
            float3 l = normalize(DirectionalLights[sun].DirectionAndShadowBias.xyz);
            float shadow = LightCounts.y == sun ? VolumeSunShadow(position) : 1.0;
            light += DirectionalLights[sun].ColorTimesIntensity.xyz * shadow * VolumePhase(dot(ray, l), g);
        }
        int count = min(max(LightCounts.x, 0), 24);
        for (int local = 0; local < count; local++)
        {
            light += VolumeLocalLight(LocalLights[local], position, ray, g);
        }
        sum += light * density * width * transmittance;
    }
    // 高さの霧の式が掛けた分より濃くしたときだけ、後ろの絵を余分に暗くする。
    float kept = exp(-optical * saturate(1.0 - 1.0 / max(scale, 1e-3)));
    return float4(EncodeSceneColor(float4(sum * VolumetricFogParams.xyz * SceneExposure(), 1.0)).rgb, kept);
}

// 動いた物の、1 フレームで画面の上を動いた量（画素）。DrawPresentationMode に、行列の番号が入る。
// 頂点の列は 2 本。2 本目は前のフレームの場所で、形が変わらない物では 1 本目と同じ。骨や布や粒の動きも、これで写る。
struct MotionVertexInput
{
    float3 Position : POSITION;
    float3 Earlier : EARLIER;
};
struct MotionVertexOutput
{
    noperspective centroid float4 Position : SV_Position;
    float3 WorldPosition : TEXCOORD0;
    float4 Before : TEXCOORD1;
    float2 ClipDistance : SV_ClipDistance0;
};
MotionVertexOutput ObjectMotionVSMain(MotionVertexInput input)
{
    VertexInput plain;
    plain.Position = input.Position;
    plain.Normal = float3(0.0, 0.0, 1.0);
    plain.Tangent = float4(1.0, 0.0, 0.0, 1.0);
    plain.Uv = 0.0;
    VertexOutput here = VSMain(plain);
    MotionVertexOutput output;
    output.Position = here.Position;
    output.WorldPosition = here.WorldPosition;
    output.Before = mul(float4(input.Earlier, 1.0), MovedObjects[DrawPresentationMode].ToBefore);
    output.ClipDistance = here.ClipDistance;
    return output;
}
float4 ObjectMotionPSMain(MotionVertexOutput input) : SV_Target
{
    float sceneDistance = BlendDistance.Load(int3(int2(input.Position.xy), 0));
    float here = distance(input.WorldPosition, CameraPositionWS.xyz);
    if (sceneDistance <= 0.0 || here > sceneDistance * 1.002 + 0.005)
    {
        discard;
    }
    float4 previous = input.Before;
    if (previous.w <= 1e-4)
    {
        discard;
    }
    float2 before = (previous.xy / previous.w * float2(0.5, -0.5) + 0.5) * ViewportSize.xy;
    return float4(input.Position.xy - before, 0.0, 1.0);
}

// 別のカメラの絵を、材質の画像へ写す。露出を掛けた線形の色を 0～1 に切り、sRGB で入れる。
float4 SceneCaptureCopyPS(PostProcessVertexOutput input) : SV_Target
{
    float2 uv = clamp(input.Uv * PostProcessParams.xy, PostProcessParams.zw, PostProcessParams.xy - PostProcessParams.zw);
    return float4(LinearToSrgb(saturate(DecodeSceneColor(SceneColor.SampleLevel(PostProcessSampler, uv, 0.0).rgb))), 1.0);
}

// 視線をたどって、奥の表面の位置を求める。透視でも平行投影でも同じ式で求まる。
float3 ScenePosition(float3 onRay, float3 rayDirection, float sceneDistance)
{
    float3 fromCamera = onRay - CameraPositionWS.xyz;
    float along = dot(fromCamera, rayDirection);
    float inside = along * along - dot(fromCamera, fromCamera) + sceneDistance * sceneDistance;
    return onRay + rayDirection * (sqrt(max(inside, 0.0)) - along);
}

void BlendPSMain(VertexOutput input)
{
    bool frontFace = SeesOuterSide(input);
    uint materialIndex = SurfaceMaterialIndex(input);
    MaterialData material = Materials[materialIndex];
    SurfaceExtraData extra = SurfaceExtras[materialIndex];
    uint2 pixel = uint2(input.Position.xy);
    float sceneDistance = BlendDistance[pixel];
    float3 background = DecodeSceneColor(BlendTarget[pixel].rgb);
    if (extra.Blend == SurfaceBlendDecal)
    {
        // 箱の奥の面だけを描く。カメラが箱の中にあっても 1 画素に 1 回になる。
        float3 position = ScenePosition(input.WorldPosition, -SurfaceViewDirection(input.WorldPosition), sceneDistance);
        float3 normal = normalize(cross(ddx(position), ddy(position)) + float3(0.0, 1e-12, 0.0));
        float4x4 world = Instances[input.Instance].World;
        float3 row0 = world[0].xyz;
        float3 row1 = world[1].xyz;
        float3 row2 = world[2].xyz;
        float3 offset = position - world[3].xyz;
        float determinant3 = dot(row0, cross(row1, row2));
        float3 local = float3(dot(offset, cross(row1, row2)), dot(offset, cross(row2, row0)), dot(offset, cross(row0, row1))) / determinant3;
        float2 uv = float2(local.x + 0.5, 0.5 - local.z) * extra.UvScale + extra.UvOffset;
        float2 uvDx = clamp(ddx(uv), -0.05, 0.05);
        float2 uvDy = clamp(ddy(uv), -0.05, 0.05);
        if (frontFace || sceneDistance <= 0.0 || any(abs(local) > 0.5))
        {
            discard;
        }
        float3 view = SurfaceViewDirection(position);
        normal = dot(normal, view) < 0.0 ? -normal : normal;
        float4 color = MaterialTextures[NonUniformResourceIndex(material.Textures.x)].SampleGrad(LinearSampler, uv, uvDx, uvDy) * material.BaseColorFactor;
        float2 roughMetal = MaterialTextures[NonUniformResourceIndex(material.Textures.z)].SampleGrad(LinearSampler, uv, uvDx, uvDy).gb;
        float3 bump = MaterialTextures[NonUniformResourceIndex(material.Textures.y)].SampleGrad(LinearSampler, uv, uvDx, uvDy).rgb * (255.0 / 127.0) - 128.0 / 127.0;
        float3 tangent = normalize(row0 - normal * dot(normal, row0) + float3(1e-12, 0.0, 0.0));
        float3 bitangent = cross(normal, tangent);
        SurfaceData surface;
        surface.Position = position;
        surface.BaseColor = color.rgb;
        surface.Roughness = max(saturate(roughMetal.x * material.MaterialParams.x), 0.045);
        surface.Metallic = saturate(roughMetal.y * material.MaterialParams.y);
        surface.VertexNormal = normal;
        surface.Normal = normalize(tangent * bump.x + bitangent * bump.y + normal * max(bump.z, 1e-3));
        surface.Emissive = MaterialTextures[NonUniformResourceIndex(material.Textures.w)].SampleGrad(LinearSampler, uv, uvDx, uvDy).rgb * material.EmissiveNits.xyz * Instances[input.Instance].EmissiveScale;
        surface.DielectricF0 = 0.04;
        surface.Occlusion = 1.0;
        surface.UnderCoat = 0.0;
        float3 up = normalize(row1);
        float amount = saturate(color.a * extra.Opacity) * smoothstep(0.1, 0.45, dot(normal, up)) * smoothstep(0.5, 0.42, abs(local.y));
        float3 decalFog;
        float3 lit = LightSpecialSurface(surface, extra, input.Position, decalFog);
        BlendTarget[pixel] = float4(EncodeSceneColor(float4(lerp(background, lit, amount), 1.0)).rgb, 1.0);
        return;
    }
    VertexOutput prepared = PrepareSurface(input, frontFace, extra);
    float opacity = saturate(SurfaceAlpha(materialIndex, prepared.Uv) * extra.Opacity);
    SurfaceData surface = ApplySurfaceLayer(EvaluateSurface(prepared), extra, prepared.Uv);
    ClipSurface(input, frontFace, extra);
    if (sceneDistance > 0.0 && distance(input.WorldPosition, CameraPositionWS.xyz) > sceneDistance)
    {
        discard;
    }
    float3 view = SurfaceViewDirection(surface.Position);
    // 波や凹凸では、補間した法線が見る人の反対を向くことがある。そのまま照らすと黒くなるので、見える側まで起こす。
    surface.Normal = normalize(surface.Normal + view * max(0.02 - dot(surface.Normal, view), 0.0));
    float facing = saturate(dot(surface.Normal, view));
    if (extra.Refraction > 0.0)
    {
        // 面の傾きの分だけ、奥の絵をずらして見せる。ずらした先が手前の物なら、ずらさない。
        float4 bentClip = mul(float4(surface.Position - surface.Normal * extra.Refraction, 1.0), ViewProjection);
        float4 hereClip = mul(float4(surface.Position - view * extra.Refraction, 1.0), ViewProjection);
        float2 shift = (bentClip.xy / bentClip.w - hereClip.xy / hereClip.w) * float2(0.5, -0.5) * ViewportSize.xy;
        int2 target = clamp(int2(input.Position.xy + shift), int2(0, 0), int2(ViewportSize.xy) - 1);
        float targetDistance = BlendDistance[target];
        if (targetDistance <= 0.0 || targetDistance > distance(input.WorldPosition, CameraPositionWS.xyz))
        {
            background = DecodeSceneColor(BlendSceneCopy[target].rgb);
        }
    }
    float fresnel = 0.04 + 0.96 * pow(1.0 - facing, 5.0);
    surface.BaseColor *= opacity;
    surface.Emissive *= opacity;
    float3 fogOnly;
    float3 lit = LightSpecialSurface(surface, extra, input.Position, fogOnly);
    // 色のついたガラスのように、通る光にも基本の色が掛かる。
    float3 passes = (1.0 - opacity) * (1.0 - fresnel) * lerp(float3(1.0, 1.0, 1.0), saturate(material.BaseColorFactor.rgb), extra.Refraction > 0.0 ? 1.0f : 0.0f);
    float3 blended = background * passes + (lit - fogOnly) + fogOnly * opacity;
    BlendTarget[pixel] = float4(EncodeSceneColor(float4(max(blended, 0.0), 1.0)).rgb, 1.0);
}

// 粒子（StageGpuEffects、StageEffects）。Instances の代わりに 2 行の値を束縛する。1 行目の先頭が 0 なら光、1 なら煙、2 なら光の帯。
// 2 番目が 0 でなければ、その数から 1 を引いた行の Size に、最初に描く粒の番号が整数のまま入っている。
struct ParticleSprite
{
    float3 Center;
    float Size;
    float4 Color;
    // 帯の点では、帯の向き。
    float3 Stretch;
    // 帯の点では、次の点につなぐなら 1、線の終わりなら 0。
    float Angle;
};
StructuredBuffer<ParticleSprite> ParticleSprites : register(t29);
struct ParticleVertex
{
    float4 Position : SV_Position;
    float3 WorldPosition : TEXCOORD0;
    float2 Corner : TEXCOORD1;
    float4 Color : TEXCOORD2;
    nointerpolation float2 SizeAndAngle : TEXCOORD3;
};
// 点 index と次の点の間の板。幅は、帯の向きとカメラの向きの両方に直角に広げる。
ParticleVertex RibbonVertex(uint index, float2 at)
{
    ParticleSprite here = ParticleSprites[index];
    bool joined = here.Angle > 0.0;
    if (joined && at.y > 0.0)
    {
        here = ParticleSprites[index + 1u];
    }
    float3 across = cross(here.Stretch, SurfaceViewDirection(here.Center));
    across /= max(length(across), 1e-20);
    ParticleVertex output;
    output.WorldPosition = here.Center + across * at.x * here.Size * 0.5;
    output.Position = mul(float4(output.WorldPosition, 1.0), ViewProjection);
    if (!joined)
    {
        output.Position = float4(2.0, 2.0, 0.0, 1.0);
    }
    output.Position.z = output.Position.w * 0.5;
    output.Corner = float2(at.x, 0.0);
    output.Color = here.Color;
    output.SizeAndAngle = float2(here.Size, 0.0);
    return output;
}
ParticleVertex ParticleVSMain(uint vertex : SV_VertexID)
{
    uint header = uint(Instances[0].World[0].y);
    uint first = header != 0u ? asuint(ParticleSprites[header - 1u].Size) : 0u;
    ParticleSprite sprite = ParticleSprites[first + vertex / 6u];
    uint corner = vertex % 6u;
    float2 at = float2(corner == 1u || corner == 2u || corner == 4u ? 1.0 : -1.0, corner == 2u || corner == 4u || corner == 5u ? 1.0 : -1.0);
    if (Instances[0].World[0].x > 1.5)
    {
        return RibbonVertex(vertex / 6u, at);
    }
    float3 right = normalize(InverseViewProjection[0].xyz);
    float3 up = normalize(InverseViewProjection[1].xyz);
    float3 across = right;
    float3 along = up;
    float reach = sprite.Size * 0.5;
    float2 streak = float2(dot(sprite.Stretch, right), dot(sprite.Stretch, up));
    float streakLength = length(streak);
    if (streakLength > 1e-5)
    {
        along = (right * streak.x + up * streak.y) / streakLength;
        across = (right * streak.y - up * streak.x) / streakLength;
        reach += streakLength * 0.5;
    }
    ParticleVertex output;
    output.WorldPosition = sprite.Center + across * at.x * sprite.Size * 0.5 + along * at.y * reach;
    output.Position = mul(float4(output.WorldPosition, 1.0), ViewProjection);
    if (sprite.Color.a <= 0.0 || sprite.Size <= 0.0)
    {
        output.Position = float4(2.0, 2.0, 0.0, 1.0);
    }
    output.Position.z = output.Position.w * 0.5;
    output.Corner = at;
    output.Color = sprite.Color;
    output.SizeAndAngle = float2(sprite.Size, sprite.Angle);
    return output;
}
float PuffNoise(float2 at)
{
    float2 cell = floor(at);
    float2 f = at - cell;
    f = f * f * (3.0 - 2.0 * f);
    float4 corners = frac(sin(float4(dot(cell, float2(127.1, 311.7)), dot(cell + float2(1, 0), float2(127.1, 311.7)), dot(cell + float2(0, 1), float2(127.1, 311.7)), dot(cell + 1.0, float2(127.1, 311.7)))) * 43758.5453);
    return lerp(lerp(corners.x, corners.y, f.x), lerp(corners.z, corners.w, f.x), f.y);
}
float3 AirLight(float3 position, float3 ray, float forward)
{
    // 空気に浮く物が受ける光。どの向きからの光も同じように散らす。局所光は 8 個まで。
    float3 sky = SkyLightParams.x > 0.5 ? float3(SkyIrradianceSh[0].w, SkyIrradianceSh[1].w, SkyIrradianceSh[2].w) : float3(0.0, 0.0, 0.0);
    float3 light = AmbientColor.xyz + sky;
    int count = min(max(LightCounts.x, 0), 8);
    for (int local = 0; local < count; local++)
    {
        light += VolumeLocalLight(LocalLights[local], position, ray, forward) * 4.0;
    }
    return light;
}
void ParticlePSMain(ParticleVertex input)
{
    float squared = dot(input.Corner, input.Corner);
    uint2 pixel = uint2(input.Position.xy);
    float sceneDistance = BlendDistance[pixel];
    float reach = distance(input.WorldPosition, CameraPositionWS.xyz);
    bool smoke = Instances[0].World[0].x == 1.0;
    float size = input.SizeAndAngle.x;
    // 面に刺さった所と、目の前に来た粒子は、なめらかに消す。
    float soft = sceneDistance > 0.0 ? saturate((sceneDistance - reach) / max(size * (smoke ? 0.5 : 0.1), 1e-4)) : 1.0;
    soft *= saturate(reach / max(size, 1e-4) * 2.0 - 0.3);
    if (squared >= 1.0 || soft <= 0.0)
    {
        return;
    }
    float falloff = 1.0 - squared;
    if (!smoke)
    {
        float3 added = input.Color.rgb * (input.Color.a * falloff * falloff * soft * SceneExposure());
        BlendTarget[pixel] = float4(EncodeSceneColor(float4(DecodeSceneColor(BlendTarget[pixel].rgb) + added, 1.0)).rgb, 1.0);
        return;
    }
    float s = sin(input.SizeAndAngle.y);
    float c = cos(input.SizeAndAngle.y);
    float2 turned = float2(input.Corner.x * c - input.Corner.y * s, input.Corner.x * s + input.Corner.y * c);
    float wisp = PuffNoise(turned * 2.2 + input.SizeAndAngle.y * 17.0) * 0.6 + PuffNoise(turned * 5.1 + input.SizeAndAngle.y * 31.0) * 0.4;
    float amount = saturate(input.Color.a * soft * smoothstep(0.0, 0.7, falloff * (0.55 + 0.9 * wisp)));
    if (amount <= 0.002)
    {
        return;
    }
    float3 view = SurfaceViewDirection(input.WorldPosition);
    float3 right = normalize(InverseViewProjection[0].xyz);
    float3 up = normalize(InverseViewProjection[1].xyz);
    float3 normal = right * input.Corner.x + up * input.Corner.y + view * sqrt(falloff);
    float3 light = AirLight(input.WorldPosition, -view, 0.0);
    for (int sun = 0; sun < LightCounts.z; sun++)
    {
        float shadow = LightCounts.y == sun ? VolumeSunShadow(input.WorldPosition) : 1.0;
        float wrapped = saturate((dot(normal, normalize(DirectionalLights[sun].DirectionAndShadowBias.xyz)) + 0.6) / 1.6);
        light += DirectionalLights[sun].ColorTimesIntensity.xyz * shadow * wrapped / PI;
    }
    float3 lit = ApplySceneFog(input.Color.rgb * light, input.WorldPosition) * SceneExposure();
    float3 background = DecodeSceneColor(BlendTarget[pixel].rgb);
    BlendTarget[pixel] = float4(EncodeSceneColor(float4(lerp(background, lit, amount), 1.0)).rgb, 1.0);
}

// 粒ごとに置く形（StageEffects）。不透明なので、ほかの物と同じ光の計算をして、色と距離と深度を書く。
struct ParticleMesh
{
    float3 Center;
    float Size;
    float3 Color;
    float Glow;
    float4 Turn;
};
StructuredBuffer<ParticleMesh> ParticleMeshes : register(t29);
// 頂点ごとに、場所と法線が並ぶ。
StructuredBuffer<float3> ParticleShape : register(t22);
struct ParticleMeshVertex
{
    noperspective centroid float4 Position : SV_Position;
    float3 WorldPosition : TEXCOORD0;
    float3 Normal : TEXCOORD1;
    float3 DepthPosition : TEXCOORD2;
    nointerpolation float4 Color : TEXCOORD3;
    float2 ClipDistance : SV_ClipDistance0;
};
float3 TurnBy(float4 turn, float3 value)
{
    return value + 2.0 * cross(turn.xyz, cross(turn.xyz, value) + turn.w * value);
}
ParticleMeshVertex ParticleMeshVSMain(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    ParticleMesh mesh = ParticleMeshes[instance];
    ParticleMeshVertex output;
    output.WorldPosition = mesh.Center + TurnBy(mesh.Turn, ParticleShape[vertex * 2u]) * mesh.Size;
    output.Normal = TurnBy(mesh.Turn, ParticleShape[vertex * 2u + 1u]);
    output.DepthPosition = output.WorldPosition - CameraPositionWS.xyz;
    output.Color = float4(mesh.Color, mesh.Glow);
    float4 clip = mul(float4(output.WorldPosition, 1.0), ViewProjection);
    output.ClipDistance = float2(clip.z, clip.w - clip.z);
    // 対数の深度は画素で求める。ここでは、それより必ず小さい 0 にしておく。
    output.Position = float4(clip.xy, DepthEncoding0.x == 0.0 ? clip.z : 0.0, clip.w);
    return output;
}
StagePixelOutput ParticleMeshPSMain(ParticleMeshVertex input)
{
    if (DepthEncoding0.x == 1.0 && IsBeyondRadialFarPlane(input.WorldPosition))
    {
        discard;
    }
    float3 normal = normalize(input.Normal);
    normal = dot(normal, SurfaceViewDirection(input.WorldPosition)) < 0.0 ? -normal : normal;
    SurfaceData surface = (SurfaceData)0;
    surface.Position = input.WorldPosition;
    surface.BaseColor = saturate(input.Color.rgb);
    surface.Roughness = 0.6;
    surface.Normal = normal;
    surface.VertexNormal = normal;
    surface.Emissive = input.Color.rgb * input.Color.a;
    surface.DielectricF0 = 0.04;
    surface.Occlusion = 1.0;
    surface.UnderCoat = 0.0;
    VertexOutput placed = (VertexOutput)0;
    placed.Position = input.Position;
    placed.WorldPosition = input.WorldPosition;
    placed.DepthPosition = input.DepthPosition;
    return CompleteStageSurface(placed, float4(EvaluateSurfaceLighting(surface, input.Position), 1.0));
}

// 煙と炎の箱。Instances の 1 行目は箱の行列と、濃さ・炎の明るさ・煙の色、2 行目は逆行列とマスの数。箱の奥の面だけを描き、視線をたどる。
StructuredBuffer<uint2> GasCells : register(t29);
struct GasVertex
{
    float4 Position : SV_Position;
    float3 WorldPosition : TEXCOORD0;
    nointerpolation float3 Outward : TEXCOORD1;
};
GasVertex GasVSMain(uint vertex : SV_VertexID)
{
    uint face = vertex / 6u;
    uint corner = vertex % 6u;
    float2 at = float2(corner == 1u || corner == 2u || corner == 4u ? 0.5 : -0.5, corner == 2u || corner == 4u || corner == 5u ? 0.5 : -0.5);
    uint axis = face / 2u;
    float side = (face & 1u) != 0u ? 0.5 : -0.5;
    float3 local = axis == 0u ? float3(side, at) : axis == 1u ? float3(at.x, side, at.y) : float3(at, side);
    float3 outward = axis == 0u ? float3(side, 0.0, 0.0) : axis == 1u ? float3(0.0, side, 0.0) : float3(0.0, 0.0, side);
    GasVertex output;
    output.WorldPosition = mul(float4(local, 1.0), Instances[0].World).xyz;
    output.Outward = mul(float4(outward, 0.0), Instances[0].World).xyz;
    output.Position = mul(float4(output.WorldPosition, 1.0), ViewProjection);
    output.Position.z = output.Position.w * 0.5;
    return output;
}
float3 GasAt(float3 at, int3 cells)
{
    at = clamp(at * float3(cells) - 0.5, 0.0, float3(cells) - 1.0);
    int3 cell = int3(at);
    float3 f = at - float3(cell);
    float3 sum = 0.0;
    [unroll]
    for (int corner = 0; corner < 8; corner++)
    {
        int3 side = int3(corner & 1, (corner >> 1) & 1, corner >> 2);
        int3 c = min(cell + side, cells - 1);
        float3 weight = lerp(1.0 - f, f, float3(side));
        uint2 packed = GasCells[c.x + cells.x * (c.y + cells.y * c.z)];
        sum += float3(f16tof32(packed.x), f16tof32(packed.x >> 16), f16tof32(packed.y)) * (weight.x * weight.y * weight.z);
    }
    return sum;
}
// 視線が箱の中を通る範囲。奥の面から手前へ戻る長さで、first から span まで。
struct GasPath
{
    float3 Ray;
    float3 Last;
    float3 Back;
    float First;
    float Span;
};
bool TraceGasBox(GasVertex input, out GasPath path)
{
    float3 ray = -SurfaceViewDirection(input.WorldPosition);
    path = (GasPath)0;
    if (dot(ray, input.Outward) <= 0.0)
    {
        return false;
    }
    float sceneDistance = BlendDistance[uint2(input.Position.xy)];
    // 奥の面から手前へ戻る向きで、箱に入る点を求める。平行投影でも同じ式になる。
    float3 last = mul(float4(input.WorldPosition, 1.0), Instances[1].World).xyz;
    float3 back = mul(float4(-ray, 0.0), Instances[1].World).xyz;
    float3 inverse = 1.0 / select(abs(back) < 1e-7, 1e-7, back);
    float3 leave = max((-0.5 - last) * inverse, (0.5 - last) * inverse);
    float span = min(leave.x, min(leave.y, leave.z));
    float ahead = dot(input.WorldPosition - CameraPositionWS.xyz, ray);
    bool parallelView = all(float3(InverseViewProjection[0].w, InverseViewProjection[1].w, InverseViewProjection[2].w) == 0.0);
    span = parallelView ? span : min(span, ahead);
    float first = 0.0;
    if (sceneDistance > 0.0)
    {
        float3 surface = ScenePosition(input.WorldPosition, ray, sceneDistance);
        first = max(dot(input.WorldPosition - surface, ray), 0.0);
    }
    path.Ray = ray;
    path.Last = last;
    path.Back = back;
    path.First = first;
    path.Span = span;
    return span > first;
}
void GasPSMain(GasVertex input)
{
    GasPath path;
    if (!TraceGasBox(input, path))
    {
        return;
    }
    float3 ray = path.Ray;
    float3 last = path.Last;
    float3 back = path.Back;
    float first = path.First;
    float span = path.Span;
    uint2 pixel = uint2(input.Position.xy);
    int3 cells = int3(Instances[1].ConservativeRasterDepth, Instances[1].EmissiveScale);
    float3 color = float3(Instances[0].EmissiveScale, Instances[0].SelectionWeight, asfloat(Instances[0].Material));
    float thickness = Instances[0].ConservativeRasterDepth.x;
    float fire = Instances[0].ConservativeRasterDepth.y;
    const int steps = 64;
    float width = (span - first) / steps;
    float noise = frac(52.9829189 * frac(dot(input.Position.xy, float2(0.06711056, 0.00583715))));
    float3 sum = 0.0;
    float kept = 1.0;
    float shadow = 1.0;
    float3 surround = AirLight(input.WorldPosition - ray * (span + first) * 0.5, ray, 0.0);
    float3 toSun = normalize(DirectionalLights[0].DirectionAndShadowBias.xyz);
    float3 sunColor = LightCounts.z > 0 ? DirectionalLights[0].ColorTimesIntensity.xyz * (VolumePhase(dot(ray, toSun), 0.35) * 2.0) : float3(0.0, 0.0, 0.0);
    // 手前から奥へたどる。
    for (int index = 0; index < steps; index++)
    {
        float from = span - (float(index) + noise) * width;
        float3 inBox = last + back * from + 0.5;
        // 箱の天井と横の面では薄くして、煙が平らに切れて見えないようにする。
        float3 side = min(inBox, 1.0 - inBox);
        float edge = smoothstep(0.0, 0.12, min(min(side.x, side.z), 1.0 - inBox.y));
        float3 gas = GasAt(inBox, cells) * float3(edge, edge, 1.0);
        if ((index & 7) == 0)
        {
            shadow = LightCounts.y == 0 ? VolumeSunShadow(input.WorldPosition - ray * from) : 1.0;
        }
        float optical = gas.x * thickness * width;
        float passes = exp(-optical);
        float3 light = surround * (0.35 + 0.65 * gas.z) + sunColor * gas.z * shadow;
        float hot = saturate(gas.y);
        float3 flame = lerp(float3(1.0, 0.13, 0.01), float3(1.0, 0.55, 0.18), smoothstep(0.15, 0.8, hot)) * (hot * hot * fire);
        sum += kept * (color * light * (1.0 - passes) + flame * width);
        kept *= passes;
        if (kept < 0.01)
        {
            break;
        }
    }
    float3 background = DecodeSceneColor(BlendTarget[pixel].rgb);
    BlendTarget[pixel] = float4(EncodeSceneColor(float4(background * kept + sum * SceneExposure(), 1.0)).rgb, 1.0);
}

// 水の箱。水の量が半分になる所を水面とし、面の光は、ほかの表面と同じ計算で求める。
void LiquidPSMain(GasVertex input)
{
    GasPath path;
    if (!TraceGasBox(input, path))
    {
        return;
    }
    uint2 pixel = uint2(input.Position.xy);
    int3 cells = int3(Instances[1].ConservativeRasterDepth, Instances[1].EmissiveScale);
    float3 color = float3(Instances[0].EmissiveScale, Instances[0].SelectionWeight, asfloat(Instances[0].Material));
    float murk = Instances[0].ConservativeRasterDepth.y;
    const int steps = 96;
    float width = (path.Span - path.First) / steps;
    float noise = frac(52.9829189 * frac(dot(input.Position.xy, float2(0.06711056, 0.00583715))));
    float depth = 0.0;
    float hit = -1.0;
    bool wasInside = true;
    for (int index = 0; index < steps; index++)
    {
        float from = path.Span - (float(index) + noise) * width;
        bool inside = GasAt(path.Last + path.Back * from + 0.5, cells).x > 0.5;
        if (inside && !wasInside && hit < 0.0)
        {
            // 最初に水へ入る所を、細かく探す。
            float dry = from + width;
            hit = from;
            for (int halving = 0; halving < 6; halving++)
            {
                float middle = (dry + hit) * 0.5;
                if (GasAt(path.Last + path.Back * middle + 0.5, cells).x > 0.5)
                {
                    hit = middle;
                }
                else
                {
                    dry = middle;
                }
            }
        }
        depth += inside ? width : 0.0;
        wasInside = inside;
    }
    if (depth <= 0.0)
    {
        return;
    }
    float opacity = 1.0 - exp(-murk * depth);
    float3 background = DecodeSceneColor(BlendTarget[pixel].rgb);
    // 水の中から見ているときは、面がないので、濁りだけを足す。
    if (hit < 0.0)
    {
        float3 surround = AirLight(input.WorldPosition - path.Ray * path.Span, path.Ray, 0.0) * color * SceneExposure();
        BlendTarget[pixel] = float4(EncodeSceneColor(float4(lerp(background, surround, opacity), 1.0)).rgb, 1.0);
        return;
    }
    float3 view = -path.Ray;
    float3 at = path.Last + path.Back * hit + 0.5;
    float3 side = 1.0 / float3(cells);
    float3 slope = float3(
        GasAt(at - float3(side.x, 0.0, 0.0), cells).x - GasAt(at + float3(side.x, 0.0, 0.0), cells).x,
        GasAt(at - float3(0.0, side.y, 0.0), cells).x - GasAt(at + float3(0.0, side.y, 0.0), cells).x,
        GasAt(at - float3(0.0, 0.0, side.z), cells).x - GasAt(at + float3(0.0, 0.0, side.z), cells).x) * float3(cells);
    float3 normal = normalize(mul(slope, (float3x3)Instances[1].World) + view * 1e-5);
    normal = normalize(normal + view * max(0.02 - dot(normal, view), 0.0));
    SurfaceData surface;
    surface.Position = input.WorldPosition - path.Ray * hit;
    surface.BaseColor = color * opacity;
    surface.Roughness = 0.08;
    surface.Metallic = 0.0;
    surface.VertexNormal = normal;
    surface.Normal = normal;
    surface.Emissive = 0.0;
    surface.DielectricF0 = 0.02;
    surface.Occlusion = 1.0;
    surface.UnderCoat = 0.0;
    // 水の厚みに合わせて、奥の絵をずらして見せる。ずらした先が手前の物なら、ずらさない。
    float bend = depth * 0.25;
    float4 bentClip = mul(float4(surface.Position - normal * bend, 1.0), ViewProjection);
    float4 hereClip = mul(float4(surface.Position - view * bend, 1.0), ViewProjection);
    float2 shift = (bentClip.xy / bentClip.w - hereClip.xy / hereClip.w) * float2(0.5, -0.5) * ViewportSize.xy;
    int2 target = clamp(int2(input.Position.xy + shift), int2(0, 0), int2(ViewportSize.xy) - 1);
    float targetDistance = BlendDistance[target];
    if (targetDistance <= 0.0 || targetDistance > distance(surface.Position, CameraPositionWS.xyz))
    {
        background = DecodeSceneColor(BlendSceneCopy[target].rgb);
    }
    float fresnel = 0.02 + 0.98 * pow(1.0 - saturate(dot(normal, view)), 5.0);
    float3 fogOnly;
    float3 lit = LightSpecialSurface(surface, (SurfaceExtraData)0, input.Position, fogOnly);
    float3 blended = background * (1.0 - opacity) * (1.0 - fresnel) + (lit - fogOnly) + fogOnly * opacity;
    BlendTarget[pixel] = float4(EncodeSceneColor(float4(max(blended, 0.0), 1.0)).rgb, 1.0);
}
""";
}
