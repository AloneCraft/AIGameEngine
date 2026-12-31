using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// ビジュアル・シェーダーグラフのノード種別。
/// 線形 HDR 空間で評価され、WGSL / HLSL / GLSL へ自動コンパイルされる。
/// </summary>
public enum DccShaderNodeKind{
    ColorConstant,
    Fresnel,
    SimplexNoise,
    TimeScroll,
    GradientRamp,
    Multiply,
    Add,
    Lerp,
    MasterOutput
}

/// <summary>
/// シェーダーグラフ上の 1 ノード（位置・種別・パラメータ）。
/// </summary>
public sealed class DccShaderNode{
    public required string Id{get;set;}
    public required string Title{get;set;}
    public DccShaderNodeKind Kind{get;set;}
    public float X{get;set;}
    public float Y{get;set;}
    public float R{get;set;}=1f;
    public float G{get;set;}=1f;
    public float B{get;set;}=1f;
    public float SecondaryR{get;set;}=0.1f;
    public float SecondaryG{get;set;}=0.1f;
    public float SecondaryB{get;set;}=0.15f;
    public float ParamA{get;set;}=2.0f;
    public float ParamB{get;set;}=1.0f;
}

/// <summary>
/// ノード間の接続（出力ノード → 入力ノードのソケット）。
/// </summary>
public sealed record DccShaderConnection(string FromNodeId,string ToNodeId,string ToInput);

