struct SceneObject {
    row_major float4x4 ModelToEye;
    row_major float4x4 NormalToEye;
    float4 Lens;           // X/Y の投影倍率、近面、対数深度の遠面
    float4 Albedo;
    float4 TowardLight;    // w: ビュー空間のワールド上方向 X
    float4 DirectLight;    // w: ビュー空間のワールド上方向 Y
    float4 AmbientLight;   // w: ビュー空間のワールド上方向 Z
    row_major float4x4 EyeToShadow;
    float4 ShadowSettings; // x: 正規化バイアス、負ならシャドウ無効。y: 面の素材（画像と接線）の有無。
    float4 HeightFog;      // 原点の密度、下端からの減衰、最大不透明度
    float4 HeightFogColor;
    float4 SkyRight;       // xyz: ビュー空間の R 軸、w: カメラ高度 (km)
    float4 SkyColor;
    float4 SkySun;
    float4 CloudLayer, CloudTrace, CloudOrigin, CloudAlbedo;
    float4 Material;       // x: 粗さ、y: metallic（素材の係数。画像の値を掛ける）
    float4 Emission;       // rgb: 画面の光の単位の発光。発光の画像の線形の色を掛ける
};

[[vk::binding(0, 0)]] ConstantBuffer<SceneObject> Object;
[[vk::binding(1, 0)]] Texture2D<float4> LogHdr;
[[vk::binding(2, 0)]] Texture2D<float> DirectionalShadow;

struct VirtualShadowData {
    row_major float4x4 WindowProjection;
    row_major float4x4 DetailProjection;
    float4 Settings; // 外側と詳細のバイアス、外側と詳細のグリッド幅
    float4 Tile;     // 物理グリッド幅、タイル幅、ページ幅、余白
    uint4 OuterSlots[9];
    uint4 DetailSlots[4];
};

struct VirtualPageData {
    row_major float4x4 EyeToPage;
};

[[vk::binding(3, 0)]] ConstantBuffer<VirtualShadowData> VirtualShadow;
[[vk::binding(4, 0)]] Texture2D<float> VirtualShadowAtlas;
// PortableLocalShadowPages.Packet の長さフィールドを除いた float4 レコード。
[[vk::binding(5, 0)]] StructuredBuffer<float4> LocalLightPacket;
[[vk::binding(6, 0)]] Texture2D<float> LocalShadowAtlas;
// 面の素材。基本色と発光は sRGB の形式なので標本は線形の値になる。法線と metallic・粗さ（G が粗さ、B が metallic）はそのままの値。
[[vk::binding(8, 0)]] Texture2D<float4> BaseColorImage;
[[vk::binding(9, 0)]] SamplerState SurfaceSampler;
[[vk::binding(10, 0)]] Texture2D<float4> NormalImage;
[[vk::binding(11, 0)]] Texture2D<float4> MetallicRoughnessImage;
[[vk::binding(12, 0)]] Texture2D<float4> EmissiveImage;
[[vk::push_constant]] ConstantBuffer<VirtualPageData> VirtualPage;

struct SceneVertex {
    [[vk::location(0)]] float3 Position : POSITION;
    [[vk::location(1)]] float3 Normal : NORMAL;
    [[vk::location(2)]] float2 Uv : TEXCOORD0;
    [[vk::location(3)]] float4 Tangent : TANGENT; // xyz: 接線、w: 従法線の符号
};

struct SceneFragment {
    float4 Clip : SV_Position;
    [[vk::location(0)]] float3 Eye : TEXCOORD0;
    [[vk::location(1)]] float3 Normal : TEXCOORD1;
    [[vk::location(2)]] float2 Uv : TEXCOORD2;
    [[vk::location(3)]] float4 Tangent : TEXCOORD3;
};

