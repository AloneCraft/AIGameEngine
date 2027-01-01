using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// シェーダーノードグラフの入力サンプル（UV・法線・視線・時間）。
/// </summary>
public readonly record struct DccShaderSample(Vector2 Uv,Vector3 WorldNormal,Vector3 ViewDir,float TimeSeconds);

/// <summary>ノードのつながりを、見本の絵のために CPU で計算し、ゲームのために材質の計算として書き出す。2 つは同じ式を使う。</summary>
public static class DccShaderGraphCompiler{
    private static readonly Vector3 Unlinked=new(0.45f,0.45f,0.52f);

    public static DccEvaluatedSurface EvaluateCpu(DccShaderGraphRecipe Recipe,DccShaderSample Sample)=>Prepare(Recipe)(Sample);

    /// <summary>つながりを 1 度だけたどり、何度でも呼べる計算にする。</summary>
    public static Func<DccShaderSample,DccEvaluatedSurface> Prepare(DccShaderGraphRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Order=Recipe.Order();
        var Slots=Order.Select((Node,Index)=>(Node.Id,Index)).ToDictionary(static Entry=>Entry.Id,static Entry=>Entry.Index,StringComparer.Ordinal);
        var Sources=Order.Select(Node=>DccShaderGraphRecipe.InputsOf(Node.Kind).Select(Input=>Recipe.SourceOf(Node.Id,Input) is {} From?Slots[From]:-1).ToArray()).ToArray();
        var Nodes=Order.ToArray();
        var (Roughness,Metallic,Glow)=(Recipe.BaseRoughness,Recipe.BaseMetallic,Math.Max(0f,Recipe.EmissiveBoost));
        return Sample=>{
            Span<Vector3> Results=stackalloc Vector3[Nodes.Length];
            for(var Index=0;Index<Nodes.Length-1;Index++){Results[Index]=Evaluate(Nodes[Index],Sources[Index],Results,Sample);}
            var Ends=Sources[^1];
            return new DccEvaluatedSurface(
                Vector3.Max(Vector3.Zero,Read(Results,Ends[0],Unlinked)),
                Math.Clamp(Read(Results,Ends[2],new(Roughness)).X,0.02f,1f),
                Math.Clamp(Read(Results,Ends[3],new(Metallic)).X,0f,1f),
                Vector3.Max(Vector3.Zero,Read(Results,Ends[1],Vector3.Zero))*Glow);
        };
    }

    public static DccSurfaceProgram BuildSurface(DccShaderGraphRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Order=Recipe.Order();
        var Names=new Dictionary<string,string>(StringComparer.Ordinal);
        var Writer=new DccSurfaceWriter("//@lighting Lit\n");
        for(var Index=0;Index<Order.Count;Index++){
            var Node=Order[Index];
            string Input(string Name,string Otherwise)=>Recipe.SourceOf(Node.Id,Name) is {} From?Names[From]:Otherwise;
            string First()=>Writer.Color("NodeColor"+Index,new(Node.R,Node.G,Node.B));
            string Second()=>Writer.Color("NodeOther"+Index,new(Node.SecondaryR,Node.SecondaryG,Node.SecondaryB));
            string Settings()=>Writer.Value("NodeValue"+Index,Node.ParamA,Node.ParamB);
            if(Node.Kind==DccShaderNodeKind.MasterOutput){
                var Finish=Writer.Value("SurfaceFinish",Recipe.BaseRoughness,Recipe.BaseMetallic,Recipe.EmissiveBoost);
                Writer.Line($"o.BaseColor=saturate({Input("BaseColor","float3(0.45,0.45,0.52)")});");
                Writer.Line($"o.Roughness=clamp({Input("Roughness",Finish+".xxx")}.x,0.02,1.0);");
                Writer.Line($"o.Metallic=saturate({Input("Metallic",Finish+".yyy")}.x);");
                Writer.Line($"o.Emissive=max({Input("Emissive","0.0")},0.0)*max({Finish}.z,0.0);");
                break;
            }
            var Code=Node.Kind switch{
                DccShaderNodeKind.ColorConstant=>First(),
                DccShaderNodeKind.TimeScroll=>$"float3(m.Uv0+m.Time*{Settings()}.xy,m.Time)",
                DccShaderNodeKind.SimplexNoise=>$"GraphNoise({Input("UV","float3(m.Uv0,0.0)")}.xy,{Settings()}.xy).xxx",
                DccShaderNodeKind.Fresnel=>$"{First()}*GraphEdge(m,{Settings()}.xy)",
                DccShaderNodeKind.GradientRamp=>$"lerp({First()},{Second()},saturate({Input("Factor","m.Uv0.yyy")}.x))",
                DccShaderNodeKind.Multiply=>$"{Input("A",First())}*{Input("B",Settings()+".xxx")}",
                DccShaderNodeKind.Add=>$"{Input("A",First())}+{Input("B",Second())}",
                DccShaderNodeKind.Lerp=>$"lerp({Input("A",First())},{Input("B",Second())},saturate({Input("Factor",Settings()+".xxx")}.x))",
                _=>throw new ArgumentOutOfRangeException(nameof(Recipe))
            };
            Names[Node.Id]="node"+Index;
            Writer.Line($"float3 node{Index}={Code};");
        }
        return Writer.Build(Functions.Replace("\r\n","\n",StringComparison.Ordinal));
    }