/// <summary>
/// ビジュアル・シェーダーノードグラフのレシピ（JSON 永続化・AOT 対応）。
/// </summary>
public sealed class DccShaderGraphRecipe{
    public required string Name{get;set;}
    public string Preset{get;set;}="HologramEnergy";
    public string PhysicsMaterialTag{get;set;}="Default";
    public string AudioMaterialTag{get;set;}="Default";
    public float BaseRoughness{get;set;}=0.35f;
    public float BaseMetallic{get;set;}=0.15f;
    public float EmissiveBoost{get;set;}=1.4f;
    public List<DccShaderNode> Nodes{get;set;}=[];
    public List<DccShaderConnection> Connections{get;set;}=[];

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccShaderGraphRecipe);

    public static DccShaderGraphRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccShaderGraphRecipe)
            ??throw new InvalidOperationException("シェーダーグラフレシピの読み込みに失敗しました。");
    }

    public static DccShaderGraphRecipe CreatePreset(string PresetName,string? AssetName=null){
        var Key=(PresetName??"").Trim().ToLowerInvariant();
        return Key switch{
            "lava" or "magma" or "lavamagma" or "溶岩"=>new DccShaderGraphRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"LavaMagma":AssetName,
                Preset="LavaMagma",
                PhysicsMaterialTag="Stone",
                AudioMaterialTag="Stone",
                BaseRoughness=0.68f,
                BaseMetallic=0.05f,
                EmissiveBoost=2.2f,
                Nodes=[
                    new DccShaderNode{Id="time",Title="時間スクロール",Kind=DccShaderNodeKind.TimeScroll,X=40,Y=50,ParamA=0.22f,ParamB=-0.14f},
                    new DccShaderNode{Id="noise",Title="マグマノイズ",Kind=DccShaderNodeKind.SimplexNoise,X=230,Y=50,ParamA=5.5f,ParamB=3.0f},
                    new DccShaderNode{Id="grad",Title="黒曜石→溶岩",Kind=DccShaderNodeKind.GradientRamp,X=420,Y=50,R=0.08f,G=0.06f,B=0.07f,SecondaryR=1.85f,SecondaryG=0.42f,SecondaryB=0.06f},
                    new DccShaderNode{Id="fresnel",Title="熱縁フレネル",Kind=DccShaderNodeKind.Fresnel,X=230,Y=190,R=1.6f,G=0.55f,B=0.12f,ParamA=2.8f,ParamB=0.85f},
                    new DccShaderNode{Id="master",Title="マスター出力",Kind=DccShaderNodeKind.MasterOutput,X=620,Y=110}
                ],
                Connections=[
                    new("time","noise","UV"),
                    new("noise","grad","Factor"),
                    new("grad","master","BaseColor"),
                    new("fresnel","master","Emissive")
                ]
            },
            "water" or "ripple" or "waterripple" or "水面"=>new DccShaderGraphRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"WaterRipple":AssetName,
                Preset="WaterRipple",
                PhysicsMaterialTag="Water",
                AudioMaterialTag="Water",
                BaseRoughness=0.08f,
                BaseMetallic=0.02f,
                EmissiveBoost=0.5f,
                Nodes=[
                    new DccShaderNode{Id="time",Title="波紋スクロール",Kind=DccShaderNodeKind.TimeScroll,X=40,Y=50,ParamA=0.45f,ParamB=0.30f},
                    new DccShaderNode{Id="noise",Title="さざ波ノイズ",Kind=DccShaderNodeKind.SimplexNoise,X=230,Y=50,ParamA=7.0f,ParamB=2.0f},
                    new DccShaderNode{Id="grad",Title="深水→浅瀬",Kind=DccShaderNodeKind.GradientRamp,X=420,Y=50,R=0.05f,G=0.22f,B=0.48f,SecondaryR=0.28f,SecondaryG=0.76f,SecondaryB=0.88f},
                    new DccShaderNode{Id="fresnel",Title="水面反射フレネル",Kind=DccShaderNodeKind.Fresnel,X=230,Y=190,R=0.72f,G=0.92f,B=1.0f,ParamA=3.5f,ParamB=0.9f},
                    new DccShaderNode{Id="master",Title="マスター出力",Kind=DccShaderNodeKind.MasterOutput,X=620,Y=110}
                ],
                Connections=[
                    new("time","noise","UV"),
                    new("noise","grad","Factor"),
                    new("grad","master","BaseColor"),
                    new("fresnel","master","Emissive")
                ]
            },
            "toon" or "stone" or "toonrimstone" or "トゥーン石"=>new DccShaderGraphRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"ToonRimStone":AssetName,
                Preset="ToonRimStone",
                PhysicsMaterialTag="Stone",
                AudioMaterialTag="Stone",
                BaseRoughness=0.78f,
                BaseMetallic=0.04f,
                EmissiveBoost=0.35f,
                Nodes=[
                    new DccShaderNode{Id="noise",Title="石肌ノイズ",Kind=DccShaderNodeKind.SimplexNoise,X=180,Y=50,ParamA=4.2f,ParamB=2.0f},
                    new DccShaderNode{Id="grad",Title="影石→明石",Kind=DccShaderNodeKind.GradientRamp,X=390,Y=50,R=0.22f,G=0.24f,B=0.28f,SecondaryR=0.62f,SecondaryG=0.64f,SecondaryB=0.58f},
                    new DccShaderNode{Id="fresnel",Title="トゥーンリム",Kind=DccShaderNodeKind.Fresnel,X=230,Y=190,R=0.85f,G=0.88f,B=1.0f,ParamA=4.0f,ParamB=0.55f},
                    new DccShaderNode{Id="master",Title="マスター出力",Kind=DccShaderNodeKind.MasterOutput,X=620,Y=110}
                ],
                Connections=[
                    new("noise","grad","Factor"),
                    new("grad","master","BaseColor"),
                    new("fresnel","master","Emissive")
                ]
            },
            _=>new DccShaderGraphRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"HologramEnergy":AssetName,
                Preset="HologramEnergy",
                PhysicsMaterialTag="Energy",
                AudioMaterialTag="Glass",
                BaseRoughness=0.18f,
                BaseMetallic=0.35f,
                EmissiveBoost=1.85f,
                Nodes=[
                    new DccShaderNode{Id="time",Title="時間スクロール",Kind=DccShaderNodeKind.TimeScroll,X=40,Y=50,ParamA=0.0f,ParamB=0.65f},
                    new DccShaderNode{Id="noise",Title="エネルギーノイズ",Kind=DccShaderNodeKind.SimplexNoise,X=230,Y=50,ParamA=6.0f,ParamB=2.0f},
                    new DccShaderNode{Id="grad",Title="シアン→バイオレット",Kind=DccShaderNodeKind.GradientRamp,X=420,Y=50,R=0.10f,G=0.72f,B=1.0f,SecondaryR=0.68f,SecondaryG=0.32f,SecondaryB=1.25f},
                    new DccShaderNode{Id="fresnel",Title="境界フレネル",Kind=DccShaderNodeKind.Fresnel,X=230,Y=190,R=0.35f,G=0.95f,B=1.50f,ParamA=2.6f,ParamB=1.15f},
                    new DccShaderNode{Id="master",Title="マスター出力",Kind=DccShaderNodeKind.MasterOutput,X=620,Y=110}
                ],
                Connections=[
                    new("time","noise","UV"),
                    new("noise","grad","Factor"),
                    new("grad","master","BaseColor"),
                    new("fresnel","master","Emissive")
                ]
            }
        };
    }
}

/// <summary>
/// シェーダーノードグラフの入力サンプル（UV・法線・視線・時間）。
/// </summary>
public readonly record struct DccShaderSample(Vector2 Uv,Vector3 WorldNormal,Vector3 ViewDir,float TimeSeconds);

