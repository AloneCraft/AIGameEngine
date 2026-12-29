namespace CSharpGameEngine.Kernels;

/// <summary>
/// .NET の関数 1 つと、各言語での書き方。<c>{0}</c> が 1 番目の引数になる（インスタンスのメソッドでは、その値自身）。
/// 表にない関数は、使えない書き方としてエラーにする。
/// </summary>
internal sealed class IntrinsicFragment {
    private readonly string Hlsl;
    private readonly string Wgsl;
    private readonly string Glsl;

    private IntrinsicFragment(string Hlsl,string Wgsl,string Glsl){
        this.Hlsl=Hlsl;
        this.Wgsl=Wgsl;
        this.Glsl=Glsl;
    }
    private IntrinsicFragment(string Same):this(Same,Same,Same){ }
    /// <summary>呼ぶ関数を、書き出す計算に加える。エンジンが作る関数を呼ぶときだけ要る。</summary>
    internal Action<KernelWriter>?Prepare { get; private set; }

    /// <summary>2 回以上書く引数は、先に変数へ入れておく。</summary>
    internal bool Repeats(int Argument){
        var Mark="{"+Argument+"}";
        return this.Wgsl.IndexOf(Mark,StringComparison.Ordinal)!=this.Wgsl.LastIndexOf(Mark,StringComparison.Ordinal);
    }

    internal string Write(KernelLanguage Language,IReadOnlyList<string>Arguments){
        var Template=Language switch{ KernelLanguage.Hlsl=>this.Hlsl,KernelLanguage.Wgsl=>this.Wgsl,_=>this.Glsl };
        var Parts=Template.Split('{','}');
        // 分けた列の奇数番目が、引数の番号になる。
        for(var Index=1;Index<Parts.Length;Index+=2){ Parts[Index]=Arguments[Parts[Index][0]-'0']; }
        return string.Concat(Parts);
    }

    /// <summary><c>型.名前(引数の型,…)</c> から探す。</summary>
    internal static IntrinsicFragment?Find(string Signature){
        Table.TryGetValue(Signature,out var Found);
        return Found;
    }

