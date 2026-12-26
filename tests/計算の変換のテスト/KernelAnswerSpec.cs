using System.Numerics;
using System.Text;
using CSharpGameEngine.Effects;

namespace CSharpGameEngine.Kernels.Tests;

/// <summary>書き出した計算を GPU で動かし、同じ C# を CPU で動かした答えと比べる。</summary>
public sealed class KernelAnswerSpec {
    private const int Rows=512;
    private const string Inputs="public int A,B; public uint U,W; public float F,G,H; public bool C,D; public Vector2 L; public Vector3 P,Q; public Vector4 M;";
    /// <summary>四則の誤差。GPU は割り算と、掛け算と足し算の組を、CPU と違う丸めで計算してよい。</summary>
    private const float Plain=2e-6f;

    /// <summary>型、式、許す差。小数は「大きさに対する割合」と「差そのもの」の、広いほうまで許す。</summary>
    private static readonly (string Type,string Code,float Share,float Gap)[]Operators=[
        ("int","A+B",0,0),("int","A-B-(A-B)*3",0,0),("int","A-(B-A)",0,0),("int","A*(B+3)",0,0),("int","(A+B)*(A-B)",0,0),
        ("int","(A>>1)/(-(B&1023)-1)",0,0),("int","(A>>1)%(-(B&1023)-1)",0,0),("int","(A>>1)%((B&1023)+1)",0,0),("int","(A>>1)-(A>>1)/7*7",0,0),
        ("uint","U/(W|1u)",0,0),("uint","U%(W|1u)",0,0),("uint","U-W*3u",0,0),
        ("int","A&B|A^B",0,0),("int","(A|B)&(A^~B)",0,0),("int","A&(B|3)",0,0),("int","-A+~B",0,0),("int","-(-A)",0,0),("int","-(B-A)",0,0),
        ("int","A<<B",0,0),("int","A>>B",0,0),("int","A>>>B",0,0),("uint","U<<A",0,0),("uint","U>>A",0,0),("int","1<<(B&31)",0,0),("int","A<<33",0,0),("int","A>>(B-A)",0,0),("int","(A<<3)+1",0,0),("int","A<<3+1",0,0),
        ("int","(int)U",0,0),("uint","(uint)A",0,0),("int","(int)F",0,0),("uint","(uint)F",0,0),("int","(int)(F*1e9f)",0,0),("uint","(uint)(F*1e9f)",0,0),("int","(int)-F",0,0),
        ("float","A",3e-7f,0),("float","U",3e-7f,0),("float","(float)A/(float)3",Plain,0),
        ("bool","A<B",0,0),("bool","A<=B",0,0),("bool","A>B==C",0,0),("bool","A>=B!=C",0,0),("bool","U<W",0,0),("bool","U>=W",0,0),("bool","F<G",0,0),("bool","F>=G",0,0),("bool","F!=G",0,0),
        ("bool","C&&D||!C",0,0),("bool","C&&(D||!C)",0,0),("bool","C&D|C^D",0,0),("bool","C^D^true",0,0),("bool","!(C|D)",0,0),("bool","!C==D",0,0),
        ("int","C?A:B",0,0),("int","C?D?1:2:3",0,0),("int","(C?A:B)*2",0,0),("float","A>B?F:G",0,0),
        ("float","F+G",Plain,0),("float","F-(G-H)",Plain,1e-3f),("float","F*(G+H)",Plain,1e-2f),("float","F/(1f+G*G)",Plain,0),("float","F*G/(H*H+1f)",Plain,0),("float","-F*-G",Plain,0),
        ("float","F%3f",0,2e-3f),("float","-F%(1f+H*H)",0,0.02f),("float","F*1e-10f*1e12f",Plain,0),("float","0.1f+F*0.3f",Plain,1e-4f),
        ("Vector3","P+Q*2f",Plain,1e-3f),("Vector3","P-(Q-P)",Plain,1e-3f),("Vector3","2f*P*Q",Plain,0),("Vector3","P/(1f+F*F)",Plain,0),("Vector3","P/(Q*Q+Vector3.One)",Plain,0),("Vector3","-P",0,0),
        ("bool","P==Q",0,0),("bool","P!=P",0,0),("bool","P==P*1f",0,0),("bool","new Vector3(3e38f)*10f==P",0,0),("Vector3","C?P:Q",0,0),
        ("Vector4","M*F",Plain,0),("Vector2","L-new Vector2(F,G)",Plain,1e-3f),("Vector3","new(L,F)",0,0),("Vector4","new(P,F)",0,0),("Vector4","new(L,F,G)",0,0),("Vector3","new(F+1f)",Plain,0),
        ("float","P.X+P.Y*Q.Z",Plain,1e-2f),("float","M.W",0,0),("float","(P+Q).Y",Plain,0),("Vector3","default",0,0),("Vector3","new()",0,0),("Vector3","Vector3.UnitY+Vector3.Zero",0,0),("Vector4","Vector4.UnitW",0,0),("Vector2","Vector2.One",0,0)
    ];