/// <summary>
/// シェーダーノードグラフのコンパイル結果（WGSL / HLSL / GLSL＋構造ハッシュ）。
/// </summary>
public sealed record DccCompiledShaderGraph(string StructureHash,string Wgsl,string Hlsl,string Glsl);

/// <summary>
/// シェーダーノードグラフの決定的 CPU 評価器および 3 バックエンド（WGSL/HLSL/GLSL）コンパイラ。
/// </summary>
public static class DccShaderGraphCompiler{
    public static DccEvaluatedSurface EvaluateCpu(DccShaderGraphRecipe Recipe,DccShaderSample Sample){
        ArgumentNullException.ThrowIfNull(Recipe);
        var ById=Recipe.Nodes.ToDictionary(static N=>N.Id,StringComparer.Ordinal);
        var Incoming=Recipe.Connections.ToLookup(static C=>C.ToNodeId,StringComparer.Ordinal);
        var Cache=new Dictionary<string,Vector3>(StringComparer.Ordinal);

        Vector3 EvalNode(string NodeId,int Depth){
            if(Depth>16||!ById.TryGetValue(NodeId,out var Node)){return Vector3.Zero;}
            if(Cache.TryGetValue(NodeId,out var Hit)){return Hit;}

            Vector3? ReadInput(string InputName){
                var Conn=Incoming[NodeId].FirstOrDefault(C=>string.Equals(C.ToInput,InputName,StringComparison.OrdinalIgnoreCase));
                return Conn is null?null:EvalNode(Conn.FromNodeId,Depth+1);
            }

            Vector3 Result;
            switch(Node.Kind){
                case DccShaderNodeKind.ColorConstant:
                    Result=new Vector3(Node.R,Node.G,Node.B);
                    break;
                case DccShaderNodeKind.TimeScroll:
                    Result=new Vector3(Sample.Uv.X+Sample.TimeSeconds*Node.ParamA,Sample.Uv.Y+Sample.TimeSeconds*Node.ParamB,Sample.TimeSeconds);
                    break;
                case DccShaderNodeKind.SimplexNoise:{
                    var UvIn=ReadInput("UV")??new Vector3(Sample.Uv.X,Sample.Uv.Y,0f);
                    var Scale=Math.Max(0.2f,Node.ParamA);
                    var V=ValueNoise2D(UvIn.X*Scale,UvIn.Y*Scale);
                    if(Node.ParamB>=2f){
                        V=V*0.65f+ValueNoise2D(UvIn.X*Scale*2.1f+7.3f,UvIn.Y*Scale*2.1f-3.1f)*0.35f;
                    }
                    Result=new Vector3(V,V,V);
                    break;
                }
                case DccShaderNodeKind.Fresnel:{
                    var N=Vector3.Normalize(Sample.WorldNormal==Vector3.Zero?Vector3.UnitZ:Sample.WorldNormal);
                    var V=Vector3.Normalize(Sample.ViewDir==Vector3.Zero?Vector3.UnitZ:Sample.ViewDir);
                    var NdV=Math.Clamp(Vector3.Dot(N,V),0f,1f);
                    var F=MathF.Pow(1f-NdV,Math.Max(0.2f,Node.ParamA))*Math.Max(0f,Node.ParamB);
                    Result=new Vector3(Node.R*F,Node.G*F,Node.B*F);
                    break;
                }
                case DccShaderNodeKind.GradientRamp:{
                    var FactorVec=ReadInput("Factor")??new Vector3(Sample.Uv.Y,Sample.Uv.Y,Sample.Uv.Y);
                    var T=Math.Clamp(FactorVec.X,0f,1f);
                    var A=new Vector3(Node.R,Node.G,Node.B);
                    var B=new Vector3(Node.SecondaryR,Node.SecondaryG,Node.SecondaryB);
                    Result=Vector3.Lerp(A,B,T);
                    break;
                }
                case DccShaderNodeKind.Multiply:{
                    var A=ReadInput("A")??new Vector3(Node.R,Node.G,Node.B);
                    var B=ReadInput("B")??new Vector3(Node.ParamA);
                    Result=A*B;
                    break;
                }
                case DccShaderNodeKind.Add:{
                    var A=ReadInput("A")??new Vector3(Node.R,Node.G,Node.B);
                    var B=ReadInput("B")??new Vector3(Node.SecondaryR,Node.SecondaryG,Node.SecondaryB);
                    Result=A+B;
                    break;
                }
                case DccShaderNodeKind.Lerp:{
                    var A=ReadInput("A")??new Vector3(Node.R,Node.G,Node.B);
                    var B=ReadInput("B")??new Vector3(Node.SecondaryR,Node.SecondaryG,Node.SecondaryB);
                    var T=Math.Clamp((ReadInput("Factor")?.X)??Node.ParamA,0f,1f);
                    Result=Vector3.Lerp(A,B,T);
                    break;
                }
                default:
                    Result=new Vector3(Node.R,Node.G,Node.B);
                    break;
            }
            Cache[NodeId]=Result;
            return Result;
        }

        var Master=Recipe.Nodes.FirstOrDefault(static N=>N.Kind==DccShaderNodeKind.MasterOutput);
        if(Master is null){
            return new DccEvaluatedSurface(new Vector3(0.5f,0.5f,0.5f),Recipe.BaseRoughness,Recipe.BaseMetallic,Vector3.Zero);
        }

        var BaseConn=Incoming[Master.Id].FirstOrDefault(static C=>string.Equals(C.ToInput,"BaseColor",StringComparison.OrdinalIgnoreCase));
        var EmissiveConn=Incoming[Master.Id].FirstOrDefault(static C=>string.Equals(C.ToInput,"Emissive",StringComparison.OrdinalIgnoreCase));
        var BaseColor=BaseConn is null?new Vector3(0.45f,0.45f,0.52f):EvalNode(BaseConn.FromNodeId,0);
        var Emissive=(EmissiveConn is null?Vector3.Zero:EvalNode(EmissiveConn.FromNodeId,0))*Math.Max(0f,Recipe.EmissiveBoost);
        return new DccEvaluatedSurface(
            Vector3.Max(Vector3.Zero,BaseColor),
            Math.Clamp(Recipe.BaseRoughness,0.02f,1f),
            Math.Clamp(Recipe.BaseMetallic,0f,1f),
            Vector3.Max(Vector3.Zero,Emissive));
    }