SceneFragment SceneVertexMain(SceneVertex input) {
    SceneFragment output;
    output.Eye = mul(float4(input.Position, 1.0), Object.ModelToEye).xyz;
    output.Normal = mul(float4(input.Normal, 0.0), Object.NormalToEye).xyz;
    output.Uv = input.Uv;
    // 接線は面に沿った向きなので、法線と違い姿勢の行列をそのまま掛ける。
    output.Tangent = float4(mul(float4(input.Tangent.xyz, 0.0), Object.ModelToEye).xyz, input.Tangent.w);
    output.Clip = float4(output.Eye.xy * Object.Lens.xy, output.Eye.z - Object.Lens.z, output.Eye.z);
    return output;
}

struct ScenePixel {
    float4 Color : SV_Target0;
    float Depth : SV_Depth;
};

float EncodeShadowDepth(float depth) {
    return log2(1.0 + saturate(depth));
}

float4 ShadowVertexMain(SceneVertex input) : SV_Position {
    float4 eye = mul(float4(input.Position, 1.0), Object.ModelToEye);
    return mul(eye, Object.EyeToShadow);
}

float4 VirtualShadowVertexMain(SceneVertex input) : SV_Position {
    float4 eye = mul(float4(input.Position, 1.0), Object.ModelToEye);
    return mul(eye, VirtualPage.EyeToPage);
}

float ShadowFragmentMain(float4 position : SV_Position) : SV_Depth {
    return EncodeShadowDepth(position.z);
}

float ReceiverShadowReference(int2 texelAddress, float2 texel, float receiverDepth, float2 depthPerTexel, float bias) {
    float depth = receiverDepth + dot(float2(texelAddress) - texel, depthPerTexel);
    // D16 の量子化差は、符号化後の 1 段階分の余裕を持たせる。
    return EncodeShadowDepth(depth - bias) - 1.0 / 65535.0;
}

float2 ShadowDepthPerTexel(float3 dx, float3 dy, float2 extent) {
    float determinant = dx.x * dy.y - dx.y * dy.x;
    if (!(abs(determinant) > 1e-12)) { return 0.0; }
    float2 depthPerNdc = float2(dx.z * dy.y - dy.z * dx.y, dx.x * dy.z - dy.x * dx.z) / determinant;
    return depthPerNdc * float2(2.0, -2.0) / extent;
}

float ShadowTap(int2 address, int2 end, float2 texel, float receiverDepth, float2 depthPerTexel) {
    int2 texelAddress = clamp(address, 0, end);
    float reference = ReceiverShadowReference(texelAddress, texel, receiverDepth, depthPerTexel, Object.ShadowSettings.x);
    return reference <= DirectionalShadow.Load(int3(texelAddress, 0)) ? 1.0 : 0.0;
}

float DirectionalVisibility(float4 clipPosition, float3 ndc, float3 dx, float3 dy) {
    if (Object.ShadowSettings.x < 0.0) { return 1.0; }
    if (clipPosition.w <= 0.0) { return 1.0; }
    if (any(abs(ndc.xy) > 1.0) || ndc.z < 0.0 || ndc.z > 1.0) { return 1.0; }

    // ShadowVertexMain の -fvk-invert-y と正の Vulkan ビューポートに対応する。
    float2 uv = ndc.xy * float2(0.5, -0.5) + 0.5;
    uint2 extent;
    DirectionalShadow.GetDimensions(extent.x, extent.y);
    float2 texel = uv * float2(extent) - 0.5;
    int2 origin = int2(floor(texel));
    float2 weight = frac(texel);
    int2 end = int2(extent) - 1;
    float2 depthPerTexel = ShadowDepthPerTexel(dx, dy, float2(extent));
    float tap00 = ShadowTap(origin, end, texel, ndc.z, depthPerTexel);
    float tap10 = ShadowTap(origin + int2(1, 0), end, texel, ndc.z, depthPerTexel);
    float tap01 = ShadowTap(origin + int2(0, 1), end, texel, ndc.z, depthPerTexel);
    float tap11 = ShadowTap(origin + int2(1, 1), end, texel, ndc.z, depthPerTexel);
    return lerp(lerp(tap00, tap10, weight.x), lerp(tap01, tap11, weight.x), weight.y);
}

uint VirtualSlotAt(int2 cell, int side, bool detail) {
    if (any(cell < 0) || any(cell >= side)) { return 0; }
    uint index = uint(cell.y * side + cell.x);
    if (detail) { return VirtualShadow.DetailSlots[index >> 2][index & 3u]; }
    return VirtualShadow.OuterSlots[index >> 2][index & 3u];
}

