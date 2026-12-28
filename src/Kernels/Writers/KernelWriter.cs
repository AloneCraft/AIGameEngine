using System.Globalization;
using System.Text;

namespace AIGameEngine.Kernels;

/// <summary>
/// 計算 1 回を文字列にする。3 つの言語で同じ所はここに置き、違う所だけを派生クラスが決める。
/// </summary>
internal abstract partial class KernelWriter {
    private readonly StringBuilder Text=new();
    /// <summary>使った順。先に使う物を呼ぶ関数は、必ず後ろに並ぶ。</summary>
    private readonly List<string>Helpers=[];
    private int Depth;
    /// <summary>格子を、置いた物ごとに分けるか。</summary>
    private bool UsesCellBase;

    internal static KernelWriter Create(KernelLanguage Language)=>Language switch{
        KernelLanguage.Hlsl=>new HlslWriter(),
        KernelLanguage.Wgsl=>new WgslWriter(),
        KernelLanguage.GlslVertex=>new GlslVertexWriter(),
        _=>new GlslWriter()
    };

    protected abstract KernelLanguage Language { get; }
    protected abstract string NameOf(KernelType Type);
    protected abstract string Parameter(KernelVariable Variable);
    protected abstract string Signature(string Name,string Parameters,KernelType Type);
    protected abstract string Declaration(string Name,KernelType Type,string Value);
    protected abstract string Member(KernelMember Member);
    protected abstract string StructEnd { get; }
    protected abstract string Zero(KernelType Type);
    protected abstract string Number(KernelType Type,string Digits);
    /// <summary>置き場の宣言。</summary>
    /// <param name="Buffers"><c>Params</c> のほかに使う置き場の名前。</param>
    protected abstract void WriteBuffers(int ParameterRows,ISet<string>Buffers,bool AddsCells);
    /// <summary>どの関数からも見える、1 本のスレッドの値。</summary>
    protected abstract string ThreadValue(string Name);
    protected abstract void OpenMain();
    protected abstract string AddWord(string Target,string Value);
    protected abstract string BitsToFloat(string Word);
    protected abstract string FloatToBits(string Value);
    protected virtual string Prologue=>string.Empty;
    /// <summary>描く物の 1 語を書く文。</summary>
    protected virtual string WriteDrawn(int Words,int At,string Value)=>$"Drawn[Index*{Words}u+{At}u]={Value};";
    /// <summary>できあがった文字列の、最後の直し。</summary>
    protected virtual string Complete(string Source)=>Source;
    protected virtual string ReadCell(string Place,bool AddsCells)=>Place;
    protected virtual string Variable(KernelVariable Variable)=>Variable.Name;
    protected virtual string VectorEqual(string Left,string Right)=>$"all({Left}=={Right})";
    /// <summary>演算の左の値。</summary>
    protected virtual string Shifted(BinaryExpression Value,string Left)=>Left;
    protected virtual string Remainder(BinaryExpression Value,string Left,string Right)=>$"({Left}%{Right})";
    /// <summary>関数の先頭で行う準備。</summary>
    protected virtual void BeginFunction(KernelFunction Function){ }