    public static DccCompiledShaderGraph Compile(DccShaderGraphRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Sig=new StringBuilder();
        Sig.Append(Recipe.Preset).Append('|');
        foreach(var N in Recipe.Nodes){
            Sig.Append(N.Id).Append(':').Append(N.Kind).Append(',');
        }
        foreach(var C in Recipe.Connections){
            Sig.Append(C.FromNodeId).Append("->").Append(C.ToNodeId).Append('.').Append(C.ToInput).Append(';');
        }
        var Hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Sig.ToString())));

        var TimeNode=Recipe.Nodes.FirstOrDefault(static N=>N.Kind==DccShaderNodeKind.TimeScroll);
        var NoiseNode=Recipe.Nodes.FirstOrDefault(static N=>N.Kind==DccShaderNodeKind.SimplexNoise);
        var GradNode=Recipe.Nodes.FirstOrDefault(static N=>N.Kind==DccShaderNodeKind.GradientRamp);
        var FresnelNode=Recipe.Nodes.FirstOrDefault(static N=>N.Kind==DccShaderNodeKind.Fresnel);

        var SpeedX=F(TimeNode?.ParamA??0f);
        var SpeedY=F(TimeNode?.ParamB??0f);
        var NoiseScale=F(Math.Max(0.2f,NoiseNode?.ParamA??4f));
        var GradA=GradNode is null?"0.15, 0.20, 0.28":$"{F(GradNode.R)}, {F(GradNode.G)}, {F(GradNode.B)}";
        var GradB=GradNode is null?"0.65, 0.75, 0.90":$"{F(GradNode.SecondaryR)}, {F(GradNode.SecondaryG)}, {F(GradNode.SecondaryB)}";
        var FresCol=FresnelNode is null?"0.40, 0.85, 1.20":$"{F(FresnelNode.R)}, {F(FresnelNode.G)}, {F(FresnelNode.B)}";
        var FresPow=F(Math.Max(0.2f,FresnelNode?.ParamA??2.5f));
        var FresInt=F(Math.Max(0f,(FresnelNode?.ParamB??0.8f)*Recipe.EmissiveBoost));

        var Wgsl=$$"""
        // AIGameEngine DCC Visual Shader Graph (Linear HDR) - {{Recipe.Name}}
        struct ShaderGraphUniforms {
            time_sec: f32,
            roughness: f32,
            metallic: f32,
            emissive_boost: f32,
        };
        @group(1) @binding(0) var<uniform> u_graph: ShaderGraphUniforms;

        fn hash21(p: vec2<f32>) -> f32 {
            let h = dot(p, vec2<f32>(127.1, 311.7));
            return fract(sin(h) * 43758.5453123);
        }

        fn value_noise(p: vec2<f32>) -> f32 {
            let i = floor(p);
            let f = fract(p);
            let u = f * f * (3.0 - 2.0 * f);
            return mix(
                mix(hash21(i + vec2<f32>(0.0, 0.0)), hash21(i + vec2<f32>(1.0, 0.0)), u.x),
                mix(hash21(i + vec2<f32>(0.0, 1.0)), hash21(i + vec2<f32>(1.0, 1.0)), u.x),
                u.y
            );
        }

        fn evaluate_shader_graph(uv: vec2<f32>, world_normal: vec3<f32>, view_dir: vec3<f32>) -> vec3<f32> {
            let scrolled_uv = uv + vec2<f32>({{SpeedX}}, {{SpeedY}}) * u_graph.time_sec;
            let n = value_noise(scrolled_uv * {{NoiseScale}});
            let base_linear = mix(vec3<f32>({{GradA}}), vec3<f32>({{GradB}}), clamp(n, 0.0, 1.0));
            let ndv = clamp(dot(normalize(world_normal), normalize(view_dir)), 0.0, 1.0);
            let fresnel = pow(1.0 - ndv, {{FresPow}}) * {{FresInt}};
            let emissive_linear = vec3<f32>({{FresCol}}) * fresnel;
            return base_linear + emissive_linear;
        }
        """;

        var Hlsl=$$"""
        // AIGameEngine DCC Visual Shader Graph (Linear HDR) - {{Recipe.Name}}
        cbuffer ShaderGraphUniforms {
            float TimeSec;
            float Roughness;
            float Metallic;
            float EmissiveBoost;
        };

        float Hash21(float2 p) {
            return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453123);
        }

        float ValueNoise(float2 p) {
            float2 i = floor(p);
            float2 f = frac(p);
            float2 u = f * f * (3.0 - 2.0 * f);
            return lerp(
                lerp(Hash21(i + float2(0.0, 0.0)), Hash21(i + float2(1.0, 0.0)), u.x),
                lerp(Hash21(i + float2(0.0, 1.0)), Hash21(i + float2(1.0, 1.0)), u.x),
                u.y
            );
        }

        float3 EvaluateShaderGraph(float2 uv, float3 worldNormal, float3 viewDir) {
            float2 scrolledUv = uv + float2({{SpeedX}}, {{SpeedY}}) * TimeSec;
            float n = ValueNoise(scrolledUv * {{NoiseScale}});
            float3 baseLinear = lerp(float3({{GradA}}), float3({{GradB}}), saturate(n));
            float ndv = saturate(dot(normalize(worldNormal), normalize(viewDir)));
            float fresnel = pow(1.0 - ndv, {{FresPow}}) * {{FresInt}};
            float3 emissiveLinear = float3({{FresCol}}) * fresnel;
            return baseLinear + emissiveLinear;
        }
        """;

        var Glsl=$$"""
        #version 310 es
        // AIGameEngine DCC Visual Shader Graph (Linear HDR) - {{Recipe.Name}}
        uniform float uTimeSec;
        uniform float uRoughness;
        uniform float uMetallic;
        uniform float uEmissiveBoost;

        float hash21(vec2 p) {
            return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453123);
        }

        float value_noise(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            vec2 u = f * f * (3.0 - 2.0 * f);
            return mix(
                mix(hash21(i + vec2(0.0, 0.0)), hash21(i + vec2(1.0, 0.0)), u.x),
                mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), u.x),
                u.y
            );
        }

        vec3 evaluate_shader_graph(vec2 uv, vec3 worldNormal, vec3 viewDir) {
            vec2 scrolledUv = uv + vec2({{SpeedX}}, {{SpeedY}}) * uTimeSec;
            float n = value_noise(scrolledUv * {{NoiseScale}});
            vec3 baseLinear = mix(vec3({{GradA}}), vec3({{GradB}}), clamp(n, 0.0, 1.0));
            float ndv = clamp(dot(normalize(worldNormal), normalize(viewDir)), 0.0, 1.0);
            float fresnel = pow(1.0 - ndv, {{FresPow}}) * {{FresInt}};
            vec3 emissiveLinear = vec3({{FresCol}}) * fresnel;
            return baseLinear + emissiveLinear;
        }
        """;

        return new DccCompiledShaderGraph(Hash,Wgsl,Hlsl,Glsl);
    }

    private static float ValueNoise2D(float X,float Y){
        var Ix=MathF.Floor(X);
        var Iy=MathF.Floor(Y);
        var Fx=X-Ix;
        var Fy=Y-Iy;
        var Ux=Fx*Fx*(3f-2f*Fx);
        var Uy=Fy*Fy*(3f-2f*Fy);
        var A=Hash21(Ix,Iy);
        var B=Hash21(Ix+1f,Iy);
        var C=Hash21(Ix,Iy+1f);
        var D=Hash21(Ix+1f,Iy+1f);
        var Top=A+(B-A)*Ux;
        var Bot=C+(D-C)*Ux;
        return Top+(Bot-Top)*Uy;
    }

    private static float Hash21(float X,float Y){
        var S=MathF.Sin(X*127.1f+Y*311.7f)*43758.5453123f;
        return S-MathF.Floor(S);
    }

    private static string F(float V)=>V.ToString("0.###",CultureInfo.InvariantCulture);
}

