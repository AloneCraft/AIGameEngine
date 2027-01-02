using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Particles;
/// <summary>GPU の計算へ渡す値の並び。C# の式 1 つに、決まった行（uint4）を割り当てる。</summary>
internal sealed class GpuValues{
    /// <summary>生まれた時刻に合わせて、前のコマと今のコマの間を取る値（粒の環境.間にする と同じ物）。</summary>
    private static readonly HashSet<string> Between=new(StringComparer.Ordinal){
        "Time","RealTime","System_Age","Owner_TimeSinceRendered","Owner_LODDistance","Owner_LODDistanceFraction","Owner_Position","Owner_Velocity","Owner_Scale","Owner_SystemXAxis","Owner_SystemYAxis","Owner_SystemZAxis","Owner_Rotation",
    };
    private readonly record struct One(string Text,HlslType Type,int Row,int Before);
    private readonly Dictionary<string,One> Known=new(StringComparer.Ordinal);
    private readonly SortedDictionary<string,(int Row,string Kind)> Doors=new(StringComparer.Ordinal);
    /// <summary>見出しの行の数。並びは 粒子.hlsl と、ゲーム側の 計算する放出元 が決める。</summary>
    internal const int Header=8;
    internal int Rows{get;private set;}=Header;
    /// <summary>粒ごとに変わる値。粒子.hlsl が決める。</summary>
    private static readonly Regex Own=new("^c\\.(\\w+)$",RegexOptions.Compiled);
    private static readonly Regex Made=new("^new (Vector|I|B)([234])\\((.*)\\)$",RegexOptions.Compiled);
    /// <summary>C# で書いた値の式を、HLSL の名前か定数にする。</summary>
    internal string Name(string Text,HlslType Type){
        // 今の数は GPU の側にある。CPU が知っている数は、数コマ前の物。
        if(Text=="this.NumParticles"){return "Storage[COUNTS]";}
        if(Text.StartsWith("p.",StringComparison.Ordinal)){return "ParticleNow."+Text[2..].TrimStart('@');}
        if(Text=="c.Owner_Position"){Text="c.E.Owner_Position";}
        if(Own.Match(Text) is{Success:true} Local){return "C_"+Local.Groups[1].Value;}
        if(Text.StartsWith("default(",StringComparison.Ordinal)){return $"(({GpuWriter.TypeName(Type)})0)";}
        if(Text is "true" or "false"||Regex.IsMatch(Text,"^-?[0-9.]+(E[-+]?[0-9]+)?f?$")){return Plain(Text);}
        if(Made.Match(Text) is{Success:true} Many){
            var Word=Many.Groups[1].Value switch{"Vector"=>"float","B"=>"bool",_=>"int"};
            return $"{Word}{Many.Groups[2].Value}({string.Join(',',Many.Groups[3].Value.Split(',').Select(Plain))})";
        }
        if(Text.StartsWith("new Matrix4x4(",StringComparison.Ordinal)){return $"float4x4({string.Join(',',Text[14..^1].Split(',').Select(Plain))})";}
        if(this.Known.TryGetValue(Text,out var Same)){return "GivenRow"+Same.Row;}
        if(Type.IsStruct&&Type.Name is not("NiagaraID" or "NiagaraEmitterID" or "NiagaraSpawnInfo" or "FViewInfo")){throw new FormatException(T($"構造体「{Type.Name}」は、GPU の計算へ渡せません。",$"Struct \"{Type.Name}\" cannot be passed to a GPU simulation.",$"La estructura «{Type.Name}» no se puede pasar a una simulación de GPU.",$"结构体“{Type.Name}”无法传给 GPU 计算。",$"구조체 '{Type.Name}'은(는) GPU 계산에 전달할 수 없습니다."));}
        int Size;
        if(Type.Name=="FViewInfo"){Size=16;}else{Size=Math.Max(Type.Rows,1);}
        var Row=this.Rows;
        this.Rows+=Size;
        var Before=-1;
        if(Text.StartsWith("c.E.",StringComparison.Ordinal)&&Between.Contains(Text[4..])){
            Before=this.Rows;
            this.Rows+=Size;
        }
        this.Known[Text]=new(Text,Type,Row,Before);
        return "GivenRow"+Row;
    }
    private static string Plain(string Text){
        if(Text.EndsWith('f')){return GpuWriter.Real(Text[..^1]);}
        return Text;
    }
    /// <summary>口の札の、始まりの行。</summary>
    internal int Door(string Field,string Kind){
        if(this.Doors.TryGetValue(Field,out var Same)){return Same.Row;}
        var Row=this.Rows;
        this.Rows+=Kind switch{"Camera"=>20,"CollisionQuery"=>8,_=>4};
        this.Doors[Field]=(Row,Kind);
        return Row;
    }
    /// <summary>HLSL の、値の名前と、読み込む関数。</summary>
    internal string Declare(){
        var Result=new StringBuilder();
        foreach(var Item in this.Known.Values){Result.Append($"static {GpuWriter.TypeName(Item.Type)} GivenRow{Item.Row};\n");}
        Result.Append("void LoadValues(float Between){\n");
        foreach(var Item in this.Known.Values){
            var Now=Read(Item.Type,Item.Row);
            if(Item.Before>=0){
                var Way="lerp";
                if(Item.Text=="c.E.Owner_Rotation"){Way="NiagaraQuatSLerp";}
                Now=$"{Way}({Read(Item.Type,Item.Before)},{Now},Between)";
            }
            Result.Append($"    GivenRow{Item.Row}={Now};\n");
        }
        return Result.Append("}\n").ToString();
    }
    private static string Read(HlslType Type,int Row){
        if(Type.Name=="FViewInfo"){return $"ReadView({Row})";}
        if(Type.IsStruct){return $"Read{Type.Name}({Row})";}
        if(Type.IsMatrix){return $"({GpuWriter.TypeName(Type)})float4x4({string.Join(',',Enumerable.Range(Row,4).Select(static Line=>$"asfloat(Constants[{Line}])"))})";}
        var Part=$"Constants[{Row}].{"xyzw"[..Math.Max(Type.Columns,1)]}";
        return Type.Name switch{"float"=>$"asfloat({Part})","bool"=>$"({Part}!=0)","uint"=>Part,_=>$"asint({Part})"};
    }
    /// <summary>値を並びへ書く、C# の文。</summary>
    internal string Send(string Space){
        var Result=new StringBuilder();
        foreach(var Item in this.Known.Values){
            Result.Append($"{Space}入(先,{Item.Row},{Item.Text});\n");
            if(Item.Before>=0){Result.Append($"{Space}入(先,{Item.Before},前.{Item.Text[4..]});\n");}
        }
        return Result.ToString();
    }
    internal IEnumerable<string> Mouths=>this.Doors.Keys;
    internal string SendDoors(string Space)=>string.Concat(this.Doors.Select(Pair=>$"{Space}this.{Pair.Key}.札を書く(先,{Pair.Value.Row});\n"));
}
/// <summary>短くした計算を、HLSL のまま書く。型の変換は、HLSL の翻訳器に任せる。</summary>
internal sealed class GpuWriter(HlslFile File,Tidy Tidy,Func<Slot,string> Place,Func<string,HlslType,string?> Constant,Func<string,Outside?> Outside,GpuValues Values){
    private readonly StringBuilder Text=new();
    private readonly SortedDictionary<string,(HlslType Type,Expression? Value)> Globals=new(StringComparer.Ordinal);
    private readonly SortedSet<string> Structs=new(StringComparer.Ordinal);
    /// <summary>引数の違いで分けた名前から、元の名前へ。</summary>
    private readonly Dictionary<string,string> Original=File.Functions.Values.Where(static Same=>Same.Count>1).SelectMany(static Same=>Same).GroupBy(Tidy.Overload,StringComparer.Ordinal).ToDictionary(static Group=>Group.Key,static Group=>Group.First().Id,StringComparer.Ordinal);
    private int Depth;
    internal SortedSet<string> Missing{get;}=new(StringComparer.Ordinal);
    internal IEnumerable<string> UsedStructs=>this.Structs;
    /// <summary>粒子.hlsl が用意している型。</summary>
    internal static readonly HashSet<string> Ready=new(StringComparer.Ordinal){"NiagaraRandInfo","NiagaraID","NiagaraEmitterID","NiagaraSpawnInfo","MeshTriCoordinate","FViewTile","FViewInfo"};
    internal static string TypeName(HlslType Type){
        if(Type.IsMatrix){return $"{Type.Name}{Type.Rows}x{Type.Columns}";}
        if(Type.Columns>1){return Type.Name+Type.Columns.ToString(CultureInfo.InvariantCulture);}
        return Type.Name;
    }
    private string Kind(HlslType Type){
        if(Type.IsStruct){this.Struct(Type.Name);}
        return TypeName(Type);
    }
    private void Struct(string Name){
        if(Ready.Contains(Name)||!File.Structs.TryGetValue(Name,out var Fields)||!this.Structs.Add(Name)){return;}
        foreach(var Item in Fields){if(Item.Type.IsStruct){this.Struct(Item.Type.Name);}}
    }
    internal static string Real(string Text){
        var Value=float.Parse(Text,NumberStyles.Float,CultureInfo.InvariantCulture);
        if(float.IsInfinity(Value)){
            if(Value>0){return "3.402823466e+38";}
            return "-3.402823466e+38";
        }
        var Made=Value.ToString("R",CultureInfo.InvariantCulture);
        if(Made.AsSpan().IndexOfAny('.','E')>=0){return Made;}
        return Made+".0";
    }
    private void Put(string Line)=>this.Text.Append(' ',this.Depth*4).Append(Line).Append('\n');
    /// <summary>関数の全部と、使った変数。構造体は、並べる順を決めて使う側が書く。</summary>
    internal string Write(){
        foreach(var Item in Tidy.Functions.Values){
            this.Put(this.Head(Item)+"{");
            this.Depth++;
            foreach(var Line in Item.Body.Lines){this.Line(Line);}
            this.Depth--;
            this.Put("}");
        }
        var First=new StringBuilder();
        foreach(var (Id,(Type,Value)) in this.Globals.ToArray()){First.Append($"static {this.Kind(Type)} {Id}{(Value is null?"":"="+this.Value(Value))};\n");}
        foreach(var Item in Tidy.Functions.Values){First.Append(this.Head(Item)).Append(";\n");}
        return First.Append(this.Text).ToString();
    }
    /// <summary>使った構造体の宣言。中で使う物を先に書く。</summary>
    internal static string Declare(HlslFile File,IEnumerable<string> Names){
        var Result=new StringBuilder();
        var Done=new HashSet<string>(StringComparer.Ordinal);
        void Add(string Name){
            if(Ready.Contains(Name)||!File.Structs.TryGetValue(Name,out var Fields)||!Done.Add(Name)){return;}
            foreach(var Item in Fields){if(Item.Type.IsStruct){Add(Item.Type.Name);}}
            Result.Append($"struct {Name}{{ {string.Concat(Fields.Select(static Item=>{
                var Many="";
                if(Item.Count>1){ Many=$"[{Item.Count}]"; }
                return $"{TypeName(Item.Type)} {Item.Id}{Many}; ";
            }))}}};\n");
        }
        foreach(var Name in Names){Add(Name);}
        return Result.ToString();
    }
    private string Head(Function Item)=>$"{this.Kind(Item.Returns)} {this.Named(Item.Id)}({string.Join(',',Item.Parameters.Select(this.Head))})";
    private string Head(Parameter Part){
        var Plain=$"{this.Kind(Part.Type)} {Part.Id}";
        if(Part.Direction=="in"){return Plain;}
        return Part.Direction+" "+Plain;
    }
    internal string Named(string Id)=>this.Original.GetValueOrDefault(Id,Id);
    private void Inside(Block Item){
        this.Depth++;
        foreach(var Line in Item.Lines){this.Line(Line);}
        this.Depth--;
    }
    private void Line(Statement Item){
        switch(Item){
            case Block One:this.Put("{");this.Inside(One);this.Put("}");break;
            case Declare One:this.Put(this.Declared(One)+";");break;
            case Do One:this.Put(this.Value(One.Of)+";");break;
            case If One:
                this.Put($"if({this.Value(One.Condition)}){{");
                this.Inside(One.Yes);
                if(One.No is not null){this.Put("} else {");this.Inside(One.No);}
                this.Put("}");
                break;
            case Loop One:
                this.Put("{");
                this.Depth++;
                if(One.First is Block Several){foreach(var Line in Several.Lines){this.Line(Line);}}else if(One.First is{} First){this.Line(First);}
                var (While,Next)=("","");
                if(One.While is not null){While=this.Value(One.While);}
                if(One.Next is not null){Next=this.Value(One.Next);}
                if(One.TestLast){this.Put("do{");}else{this.Put($"for(;{While};{Next}){{");}
                this.Inside(One.Body);
                if(One.TestLast){this.Put($"}}while({While});");}else{this.Put("}");}
                this.Depth--;
                this.Put("}");
                break;
            case Leave One:this.Put(One.Word+";");break;
            case Return{Value:null}:this.Put("return;");break;
            case Return One:this.Put($"return {this.Value(One.Value)};");break;
            default:throw new FormatException(T("書けない文があります。","There is a statement that cannot be written.","Hay una instrucción que no se puede escribir.","存在无法生成的语句。","작성할 수 없는 문이 있습니다."));
        }
    }
    private string Declared(Declare One){
        var Sizes=string.Concat(One.Sizes.Select(Size=>$"[{this.Value(Size)}]"));
        var Start="";
        if(One.Value is Call{Function:var Made} Whole&&Made.StartsWith("new ",StringComparison.Ordinal)){Start=$"={{{string.Join(',',Whole.Arguments.Select(this.Value))}}}";}else if(One.Value is not null){Start="="+this.Value(One.Value);}
        return $"{this.Kind(One.Type)} {One.Id}{Sizes}{Start}";
    }
    private string Value(Expression Item){
        switch(Item){
            case Call{Function:"new NiagaraID"} One:return $"MakeNiagaraID({string.Join(',',One.Arguments.Select(this.Value))})";
            case Literal One:
                if(One.Type.Name=="float"){return Real(One.Text);}
                if(One.Type.Name=="uint"){return One.Text+"u";}
                return One.Text;
            case Slot One:this.Kind(One.Type);return Place(One);
            case Name One:return this.Word(One.Id);
            case Member One:return $"{this.Value(One.Of)}.{One.Id}";
            case Particles.Index One:return $"{this.Value(One.Of)}[{this.Value(One.At)}]";
            case Cast One:return $"(({this.Kind(One.Type)})({this.Value(One.Of)}))";
            case Unary{After:true} One:return $"({this.Value(One.Of)}{One.Operator})";
            case Unary One:return $"({One.Operator}{this.Value(One.Of)})";
            case Binary{Operator:","} One:return $"{this.Value(One.Left)},{this.Value(One.Right)}";
            case Binary One:
                var Right=this.Value(One.Right);
                // 負の数を引くと「--」とつながって、別の記号に読まれる。
                if(Right.StartsWith('-')){Right=$"({Right})";}
                return $"({this.Value(One.Left)}{One.Operator}{Right})";
            case Choice One:return $"({this.Value(One.Condition)}?{this.Value(One.Yes)}:{this.Value(One.No)})";
            case Assign One:return $"{this.Value(One.To)}{One.Operator}{this.Value(One.Value)}";
            case Items One:return $"{{{string.Join(',',One.Values.Select(this.Value))}}}";
            case Call One:return this.Called(One);
            default:throw new FormatException(T($"書けない式があります（{Item.GetType().Name}）。",$"There is an expression that cannot be written ({Item.GetType().Name}).",$"Hay una expresión que no se puede escribir ({Item.GetType().Name}).",$"存在无法生成的表达式（{Item.GetType().Name}）。",$"작성할 수 없는 식이 있습니다({Item.GetType().Name})."));
        }
    }
    private string Word(string Id){
        switch(Id){
            // 粒子.hlsl が決める名前。
            case "GDispatchThreadId" or "GLinearThreadId" or "GGroupId" or "GGroupThreadId" or "GGroupIndex" or "RandomCounterDeterministic" or "FFTGroupShared":return Id;
            case "View" or "PrimaryView":return Values.Name("c.E.View",new("FViewInfo"));
        }
        if(File.Constants.TryGetValue(Id,out var Type)&&Constant(Id,Type) is{} Made){return Made;}
        if(File.Globals.TryGetValue(Id,out var Global)){this.Globals[Id]=Global;}
        return Id;
    }
    private string Called(Call One){
        if(Outside(One.Function) is{} Way){return this.Foreign(One,Way);}
        var Values_=string.Join(',',One.Arguments.Select(this.Value));
        return $"{this.Named(One.Function)}({Values_})";
    }
    private string Foreign(Call One,Outside Way){
        var Shape=Tidy.Shape(One)??throw new FormatException(T($"外の口の関数「{One.Function}」の形が分かりません。",$"The signature of data interface function \"{One.Function}\" is unknown.",$"Se desconoce la firma de la función de interfaz de datos «{One.Function}».",$"无法确定数据接口函数“{One.Function}”的签名。",$"데이터 인터페이스 함수 '{One.Function}'의 형식을 알 수 없습니다."));
        var Kept=Enumerable.Range(0,One.Arguments.Count).Where(At=>At>=Shape.Count||Shape[At].Id is not("In_InstanceData" or "InstanceData")).ToArray();
        var Parts=Kept.Select(At=>this.Value(One.Arguments[At]));
        if(!Way.Known){
            this.Missing.Add($"{Way.Kind}_{Way.Method}");
            return "0";
        }
        if(Way.Kind.Length==0){return $"{Way.Method}({string.Join(',',Parts)})";}
        var Door=Values.Door(Way.Target[5..],Way.Kind).ToString(CultureInfo.InvariantCulture);
        if(Way is{Kind:"DataChannelRead",Method:"Read"}){
            // 自由な項目は、名前を番号に直して 1 つずつ受け取る。
            var (Given,Later,Index_)=(new List<string>{Door},new List<string>(),"0");
            foreach(var At in Kept){
                var Name=Shape[At].Id;
                foreach(var Head in (string[])["In_","Out_"]){if(Name.StartsWith(Head,StringComparison.Ordinal)){Name=Name[Head.Length..];}}
                var Text=this.Value(One.Arguments[At]);
                if(Name=="Index"){Index_=Text;}
                if(Name is "Index" or "Success"){Given.Add(Text);}else{Later.Add($"ChannelValue({Door},{Values.Name($"{Way.Target}.語(\"Read\",\"{Name}\")",HlslType.Int)},{Index_},{Text})");}
            }
            return string.Join(',',(string[])[$"DataChannelRead_Read({string.Join(',',Given)})",.. Later]);
        }
        // 値の名前は、ゲームの側が番号に直して渡す。
        var Words=Way.Words.Select(Text=>Values.Name($"{Way.Target}.語(\"{Way.Method}\",\"{Text}\")",HlslType.Int));
        return $"{Way.Kind}_{Way.Method}({string.Join(',',(string[])[Door,.. Words,.. Parts])})";
    }
}