    /// <summary>関数ごとに許す差。D3D11 と Vulkan の規格が GPU に許している幅を元にした。</summary>
    private static readonly (string Type,string Code,float Share,float Gap)[]Functions=[
        ("float","MathF.Abs(F)",0,0),("int","Math.Abs(A>>1)",0,0),("float","Math.Abs(F)",0,0),
        ("float","MathF.Floor(F)",0,0),("float","MathF.Ceiling(F)",0,0),("float","MathF.Truncate(F)",0,0),("float","MathF.Round(F)",0,0),("float","MathF.Round(A%100*0.5f)",0,0),
        ("float","MathF.Min(F,G)",0,0),("float","MathF.Max(F,G)",0,0),("int","Math.Min(A,B)",0,0),("int","Math.Max(A,B)",0,0),("uint","Math.Min(U,W)",0,0),("uint","Math.Max(U,W)",0,0),("float","Math.Min(F,G)",0,0),("float","Math.Max(F,G)",0,0),
        ("float","Math.Clamp(F,-2f,3f)",0,0),("int","Math.Clamp(A,-20,30)",0,0),("uint","Math.Clamp(U,4u,30u)",0,0),
        ("int","MathF.Sign(F)",0,0),("int","Math.Sign(F)",0,0),("int","Math.Sign(A)",0,0),
        ("float","MathF.Sqrt(MathF.Abs(F))",2e-6f,0),("float","MathF.Pow(MathF.Abs(H)+0.1f,1.7f)",2e-4f,0),("float","MathF.Exp(H)",2e-5f,0),("float","MathF.Log(MathF.Abs(F)+0.5f)",2e-5f,2e-6f),("float","MathF.Log2(MathF.Abs(F)+0.5f)",2e-5f,2e-6f),
        ("float","MathF.Sin(F)",0,1e-3f),("float","MathF.Cos(F)",0,1e-3f),("float","MathF.Tan(H*0.3f)",0,0.01f),
        ("float","MathF.Asin(H*0.2f)",0,1e-3f),("float","MathF.Acos(H*0.2f)",0,1e-3f),("float","MathF.Atan(F)",0,1e-3f),("float","MathF.Atan2(F,G)",0,1e-3f),("float","MathF.Atan2(-MathF.Abs(F),-MathF.Abs(G))",0,1e-3f),
        ("float","float.Lerp(F,G,0.3f)",Plain,1e-3f),
        ("uint","BitConverter.SingleToUInt32Bits(F)",0,0),("int","BitConverter.SingleToInt32Bits(F)",0,0),("float","BitConverter.UInt32BitsToSingle(U&0x3fffffffu|0x3f000000u)",0,0),("float","BitConverter.Int32BitsToSingle(A&0x3fffffff|0x3f000000)",0,0),
        ("float","Vector3.Dot(P,Q)",Plain,0.02f),("float","Vector2.Dot(L,L)",Plain,0),("float","Vector4.Dot(M,M)",Plain,0),("Vector3","Vector3.Cross(P,Q)",Plain,0.02f),
        ("float","P.Length()",4e-6f,0),("float","P.LengthSquared()",Plain,0),("float","L.Length()",4e-6f,0),("float","M.LengthSquared()",Plain,0),
        ("float","Vector3.Distance(P,Q)",4e-6f,1e-3f),("float","Vector3.DistanceSquared(P,Q)",4e-6f,0.02f),
        ("Vector3","Vector3.Normalize(P)",0,4e-6f),("Vector2","Vector2.Normalize(L)",0,4e-6f),
        ("Vector3","Vector3.Lerp(P,Q,0.25f)",Plain,1e-3f),("Vector3","Vector3.Min(P,Q)",0,0),("Vector3","Vector3.Max(P,Q)",0,0),("Vector3","Vector3.Clamp(P,-Vector3.One,new(2f))",0,0),("Vector3","Vector3.Abs(P)",0,0),("Vector3","Vector3.SquareRoot(Vector3.Abs(P))",2e-6f,0),
        ("Vector3","Vector3.Reflect(P,Vector3.UnitY)",Plain,1e-3f),("Vector2","Vector2.Reflect(L,Vector2.UnitX)",Plain,1e-3f)
    ];

