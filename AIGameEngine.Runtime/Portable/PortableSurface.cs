#if CGE_PLATFORM_BROWSER || CGE_ANDROID_VULKAN_SHADERS
using System.Numerics;
using AIGameEngine.Engine.Rendering;

namespace AIGameEngine.Runtime.Portable;

/// <summary>
/// ブラウザー（WebGPU）と Android Vulkan の面の素材。Windows の描画器と同じ 4 枚の画像を使う。基本色と発光は sRGB として読み、
/// 法線と metallic・粗さはそのままの値として読む（glTF と同じく G が粗さ、B が metallic）。画像を持たない欄は既定の画像で埋める。
/// 画像は内容のハッシュで GPU の資源を共有するので、元のモデルと切断した破片が同じ画像を何度も送らない。
/// </summary>
internal sealed record PortableSurface(RenderTextureResource BaseColor,RenderTextureResource Normal,RenderTextureResource MetallicRoughness,
    RenderTextureResource Emissive,Vector3 EmissiveNits){
    /// <summary>素材が画像も発光も持たなければ null（画像を引かない描画で足りる）。</summary>
    internal static PortableSurface? From(in StageMaterialCreateInfo Material){
        var BaseColor=Material.BaseColorTexture??RenderMaterialDefaults.White;
        var Normal=Material.NormalTexture??RenderMaterialDefaults.FlatNormal;
        var MetallicRoughness=Material.MetallicRoughnessTexture??RenderMaterialDefaults.White;
        var Emissive=Material.EmissiveTexture??RenderMaterialDefaults.White;
        var Nits=Material.EmissiveNits;
        if(!float.IsFinite(Nits.X)||!float.IsFinite(Nits.Y)||!float.IsFinite(Nits.Z)){Nits=Vector3.Zero;}
        Nits=Vector3.Max(Nits,Vector3.Zero);
        if(IsUniform(BaseColor,RenderMaterialDefaults.White)&&IsUniform(Normal,RenderMaterialDefaults.FlatNormal)
            &&IsUniform(MetallicRoughness,RenderMaterialDefaults.White)&&Nits==Vector3.Zero){
            return null;
        }
        return new(BaseColor,Normal,MetallicRoughness,Emissive,Nits);
    }

    private static bool IsUniform(RenderTextureResource Texture,RenderTextureResource Default)=>
        ReferenceEquals(Texture,Default)||Texture.Width==1&&Texture.Height==1&&Texture.Pixels.SequenceEqual(Default.Pixels);

    /// <summary>
    /// メッシュの頂点ごとの接線。xyz は接線、w は従法線の符号。接線の数が頂点の数と合わないメッシュは、Windows の描画器
    /// （<c>RenderServer</c>）と同じく法線と垂直な任意の接線で補う。法線の画像が平らなら見た目は変わらない。
    /// </summary>
    internal static Vector4 Tangent(in StageMeshCreateInfo Mesh,int Vertex){
        if(Mesh.Tangents.Count==Mesh.Positions.Count){return Mesh.Tangents[Vertex];}
        return StageMeshGeometry.ArbitraryTangentFor(Mesh.Normals[Vertex]);
    }

    /// <summary>
    /// 発光の輝度（nit）を Portable の光の単位へ換算する係数（露出を掛ける前）。Portable は太陽の照度 E（lux）から、白い拡散面の明るさを
    /// 0.64·clamp(E/6, 0, 4) とする（物理的には E/π nit）。同じ比で発光を換算すると、発光する面と日の当たる白い面の明るさの比が Windows と同じになる。
    /// E が 24 lux 以下（太陽がない場面も含む）は比が一定なので、照度 0 の夜でも発光は消えない。Unreal Filmic の表示では太陽を E/π のまま使うので 1。
    /// </summary>
    internal static float EmissiveScale(bool Filmic,float? Lux){
        const float LinearScale=.64f*MathF.PI/6f,LinearLimitLux=24f;
        if(Filmic){return 1f;}
        if(Lux is float Value&&float.IsFinite(Value)&&Value>LinearLimitLux){
            return LinearScale*LinearLimitLux/Value;
        }
        return LinearScale;
    }
}
#endif
