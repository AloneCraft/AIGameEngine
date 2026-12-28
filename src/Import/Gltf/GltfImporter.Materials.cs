using AIGameEngine.Lighting;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using SharpGLTF.Schema2;

namespace AIGameEngine.Import.Gltf;

public static partial class GltfImporter {
    private static int GetOrAddDefaultMaterial(List<ImportedPbrMaterial>Materials,Dictionary<Material,int>MaterialIndexByGltfMaterial){
        // ここでは特別な番兵値を使わずにnullをキーとして扱う。実際に読み込むコンテンツでMaterialのない
        // プリミティブはまれなので、Dictionary<Material?,int>を使う価値はない。
        // Materialは参照型だが、SharpGLTFがボックス化された「nullキー」インスタンスを渡すこともない。
        for(var I=0;I<Materials.Count;I++){
            ImportedPbrMaterial Candidate=Materials[I];
            if(Candidate is { BaseColorTextureBytes:null,NormalTextureBytes:null,MetallicRoughnessTextureBytes:null }
                &&Candidate.BaseColorFactor==new Vector4(1f,1f,1f,1f)){
                return I;
            }
        }

        Materials.Add(new ImportedPbrMaterial {
            BaseColorFactor=new Vector4(1f,1f,1f,1f),
            MetallicFactor=1f,
            RoughnessFactor=1f,
        });
        return Materials.Count-1;
    }

    private static ImportedPbrMaterial ImportMaterial(Material Material,GltfImportOptions Options,List<GltfImportDiagnostic>Diagnostics){
        MaterialChannel?BaseColorChannel=Material.FindChannel("BaseColor");
        MaterialChannel?NormalChannel=Material.FindChannel("Normal");
        MaterialChannel?MetallicRoughnessChannel=Material.FindChannel("MetallicRoughness");
        MaterialChannel?EmissiveChannel=Material.FindChannel("Emissive");
        var Context=$"material '{Material.Name??"(unnamed)"}'";

        Vector3 EmissiveFactor=EmissiveChannel is { Color: var EmissiveColor }
            ?new Vector3(EmissiveColor.X,EmissiveColor.Y,EmissiveColor.Z)
            :Vector3.Zero;
        var EmissiveStrength=EmissiveChannel?.GetFactor("EmissiveStrength")??1f;
        byte[]?EmissiveTextureBytes=ExtractTextureBytes(EmissiveChannel,Diagnostics,Context);
        float EmissiveTextureLuminanceScale=EmissiveTextureLuminance.CalculateOrIdentity(EmissiveTextureBytes);

        return new ImportedPbrMaterial {
            BaseColorFactor=BaseColorChannel?.Color??new Vector4(1f,1f,1f,1f),
            MetallicFactor=MetallicRoughnessChannel?.GetFactor("MetallicFactor")??1f,
            RoughnessFactor=MetallicRoughnessChannel?.GetFactor("RoughnessFactor")??1f,
            EmissiveFactor=EmissiveFactor,
            EmissiveStrength=EmissiveStrength,
            EmissiveNits=EmissiveFactor*EmissiveStrength*Options.EmissiveNitsPerUnit,
            BaseColorTextureBytes=ExtractTextureBytes(BaseColorChannel,Diagnostics,Context),
            NormalTextureBytes=ExtractTextureBytes(NormalChannel,Diagnostics,Context),
            MetallicRoughnessTextureBytes=ExtractTextureBytes(MetallicRoughnessChannel,Diagnostics,Context),
            EmissiveTextureLuminanceScale=EmissiveTextureLuminanceScale,
            EmissiveTextureBytes=EmissiveTextureBytes,
            WorldGrid=ReadWorldGrid(Material,Diagnostics,Context),
        };
    }

    /// <summary>
    /// <c>extras.CGE_world_grid</c>を読み取る。不正なグリッドは報告したうえで除外し、マテリアルは任意のパターンを描画せず、
    /// 単色のベースサーフェス色へフォールバックする。
    /// </summary>
    private static ImportedWorldGrid?ReadWorldGrid(Material Material,List<GltfImportDiagnostic>Diagnostics,string Context){
        if(Material.Extras is not JsonObject Extras||!Extras.TryGetPropertyValue(ImportedWorldGrid.ExtrasKey,out var Node)){
            return null;
        }
        try {
            if(Node is not JsonObject Grid){
                throw new FormatException("it must be an object");
            }
            var GridSizeMeters=Grid["gridSizeMeters"]?.GetValue<float>()??throw new FormatException("gridSizeMeters is missing");
            var SubGridDivisions=Grid["subGridDivisions"]?.GetValue<int>()??throw new FormatException("subGridDivisions is missing");
            var WireHalfWidth=Grid["wireHalfWidth"]?.GetValue<float>()??throw new FormatException("wireHalfWidth is missing");
            var GridColor=ReadColor(Grid,"gridColor");
            var SubGridColor=ReadColor(Grid,"subGridColor");
            if(!float.IsFinite(GridSizeMeters)||GridSizeMeters<=0f){
                throw new FormatException("gridSizeMeters must be a positive number");
            }
            if(SubGridDivisions<1){
                throw new FormatException("subGridDivisions must be at least 1");
            }
            if(!float.IsFinite(WireHalfWidth)||WireHalfWidth<=0f||WireHalfWidth>=0.5f){
                throw new FormatException("wireHalfWidth must be greater than 0 and less than 0.5");
            }
            return new ImportedWorldGrid(GridSizeMeters,SubGridDivisions,WireHalfWidth,GridColor,SubGridColor);
        } catch(Exception Ex) when(Ex is FormatException or InvalidOperationException or JsonException){
            Diagnostics.Add(new GltfImportDiagnostic(GltfImportDiagnosticSeverity.Warning,
                $"'{Context}': {ImportedWorldGrid.ExtrasKey} is invalid ({Ex.Message}); the material is imported without a world grid."));
            return null;
        }
    }

