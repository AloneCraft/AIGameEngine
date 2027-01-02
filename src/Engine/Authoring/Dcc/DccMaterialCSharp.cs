using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccMaskSource{
    Uniform,
    Curvature,
    AmbientOcclusion,
    UpNormal
}

public sealed record DccMaterialLayer(
    string Name,
    Vector3 BaseLinearColor,
    float Roughness,
    float Metallic,
    Vector3 EmissiveLinear,
    DccMaskSource MaskSource,
    float Opacity);

public sealed class DccMaterialRecipe{
    public const string Folder="Assets/Materials";
    public const string Suffix=".matlayers.json";

    public required string Name{get;set;}
    public string PhysicsMaterialTag{get;set;}="Default";
    public string AudioMaterialTag{get;set;}="Default";
    /// <summary>影の塗り分け。0 はなめらか、2 は明るい所と影、3 はもっと濃い影も足す。</summary>
    public int ToonSteps{get;set;}
    public List<DccMaterialLayer> Layers{get;set;}=[];

    public string ToJson()=>JsonSerializer.Serialize(this,DccShapeJsonContext.Default.DccMaterialRecipe);

    public static DccMaterialRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        var Recipe=JsonSerializer.Deserialize(Json,DccShapeJsonContext.Default.DccMaterialRecipe)
            ??throw new InvalidDataException(T("材質の編集データではありません。","This is not material edit data.","No son datos de edición de un material.","不是材质的编辑数据。","머티리얼 편집 데이터가 아닙니다."));
        if(Recipe.Layers.Count==0){throw new InvalidDataException(T("材質の層が 1 つもありません。","The material has no layers.","El material no tiene ninguna capa.","材质中一个图层也没有。","머티리얼에 레이어가 하나도 없습니다."));}
        return Recipe;
    }
}

public readonly record struct DccSurfaceSample(float Curvature,float AmbientOcclusion,Vector3 WorldNormal);

public readonly record struct DccEvaluatedSurface(Vector3 LinearColor,float Roughness,float Metallic,Vector3 EmissiveLinear);

public sealed record DccCompiledMaterialShaders(string StructureHash,string Hlsl,string Wgsl,string Glsl);

public static class DccMaterialCompiler{
    public static DccEvaluatedSurface EvaluateCpu(DccMaterialRecipe Recipe,DccSurfaceSample Sample){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Color=new Vector3(0.5f,0.5f,0.5f);
        var Roughness=0.5f;
        var Metallic=0.0f;
        var Emissive=Vector3.Zero;
        for(var Index=0;Index<Recipe.Layers.Count;Index++){
            var Layer=Recipe.Layers[Index];
            var Mask=EvaluateMask(Layer.MaskSource,Sample);
            var Weight=Math.Clamp(Mask*Layer.Opacity,0f,1f);
            if(Index==0&&Layer.MaskSource==DccMaskSource.Uniform){
                Color=Layer.BaseLinearColor;
                Roughness=Layer.Roughness;
                Metallic=Layer.Metallic;
                Emissive=Layer.EmissiveLinear;
            }else{
                Color=Vector3.Lerp(Color,Layer.BaseLinearColor,Weight);
                Roughness=Roughness+(Layer.Roughness-Roughness)*Weight;
                Metallic=Metallic+(Layer.Metallic-Metallic)*Weight;
                Emissive=Vector3.Lerp(Emissive,Layer.EmissiveLinear,Weight);
            }
        }
        return new DccEvaluatedSurface(Color,Math.Clamp(Roughness,0f,1f),Math.Clamp(Metallic,0f,1f),Emissive);
    }

