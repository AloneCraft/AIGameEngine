namespace CSharpGameEngine.Kernels;

/// <summary>ブラウザー用。WebGPU にそのまま渡す。</summary>
internal sealed class WgslWriter:KernelWriter {
    private int Parts;
    protected override KernelLanguage Language=>KernelLanguage.Wgsl;
    protected override string StructEnd=>"}";
    protected override string NameOf(KernelType Type)=>Type.Kind switch{
        KernelKind.Int=>"i32",
        KernelKind.UInt=>"u32",
        KernelKind.Float=>"f32",
        KernelKind.Vector=>$"vec{Type.Words}<f32>",
        _=>Type.Name
    };
    protected override string Parameter(KernelVariable Variable){
        if(Variable.IsReference){ return $"{Variable.Name}:ptr<function,{this.NameOf(Variable.Type)}>"; }
        return $"{GivenName(Variable)}:{this.NameOf(Variable.Type)}";
    }
    /// <summary>引数は書き換えられないので、書き換える物は別の名前で受けて写す。名前は必ず数字で終わるので、重ならない。</summary>
    private static string GivenName(KernelVariable Variable){
        if(Variable.IsAssigned){ return Variable.Name+"g"; }
        return Variable.Name;
    }
    protected override void BeginFunction(KernelFunction Function){
        foreach(var Parameter in Function.Parameters.Where(static Item=>Item is { IsReference:false,IsAssigned:true })){
            this.Line(this.Declaration(Parameter.Name,Parameter.Type,GivenName(Parameter)));
        }
    }
    protected override string Signature(string Name,string Parameters,KernelType Type){
        if(Type.Kind==KernelKind.Void){ return $"fn {Name}({Parameters})"; }
        return $"fn {Name}({Parameters})->{this.NameOf(Type)}";
    }
    protected override string Declaration(string Name,KernelType Type,string Value)=>$"var {Name}:{this.NameOf(Type)}={Value};";
    protected override string Member(KernelMember Member)=>$"{Member.Name}:{this.NameOf(Member.Type)},";
    protected override string Zero(KernelType Type)=>this.NameOf(Type)+"()";
    protected override string Number(KernelType Type,string Digits)=>Type.Kind switch{ KernelKind.UInt=>Digits+"u",KernelKind.Float=>Digits+"f",_=>Digits+"i" };
    protected override string Variable(KernelVariable Variable){
        if(Variable.IsReference){ return $"(*{Variable.Name})"; }
        return Variable.Name;
    }
    protected override string BitsToFloat(string Word)=>$"bitcast<f32>({Word})";
    protected override string FloatToBits(string Value)=>$"bitcast<u32>({Value})";
    protected override string PackHalves(string Low,string High)=>$"pack2x16float(vec2<f32>({Low},{High}))";
    protected override string AddWord(string Target,string Value)=>$"atomicAdd(&{Target},{Value})";
    protected override string ReadCell(string Place,bool AddsCells){
        if(AddsCells){ return $"atomicLoad(&{Place})"; }
        return Place;
    }

    /// <summary>値の一部を指すポインターは、対応しない環境がある。変数に写して渡し、後で戻す。参照は重ならないので、答えは同じになる。</summary>
    protected override void Call(CallStatement Call){
        var Arguments=new List<string>();
        var Back=new List<string>();
        for(var Index=0;Index<Call.Arguments.Count;Index++){
            var Argument=Call.Arguments[Index];
            if(!Call.Function.Parameters[Index].IsReference){
                Arguments.Add(this.Value(Argument));
            }else if(Argument is VariableExpression { Variable:var Whole }){
                if(Whole.IsReference){
                    Arguments.Add(Whole.Name);
                }else{
                    Arguments.Add("&"+Whole.Name);
                }
            }else{
                var Part="Part"+this.Parts++;
                this.Line(this.Declaration(Part,Argument.Type,this.Value(Argument)));
                Arguments.Add("&"+Part);
                Back.Add($"{this.Value(Argument)}={Part};");
            }
        }
        this.WriteCall(Call,Arguments);
        foreach(var Item in Back){ this.Line(Item); }
    }

    protected override string ThreadValue(string Name)=>$"var<private> {Name}:u32;";
    protected override void WriteBuffers(int ParameterRows,ISet<string>Buffers,bool AddsCells){
        this.Line($"@group(0) @binding(0) var<uniform> Params:array<vec4<u32>,{ParameterRows}>;");
        if(Buffers.Contains("Data")){ this.Line("@group(0) @binding(1) var<storage,read_write> Data:array<u32>;"); }
        var Word="u32";
        if(AddsCells){ Word="atomic<u32>"; }
        if(Buffers.Contains("Cells")){ this.Line($"@group(0) @binding(2) var<storage,read_write> Cells:array<{Word}>;"); }
        if(Buffers.Contains("Drawn")){ this.Line("@group(0) @binding(3) var<storage,read_write> Drawn:array<u32>;"); }
        if(Buffers.Contains("Given")){ this.Line("@group(0) @binding(4) var<storage,read> Given:array<u32>;"); }
        if(Buffers.Contains("Args")){ this.Line("@group(0) @binding(5) var<storage,read_write> Args:array<u32>;"); }
    }
    protected override void OpenMain(){
        this.Line($"@compute @workgroup_size({KernelProgram.GroupSize})");
        this.Line("fn main(@builtin(global_invocation_id) Id:vec3<u32>){");
        this.Line("    let Index=Id.x;");
    }
}
