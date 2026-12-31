namespace AIGameEngine.Kernels;

/// <summary>Windows 用。DXC で翻訳する。</summary>
internal sealed class HlslWriter:KernelWriter{
    protected override KernelLanguage Language=>KernelLanguage.Hlsl;
    protected override string StructEnd=>"};";
    protected override string NameOf(KernelType Type){
        if(Type.Kind==KernelKind.Vector){return "float"+Type.Words;}
        return Type.Name;
    }
    protected override string Parameter(KernelVariable Variable){
        var Text=this.NameOf(Variable.Type)+" "+Variable.Name;
        if(Variable.IsReference){return "inout "+Text;}
        return Text;
    }
    protected override string Signature(string Name,string Parameters,KernelType Type)=>$"{this.NameOf(Type)} {Name}({Parameters})";
    protected override string Declaration(string Name,KernelType Type,string Value)=>$"{this.NameOf(Type)} {Name}={Value};";
    protected override string Member(KernelMember Member)=>$"{this.NameOf(Member.Type)} {Member.Name};";
    protected override string Zero(KernelType Type)=>$"(({this.NameOf(Type)})0)";
    protected override string Number(KernelType Type,string Digits)=>Type.Kind switch{KernelKind.UInt=>Digits+"u",KernelKind.Float=>Digits+"f",_=>Digits};
    /// <summary>HLSL の <c>%</c> は、符号の違う整数の答えが決まっていない。</summary>
    protected override string Remainder(BinaryExpression Value,string Left,string Right){
        if(Value.Type.Kind==KernelKind.Float){return $"fmod({Left},{Right})";}
        if(Value.Type.Kind==KernelKind.Int){
            this.Require("int IntRemainder(int Left,int Right){\n    return Left-Right*(Left/Right);\n}\n");
            return $"IntRemainder({Left},{Right})";
        }
        return base.Remainder(Value,Left,Right);
    }
    /// <summary>型の決まっていない定数をずらすと、DXC は幅をあいまいとみなす。</summary>
    protected override string Shifted(BinaryExpression Value,string Left){
        if(Value is {Operator:KernelOperator.ShiftLeft or KernelOperator.ShiftRight,Left:ConstantExpression,Type.Kind:KernelKind.Int}){return $"int({Left})";}
        return Left;
    }
    protected override string BitsToFloat(string Word)=>$"asfloat({Word})";
    protected override string FloatToBits(string Value)=>$"asuint({Value})";
    protected override string PackHalves(string Low,string High)=>$"(f32tof16({Low})|(f32tof16({High})<<16u))";
    protected override string AddWord(string Target,string Value)=>$"InterlockedAdd({Target},{Value})";

    protected override string ThreadValue(string Name)=>$"static uint {Name};";
    protected override void WriteBuffers(int ParameterRows,ISet<string>Buffers,bool AddsCells){
        this.Line($"cbuffer Parameters:register(b0){{ uint4 Params[{ParameterRows}]; }};");
        if(Buffers.Contains("Data")){this.Line("RWStructuredBuffer<uint> Data:register(u1);");}
        if(Buffers.Contains("Cells")){this.Line("RWStructuredBuffer<uint> Cells:register(u2);");}
        if(Buffers.Contains("Drawn")){this.Line("RWStructuredBuffer<uint> Drawn:register(u3);");}
        if(Buffers.Contains("Given")){this.Line("StructuredBuffer<uint> Given:register(t4);");}
        if(Buffers.Contains("Args")){this.Line("RWStructuredBuffer<uint> Args:register(u5);");}
    }
    protected override void OpenMain(){
        this.Line($"[numthreads({KernelProgram.GroupSize},1,1)]");
        this.Line("void main(uint3 Id:SV_DispatchThreadID){");
        this.Line("    uint Index=Id.x;");
    }
}