uint VirtualSlot(float4 clipPosition, float3 ndc, float2 page, int side, float bias, bool detail) {
    if (bias < 0.0 || clipPosition.w <= 0.0 || ndc.z < 0.0 || ndc.z > 1.0) { return 0; }
    if (any(page < 0.0) || any(page >= float(side))) { return 0; }
    return VirtualSlotAt(int2(page), side, detail);
}

float DetailWeight(float2 page, int side) {
    float2 local = frac(page);
    float2 edges = min(local, 1.0 - local) * VirtualShadow.Tile.z;
    if (min(edges.x, edges.y) >= 2.0) { return 1.0; }
    int2 cell = int2(page);
    float edge = 1.0;
    if (VirtualSlotAt(cell + int2(-1, 0), side, true) == 0) { edge = min(edge, local.x); }
    if (VirtualSlotAt(cell + int2(1, 0), side, true) == 0) { edge = min(edge, 1.0 - local.x); }
    if (VirtualSlotAt(cell + int2(0, -1), side, true) == 0) { edge = min(edge, local.y); }
    if (VirtualSlotAt(cell + int2(0, 1), side, true) == 0) { edge = min(edge, 1.0 - local.y); }
    return smoothstep(0.0, 2.0, edge * VirtualShadow.Tile.z);
}

float VirtualShadowTap(int2 address, int2 start, int2 end, float2 texel,
                       float receiverDepth, float2 depthPerTexel, float bias) {
    int2 texelAddress = clamp(address, start, end);
    float reference = ReceiverShadowReference(texelAddress, texel, receiverDepth, depthPerTexel, bias);
    return reference <= VirtualShadowAtlas.Load(int3(texelAddress, 0)) ? 1.0 : 0.0;
}

float SampleVirtualPage(float2 page, uint slot, int side, float3 ndc, float3 dx, float3 dy, float bias) {
    uint index = slot - 1;
    uint physicalSide = uint(VirtualShadow.Tile.x);
    int2 tile = int2(index % physicalSide, index / physicalSide) * int(VirtualShadow.Tile.y);
    float2 withinPage = frac(page);
    // ページ内の Y は -fvk-invert-y で反転する。ページ番号と物理タイル番号はそのまま使う。
    float2 texel = float2(tile) + VirtualShadow.Tile.w +
        float2(withinPage.x, 1.0 - withinPage.y) * VirtualShadow.Tile.z - 0.5;
    int2 origin = int2(floor(texel));
    int2 end = tile + int(VirtualShadow.Tile.y) - 1;
    float2 weight = frac(texel);
    float pageSpan = float(side) * VirtualShadow.Tile.z;
    float2 depthPerTexel = ShadowDepthPerTexel(dx, dy, float2(pageSpan, pageSpan));
    float tap00 = VirtualShadowTap(origin, tile, end, texel, ndc.z, depthPerTexel, bias);
    float tap10 = VirtualShadowTap(origin + int2(1, 0), tile, end, texel, ndc.z, depthPerTexel, bias);
    float tap01 = VirtualShadowTap(origin + int2(0, 1), tile, end, texel, ndc.z, depthPerTexel, bias);
    float tap11 = VirtualShadowTap(origin + int2(1, 1), tile, end, texel, ndc.z, depthPerTexel, bias);
    return lerp(lerp(tap00, tap10, weight.x), lerp(tap01, tap11, weight.x), weight.y);
}

int LocalPointFace(float3 direction) {
    float3 axis = abs(direction);
    if (axis.x >= axis.y && axis.x >= axis.z) { return direction.x >= 0.0 ? 0 : 1; }
    if (axis.y >= axis.z) { return direction.y >= 0.0 ? 2 : 3; }
    return direction.z >= 0.0 ? 4 : 5;
}