    private const string Functions="""
        float GraphHash(float2 cell){
            return frac(sin(dot(cell,float2(127.1,311.7)))*43758.5453123);
        }
        float GraphCell(float2 at){
            float2 cell=floor(at);
            float2 inside=at-cell;
            float2 blend=inside*inside*(3.0-2.0*inside);
            return lerp(
                lerp(GraphHash(cell),GraphHash(cell+float2(1.0,0.0)),blend.x),
                lerp(GraphHash(cell+float2(0.0,1.0)),GraphHash(cell+float2(1.0,1.0)),blend.x),
                blend.y);
        }
        // setting.x は細かさ、setting.y が 2 以上なら細かい模様を重ねる。
        float GraphNoise(float2 at,float2 setting){
            at*=max(setting.x,0.2);
            float coarse=GraphCell(at);
            return setting.y>=2.0?coarse*0.65+GraphCell(at*2.1+float2(7.3,-3.1))*0.35:coarse;
        }
        float GraphEdge(MaterialInputs m,float2 setting){
            return pow(max(1.0-saturate(dot(m.Normal,m.View)),1e-5),max(setting.x,0.2))*max(setting.y,0.0);
        }

        """;

    private static Vector3 Evaluate(DccShaderNode Node,int[] Sources,ReadOnlySpan<Vector3> Results,DccShaderSample Sample){
        var First=new Vector3(Node.R,Node.G,Node.B);
        var Second=new Vector3(Node.SecondaryR,Node.SecondaryG,Node.SecondaryB);
        switch(Node.Kind){
            case DccShaderNodeKind.TimeScroll:
                return new(Sample.Uv.X+Sample.TimeSeconds*Node.ParamA,Sample.Uv.Y+Sample.TimeSeconds*Node.ParamB,Sample.TimeSeconds);
            case DccShaderNodeKind.SimplexNoise:{
                var At=Read(Results,Sources[0],new(Sample.Uv,0f))*Math.Max(0.2f,Node.ParamA);
                var Coarse=Noise(At.X,At.Y);
                if(Node.ParamB>=2f){Coarse=Coarse*0.65f+Noise(At.X*2.1f+7.3f,At.Y*2.1f-3.1f)*0.35f;}
                return new(Coarse);
            }
            case DccShaderNodeKind.Fresnel:{
                var Facing=Math.Clamp(Vector3.Dot(Direction(Sample.WorldNormal),Direction(Sample.ViewDir)),0f,1f);
                return First*(MathF.Pow(1f-Facing,Math.Max(0.2f,Node.ParamA))*Math.Max(0f,Node.ParamB));
            }
            case DccShaderNodeKind.GradientRamp:
                return Vector3.Lerp(First,Second,Math.Clamp(Read(Results,Sources[0],new(Sample.Uv.Y)).X,0f,1f));
            case DccShaderNodeKind.Multiply:
                return Read(Results,Sources[0],First)*Read(Results,Sources[1],new(Node.ParamA));
            case DccShaderNodeKind.Add:
                return Read(Results,Sources[0],First)+Read(Results,Sources[1],Second);
            case DccShaderNodeKind.Lerp:
                return Vector3.Lerp(Read(Results,Sources[0],First),Read(Results,Sources[1],Second),Math.Clamp(Read(Results,Sources[2],new(Node.ParamA)).X,0f,1f));
            default:
                return First;
        }
    }

    private static Vector3 Read(ReadOnlySpan<Vector3> Results,int Source,Vector3 Otherwise){
        if(Source<0){return Otherwise;}
        return Results[Source];
    }

    private static Vector3 Direction(Vector3 Value){
        if(Value==Vector3.Zero){return Vector3.UnitZ;}
        return Vector3.Normalize(Value);
    }

    private static float Noise(float X,float Y){
        var CellX=MathF.Floor(X);
        var CellY=MathF.Floor(Y);
        var InX=X-CellX;
        var InY=Y-CellY;
        var BlendX=InX*InX*(3f-2f*InX);
        var BlendY=InY*InY*(3f-2f*InY);
        var Top=float.Lerp(Hash(CellX,CellY),Hash(CellX+1f,CellY),BlendX);
        var Bottom=float.Lerp(Hash(CellX,CellY+1f),Hash(CellX+1f,CellY+1f),BlendX);
        return float.Lerp(Top,Bottom,BlendY);
    }

    private static float Hash(float X,float Y){
        var Value=MathF.Sin(X*127.1f+Y*311.7f)*43758.5453123f;
        return Value-MathF.Floor(Value);
    }
}