    internal string Write(KernelProgram Program,KernelPassBody Pass){
        var AddsCells=!Pass.AddedGrids.IsEmpty;
        this.Volume=Program.Volume;
        this.Use=Pass.Box;
        // 立体の格子の整数の値も、同じ置き場に足す。
        AddsCells|=Pass.Stages.Any(static Stage=>Stage.AddsVolume);
        this.AddsCells=AddsCells;
        this.UsesCellBase=Pass.Kind!=KernelPassKind.Plain&&!(Pass.AddedGrids.IsEmpty&&Pass.ReadGrids.IsEmpty);
        foreach(var Grid in Pass.ReadGrids){ this.WriteReadCell(Grid,AddsCells); }
        foreach(var Grid in Pass.AddedGrids){ this.WriteAddCell(Grid); }
        var Done=new HashSet<KernelFunction>();
        foreach(var Stage in Pass.Stages){ this.WriteFunction(Stage.Function,Done); }
        var Buffers=new HashSet<string>{ "Data" };
        if(AddsCells||!Pass.ReadGrids.IsEmpty||Program.Volume!=null){ Buffers.Add("Cells"); }
        if(Pass.Kind==KernelPassKind.Plain){
            if(Pass.Stages[0].Drawn!=null){ Buffers.Add("Drawn"); }
            this.WriteMain(Program,Pass);
        }else{
            Buffers.Add("Given");
            if(Pass.Kind is KernelPassKind.Draw or KernelPassKind.Fog){ Buffers.Add("Drawn"); }
            this.WriteParticleMain(Program,Program.Particles!,Pass);
        }
        return this.Finish(Program.StructTypes,Program.ParameterWords/4,Buffers,AddsCells);
    }
    private string Finish(IEnumerable<KernelType>StructTypes,int ParameterRows,ISet<string>Buffers,bool AddsCells){
        var Body=this.Text.ToString();
        // WebGPU は、宣言しても使わない置き場を自動の並びから外す。使う物だけを宣言すれば、宣言とつなぐ物がいつも一致する。
        Buffers.IntersectWith([..Buffers.Where(Name=>UsesBufferSymbol(Body,Name)||this.Helpers.Any(Helper=>UsesBufferSymbol(Helper,Name)))]);
        this.Text.Clear();
        this.Text.Append(this.Prologue);
        foreach(var Type in StructTypes){
            this.Line($"struct {Type.Name}{{");
            this.Depth++;
            foreach(var Member in Type.Members){ this.Line(this.Member(Member)); }
            this.Depth--;
            this.Line(this.StructEnd);
        }
        this.WriteBuffers(ParameterRows,Buffers,AddsCells);
        if(this.UsesCellBase){ this.Line(this.ThreadValue("CellBase")); }
        if(this.UsesBox){
            foreach(var Name in new[]{ "BoxAt","BoxData","BoxSums" }){ this.Line(this.ThreadValue(Name)); }
        }
        foreach(var Helper in this.Helpers){ this.Text.Append(Helper); }
        return this.Complete(this.Text.Append(Body).ToString());
    }

    private static bool UsesBufferSymbol(string Source,string Name){
        var Needle=Name+"[";
        var Index=0;
        while((Index=Source.IndexOf(Needle,Index,StringComparison.Ordinal))>=0){
            if(Index==0||(!char.IsLetterOrDigit(Source[Index-1])&&Source[Index-1]!='_'&&Source[Index-1]!='.')){
                return true;
            }
            Index+=Needle.Length;
        }
        return false;
    }

    protected void Line(string Content)=>this.Text.Append(' ',this.Depth*4).Append(Content).Append('\n');
    protected void Raw(string Content)=>this.Text.Append(Content);
    /// <summary>使ったときだけ、前に 1 度だけ書き出す関数。</summary>
    protected void Require(string Helper){
        if(!this.Helpers.Contains(Helper)){ this.Helpers.Add(Helper); }
    }
    private void Block(string Head,Action Body){
        this.Line(Head+"{");
        this.Depth++;
        Body();
        this.Depth--;
        this.Line("}");
    }

    private void WriteFunction(KernelFunction Function,HashSet<KernelFunction>Done){
        if(!Done.Add(Function)){ return; }
        foreach(var Called in Function.Calls){ this.WriteFunction(Called,Done); }
        this.Block(this.Signature(Function.Name,string.Join(",",Function.Parameters.Select(this.Parameter)),Function.Type),()=>{
            this.BeginFunction(Function);
            this.Statements(Function.Body);
        });
    }

