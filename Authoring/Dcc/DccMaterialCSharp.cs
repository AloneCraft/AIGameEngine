using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace AIGameEngine.Authoring.Dcc;

public enum DccMaskSource {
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

public sealed class DccMaterialRecipe {
    public required string Name { get; set; }
    public string PhysicsMaterialTag { get; set; }="Default";
    public string AudioMaterialTag { get; set; }="Default";
    public int ToonSteps { get; set; }
    public List<DccMaterialLayer> Layers { get; set; }=[];
}

public readonly record struct DccSurfaceSample(float Curvature,float AmbientOcclusion,Vector3 WorldNormal);

public readonly record struct DccEvaluatedSurface(Vector3 LinearColor,float Roughness,float Metallic,Vector3 EmissiveLinear);

public sealed record DccCompiledMaterialShaders(string StructureHash,string Hlsl,string Wgsl,string Glsl);

public static class DccMaterialCompiler {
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
