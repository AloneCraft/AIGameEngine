using System.Reflection;

namespace CSharpGameEngine.Kernels.Tests;

/// <summary>同じ入力を CPU と GPU で動かし、値の名前ごとに語を並べる。</summary>
internal sealed class Comparison {
    internal required KernelProgram Program { get; init; }
    internal required CpuEffect Cpu { get; init; }
    internal required GpuMemory Gpu { get; init; }
    internal int Rows=>this.Cpu.Rows.Length;

    internal static Comparison Run(EffectSource Source,Func<Type,int,object>MakeRow,int Rows,KernelLanguage Language,KernelOptions?Options=null,int Steps=1,Func<Type,object[]>?MakeInputs=null){
        var Program=Source.Program(Options);
        var Effect=Source.Load();
        var Element=Array.Find(Effect.GetNestedTypes(),static Type=>Type.Name is "Row" or "Spark" or "sample")!;
        var Items=Enumerable.Range(0,Rows).Select(Index=>MakeRow(Element,Index)).ToArray();
        var Inputs=MakeInputs?.Invoke(Effect)??[];
        var Parameters=new uint[Program.ParameterWords];
        Parameters[0]=Parameters[1]=(uint)Rows;
        foreach(var Input in Program.Inputs){
            var Words=new List<uint>();
            CpuEffect.Pack(Inputs.Single(Item=>Item.GetType().FullName!.Replace('+','.')==Input.TypeName),Words);
            Assert.Equal(Input.Words,Words.Count);
            Words.CopyTo(Parameters,Input.Offset);
        }
        var Data=new uint[Program.Stride*Rows];
        for(var Index=0;Index<Rows;Index++){
            foreach(var Field in Program.Fields){
                var Words=WordsOf(Items[Index],Field.Name);
                Assert.Equal(Field.Words,Words.Count);
                for(var Word=0;Word<Words.Count;Word++){ Data[(Field.Offset+Word)*Rows+Index]=Words[Word]; }
            }
        }
        var Cpu=new CpuEffect(Effect,Items,Inputs);
        for(var Step=0;Step<Steps;Step++){ Cpu.Step(); }
        return new(){ Program=Program,Cpu=Cpu,Gpu=CSharpGameEngine.Kernels.Tests.Gpu.Run(Program,Language,Parameters,Data,Rows,Steps) };
    }

    private static List<uint>WordsOf(object Row,string Field){
        var Words=new List<uint>();
        CpuEffect.Pack(Array.Find(CpuEffect.FieldsOf(Row.GetType()),Item=>Item.Name==Field)!.GetValue(Row)!,Words);
        return Words;
    }

    internal uint[]CpuWords(int Row,string Field)=>[..WordsOf(this.Cpu.Rows[Row],Field)];
    internal uint[]GpuWords(int Row,string Field)=>Words(this.Program,this.Gpu,this.Rows,Row,Field);
    internal static uint[]Words(KernelProgram Program,GpuMemory Memory,int Rows,int Row,string Field){
        var Place=Program.Fields.Single(Item=>Item.Name==Field);
        return [..Enumerable.Range(0,Place.Words).Select(Word=>Memory.Data[(Place.Offset+Word)*Rows+Row])];
    }
    internal float CpuFloat(int Row,string Field,int Word=0)=>BitConverter.UInt32BitsToSingle(this.CpuWords(Row,Field)[Word]);
    internal float GpuFloat(int Row,string Field,int Word=0)=>BitConverter.UInt32BitsToSingle(this.GpuWords(Row,Field)[Word]);

    /// <summary>全部の値が 1 ビットも違わないことを確かめる。</summary>
    internal void AssertSame(params string[]Except){
        foreach(var Field in this.Program.Fields.Where(Field=>!Except.Contains(Field.Name))){
            for(var Row=0;Row<this.Rows;Row++){
                var (Expected,Actual)=(this.CpuWords(Row,Field.Name),this.GpuWords(Row,Field.Name));
                if(!Expected.AsSpan().SequenceEqual(Actual)){ Assert.Fail($"{Field.Name} の {Row} 番: CPU {Show(Expected)}, GPU {Show(Actual)}"); }
            }
        }
    }
    private static string Show(uint[]Words)=>string.Join(" ",Words.Select(static Word=>$"{(int)Word} ({BitConverter.UInt32BitsToSingle(Word)})"));

    internal static object Set(object Target,string Field,object Value){
        Target.GetType().GetField(Field,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)!.SetValue(Target,Value);
        return Target;
    }
}
