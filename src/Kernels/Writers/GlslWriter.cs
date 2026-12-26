namespace CSharpGameEngine.Kernels;

/// <summary>Android 用（GLSL ES 3.1）。</summary>
internal class GlslWriter:KernelWriter {
    protected override KernelLanguage Language=>KernelLanguage.Glsl;
    protected override string Prologue=>$"#version 310 es\nprecision highp float;\nprecision highp int;\nlayout(local_size_x={KernelProgram.GroupSize}) in;\n";
    protected override string StructEnd=>"};";
    protected override string NameOf(KernelType Type){
        if(Type.Kind==KernelKind.Vector){ return "vec"+Type.Words; }
        return Type.Name;
    }
    protected override string Parameter(KernelVariable Variable){
        var Text=this.NameOf(Variable.Type)+" "+Variable.Name;
        if(Variable.IsReference){ return "inout "+Text; }
        return Text;
    }
    protected override string Signature(string Name,string Parameters,KernelType Type)=>$"{this.NameOf(Type)} {Name}({Parameters})";
    protected override string Declaration(string Name,KernelType Type,string Value)=>$"{this.NameOf(Type)} {Name}={Value};";
    protected override string Member(KernelMember Member)=>$"{this.NameOf(Member.Type)} {Member.Name};";
    protected override string Zero(KernelType Type)=>Type.Kind switch{
        KernelKind.Bool=>"false",
        KernelKind.Struct=>$"{Type.Name}({string.Join(",",Type.Members.Select(Member=>this.Zero(Member.Type)))})",
        KernelKind.Vector=>$"{this.NameOf(Type)}(0.0)",
        KernelKind.Float=>"0.0",
        KernelKind.UInt=>"0u",
        _=>"0"
    };
    protected override string Number(KernelType Type,string Digits){
        if(Type.Kind==KernelKind.UInt){ return Digits+"u"; }
        return Digits;
    }
    /// <summary>ES の <c>%</c> は、小数で使えず、負の整数の答えも決まっていない。</summary>
    protected override string Remainder(BinaryExpression Value,string Left,string Right){
        switch(Value.Type.Kind){
            case KernelKind.Float:
                this.Require("float FloatRemainder(float Left,float Right){\n    return Left-Right*trunc(Left/Right);\n}\n");
                return $"FloatRemainder({Left},{Right})";
            case KernelKind.Int:
                this.Require("int IntRemainder(int Left,int Right){\n    return Left-Right*(Left/Right);\n}\n");
                return $"IntRemainder({Left},{Right})";
            default:
                return base.Remainder(Value,Left,Right);
        }
    }
    protected override string VectorEqual(string Left,string Right)=>$"({Left}=={Right})";
    protected override string BitsToFloat(string Word)=>$"uintBitsToFloat({Word})";
    protected override string FloatToBits(string Value)=>$"floatBitsToUint({Value})";
    protected override string PackHalves(string Low,string High)=>$"packHalf2x16(vec2({Low},{High}))";
    protected override string AddWord(string Target,string Value)=>$"atomicAdd({Target},{Value})";

    protected override string ThreadValue(string Name)=>$"uint {Name};";
    protected override void WriteBuffers(int ParameterRows,ISet<string>Buffers,bool AddsCells){
        this.Line($"layout(std140,binding=0) uniform Parameters{{ uvec4 Params[{ParameterRows}]; }};");
        if(Buffers.Contains("Data")){ this.Line("layout(std430,binding=1) buffer DataWords{ uint Data[]; };"); }
        if(Buffers.Contains("Cells")){ this.Line("layout(std430,binding=2) buffer CellWords{ uint Cells[]; };"); }
        if(Buffers.Contains("Drawn")){ this.Line("layout(std430,binding=3) buffer DrawnWords{ uint Drawn[]; };"); }
        if(Buffers.Contains("Given")){ this.Line("layout(std430,binding=4) readonly buffer GivenWords{ uint Given[]; };"); }
        if(Buffers.Contains("Args")){ this.Line("layout(std430,binding=5) buffer ArgsWords{ uint Args[]; };"); }
    }
    protected override void OpenMain(){
        this.Line("void main(){");
        this.Line("    uint Index=gl_GlobalInvocationID.x;");
    }
}
