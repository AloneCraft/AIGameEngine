namespace CSharpGameEngine.Kernels;

/// <summary>Windows 用。DXC で翻訳する。</summary>
internal sealed class HlslWriter:KernelWriter {
    protected override KernelLanguage Language=>KernelLanguage.Hlsl;
    protected override string StructEnd=>"};";
    protected override string NameOf(KernelType Type){
        if(Type.Kind==KernelKind.Vector){ return "float"+Type.Words; }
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
    protected override string Zero(KernelType Type)=>$"(({this.NameOf(Type)})0)";
    protected override string Number(KernelType Type,string Digits)=>Type.Kind switch{ KernelKind.UInt=>Digits+"u",KernelKind.Float=>Digits+"f",_=>Digits };
    protected override string Remainder(BinaryExpression Value,string Left,string Right){
        if(Value.Type.Kind==KernelKind.Float){ return $"fmod({Left},{Right})"; }
        return base.Remainder(Value,Left,Right);
    }
    /// <summary>型の決まっていない定数をずらすと、DXC は幅をあいまいとみなす。</summary>
    protected override string Shifted(BinaryExpression Value,string Left){
        if(Value is { Operator:KernelOperator.ShiftLeft or KernelOperator.ShiftRight,Left:ConstantExpression,Type.Kind:KernelKind.Int }){ return $"int({Left})"; }
        return Left;
    }
    protected override string BitsToFloat(string Word)=>$"asfloat({Word})";
    protected override string FloatToBits(string Value)=>$"asuint({Value})";
    protected override string AddWord(string Target,string Value)=>$"InterlockedAdd({Target},{Value})";

    protected override void WriteBuffers(int ParameterRows,bool UsesCells,bool AddsCells,bool Draws){
        this.Line($"cbuffer Parameters:register(b0){{ uint4 Params[{ParameterRows}]; }};");
        this.Line("RWStructuredBuffer<uint> Data:register(u1);");
        if(UsesCells){ this.Line("RWStructuredBuffer<uint> Cells:register(u2);"); }
        if(Draws){ this.Line("RWStructuredBuffer<uint> Drawn:register(u3);"); }
    }
    protected override void OpenMain(){
        this.Line($"[numthreads({KernelProgram.GroupSize},1,1)]");
        this.Line("void main(uint3 Id:SV_DispatchThreadID){");
        this.Line("    uint Index=Id.x;");
    }
}