    [Theory,Trait("Category","Gpu")]
    [InlineData(KernelLanguage.Hlsl)]
    [InlineData(KernelLanguage.Wgsl)]
    [InlineData(KernelLanguage.Glsl)]
    public void Operator(KernelLanguage Language)=>AssertCases(Operators,Language);

    [Theory,Trait("Category","Gpu")]
    [InlineData(KernelLanguage.Hlsl)]
    [InlineData(KernelLanguage.Wgsl)]
    [InlineData(KernelLanguage.Glsl)]
    public void Function(KernelLanguage Language)=>AssertCases(Functions,Language);

    /// <summary>計算の順番、写し、参照、くり返し。整数なので、1 ビットも違わないことを求める。</summary>
    [Theory,Trait("Category","Gpu")]
    [InlineData(KernelLanguage.Hlsl)]
    [InlineData(KernelLanguage.Wgsl)]
    [InlineData(KernelLanguage.Glsl)]
    public void Statement(KernelLanguage Language){
        var Actual=Comparison.Run(EffectSource.Sample("Statements"),static (Type,Index)=>Comparison.Set(Activator.CreateInstance(Type)!,"Input",Index-20),64,Language,new(){ RemoveUnused=false },3,static Effect=>{
            var Setting=Activator.CreateInstance(Effect.Assembly.GetType("Sample.Setting")!)!;
            var Start=Comparison.Set(Activator.CreateInstance(Effect.Assembly.GetType("Sample.Counter")!)!,"Value",3);
            Comparison.Set(Setting,"Start",Start);
            Comparison.Set(Setting,"Scale",new Vector2(2.5f,1f));
            Comparison.Set(Setting,"On",true);
            return [Comparison.Set(Setting,"Mood",Enum.ToObject(Effect.Assembly.GetType("Sample.Mood")!,5u))];
        });
        Actual.AssertSame();
        {
            //試験そのものが空でないこと。手で計算した答えとも比べる
            Assert.Equal(1u+20u*7u+300u*31u,Actual.CpuWords(20,"Order")[0]);
            Assert.Equal(443u,Actual.CpuWords(20,"Copied")[0]);
        }
    }

    [Theory,Trait("Category","Gpu")]
    [InlineData(KernelLanguage.Hlsl)]
    [InlineData(KernelLanguage.Wgsl)]
    [InlineData(KernelLanguage.Glsl)]
    public void Name(KernelLanguage Language){
        // 番号 -2、-1、8、9 は格子の外。足しても捨て、読んでも 0 になる
        Comparison.Run(EffectSource.Sample("Names"),static (Type,Index)=>Comparison.Set(Activator.CreateInstance(Type)!,"input",Index%12-2),96,Language,new(){ RemoveUnused=false },1,static Effect=>{
            var Input=Activator.CreateInstance(Effect.Assembly.GetType("Sample.texture2D")!)!;
            Comparison.Set(Input,"sampler",1.5f);
            return [Comparison.Set(Input,"vec3f",40)];
        }).AssertSame();
    }