float LocalVisibility(float3 eye, float3 eyeDx, float3 eyeDy, int face, float bias, float4 header) {
    int firstRow = int(header.y) + face * 4;
    float4x4 projection = float4x4(LocalLightPacket[firstRow], LocalLightPacket[firstRow + 1],
                                    LocalLightPacket[firstRow + 2], LocalLightPacket[firstRow + 3]);
    float4 projected = mul(float4(eye, 1.0), projection);
    if (projected.w <= 0.0) { return 1.0; }
    float3 ndc = projected.xyz / projected.w;
    if (any(abs(ndc.xy) > 1.0) || ndc.z <= 0.0 || ndc.z >= 1.0) { return 1.0; }
    int side = int(header.w);
    float2 pagePosition = (ndc.xy * float2(0.5, -0.5) + 0.5) * header.w;
    int2 page = min(int2(pagePosition), side - 1);
    float4 rect = LocalLightPacket[int(header.z) + face * side * side + page.y * side + page.x];
    if (rect.x <= 0.0) { return 1.0; }

    uint2 extent;
    LocalShadowAtlas.GetDimensions(extent.x, extent.y);
    // ページ行とタイル内の行はともに上から数える。描画時に頂点の Y が反転する。
    float2 atlasPosition = (rect.zw + (pagePosition - float2(page)) * rect.xy) * float2(extent);
    int2 origin = min(int2(atlasPosition), int2(extent) - 1);
    float4 dx = mul(float4(eyeDx, 0.0), projection);
    float4 dy = mul(float4(eyeDy, 0.0), projection);
    float2 depthPerTexel = ShadowDepthPerTexel(dx.xyz - ndc * dx.w, dy.xyz - ndc * dy.w,
                                              header.w * rect.xy * float2(extent));
    float visibility = 0.0;
    [unroll] for (int y = -1; y <= 1; y++) {
        [unroll] for (int x = -1; x <= 1; x++) {
            int2 address = clamp(origin + int2(x, y), 0, int2(extent) - 1);
            float reference = ReceiverShadowReference(address, atlasPosition - 0.5, ndc.z, depthPerTexel, bias);
            visibility += reference <= LocalShadowAtlas.Load(int3(address, 0)) ? 1.0 : 0.0;
        }
    }
    return visibility / 9.0;
}

float3 LocalIrradiance(float3 eye, float3 eyeDx, float3 eyeDy, float3 normal) {
    float4 header = LocalLightPacket[0];
    float3 result = 0.0;
    for (int i = 0; i < int(header.x); i++) {
        int firstRow = 1 + i * 4;
        float4 source = LocalLightPacket[firstRow];
        float4 direction = LocalLightPacket[firstRow + 1];
        float4 radiance = LocalLightPacket[firstRow + 2];
        float4 shadow = LocalLightPacket[firstRow + 3];
        float3 delta = source.xyz - eye;
        float distanceSquared = dot(delta, delta);
        float rangeSquared = source.w * source.w;
        if (distanceSquared <= 1e-8 || distanceSquared >= rangeSquared) { continue; }
        float3 lightDirection = delta * rsqrt(distanceSquared);
        float cosine = max(dot(normal, lightDirection), 0.0);
        if (cosine <= 0.0) { continue; }
        bool spot = shadow.x > 0.0;
        float angular = 1.0;
        if (spot) {
            angular = saturate((dot(direction.xyz, -lightDirection) - radiance.w) / max(direction.w - radiance.w, 1e-5));
            angular *= angular;
            if (angular == 0.0) { continue; }
        }
        float ratio = distanceSquared / rangeSquared;
        float fade = 1.0 - ratio * ratio;
        float visibility = 1.0;
        if (shadow.y >= 0.0) {
            int face = int(shadow.y) + (spot ? 0 : LocalPointFace(-delta));
            visibility = LocalVisibility(eye, eyeDx, eyeDy, face, shadow.z, header);
        }
        result += radiance.rgb * (cosine * angular * fade * fade * visibility / max(distanceSquared, 1e-4));
    }
    return result;
}

float3 WorldUpInView() {
    return float3(Object.TowardLight.w, Object.DirectLight.w, Object.AmbientLight.w);
}