    private static Vector3 ReadColor(JsonObject Grid,string Name){
        if(Grid[Name] is not JsonArray Values||Values.Count!=3){
            throw new FormatException($"{Name} must be three numbers");
        }
        var Color=new Vector3(Values[0]!.GetValue<float>(),Values[1]!.GetValue<float>(),Values[2]!.GetValue<float>());
        if(!float.IsFinite(Color.X)||!float.IsFinite(Color.Y)||!float.IsFinite(Color.Z)||Color.X<0f||Color.Y<0f||Color.Z<0f){
            throw new FormatException($"{Name} must be finite and not negative");
        }
        return Color;
    }

    /// <summary>
    /// エンジンは頂点ごとにUVセットを1つだけ持つため、インポート時にKHR_texture_transformをTEXCOORD_0へ焼き込む。
    /// ベースカラーのテクスチャがある場合はその変換を採用し、ない場合は最初に見つかったテクスチャチャンネルの変換を採用する。
    /// 変換が異なるチャンネルは報告する。異なるマッピングでサンプリングされるためである。
    /// </summary>
    private static GltfUvTransform?ResolveUvTransform(Material?Material,List<GltfImportDiagnostic>Diagnostics,string Context){
        if(Material is null){
            return null;
        }
        MaterialChannel[]Textured=[.. new[]{"BaseColor","Normal","MetallicRoughness","Emissive","Occlusion"}
            .Select(Material.FindChannel).Where(static Channel=>Channel?.Texture is not null&&Channel.Value.TextureCoordinate==0).Select(static Channel=>Channel!.Value)];
        if(Textured.Length==0){
            return null;
        }
        GltfUvTransform?Transform=ToUvTransform(Textured[0]);
        foreach(MaterialChannel Channel in Textured.Skip(1)){
            if(ToUvTransform(Channel)!=Transform){
                Diagnostics.Add(new GltfImportDiagnostic(GltfImportDiagnosticSeverity.Warning,
                    $"'{Context}': the {Channel.Key} texture's KHR_texture_transform differs from the {Textured[0].Key} texture's; it is sampled with the {Textured[0].Key} mapping because meshes carry one UV set."));
            }
        }
        return Transform;
    }

    private static GltfUvTransform?ToUvTransform(MaterialChannel Channel)=>
        Channel.TextureTransform is TextureTransform Transform
            ?new GltfUvTransform(Transform.Offset,Transform.Scale,Transform.Rotation)
            :null;

    private static void ApplyUvTransform(Vector2[]?Uvs,bool UvsUsable,GltfUvTransform?Transform){
        if(!UvsUsable||Uvs is null||Transform is not GltfUvTransform Value){
            return;
        }
        for(var I=0;I<Uvs.Length;I++){
            Uvs[I]=Value.Apply(Uvs[I]);
        }
    }

    /// <summary>
    /// チャンネルのテクスチャのエンコード済みバイト列。エンジンは各テクスチャを頂点の単一UVセットでサンプリングするため、
    /// 別のセットに割り当てられたテクスチャ（<c>texCoord</c>が0より大きいもの）は報告して除外する。
    /// 誤った座標でサンプリングされるのを防ぐためである。
    /// </summary>
    private static byte[]?ExtractTextureBytes(MaterialChannel?Channel,List<GltfImportDiagnostic>Diagnostics,string Context){
        if(Channel?.Texture?.PrimaryImage is not Image Image){
            return null;
        }
        if(Channel.Value.TextureCoordinate!=0){
            Diagnostics.Add(new GltfImportDiagnostic(GltfImportDiagnosticSeverity.Warning,
                $"'{Context}': the {Channel.Value.Key} texture uses TEXCOORD_{Channel.Value.TextureCoordinate}, but meshes carry one UV set (TEXCOORD_0); the texture is ignored."));
            return null;
        }
        return Image.Content.Content.ToArray();
    }

    private static ImportedLight ImportLight(PunctualLight Light){
        var Color=new LinearLightColor(Light.Color.X,Light.Color.Y,Light.Color.Z);
        LightRange? Range=Light.Range is float Distance&&float.IsFinite(Distance)?new LightRange(Distance):null;
        return Light.LightType switch {
            PunctualLightType.Directional=>new ImportedDirectionalLight(Color,new Illuminance(Light.Intensity)),
            PunctualLightType.Point=>new ImportedPointLight(Color,new LuminousIntensity(Light.Intensity),Range),
            PunctualLightType.Spot=>new ImportedSpotLight(Color,new LuminousIntensity(Light.Intensity),Range,new ImportedSpotCone(Light.InnerConeAngle,Light.OuterConeAngle)),
            _=>throw new NotSupportedException("Unsupported punctual light kind."),
        };
    }

    /// <summary>
    /// 単一のglTFプリミティブから描画可能なジオメトリを構築する。<see cref="Import(string)"/>と同じNORMAL／TEXCOORD_0欠落時の補完に加え、TANGENTも生成す
    /// る（単一メッシュのプレビュー経路では不要）。POSITIONまたは三角形データが完全にない場合に限り、診断とともにnullを返す。
    /// </summary>
}
