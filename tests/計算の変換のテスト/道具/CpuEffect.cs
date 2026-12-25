using System.Numerics;
using System.Reflection;
using CSharpGameEngine.Effects;

namespace CSharpGameEngine.Kernels.Tests;

/// <summary>同じ C# を、翻訳せずに CPU で動かす。段は 1 つずつ、全部の粒について終えてから次へ進む。</summary>
internal sealed class CpuEffect {
    private readonly MethodInfo[]Stages;
    private readonly Dictionary<Type,object>Grids=[];
    private readonly Dictionary<Type,object>Inputs;
    internal Type Element { get; }
    internal object[]Rows { get; }
    /// <summary>描く段が返した物。段の順に、粒の数だけ並ぶ。</summary>
    internal List<object[]>Drawn { get; }=[];

    internal CpuEffect(Type Effect,object[]Rows,params object[]Inputs){
        this.Stages=[..Effect.GetMethods(BindingFlags.Public|BindingFlags.Static|BindingFlags.DeclaredOnly).OrderBy(static Method=>Method.MetadataToken)];
        this.Rows=Rows;
        this.Element=Rows[0].GetType();
        this.Inputs=Inputs.ToDictionary(static Input=>Input.GetType());
        foreach(var Type in this.Stages.SelectMany(static Stage=>Stage.GetParameters()).Select(static Parameter=>Plain(Parameter.ParameterType)).Where(IsGrid).Distinct()){
            this.Grids[Type]=Activator.CreateInstance(Type,Type.GetGenericArguments()[0].GetCustomAttribute<EffectCellsAttribute>()!.Count)!;
        }
    }

    internal static Type Plain(Type Type){
        if(Type.IsByRef){ return Type.GetElementType()!; }
        return Type;
    }
    private static bool IsGrid(Type Type)=>Type.IsGenericType&&Type.GetGenericTypeDefinition()==typeof(EffectGrid<>);

    internal void Step(){
        this.Drawn.Clear();
        foreach(var Stage in this.Stages){
            var Parameters=Stage.GetParameters();
            var Row=Array.FindIndex(Parameters,Parameter=>Plain(Parameter.ParameterType)==this.Element);
            var Number=Array.FindIndex(Parameters,static Parameter=>Parameter.ParameterType==typeof(uint));
            var Arguments=new object[Parameters.Length];
            for(var Index=0;Index<Arguments.Length;Index++){
                var Type=Plain(Parameters[Index].ParameterType);
                if(IsGrid(Type)){
                    Arguments[Index]=this.Grids[Type];
                }else if(Index!=Row&&Index!=Number){
                    Arguments[Index]=this.Inputs[Type];
                }
            }
            var Results=new object[this.Rows.Length];
            for(var Index=0;Index<this.Rows.Length;Index++){
                Arguments[Row]=this.Rows[Index];
                if(Number>=0){ Arguments[Number]=(uint)Index; }
                var Result=Stage.Invoke(null,Arguments);
                if(Parameters[Row].ParameterType.IsByRef&&!Parameters[Row].IsIn){ this.Rows[Index]=Arguments[Row]; }
                Results[Index]=Result!;
            }
            if(Stage.ReturnType!=typeof(void)){ this.Drawn.Add(Results); }
        }
    }

    internal uint[]GridWords(){
        var Words=new List<uint>();
        foreach(var (Type,Grid) in this.Grids){
            var Item=Type.GetProperty("Item")!;
            var Count=Type.GetGenericArguments()[0].GetCustomAttribute<EffectCellsAttribute>()!.Count;
            for(var Index=0;Index<Count;Index++){ Pack(Item.GetValue(Grid,[Index])!,Words); }
        }
        return [..Words];
    }

    internal static FieldInfo[]FieldsOf(Type Type)=>[..Type.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).OrderBy(static Field=>Field.MetadataToken)];

    /// <summary>値を、宣言した順に 32 ビットの語へ並べる。</summary>
    internal static void Pack(object Value,List<uint>Words){
        switch(Value){
            case float Number:Words.Add(BitConverter.SingleToUInt32Bits(Number));break;
            case int Number:Words.Add((uint)Number);break;
            case uint Number:Words.Add(Number);break;
            case bool Flag:Words.Add(Convert.ToUInt32(Flag));break;
            case Enum Name:Pack(Convert.ChangeType(Name,Enum.GetUnderlyingType(Name.GetType()),null),Words);break;
            case Vector2 Vector:Words.AddRange(Bits(Vector.X,Vector.Y));break;
            case Vector3 Vector:Words.AddRange(Bits(Vector.X,Vector.Y,Vector.Z));break;
            case Vector4 Vector:Words.AddRange(Bits(Vector.X,Vector.Y,Vector.Z,Vector.W));break;
            default:
                foreach(var Field in FieldsOf(Value.GetType())){ Pack(Field.GetValue(Value)!,Words); }
                break;
        }
    }
    private static IEnumerable<uint>Bits(params float[]Values)=>Values.Select(BitConverter.SingleToUInt32Bits);
}