float3 ApplyHeightFog(float3 radiance, float verticalDistance, float distance) {
    if (Object.HeightFog.x <= 0.0) return radiance;
    float falloff = max(-127.0, Object.HeightFog.y * verticalDistance);
    float integral = 0.69314718;
    if (abs(falloff) > 1e-4) integral = (1.0 - exp2(-falloff)) / falloff;
    float transmission = max(1.0 - Object.HeightFog.z, exp2(-Object.HeightFog.x * integral * distance));
    return lerp(Object.HeightFogColor.rgb, radiance, transmission);
}

struct SurfaceSample {
    float3 Albedo;
    float3 Normal;
    float Roughness;
    float Metallic;
    float3 Emission;
};

// 面の素材を標本する。素材の有無は描画ごとに一様なので、微分は分岐の外で求めて SampleGrad に渡す。
SurfaceSample SampleSurface(SceneFragment input) {
    SurfaceSample surface;
    surface.Albedo = Object.Albedo.rgb;
    surface.Normal = normalize(input.Normal);
    surface.Roughness = Object.Material.x;
    surface.Metallic = Object.Material.y;
    surface.Emission = Object.Emission.rgb;
    float2 uvDx = ddx(input.Uv), uvDy = ddy(input.Uv);
    [branch] if (Object.ShadowSettings.y > 0.5) {
        surface.Albedo *= BaseColorImage.SampleGrad(SurfaceSampler, input.Uv, uvDx, uvDy).rgb;
        float4 packed = MetallicRoughnessImage.SampleGrad(SurfaceSampler, input.Uv, uvDx, uvDy);
        surface.Roughness *= packed.g;
        surface.Metallic *= packed.b;
        surface.Emission *= EmissiveImage.SampleGrad(SurfaceSampler, input.Uv, uvDx, uvDy).rgb;
        float3 normalSample = NormalImage.SampleGrad(SurfaceSampler, input.Uv, uvDx, uvDy).rgb * 2.0 - 1.0;
        // Windows の描画器と同じく、頂点の法線へ直交させた接線と符号付きの従法線で接空間を作る。接線が潰れた頂点は法線の画像を使わない。
        float3 tangent = input.Tangent.xyz - surface.Normal * dot(surface.Normal, input.Tangent.xyz);
        if (dot(tangent, tangent) > 1e-12 && dot(normalSample, normalSample) > 0.0) {
            float3 t = normalize(tangent);
            float3 b = cross(surface.Normal, t) * (input.Tangent.w >= 0.0 ? 1.0 : -1.0);
            float3 n = normalize(normalSample);
            surface.Normal = normalize(t * n.x + b * n.y + surface.Normal * n.z);
        }
    }
    surface.Roughness = clamp(surface.Roughness, 0.045, 1.0);
    surface.Metallic = saturate(surface.Metallic);
    return surface;
}

// 一様な環境光に対する鏡面反射の割合（Karis の解析的な近似）。f0 は垂直に見たときの反射率。
float3 EnvironmentSpecular(float3 f0, float roughness, float nDotV) {
    float4 r = roughness * float4(-1.0, -0.0275, -0.572, 0.022) + float4(1.0, 0.0425, 1.04, -0.04);
    float a004 = min(r.x * r.x, exp2(-9.28 * nDotV)) * r.x + r.y;
    float2 ab = float2(-1.04, 1.04) * a004 + r.zw;
    return f0 * ab.x + ab.y;
}