    private void WriteMain(KernelProgram Program,KernelPassBody Pass){
        this.OpenMain();
        this.Depth++;
        var Index=new KernelVariable("Index",KernelType.UInt);
        this.Line(this.Declaration("Capacity",KernelType.UInt,"Params[0].y"));
        this.Line("if(Index>=Params[0].x){ return; }");
        var Element=new KernelVariable("Element",Program.Element);
        this.Line(this.Declaration(Element.Name,Element.Type,this.Zero(Element.Type)));
        string DataWord(int Word)=>$"Data[{Word}u*Capacity+Index]";
        foreach(var (Place,Word) in this.Places(Program,Element,Pass.Loads)){ this.Line(this.Value(Place)+"="+this.FromWord(Place.Type,DataWord(Word))+";"); }
        var Inputs=new Dictionary<KernelType,KernelVariable>();
        for(var Number=0;Number<Program.InputTypes.Length;Number++){
            var Type=Program.InputTypes[Number];
            if(!Pass.Stages.Any(Stage=>Stage.Roles.Any(Item=>Item.Role==StageRole.Input&&Item.Type==Type))){ continue; }
            var Input=new KernelVariable("Input"+Number,Type);
            Inputs.Add(Type,Input);
            this.Line(this.Declaration(Input.Name,Type,this.Zero(Type)));
            var Word=Program.Inputs[Number].Offset;
            foreach(var Leaf in Leaves(new VariableExpression(Input))){
                this.Line(this.Value(Leaf)+"="+this.FromWord(Leaf.Type,$"Params[{Word/4}].{"xyzw"[Word%4]}")+";");
                Word++;
            }
        }
        foreach(var Stage in Pass.Stages){
            var Arguments=Stage.Roles.Select(Item=>(KernelExpression)new VariableExpression(Item.Role switch{ StageRole.Element=>Element,StageRole.Index=>Index,_=>Inputs[Item.Type] })).ToArray();
            KernelVariable?Result=null;
            if(Stage.Drawn!=null){ Result=new("Result",Stage.Drawn); }
            this.Call(new(Stage.Function,Arguments,Result));
            if(Result==null){ continue; }
            var Word=0;
            foreach(var Leaf in Leaves(new VariableExpression(Result))){ this.Line($"Drawn[Index*{Result.Type.Words}u+{Word++}u]={this.ToWord(Leaf)};"); }
        }
        foreach(var (Place,Word) in this.Places(Program,Element,Pass.Stores)){ this.Line(DataWord(Word)+"="+this.ToWord(Place)+";"); }
        this.Depth--;
        this.Line("}");
    }
    private IEnumerable<(KernelExpression Place,int Word)>Places(KernelProgram Program,KernelVariable Element,IEnumerable<KernelMember>Members){
        foreach(var Member in Members){
            var Word=Program.Fields.First(Field=>Field.Name==Member.SourceName).Offset;
            foreach(var Leaf in Leaves(new MemberExpression(new VariableExpression(Element),Member))){ yield return (Leaf,Word++); }
        }
    }
    /// <summary>1 語ずつの値に分ける。順番は、CPU 側で語を並べる順と同じ。</summary>
    private static IEnumerable<KernelExpression>Leaves(KernelExpression Value){
        if(Value.Type.Members.IsEmpty){ return [Value]; }
        return Value.Type.Members.SelectMany(Member=>Leaves(new MemberExpression(Value,Member)));
    }
    private string FromWord(KernelType Type,string Word)=>Type.Kind switch{
        KernelKind.Float=>this.BitsToFloat(Word),
        KernelKind.Bool=>$"({Word}!=0u)",
        KernelKind.UInt=>Word,
        _=>$"{this.NameOf(Type)}({Word})"
    };
    private string ToWord(KernelExpression Value)=>Value.Type.Kind switch{
        KernelKind.Float=>this.FloatToBits(this.Value(Value)),
        KernelKind.UInt=>this.Value(Value),
        _=>$"{this.NameOf(KernelType.UInt)}({this.Value(Value)})"
    };

    private void WriteReadCell(KernelGrid Grid,bool AddsCells){
        var At=new KernelVariable("At",KernelType.Int);
        var Result=new KernelVariable("Result",Grid.Cell);
        this.Block(this.Signature("ReadCell"+Grid.Number,this.Parameter(At),Grid.Cell),()=>{
            this.Line(this.Declaration(Result.Name,Result.Type,this.Zero(Result.Type)));
            this.Block($"if(At>={this.Whole(0)}&&At<{this.Whole(Grid.Count)})",()=>{
                var Word=0;
                foreach(var Leaf in Leaves(new VariableExpression(Result))){ this.Line(this.Value(Leaf)+"="+this.FromWord(Leaf.Type,this.ReadCell(this.CellWord(Grid,Word++),AddsCells))+";"); }
            });
            this.Line("return Result;");
        });
    }
    private void WriteAddCell(KernelGrid Grid){
        var At=new KernelVariable("At",KernelType.Int);
        var Value=new KernelVariable("Value",Grid.Cell);
        this.Block(this.Signature("AddCell"+Grid.Number,this.Parameter(At)+","+this.Parameter(Value),KernelType.Void),()=>
            this.Block($"if(At>={this.Whole(0)}&&At<{this.Whole(Grid.Count)})",()=>{
                var Word=0;
                foreach(var Leaf in Leaves(new VariableExpression(Value))){ this.Line(this.AddWord(this.CellWord(Grid,Word++),this.ToWord(Leaf))+";"); }
            }));
    }
    private string CellWord(KernelGrid Grid,int Word)=>$"Cells[{this.CellStart}{Grid.Offset+Word}u+{this.NameOf(KernelType.UInt)}(At)*{Grid.Cell.Words}u]";
    private string CellStart {
        get {
            if(this.UsesCellBase){ return "CellBase+"; }
            return string.Empty;
        }
    }
    private string Whole(int Value)=>this.Number(KernelType.Int,Value.ToString(CultureInfo.InvariantCulture));