    public static DccCompiledMaterialShaders Compile(DccMaterialRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Signature=new StringBuilder();
        Signature.Append("toon:").Append(Recipe.ToonSteps).Append(';');
        for(var Index=0;Index<Recipe.Layers.Count;Index++){
            Signature.Append(Index).Append(':').Append(Recipe.Layers[Index].MaskSource).Append(';');
        }
        var StructureHash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Signature.ToString())));
        var LayerCount=Math.Max(Recipe.Layers.Count,1);
        return new DccCompiledMaterialShaders(
            StructureHash,
            EmitHlsl(Recipe,LayerCount),
            EmitWgsl(Recipe,LayerCount),
            EmitGlsl(Recipe,LayerCount));
    }

    /// <summary>
    /// 層を重ねる計算を、ゲームの材質として書き出す。角と、くぼみは、画面の中で面の向きがどう変わるかから求める。
    /// 平らな面どうしが直角に合わさる角のように、面の向きが急に変わる所には出ない。
    /// </summary>
    public static DccSurfaceProgram BuildSurface(DccMaterialRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Writer=new DccSurfaceWriter("//@lighting Lit\n");
        Writer.Line("float bend=LayerBend(m);");
        Writer.Line("float3 color=0.5;");
        Writer.Line("float3 light=0.0;");
        Writer.Line("float2 finish=float2(0.5,0.0);");
        for(var Index=0;Index<Recipe.Layers.Count;Index++){
            var Layer=Recipe.Layers[Index];
            var Color=Writer.Color("LayerColor"+Index,Layer.BaseLinearColor);
            var Glow=Writer.Color("LayerGlow"+Index,Layer.EmissiveLinear);
            var Finish=Writer.Value("LayerFinish"+Index,Layer.Roughness,Layer.Metallic,Layer.Opacity);
            var Weight="weight"+Index;
            if(Index==0&&Layer.MaskSource==DccMaskSource.Uniform){Writer.Line($"float {Weight}=1.0;");}
            else{Writer.Line($"float {Weight}=saturate({SurfaceMask(Layer.MaskSource)}*{Finish}.z);");}
            Writer.Line($"color=lerp(color,{Color},{Weight});");
            Writer.Line($"light=lerp(light,{Glow},{Weight});");
            Writer.Line($"finish=lerp(finish,{Finish}.xy,{Weight});");
        }
        Writer.Line("o.BaseColor=saturate(color);");
        Writer.Line("o.Roughness=saturate(finish.x);");
        Writer.Line("o.Metallic=saturate(finish.y);");
        Writer.Line("o.Emissive=light;");
        return Writer.Build("""
            // 面の曲がり（1/m）。ふくらんだ所は正、くぼんだ所は負。
            float LayerBend(MaterialInputs m){
                float3 placeX=ddx(m.WorldPosition);
                float3 placeY=ddy(m.WorldPosition);
                float turn=dot(ddx(m.Normal),placeX)+dot(ddy(m.Normal),placeY);
                return turn/max(dot(placeX,placeX)+dot(placeY,placeY),1e-10);
            }

            """.Replace("\r\n","\n",StringComparison.Ordinal));
    }

    private static string SurfaceMask(DccMaskSource Source)=>Source switch{
        DccMaskSource.Uniform=>"1.0",
        DccMaskSource.Curvature=>"saturate(bend*0.25)",
        DccMaskSource.AmbientOcclusion=>"saturate(-bend*0.25)",
        DccMaskSource.UpNormal=>"saturate(m.Normal.y)",
        _=>throw new ArgumentOutOfRangeException(nameof(Source))
    };

    private static float EvaluateMask(DccMaskSource Source,DccSurfaceSample Sample){
        return Source switch{
            DccMaskSource.Uniform=>1f,
            DccMaskSource.Curvature=>Math.Clamp(Sample.Curvature,0f,1f),
            DccMaskSource.AmbientOcclusion=>Math.Clamp(1f-Sample.AmbientOcclusion,0f,1f),
            DccMaskSource.UpNormal=>Math.Clamp(Sample.WorldNormal.Y,0f,1f),
            _=>0f
        };
    }

    private static string EmitHlsl(DccMaterialRecipe Recipe,int LayerCount){
        var Sb=new StringBuilder();
        Sb.AppendLine($"cbuffer MaterialParams {{ float4 LayerColor[{LayerCount}]; float4 LayerProps[{LayerCount}]; }};");
        Sb.AppendLine("float3 EvaluateSurface(float curvature, float ao, float3 worldNormal){");
        Sb.AppendLine("    float3 color = LayerColor[0].rgb;");
        for(var Index=1;Index<Recipe.Layers.Count;Index++){
            var MaskExpr=HlslMask(Recipe.Layers[Index].MaskSource);
            Sb.AppendLine($"    color = lerp(color, LayerColor[{Index}].rgb, saturate(({MaskExpr}) * LayerProps[{Index}].z));");
        }
        Sb.AppendLine("    return color;");
        Sb.AppendLine("}");
        return Sb.ToString();
    }

    private static string EmitWgsl(DccMaterialRecipe Recipe,int LayerCount){
        var Sb=new StringBuilder();
        Sb.AppendLine($"struct MaterialParams {{ layer_color: array<vec4<f32>, {LayerCount}>, layer_props: array<vec4<f32>, {LayerCount}> }};");
        Sb.AppendLine("@group(1) @binding(0) var<uniform> params: MaterialParams;");
        Sb.AppendLine("fn evaluate_surface(curvature: f32, ao: f32, world_normal: vec3<f32>) -> vec3<f32> {");
        Sb.AppendLine("    var color: vec3<f32> = params.layer_color[0].rgb;");
        for(var Index=1;Index<Recipe.Layers.Count;Index++){
            var MaskExpr=WgslMask(Recipe.Layers[Index].MaskSource);
            Sb.AppendLine($"    color = mix(color, params.layer_color[{Index}].rgb, clamp(({MaskExpr}) * params.layer_props[{Index}].z, 0.0, 1.0));");
        }
        Sb.AppendLine("    return color;");
        Sb.AppendLine("}");
        return Sb.ToString();
    }

    private static string EmitGlsl(DccMaterialRecipe Recipe,int LayerCount){
        var Sb=new StringBuilder();
        Sb.AppendLine("#version 310 es");
        Sb.AppendLine($"uniform vec4 uLayerColor[{LayerCount}];");
        Sb.AppendLine($"uniform vec4 uLayerProps[{LayerCount}];");
        Sb.AppendLine("vec3 evaluate_surface(float curvature, float ao, vec3 worldNormal){");
        Sb.AppendLine("    vec3 color = uLayerColor[0].rgb;");
        for(var Index=1;Index<Recipe.Layers.Count;Index++){
            var MaskExpr=GlslMask(Recipe.Layers[Index].MaskSource);
            Sb.AppendLine($"    color = mix(color, uLayerColor[{Index}].rgb, clamp(({MaskExpr}) * uLayerProps[{Index}].z, 0.0, 1.0));");
        }
        Sb.AppendLine("    return color;");
        Sb.AppendLine("}");
        return Sb.ToString();
    }

    private static string HlslMask(DccMaskSource Source)=>Source switch{
        DccMaskSource.Uniform=>"1.0",
        DccMaskSource.Curvature=>"saturate(curvature)",
        DccMaskSource.AmbientOcclusion=>"saturate(1.0 - ao)",
        DccMaskSource.UpNormal=>"saturate(worldNormal.y)",
        _=>"0.0"
    };

    private static string WgslMask(DccMaskSource Source)=>Source switch{
        DccMaskSource.Uniform=>"1.0",
        DccMaskSource.Curvature=>"clamp(curvature, 0.0, 1.0)",
        DccMaskSource.AmbientOcclusion=>"clamp(1.0 - ao, 0.0, 1.0)",
        DccMaskSource.UpNormal=>"clamp(world_normal.y, 0.0, 1.0)",
        _=>"0.0"
    };

    private static string GlslMask(DccMaskSource Source)=>Source switch{
        DccMaskSource.Uniform=>"1.0",
        DccMaskSource.Curvature=>"clamp(curvature, 0.0, 1.0)",
        DccMaskSource.AmbientOcclusion=>"clamp(1.0 - ao, 0.0, 1.0)",
        DccMaskSource.UpNormal=>"clamp(worldNormal.y, 0.0, 1.0)",
        _=>"0.0"
    };
}