// DirectLight はランバートの 1/pi を含む。鏡面項はその単位に合わせて返す。
float3 DirectionalResponse(SurfaceSample surface, float3 view, float nDotL) {
    float3 halfVector = view + Object.TowardLight.xyz;
    float3 halfDirection = halfVector * rsqrt(max(dot(halfVector, halfVector), 1e-10));
    float nDotV = saturate(dot(surface.Normal, view)) + 1e-4;
    float nDotH = saturate(dot(surface.Normal, halfDirection));
    float vDotH = saturate(dot(view, halfDirection));
    float roughness2 = surface.Roughness * surface.Roughness;
    float alpha2 = roughness2 * roughness2;
    float nDotH2 = nDotH * nDotH;
    float denominator = (1.0 - nDotH2) + alpha2 * nDotH2;
    float distribution = alpha2 / (denominator * denominator);
    float viewVisibility = nDotL * sqrt(lerp(nDotV * nDotV, 1.0, alpha2));
    float lightVisibility = nDotV * sqrt(lerp(nDotL * nDotL, 1.0, alpha2));
    float smith = 0.5 / max(viewVisibility + lightVisibility, 1e-5);
    float3 f0 = lerp(0.04, surface.Albedo, surface.Metallic);
    float3 fresnel = f0 + (1.0 - f0) * pow(1.0 - vDotH, 5.0);
    float3 diffuse = (1.0 - fresnel) * (1.0 - surface.Metallic) * surface.Albedo;
    return diffuse + fresnel * (distribution * smith);
}

ScenePixel ShadeScene(SceneFragment input, SurfaceSample surface, float visibility, float3 localIrradiance) {
    float3 magnitude = abs(input.Eye);
    float largest = max(magnitude.x, max(magnitude.y, magnitude.z));
    // 広域座標では単精度の二乗和が範囲を超えるため、先に正規化する。
    float radius = largest > 1e18 ? largest * length(input.Eye / largest) : length(input.Eye);
    clip(Object.Lens.w - radius);

    float3 view = -input.Eye / max(radius, 1e-10);
    float cosine = saturate(dot(surface.Normal, Object.TowardLight.xyz));
    // 金属は拡散反射を持たない。環境からの光は反射の画像を持たないので、一様な環境光として鏡面反射も足す。
    float3 specular = EnvironmentSpecular(lerp(0.04, surface.Albedo, surface.Metallic), surface.Roughness,
                                          saturate(dot(surface.Normal, view)));
    float3 radiance = (surface.Albedo * (1.0 - surface.Metallic) + specular) * (Object.AmbientLight.rgb + localIrradiance)
        + surface.Emission;
    [branch] if (cosine > 0.0 && visibility > 0.0) {
        radiance += DirectionalResponse(surface, view, cosine) * Object.DirectLight.rgb * (cosine * visibility);
    }
    radiance = ApplyHeightFog(max(0.0, radiance), dot(input.Eye, WorldUpInView()), radius);
    ScenePixel output;
    output.Depth = log2(1.0 + radius) / log2(1.0 + Object.Lens.w);
    output.Color = float4(log2(1.0 + 256.0 * radiance), 1.0);
    return output;
}

ScenePixel SceneFragmentMain(SceneFragment input) {
    return ShadeScene(input, SampleSurface(input), 1.0, 0.0);
}

float CoarseVisibility(float3 eye) {
    float4 shadowClip = mul(float4(eye, 1.0), Object.EyeToShadow);
    float3 ndc = shadowClip.xyz / max(shadowClip.w, 1e-20);
    float3 dx = ddx(ndc);
    float3 dy = ddy(ndc);
    return DirectionalVisibility(shadowClip, ndc, dx, dy);
}

ScenePixel ShadowedSceneFragmentMain(SceneFragment input) {
    return ShadeScene(input, SampleSurface(input), CoarseVisibility(input.Eye), 0.0);
}