    private static void AssertCases((string Type,string Code,float Share,float Gap)[]Cases,KernelLanguage Language){
        var Text=new StringBuilder("[Effect] public struct Fx {\npublic struct Row { "+Inputs+"\n");
        for(var Index=0;Index<Cases.Length;Index++){ Text.Append($"public {Cases[Index].Type} R{Index};\n"); }
        Text.Append("}\n");
        for(var Index=0;Index<Cases.Length;Index++){
            // 式の中の短い名前は、粒の値を先に写した変数を指す。
            if(Index%16==0){ Text.Append($"public static void Run{Index}(ref Row Row){{ int A=Row.A,B=Row.B; uint U=Row.U,W=Row.W; float F=Row.F,G=Row.G,H=Row.H; bool C=Row.C,D=Row.D; var L=Row.L; Vector3 P=Row.P,Q=Row.Q; var M=Row.M;\n"); }
            Text.Append($"Row.R{Index}={Cases[Index].Code};\n");
            if(Index%16==15||Index==Cases.Length-1){ Text.Append("}\n"); }
        }
        var Actual=Comparison.Run(new(Text.Append('}').ToString()),MakeRow,Rows,Language,new(){ RemoveUnused=false });
        var Wrong=new List<string>();
        for(var Index=0;Index<Cases.Length;Index++){
            var (Type,Code,Share,Gap)=Cases[Index];
            var Real=Type is "float" or "Vector2" or "Vector3" or "Vector4";
            for(var Row=0;Row<Rows;Row++){
                var (Expected,Found)=(Actual.CpuWords(Row,"R"+Index),Actual.GpuWords(Row,"R"+Index));
                var Bad=-1;
                for(var Word=0;Word<Expected.Length&&Bad<0;Word++){
                    if(Expected[Word]==Found[Word]){ continue; }
                    var (Left,Right)=(BitConverter.UInt32BitsToSingle(Expected[Word]),BitConverter.UInt32BitsToSingle(Found[Word]));
                    // 0 と -0 は同じとみなす。
                    if(!Real||!(MathF.Abs(Left-Right)<=MathF.Max(MathF.Abs(Left)*Share,Gap))){ Bad=Word; }
                }
                if(Bad<0){ continue; }
                var (Cpu,Gpu)=($"{(int)Expected[Bad]}",$"{(int)Found[Bad]}");
                if(Real){ (Cpu,Gpu)=($"{BitConverter.UInt32BitsToSingle(Expected[Bad]):R}",$"{BitConverter.UInt32BitsToSingle(Found[Bad]):R}"); }
                Wrong.Add($"{Type} {Code} の {Row} 番: CPU {Cpu}, GPU {Gpu}  入力 {string.Join(" ",CpuEffect.FieldsOf(Actual.Cpu.Element).Take(14).Select(Field=>Field.Name+"="+Field.GetValue(Actual.Cpu.Rows[Row])))}");
                break;
            }
        }
        Assert.True(Wrong.Count==0,$"{Language}: {Wrong.Count} / {Cases.Length}\n"+string.Join("\n",Wrong));
    }

    /// <summary>端の値と、種を決めた乱数を混ぜる。</summary>
    private static object MakeRow(Type Type,int Index){
        var Dice=new Random(Index);
        int[]Edges=[0,1,-1,2,-2,7,31,32,33,255,65536,int.MaxValue,int.MinValue,int.MaxValue-1,int.MinValue+1];
        int Whole(){
            if(Dice.Next(3)==0){ return Edges[Dice.Next(Edges.Length)]; }
            if(Dice.Next(2)==0){ return Dice.Next(-50,50); }
            return Dice.Next(int.MinValue,int.MaxValue);
        }
        float Real(float Size)=>(Dice.NextSingle()*2f-1f)*Size;
        Vector3 Solid()=>new(Real(20f),Real(20f),Real(20f));
        var Row=Activator.CreateInstance(Type)!;
        foreach(var (Name,Value) in new (string,object)[]{
            ("A",Whole()),("B",Whole()),("U",(uint)Whole()),("W",(uint)Whole()),("F",Real(30f)),("G",Real(30f)),("H",Real(4f)),("C",Dice.Next(2)==0),("D",Dice.Next(2)==0),
            ("L",new Vector2(Real(9f),Real(9f))),("P",Solid()),("Q",Solid()),("M",new Vector4(Solid(),Real(9f)))
        }){ Comparison.Set(Row,Name,Value); }
        if(Index%8==0){ Comparison.Set(Row,"Q",Type.GetField("P")!.GetValue(Row)!); }
        return Row;
    }
}