/// <summary>
/// ポストプロセスのトーンマップ方式。
/// </summary>
public enum DccPostTonemapMode{
    AcesFilmic,
    Neutral,
    RetroPosterize
}

/// <summary>
/// ポストプロセス視覚エディタのレシピ（線形 HDR → トーンマップ → 表示 sRGB）。
/// </summary>
public sealed class DccPostProcessRecipe{
    public required string Name{get;set;}
    public string Preset{get;set;}="CinematicHdr";
    public float ExposureEv{get;set;}=0.15f;
    public float BloomIntensity{get;set;}=0.35f;
    public float BloomThreshold{get;set;}=1.0f;
    public float VignetteIntensity{get;set;}=0.28f;
    public float VignetteSmoothness{get;set;}=0.55f;
    public float ChromaticAberration{get;set;}=0.08f;
    public float ScanlineIntensity{get;set;}=0.0f;
    public float ColorTemp{get;set;}=0.0f; // -1 cool .. +1 warm
    public float Saturation{get;set;}=1.08f;
    public float Contrast{get;set;}=1.04f;
    public DccPostTonemapMode TonemapMode{get;set;}=DccPostTonemapMode.AcesFilmic;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccPostProcessRecipe);

    public static DccPostProcessRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccPostProcessRecipe)
            ??throw new InvalidOperationException("ポストプロセスレシピの読み込みに失敗しました。");
    }

    public static DccPostProcessRecipe CreatePreset(string PresetName,string? AssetName=null){
        var Key=(PresetName??"").Trim().ToLowerInvariant();
        return Key switch{
            "cyber" or "neon" or "cyberneon" or "サイバー"=>new DccPostProcessRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"CyberNeonPost":AssetName,
                Preset="CyberNeon",
                ExposureEv=0.25f,
                BloomIntensity=0.65f,
                BloomThreshold=0.85f,
                VignetteIntensity=0.38f,
                VignetteSmoothness=0.50f,
                ChromaticAberration=0.45f,
                ScanlineIntensity=0.12f,
                ColorTemp=-0.35f,
                Saturation=1.28f,
                Contrast=1.14f,
                TonemapMode=DccPostTonemapMode.AcesFilmic
            },
            "retro" or "crt" or "retrocrt" or "レトロ"=>new DccPostProcessRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"RetroCrtPost":AssetName,
                Preset="RetroCrt",
                ExposureEv=0.05f,
                BloomIntensity=0.22f,
                BloomThreshold=0.95f,
                VignetteIntensity=0.48f,
                VignetteSmoothness=0.42f,
                ChromaticAberration=0.30f,
                ScanlineIntensity=0.52f,
                ColorTemp=0.15f,
                Saturation=1.18f,
                Contrast=1.10f,
                TonemapMode=DccPostTonemapMode.RetroPosterize
            },
            "warm" or "fantasy" or "warmfantasy" or "ファンタジー"=>new DccPostProcessRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"WarmFantasyPost":AssetName,
                Preset="WarmFantasy",
                ExposureEv=0.20f,
                BloomIntensity=0.42f,
                BloomThreshold=0.90f,
                VignetteIntensity=0.20f,
                VignetteSmoothness=0.65f,
                ChromaticAberration=0.04f,
                ScanlineIntensity=0.0f,
                ColorTemp=0.32f,
                Saturation=1.15f,
                Contrast=1.02f,
                TonemapMode=DccPostTonemapMode.AcesFilmic
            },
            _=>new DccPostProcessRecipe{
                Name=string.IsNullOrWhiteSpace(AssetName)?"CinematicHdrPost":AssetName,
                Preset="CinematicHdr",
                ExposureEv=0.15f,
                BloomIntensity=0.35f,
                BloomThreshold=1.0f,
                VignetteIntensity=0.28f,
                VignetteSmoothness=0.55f,
                ChromaticAberration=0.08f,
                ScanlineIntensity=0.0f,
                ColorTemp=0.05f,
                Saturation=1.08f,
                Contrast=1.05f,
                TonemapMode=DccPostTonemapMode.AcesFilmic
            }
        };
    }
}