float VirtualDirectionalVisibility(float4 eye) {
    float4 coarseClip = mul(eye, Object.EyeToShadow);
    float4 outerClip = mul(eye, VirtualShadow.WindowProjection);
    float4 detailClip = mul(eye, VirtualShadow.DetailProjection);
    float3 coarse = coarseClip.xyz / max(coarseClip.w, 1e-20);
    float3 outer = outerClip.xyz / max(outerClip.w, 1e-20);
    float3 detail = detailClip.xyz / max(detailClip.w, 1e-20);
    float3 coarseDx = ddx(coarse), coarseDy = ddy(coarse);
    float3 outerDx = ddx(outer), outerDy = ddy(outer);
    float3 detailDx = ddx(detail), detailDy = ddy(detail);
    int outerSide = int(VirtualShadow.Settings.z);
    int detailSide = int(VirtualShadow.Settings.w);
    float outerBias = VirtualShadow.Settings.x;
    float detailBias = VirtualShadow.Settings.y;
    float2 outerPage = (outer.xy * 0.5 + 0.5) * float(outerSide);
    float2 detailPage = (detail.xy * 0.5 + 0.5) * float(detailSide);
    uint detailSlot = VirtualSlot(detailClip, detail, detailPage, detailSide, detailBias, true);
    float weight = detailSlot > 0 ? DetailWeight(detailPage, detailSide) : 0.0;
    float inner = 1.0, visibility = 1.0;
    if (weight > 0.0) {
        inner = SampleVirtualPage(detailPage, detailSlot, detailSide, detail, detailDx, detailDy, detailBias);
    }
    if (weight < 1.0) {
        uint outerSlot = VirtualSlot(outerClip, outer, outerPage, outerSide, outerBias, false);
        visibility = outerSlot > 0
            ? SampleVirtualPage(outerPage, outerSlot, outerSide, outer, outerDx, outerDy, outerBias)
            : DirectionalVisibility(coarseClip, coarse, coarseDx, coarseDy);
    }
    return lerp(visibility, inner, weight);
}

ScenePixel VirtualSceneFragmentMain(SceneFragment input) {
    return ShadeScene(input, SampleSurface(input), VirtualDirectionalVisibility(float4(input.Eye, 1.0)), 0.0);
}

ScenePixel LocalSceneFragmentMain(SceneFragment input) {
    float3 eyeDx = ddx(input.Eye), eyeDy = ddy(input.Eye);
    SurfaceSample surface = SampleSurface(input);
    return ShadeScene(input, surface, CoarseVisibility(input.Eye),
                      LocalIrradiance(input.Eye, eyeDx, eyeDy, surface.Normal));
}

ScenePixel VirtualLocalSceneFragmentMain(SceneFragment input) {
    float3 eyeDx = ddx(input.Eye), eyeDy = ddy(input.Eye);
    SurfaceSample surface = SampleSurface(input);
    return ShadeScene(input, surface, VirtualDirectionalVisibility(float4(input.Eye, 1.0)),
                      LocalIrradiance(input.Eye, eyeDx, eyeDy, surface.Normal));
}

struct DisplayFragment {
    float4 Clip : SV_Position;
    [[vk::location(0)]] float2 UV : TEXCOORD0;
};

DisplayFragment DisplayVertexMain(uint vertex : SV_VertexID) {
    float2 corner = float2((vertex << 1) & 2, vertex & 2);
    DisplayFragment output;
    output.Clip = float4(corner * 2.0 - 1.0, 0.0, 1.0);
    // 正の Vulkan ビューポートではクリップ座標の Y=-1 が画像の先頭行に対応する。
    output.UV = corner;
    return output;
}

DisplayFragment SkyVertexMain(uint vertex : SV_VertexID) {
    DisplayFragment output = DisplayVertexMain(vertex);
    output.Clip.z = 1.0;
    return output;
}

float CloudHash(float3 cell) {
    uint3 bits = asuint((int3)cell);
    uint h = bits.x * 1597334677u ^ bits.y * 3812015801u ^ bits.z * 2798796415u;
    h = (h ^ (h >> 16u)) * 2246822519u;
    return (h >> 8u) * (1.0 / 16777216.0);
}

float CloudNoise(float3 samplePosition) {
    float3 cell = floor(samplePosition), f = frac(samplePosition);
    float3 w = f * f * (3.0 - 2.0 * f);
    float nearLayer = lerp(lerp(CloudHash(cell), CloudHash(cell + float3(1,0,0)), w.x),
                           lerp(CloudHash(cell + float3(0,1,0)), CloudHash(cell + float3(1,1,0)), w.x), w.y);
    float farLayer = lerp(lerp(CloudHash(cell + float3(0,0,1)), CloudHash(cell + float3(1,0,1)), w.x),
                          lerp(CloudHash(cell + float3(0,1,1)), CloudHash(cell + float3(1,1,1)), w.x), w.y);
    return lerp(nearLayer, farLayer, w.z);
}