    private void Statements(IReadOnlyList<KernelStatement>Items){
        foreach(var Item in Items){ this.Statement(Item); }
    }
    private void Statement(KernelStatement Item){
        switch(Item){
            case DeclareStatement Declare:
                this.Line(this.Declaration(Declare.Variable.Name,Declare.Variable.Type,this.Value(Declare.Value)));
                break;
            case AssignStatement Assign:
                this.Line(this.Value(Assign.Place)+"="+this.Value(Assign.Value)+";");
                break;
            case CallStatement Call:
                this.Call(Call);
                break;
            case AddCellStatement Add:
                this.Line($"AddCell{Add.Grid.Number}({this.Value(Add.At)},{this.Value(Add.Value)});");
                break;
            case AddVolumeStatement Add:
                this.AddToVolume(Add);
                break;
            case IfStatement If:
                this.Block("if"+this.Enclosed(If.Condition),()=>this.Statements(If.Then));
                if(If.Else.Count>0){ this.Block("else",()=>this.Statements(If.Else)); }
                break;
            case ForStatement For:
                this.Block($"for({this.Declaration(For.Counter.Name,For.Counter.Type,this.Value(For.Start))}{this.Value(For.Condition)};{For.Counter.Name}={this.Value(For.Next)})",()=>this.Statements(For.Body));
                break;
            case BreakStatement:
                this.Line("break;");
                break;
            case ContinueStatement:
                this.Line("continue;");
                break;
            case ReturnStatement { Value:null }:
                this.Line("return;");
                break;
            case ReturnStatement Return:
                this.Line("return "+this.Value(Return.Value!)+";");
                break;
            default:
                throw new InvalidOperationException("No text for "+Item.GetType().Name);
        }
    }
    protected virtual void Call(CallStatement Call)=>this.WriteCall(Call,Call.Arguments.Select(this.Value));
    protected void WriteCall(CallStatement Call,IEnumerable<string>Arguments){
        var Invocation=Call.Function.Name+"("+string.Join(",",Arguments)+")";
        if(Call.Result==null){
            this.Line(Invocation+";");
        }else{
            this.Line(this.Declaration(Call.Result.Name,Call.Result.Type,Invocation));
        }
    }

    /// <summary>条件を囲むかっこ。演算のかっこがあれば重ねない。DXC は、二重のかっこを書き間違いとみなす。</summary>
    private string Enclosed(KernelExpression Item){
        var Text=this.Value(Item);
        if(Item is UnaryExpression or BinaryExpression { Left.Type.Kind:not KernelKind.Vector,Operator:not KernelOperator.Remainder }){ return Text; }
        return $"({Text})";
    }

    /// <summary>演算は必ずかっこで囲む。優先順位が言語ごとに違っても、C# の読み方のまま計算する。</summary>
    protected string Value(KernelExpression Item){
        switch(Item){
            case ConstantExpression Constant:return this.Constant(Constant);
            case ZeroExpression Zero:return this.Zero(Zero.Type);
            case VariableExpression Variable:return this.Variable(Variable.Variable);
            case MemberExpression { Target:VolumeExpression { Read:VolumeRead.Cell or VolumeRead.Place } Volume } Part:return this.VolumeText(Volume,Part.Member);
            case VolumeExpression Volume:return this.VolumeText(Volume,null);
            case MemberExpression Member:return this.Value(Member.Target)+"."+Member.Member.Name;
            case UnaryExpression Unary:
                var Sign=Unary.Operator switch{ KernelOperator.Negate=>"-",KernelOperator.Not=>"!",_=>"~" };
                return $"({Sign}{this.Value(Unary.Operand)})";
            case BinaryExpression Binary:return this.Binary(Binary);
            case ConvertExpression Convert:return this.Convert(Convert);
            case ConstructExpression Construct:return this.NameOf(Construct.Type)+"("+string.Join(",",Construct.Parts.Select(this.Value))+")";
            case IntrinsicExpression Intrinsic:
                Intrinsic.Fragment.Prepare?.Invoke(this);
                return Intrinsic.Fragment.Write(this.Language,[..Intrinsic.Arguments.Select(this.Value)]);
            case CallExpression Call:return Call.Function.Name+"("+string.Join(",",Call.Arguments.Select(this.Value))+")";
            case WordExpression Word:return $"{Word.Buffer}[{this.Value(Word.At)}]";
            case CellExpression Cell:return $"ReadCell{Cell.Grid.Number}({this.Value(Cell.At)})";
            default:throw new InvalidOperationException("No text for "+Item.GetType().Name);
        }
    }