/// <summary>
/// ポストプロセスの CPU 評価および 3 バックエンド（WGSL/HLSL/GLSL）シェーダー生成。
/// 線形 HDR 入力に対して露出・ブルーム・色収差・ビネット・スキャンライン・ACES フィルムトーンマップ・sRGB 変換を行う。
/// </summary>
public static class DccPostProcessCompiler{
    public static Vector3 ApplyCpuPixel(DccPostProcessRecipe Recipe,Vector3 LinearHdr,float UvX,float UvY,int PixelRow=0){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Exposure=MathF.Pow(2f,Math.Clamp(Recipe.ExposureEv,-4f,4f));
        var C=Vector3.Max(Vector3.Zero,LinearHdr)*Exposure;

        // 簡易ブルーム加算（しきい値超過の HDR 輝き）
        var Luma=Vector3.Dot(C,new Vector3(0.2126f,0.7152f,0.0722f));
        if(Luma>Recipe.BloomThreshold&&Recipe.BloomIntensity>0f){
            var Excess=(Luma-Recipe.BloomThreshold)*Recipe.BloomIntensity;
            C+=C*(Excess/Math.Max(0.001f,Luma));
        }

        // 色温度（簡易 LUT カラーグレーディング）
        var Temp=Math.Clamp(Recipe.ColorTemp,-1f,1f);
        C=new Vector3(C.X*(1f+Temp*0.18f),C.Y*(1f+Temp*0.03f),C.Z*(1f-Temp*0.18f));
        C=Vector3.Max(Vector3.Zero,C);

        // 彩度・コントラスト
        var Gray=Vector3.Dot(C,new Vector3(0.2126f,0.7152f,0.0722f));
        C=Vector3.Lerp(new Vector3(Gray),C,Math.Clamp(Recipe.Saturation,0f,2.5f));
        C=Vector3.Max(Vector3.Zero,(C-new Vector3(0.18f))*Math.Clamp(Recipe.Contrast,0.5f,2f)+new Vector3(0.18f));

        // 周辺の色収差風ティント（端ほど R/B をわずかにシフト）
        var Dx=UvX-0.5f;
        var Dy=UvY-0.5f;
        var Dist=MathF.Sqrt(Dx*Dx+Dy*Dy);
        if(Recipe.ChromaticAberration>0f){
            var Ca=Recipe.ChromaticAberration*Dist*0.35f;
            C=new Vector3(C.X*(1f+Ca),C.Y,C.Z*(1f-Ca*0.5f+Ca*MathF.Abs(Dx)));
        }

        // ビネット
        if(Recipe.VignetteIntensity>0f){
            var Smooth=Math.Max(0.1f,Recipe.VignetteSmoothness);
            var Vig=1f-Math.Clamp((Dist-0.25f)/Smooth,0f,1f)*Math.Clamp(Recipe.VignetteIntensity,0f,1f);
            C*=Vig;
        }

        // スキャンライン
        if(Recipe.ScanlineIntensity>0f&&(PixelRow&1)==1){
            C*=1f-Math.Clamp(Recipe.ScanlineIntensity,0f,0.9f)*0.55f;
        }

        // トーンマップ（HDR → [0,1]）
        var Mapped=Recipe.TonemapMode switch{
            DccPostTonemapMode.Neutral=>C/(C+Vector3.One),
            DccPostTonemapMode.RetroPosterize=>Posterize(AcesFilmic(C),8f),
            _=>AcesFilmic(C)
        };

        // 表示境界 sRGB ガンマ符号化
        return new Vector3(
            MathF.Pow(Math.Clamp(Mapped.X,0f,1f),1f/2.2f),
            MathF.Pow(Math.Clamp(Mapped.Y,0f,1f),1f/2.2f),
            MathF.Pow(Math.Clamp(Mapped.Z,0f,1f),1f/2.2f));
    }