float3 TraceCloud(float3 ray, float3 background, float cosine, float sunUp) {
    float4 layer = Object.CloudLayer, trace = Object.CloudTrace;
    if (layer.z <= 0.0 || abs(ray.y) < 1e-4) return background;
    float altitude = Object.SkyRight.w;
    float2 roots = (float2(layer.x, layer.x + layer.y) - altitude) / ray.y;
    float start = max(0.0, min(roots.x, roots.y));
    float end = min(max(roots.x, roots.y), start + trace.y);
    if (end <= start || start > trace.x) return background;
    float stepKm = (end - start) / 8.0;
    float3 origin = float3(Object.CloudOrigin.x, altitude, Object.CloudOrigin.y);
    float g = Object.CloudOrigin.z;
    float phase = (1.0 - g * g) / pow(max(0.01, 1.0 + g * g - 2.0 * g * cosine), 1.5);
    float3 sunlight = Object.SkySun.rgb * max(0.0, sunUp) * (0.018 + 0.025 * phase);
    float3 ambient = Object.AmbientLight.rgb * (0.5 + Object.CloudOrigin.w);
    float3 scattered = 0.0;
    float transmission = 1.0;
    [loop] for (uint i = 0; i < 8; i++) {
        float3 p = origin + ray * (start + (i + 0.5) * stepKm);
        float height = saturate((p.y - layer.x) / layer.y);
        float body = smoothstep(0.0, 0.2, height) * (1.0 - smoothstep(0.6, 1.0, height));
        float noise = CloudNoise(p * (12.0 / trace.z) * float3(1,3,1));
        float density = max(0.0, noise - (0.5 - layer.w * 0.5)) * body * layer.z;
        float opacity = 1.0 - exp(-1000.0 * stepKm * density);
        float3 light = sunlight * (0.25 + 0.75 * height) + ambient * (1.0 - Object.CloudAlbedo.w * (1.0 - height));
        scattered += transmission * opacity * Object.CloudAlbedo.rgb * light;
        transmission *= 1.0 - opacity;
        if (transmission <= trace.w) break;
    }
    return background * transmission + scattered;
}

[earlydepthstencil]
float4 SkyFragmentMain(DisplayFragment input) : SV_Target0 {
    float2 screen = (2.0 * input.UV - 1.0) * float2(1.0, -1.0);
    float3 view = normalize(float3(screen / Object.Lens.xy, 1.0));
    float3 up = WorldUpInView(), right = Object.SkyRight.xyz;
    float3 ray = float3(dot(view, right), dot(view, up), dot(view, cross(right, up)));
    float sunUp = dot(up, Object.TowardLight.xyz);
    float cosine = dot(view, Object.TowardLight.xyz);
    float horizon = exp(-5.0 * abs(ray.y));
    float daylight = smoothstep(-0.16, 0.08, sunUp);
    float3 sky = Object.SkyColor.rgb * lerp(0.025, 1.0, daylight) * lerp(0.65, 1.55, horizon);
    float disk = smoothstep(0.999985, 0.999992, cosine) * step(0.0, sunUp) * step(0.0, ray.y);
    float aureole = pow(max(0.0, cosine), 12.0) * horizon * (1.0 - smoothstep(0.05, 0.35, sunUp));
    sky += Object.SkySun.rgb * (disk + daylight * aureole * float3(0.015, 0.005, 0.001));
    sky = TraceCloud(ray, sky, cosine, sunUp);
    sky = ApplyHeightFog(sky, ray.y * 1e6, 1e6);
    return float4(log2(1.0 + 256.0 * max(0.0, sky)), 0.0);
}

// LogHdr は RGBA16F、表示先は sRGB 形式を使用する。
float4 DisplayFragmentMain(DisplayFragment input) : SV_Target0 {
    uint2 extent;
    LogHdr.GetDimensions(extent.x, extent.y);
    uint2 texel = min(uint2(saturate(input.UV) * float2(extent)), extent - 1u);
    float3 encoded = LogHdr.Load(int3(int2(texel), 0)).rgb;
    float3 radiance = max(0.0, (exp2(encoded) - 1.0) / 256.0);
    return float4(radiance / (1.0 + radiance), 1.0);
}