    private string Constant(ConstantExpression Constant){
        switch(Constant.Value){
            case bool Flag:
                if(Flag){ return "true"; }
                return "false";
            case uint Whole:return this.Number(KernelType.UInt,Whole.ToString(CultureInfo.InvariantCulture));
            // 2147483648 は int の外なので、そのままでは書けない。
            case int.MinValue:return $"({this.Whole(-int.MaxValue)}-{this.Whole(1)})";
            case int Whole:
                var Digits=this.Whole(Whole);
                if(Whole<0){ return $"({Digits})"; }
                return Digits;
            case float Real:
                var Written=Real.ToString("R",CultureInfo.InvariantCulture);
                if(Written.IndexOfAny(['.','E'])<0){ Written+=".0"; }
                Written=this.Number(KernelType.Float,Written);
                if(Written[0]=='-'){ return $"({Written})"; }
                return Written;
            default:throw new InvalidOperationException("No text for the constant "+Constant.Value);
        }
    }

    private string Binary(BinaryExpression Item){
        var (Left,Right)=(this.Value(Item.Left),this.Value(Item.Right));
        if(Item.Left.Type.Kind==KernelKind.Vector){
            if(Item.Operator==KernelOperator.Equal){ return this.VectorEqual(Left,Right); }
            if(Item.Operator==KernelOperator.NotEqual){ return "(!"+this.VectorEqual(Left,Right)+")"; }
        }
        if(Item.Operator==KernelOperator.Remainder){ return this.Remainder(Item,Left,Right); }
        var Sign=Item.Operator switch{
            KernelOperator.Add=>"+",KernelOperator.Subtract=>"-",KernelOperator.Multiply=>"*",KernelOperator.Divide=>"/",
            KernelOperator.And=>"&",KernelOperator.Or=>"|",KernelOperator.Xor=>"^",KernelOperator.ShiftLeft=>"<<",KernelOperator.ShiftRight=>">>",
            KernelOperator.LogicalAnd=>"&&",KernelOperator.LogicalOr=>"||",KernelOperator.Equal=>"==",KernelOperator.NotEqual=>"!=",
            KernelOperator.Less=>"<",KernelOperator.LessEqual=>"<=",KernelOperator.Greater=>">",KernelOperator.GreaterEqual=>">=",
            _=>throw new InvalidOperationException("No text for "+Item.Operator)
        };
        return $"({this.Shifted(Item,Left)}{Sign}{Right})";
    }

    /// <summary>
    /// 小数から整数へは、C# と同じく、範囲の外を端の値にする。GPU の言語はこれを決めていないか、言語ごとに違う。
    /// NaN の答えは決めない。
    /// </summary>
    private string Convert(ConvertExpression Item){
        var Operand=this.Value(Item.Operand);
        if(Item.Operand.Type.Kind!=KernelKind.Float){ return $"{this.NameOf(Item.Type)}({Operand})"; }
        var (Name,Low,Over,Top)=("ToInt","-2147483648.0","2147483648.0","2147483647");
        if(Item.Type.Kind==KernelKind.UInt){ (Name,Low,Over,Top)=("ToUInt","0.0","4294967296.0","4294967295"); }
        string Real(string Digits)=>this.Number(KernelType.Float,Digits);
        this.Require($"{this.Signature(Name,this.Parameter(new("Value",KernelType.Float)),Item.Type)}{{\n    if(Value>={Real(Over)}){{ return {this.Number(Item.Type,Top)}; }}\n    return {this.NameOf(Item.Type)}(max(Value,{Real(Low)}));\n}}\n");
        return $"{Name}({Operand})";
    }
}