    public static DccCompiledShaderGraph Compile(DccPostProcessRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Sig=$"{Recipe.Preset}|{Recipe.TonemapMode}|{F(Recipe.ExposureEv)}|{F(Recipe.BloomIntensity)}|{F(Recipe.VignetteIntensity)}|{F(Recipe.ChromaticAberration)}|{F(Recipe.ScanlineIntensity)}";
        var Hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Sig)));
        var Exp=F(MathF.Pow(2f,Math.Clamp(Recipe.ExposureEv,-4f,4f)));
        var Bloom=F(Recipe.BloomIntensity);
        var Vig=F(Recipe.VignetteIntensity);
        var Ca=F(Recipe.ChromaticAberration);
        var Scan=F(Recipe.ScanlineIntensity);
        var Sat=F(Recipe.Saturation);

        var Wgsl=$$"""
        // AIGameEngine DCC PostProcess (Linear HDR -> ACES Filmic -> sRGB) - {{Recipe.Name}}
        fn aces_filmic(x: vec3<f32>) -> vec3<f32> {
            let a = 2.51;
            let b = 0.03;
            let c = 2.43;
            let d = 0.59;
            let e = 0.14;
            return clamp((x * (a * x + b)) / (x * (c * x + d) + e), vec3<f32>(0.0), vec3<f32>(1.0));
        }

        fn apply_post_process(hdr_linear: vec3<f32>, uv: vec2<f32>, screen_y: f32) -> vec3<f32> {
            var c = max(hdr_linear, vec3<f32>(0.0)) * {{Exp}};
            let luma = dot(c, vec3<f32>(0.2126, 0.7152, 0.0722));
            c = mix(vec3<f32>(luma), c, {{Sat}});
            c = c + max(c - vec3<f32>(1.0), vec3<f32>(0.0)) * {{Bloom}};
            let d = length(uv - vec2<f32>(0.5, 0.5));
            c = vec3<f32>(c.r * (1.0 + d * {{Ca}} * 0.25), c.g, c.b * (1.0 - d * {{Ca}} * 0.15));
            c = c * (1.0 - clamp((d - 0.25) * 1.8, 0.0, 1.0) * {{Vig}});
            let scan = 1.0 - step(0.5, fract(screen_y * 0.5)) * {{Scan}} * 0.45;
            let mapped = aces_filmic(c * scan);
            return pow(mapped, vec3<f32>(1.0 / 2.2));
        }
        """;

        var Hlsl=$$"""
        // AIGameEngine DCC PostProcess (Linear HDR -> ACES Filmic -> sRGB) - {{Recipe.Name}}
        float3 AcesFilmic(float3 x) {
            return saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14));
        }

        float3 ApplyPostProcess(float3 hdrLinear, float2 uv, float screenY) {
            float3 c = max(hdrLinear, 0.0) * {{Exp}};
            float luma = dot(c, float3(0.2126, 0.7152, 0.0722));
            c = lerp(luma.xxx, c, {{Sat}});
            c += max(c - 1.0, 0.0) * {{Bloom}};
            float d = length(uv - 0.5);
            c = float3(c.r * (1.0 + d * {{Ca}} * 0.25), c.g, c.b * (1.0 - d * {{Ca}} * 0.15));
            c *= 1.0 - saturate((d - 0.25) * 1.8) * {{Vig}};
            float scan = 1.0 - step(0.5, frac(screenY * 0.5)) * {{Scan}} * 0.45;
            return pow(AcesFilmic(c * scan), 1.0 / 2.2);
        }
        """;

        var Glsl=$$"""
        #version 310 es
        // AIGameEngine DCC PostProcess (Linear HDR -> ACES Filmic -> sRGB) - {{Recipe.Name}}
        vec3 aces_filmic(vec3 x) {
            return clamp((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14), 0.0, 1.0);
        }

        vec3 apply_post_process(vec3 hdrLinear, vec2 uv, float screenY) {
            vec3 c = max(hdrLinear, vec3(0.0)) * {{Exp}};
            float luma = dot(c, vec3(0.2126, 0.7152, 0.0722));
            c = mix(vec3(luma), c, {{Sat}});
            c += max(c - vec3(1.0), vec3(0.0)) * {{Bloom}};
            float d = length(uv - vec2(0.5));
            c = vec3(c.r * (1.0 + d * {{Ca}} * 0.25), c.g, c.b * (1.0 - d * {{Ca}} * 0.15));
            c *= 1.0 - clamp((d - 0.25) * 1.8, 0.0, 1.0) * {{Vig}};
            float scan = 1.0 - step(0.5, fract(screenY * 0.5)) * {{Scan}} * 0.45;
            return pow(aces_filmic(c * scan), vec3(1.0 / 2.2));
        }
        """;

        return new DccCompiledShaderGraph(Hash,Wgsl,Hlsl,Glsl);
    }

    private static Vector3 AcesFilmic(Vector3 X){
        var Num=X*(2.51f*X+new Vector3(0.03f));
        var Den=X*(2.43f*X+new Vector3(0.59f))+new Vector3(0.14f);
        return new Vector3(
            Math.Clamp(Num.X/Math.Max(0.0001f,Den.X),0f,1f),
            Math.Clamp(Num.Y/Math.Max(0.0001f,Den.Y),0f,1f),
            Math.Clamp(Num.Z/Math.Max(0.0001f,Den.Z),0f,1f));
    }

    private static Vector3 Posterize(Vector3 X,float Steps){
        return new Vector3(
            MathF.Floor(X.X*Steps)/Steps,
            MathF.Floor(X.Y*Steps)/Steps,
            MathF.Floor(X.Z*Steps)/Steps);
    }

    private static string F(float V)=>V.ToString("0.###",CultureInfo.InvariantCulture);
}