    private static readonly Dictionary<string,IntrinsicFragment>Table=CreateTable();
    private static Dictionary<string,IntrinsicFragment>CreateTable(){
        const string Lerp="({0}*(1.0-{2})+{1}*{2})";
        var Items=new Dictionary<string,IntrinsicFragment>();
        void Scalar(string Name,int Arguments,IntrinsicFragment Fragment,params string[]Types){
            foreach(var Type in Types){
                var Signature="."+Name+"("+string.Join(",",Enumerable.Repeat(Type,Arguments))+")";
                Items["System.Math"+Signature]=Fragment;
                if(Type=="float"){ Items["System.MathF"+Signature]=Fragment; }
            }
        }
        void OnlyF(string Name,int Arguments,IntrinsicFragment Fragment)=>Items["System.MathF."+Name+"("+string.Join(",",Enumerable.Repeat("float",Arguments))+")"]=Fragment;
        void Vector(string Name,string Arguments,IntrinsicFragment Fragment){
            foreach(var Size in new[]{ 2,3,4 }){
                var Type="System.Numerics.Vector"+Size;
                Items[Type+"."+Name+"("+Arguments.Replace("V",Type)+")"]=Fragment;
            }
        }
        Scalar("Abs",1,new("abs({0})"),"float","int");
        Scalar("Min",2,new("min({0},{1})"),"float","int","uint");
        Scalar("Max",2,new("max({0},{1})"),"float","int","uint");
        Scalar("Clamp",3,new("clamp({0},{1},{2})"),"float","int","uint");
        Scalar("Sign",1,new("int(sign({0}))","i32(sign({0}))","int(sign({0}))"),"float","int");
        foreach(var Name in new[]{ "Floor","Sqrt","Exp","Log","Log2","Sin","Cos","Tan","Asin","Acos","Atan" }){ OnlyF(Name,1,new(Name.ToLowerInvariant()+"({0})")); }
        OnlyF("Ceiling",1,new("ceil({0})"));
        OnlyF("Truncate",1,new("trunc({0})"));
        OnlyF("Round",1,new("round({0})","round({0})","roundEven({0})"));
        OnlyF("Pow",2,new("pow({0},{1})"));
        OnlyF("Atan2",2,new("atan2({0},{1})","atan2({0},{1})","atan({0},{1})"));
        Items["float.Lerp(float,float,float)"]=new(Lerp);
        Items["System.BitConverter.SingleToUInt32Bits(float)"]=new("asuint({0})","bitcast<u32>({0})","floatBitsToUint({0})");
        Items["System.BitConverter.SingleToInt32Bits(float)"]=new("asint({0})","bitcast<i32>({0})","floatBitsToInt({0})");
        Items["System.BitConverter.UInt32BitsToSingle(uint)"]=new("asfloat({0})","bitcast<f32>({0})","uintBitsToFloat({0})");
        Items["System.BitConverter.Int32BitsToSingle(int)"]=new("asfloat({0})","bitcast<f32>({0})","intBitsToFloat({0})");
        Vector("Dot","V,V",new("dot({0},{1})"));
        Vector("Length","",new("length({0})"));
        Vector("LengthSquared","",new("dot({0},{0})"));
        Vector("Distance","V,V",new("distance({0},{1})"));
        Vector("DistanceSquared","V,V",new("dot({0}-{1},{0}-{1})"));
        Vector("Normalize","V",new("normalize({0})"));
        Vector("Lerp","V,V,float",new(Lerp));
        Vector("Min","V,V",new("min({0},{1})"));
        Vector("Max","V,V",new("max({0},{1})"));
        Vector("Clamp","V,V,V",new("clamp({0},{1},{2})"));
        Vector("Abs","V",new("abs({0})"));
        Vector("SquareRoot","V",new("sqrt({0})"));
        Items["System.Numerics.Vector2.Reflect(System.Numerics.Vector2,System.Numerics.Vector2)"]=new("reflect({0},{1})");
        Items["System.Numerics.Vector3.Reflect(System.Numerics.Vector3,System.Numerics.Vector3)"]=new("reflect({0},{1})");
        Items["System.Numerics.Vector3.Cross(System.Numerics.Vector3,System.Numerics.Vector3)"]=new("cross({0},{1})");
        Items["CSharpGameEngine.Effects.OverLife.At(float,float)"]=new("ReadCurve1({0},{1},{2})"){ Prepare=static Writer=>Writer.RequireCurve(KernelType.Float) };
        Items["CSharpGameEngine.Effects.OverLife3.At(float,float)"]=new("ReadCurve3({0},{1},{2})"){ Prepare=static Writer=>Writer.RequireCurve(KernelType.Vector3) };
        const string Table="CSharpGameEngine.Effects.EffectTable.";
        const string First="Given[{0}+{1}]";
        const string Second="Given[{0}+{1}+1u]";
        const string Third="Given[{0}+{1}+2u]";
        Items[Table+"IsEmpty()"]=new("bool({0}==0u)");
        Items[Table+"Word(uint)"]=new(First);
        Items[Table+"Number(uint)"]=new($"asfloat({First})",$"bitcast<f32>({First})",$"uintBitsToFloat({First})");
        Items[Table+"Vector(uint)"]=new($"asfloat(uint3({First},{Second},{Third}))",$"bitcast<vec3<f32>>(vec3<u32>({First},{Second},{Third}))",$"uintBitsToFloat(uvec3({First},{Second},{Third}))");
        Items["CSharpGameEngine.Runtime.Physics.GravityQuery.VisualToward(float)"]=new("float3(0.0,-({0}),0.0)","vec3<f32>(0.0,-({0}),0.0)","vec3(0.0,-({0}),0.0)");
        return Items;
    }
}
