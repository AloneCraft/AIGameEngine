using System.Globalization;
using System.Text;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Particles;
/// <summary>C# の式。<see cref="Level"/> は結び付きの強さで、弱い式だけをかっこで囲む。</summary>
internal readonly record struct Piece(string Text,HlslType Type,int Level=100){
    /// <summary>この強さより弱ければ、かっこで囲む。</summary>
    internal string At(int Needed){
        if(this.Level<Needed){return "("+this.Text+")";}
        return this.Text;
    }
}
/// <summary>外の口（データの口）の関数を、C# でどう呼ぶか。</summary>
internal readonly record struct Outside(string Target,string Method,IReadOnlyList<string> Words,bool Known){
    /// <summary>口の種類（NiagaraDataInterface を除いたクラスの名前）。土台の関数では空。</summary>
    internal string Kind{get;init;}="";
}
/// <summary>短くした計算を、C# の文にする。値の置き場と外の口の書き方は、使う側が決める。</summary>
internal sealed class Writer(HlslFile File,Tidy Tidy,Func<Slot,string> Place,Func<string,HlslType,string?> Constant,Func<string,Outside?> Outside){
    private readonly StringBuilder Text=new();
    private readonly Dictionary<string,string> Names=new(StringComparer.Ordinal);
    private Dictionary<string,(string Name,HlslType Type)> Locals=[];
    private readonly HashSet<string> Taken=new(StringComparer.Ordinal);
    private readonly List<string> Before=[],After=[];
    private int Depth,Extra;
    private HlslType Returns;
    /// <summary>書けなかった物と、その理由。</summary>
    internal SortedSet<string> Missing{get;}=new(StringComparer.Ordinal);
    /// <summary>使った構造体。宣言は使う側が書く。</summary>
    internal SortedSet<string> Structs{get;}=new(StringComparer.Ordinal);
    /// <summary>使ったファイルの中の変数。</summary>
    internal SortedDictionary<string,(HlslType Type,Expression? Value)> Globals{get;}=new(StringComparer.Ordinal);
    internal static string TypeName(HlslType Type){
        if(Type.IsMatrix){
            if(Type.Rows==4&&Type.Columns==4){return "Matrix4x4";}
            if(Type.Rows==3&&Type.Columns==3){return "M3";}
            throw new FormatException(T($"{Type.Rows} 行 {Type.Columns} 列の行列は書けません。",$"A {Type.Rows}x{Type.Columns} matrix cannot be written.",$"No se puede escribir una matriz de {Type.Rows}x{Type.Columns}.",$"无法生成 {Type.Rows} 行 {Type.Columns} 列的矩阵。",$"{Type.Rows}행 {Type.Columns}열 행렬은 작성할 수 없습니다."));
        }
        if(Type.Columns==1){return Type.Name;}
        return Type.Name switch{"float"=>"Vector","bool"=>"B",_=>"I"}+Type.Columns.ToString(CultureInfo.InvariantCulture);
    }
    private string Struct(HlslType Type){
        if(Type.IsStruct){this.Structs.Add(Type.Name);}
        return TypeName(Type);
    }
    /// <summary>UE が関数の名前に付ける、見分けるための長い文字を外す。</summary>
    internal static string Plain(string Id){
        var Parts=Id.Split('_').Where(static Part=>!(Part.Length is >=20 and <=28&&Part.All(static Letter=>char.IsAsciiDigit(Letter)||char.IsAsciiLetterUpper(Letter)))).ToArray();
        var Result=string.Join('_',Parts).Replace("_FuncOutput_","_",StringComparison.Ordinal);
        if(Result.EndsWith("_Func",StringComparison.Ordinal)){Result=Result[..^5];}
        if(Result.EndsWith("_Emitter",StringComparison.Ordinal)){Result=Result[..^8];}
        if(Result.StartsWith("CustomHlsl",StringComparison.Ordinal)){Result="CustomHlsl";}
        return Result;
    }
    private static readonly HashSet<string> Words=new(StringComparer.Ordinal){
        "abstract","as","base","bool","break","byte","case","catch","char","checked","class","const","continue","decimal","default","delegate","do","double","else","enum","event","explicit","extern","false","finally","fixed","float","for","foreach","goto","if",
        "implicit","in","int","interface","internal","is","lock","long","namespace","new","null","object","operator","out","override","params","private","protected","public","readonly","ref","return","sbyte","sealed","short","sizeof","stackalloc","static",
        "string","struct","switch","this","throw","true","try","typeof","uint","ulong","unchecked","unsafe","ushort","using","virtual","void","volatile","while",
        // 呼び出しの引数と、よく使う関数の名前。
        "p","w","c","length","min","max","clamp","dot","cross","normalize","lerp","frac","floor","rand","sign","step","mul","distance","F","I","B",
    };
    private string Unique(string Id){
        var Base=Plain(Id);
        if(Base.Length==0||char.IsDigit(Base[0])){Base="_"+Base;}
        if(Words.Contains(Base)){Base+="_";}
        var Made=Base;
        for(var Number=2;!this.Taken.Add(Made);Number++){Made=Base+"_"+Number;}
        return Made;
    }
    /// <summary>メソッドの名前。</summary>
    internal string Method(string Id){
        if(this.Names.TryGetValue(Id,out var Known)){return Known;}
        var Base=this.Prefix+Plain(Id);
        var Made=Base;
        for(var Number=2;this.Names.ContainsValue(Made);Number++){Made=Base+"_"+Number;}
        return this.Names[Id]=Made;
    }
    /// <summary>メソッドの名前の前に付ける文字。同じ名前の計算を持つ、別の段と分ける。</summary>
    internal string Prefix{get;init;}="";
    private void Put(string Line){
        this.Text.Append(' ',this.Depth*4).Append(Line).Append('\n');
    }
    /// <summary>使う関数の全部を、メソッドとして書く。</summary>
    internal string Write(int Depth,string Common){
        this.Depth=Depth;
        foreach(var Id in Tidy.Functions.Keys){this.Method(Id);}
        foreach(var Function in Tidy.Functions.Values){this.Function(Function,Common);}
        return this.Text.ToString();
    }
    private void Function(Function Item,string Common){
        this.Taken.Clear();
        this.Locals=new(StringComparer.Ordinal);
        foreach(var Name in this.Names.Values){this.Taken.Add(Name);}
        var Parts=new List<string>();
        if(Common.Length>0){Parts.Add(Common);}
        var Start=this.Text.Length;
        try{
            foreach(var Part in Item.Parameters){
                var Name=this.Unique(Part.Id);
                this.Locals[Part.Id]=(Name,Part.Type);
                Parts.Add(Part.Direction switch{"out"=>"out ","inout"=>"ref ",_=>""}+this.Struct(Part.Type)+" "+Name);
            }
            this.Returns=Item.Returns;
            this.Put($"private {this.Struct(Item.Returns)} {this.Method(Item.Id)}({string.Join(',',Parts)}){{");
            this.Depth++;
            foreach(var Part in Item.Parameters.Where(static Part=>Part.Direction=="out")){this.Put(this.Locals[Part.Id].Name+"=default;");}
            this.Body(Item.Body);
            this.Depth--;
            this.Put("}");
        }catch(FormatException Error){
            // 書けない計算は、何もしない関数にして記録する。
            this.Text.Length=Start;
            this.Depth=Math.Max(this.Depth-1,1);
            this.Missing.Add(Plain(Item.Id)+"："+Error.Message);
            var Heads=Item.Parameters.Select((Part,Index)=>Part.Direction switch{"out"=>"out ","inout"=>"ref ",_=>""}+TypeName(Part.Type)+" 引数"+Index);
            this.Put($"private {TypeName(Item.Returns)} {this.Method(Item.Id)}({string.Join(',',(string[])[.. Common.Length>0?[Common]:Array.Empty<string>(),.. Heads])}){{");
            for(var Index=0;Index<Item.Parameters.Count;Index++){if(Item.Parameters[Index].Direction=="out"){this.Put($"    引数{Index}=default;");}}
            if(Item.Returns!=HlslType.Void){this.Put("    return default;");}
            this.Put("}");
        }
    }
    // ---- 文
    private void Body(Block Item){
        var Outer=new Dictionary<string,(string,HlslType)>(this.Locals,StringComparer.Ordinal);
        foreach(var Line in Item.Lines){this.Line(Line);}
        this.Locals=Outer;
    }
    private void Line(Statement Item){
        // 出口の型が違うときの、前と後の文。
        void Flush(Action Write){
            var (Early,Late)=((string[])[.. this.Before],(string[])[.. this.After]);
            this.Before.Clear();
            this.After.Clear();
            foreach(var One in Early){this.Put(One);}
            Write();
            foreach(var One in Late){this.Put(One);}
        }
        switch(Item){
            case Block One:
                this.Put("{");this.Depth++;
                this.Body(One);
                this.Depth--;this.Put("}");
                break;
            case Declare One:this.Declared(One,Flush);break;
            case Do{Of:Binary{Operator:","} Two}:this.Line(new Do(Two.Left));this.Line(new Do(Two.Right));break;
            case Do One:
                var Line=this.Alone(One.Of);
                Flush(()=>this.Put(Line+";"));
                break;
            case If One:
                var Condition=this.To(this.Value(One.Condition),HlslType.Bool).Text;
                Flush(()=>{
                    this.Put($"if({Condition}){{");this.Depth++;
                    this.Body(One.Yes);
                    this.Depth--;
                    if(One.No is null){this.Put("}");return;}
                    this.Put("} else {");this.Depth++;
                    this.Body(One.No);
                    this.Depth--;this.Put("}");
                });
                break;
            case Loop One:this.Repeat(One);break;
            case Leave One:this.Put(One.Word+";");break;
            case Return{Value:null}:this.Put("return;");break;
            case Return One:
                var Value=this.To(this.Value(One.Value!),this.Returns).Text;
                Flush(()=>this.Put($"return {Value};"));
                break;
            default:throw new FormatException(T("書けない文があります。","There is a statement that cannot be written.","Hay una instrucción que no se puede escribir.","存在无法生成的语句。","작성할 수 없는 문이 있습니다."));
        }
    }
    private void Declared(Declare One,Action<Action> Flush){
        if(One.Sizes.Count>0){
            var Sizes=One.Sizes.Select(Size=>this.To(this.Value(Size),HlslType.Int).At(80));
            var Many=this.Unique(One.Id);
            var Kind=this.Struct(One.Type);
            this.Locals[One.Id]=(Many,One.Type);
            this.Arrays.Add(Many);
            // 2 段の配列は、1 列に並べて持つ。
            if(One.Sizes.Count>2){throw new FormatException(T("3 段より深い配列は書けません。","Arrays with more than 3 dimensions cannot be written.","No se pueden escribir matrices de más de 3 dimensiones.","无法生成超过 3 维的数组。","3차원보다 깊은 배열은 작성할 수 없습니다."));}
            if(One.Sizes.Count==2){this.Wide[One.Id]=Sizes.Last();}
            if(One.Value is Items List){
                var All=List.Values.SelectMany(static Part=>{
                    if(Part is Items Inner){return Inner.Values;}
                    return [Part];
                }).ToArray();
                var Values=string.Join(',',All.Select(Part=>this.To(this.Value(Part),One.Type).Text));
                // 数だけの大きな表は、呼ぶたびに作らない形で書く。
                string Whole;
                if(One.Type.IsScalar&&All.Length>16){Whole=$"ReadOnlySpan<{Kind}>";}else{Whole=Kind+"[]";}
                this.Put($"{Whole} {Many}=[{Values}];");
            }else{this.Put($"var {Many}=new {Kind}[{string.Join('*',Sizes)}];");}
            return;
        }
        var Text_="default";
        if(One.Value is not null){Text_=this.To(this.Value(One.Value),One.Type).Text;}
        var Name=this.Unique(One.Id);
        this.Locals[One.Id]=(Name,One.Type);
        Flush(()=>this.Put($"{this.Struct(One.Type)} {Name}={Text_};"));
    }
    private void Repeat(Loop One){
        var Outer=new Dictionary<string,(string,HlslType)>(this.Locals,StringComparer.Ordinal);
        if(One.First is Block Several){foreach(var Line in Several.Lines){this.Line(Line);}}else if(One.First is {} First){this.Line(First);}
        string While;
        if(One.While is null){While="";}else{While=this.To(this.Value(One.While),HlslType.Bool).Text;}
        var Next=new List<string>();
        void Add(Expression? Item){
            if(Item is Binary{Operator:","} Two){Add(Two.Left);Add(Two.Right);}else if(Item is not null){Next.Add(this.Alone(Item));}
        }
        Add(One.Next);
        if(this.Before.Count+this.After.Count>0){throw new FormatException(T("繰り返しの条件の中の呼び出しは書けません。","Calls inside a loop condition cannot be written.","No se pueden escribir llamadas dentro de la condición de un bucle.","无法生成循环条件中的调用。","반복 조건 안의 호출은 작성할 수 없습니다."));}
        if(One.TestLast){this.Put("do{");}else{this.Put($"for(;{While};{string.Join(',',Next)}){{");}
        this.Depth++;
        this.Body(One.Body);
        this.Depth--;
        if(One.TestLast){this.Put($"}}while({While});");}else{this.Put("}");}
        this.Locals=Outer;
    }
    /// <summary>値を使わない式（代入と呼び出し）。</summary>
    private string Alone(Expression Item){
        switch(Item){
            case Assign One:return this.Assigned(One);
            case Unary{Operator:"++" or "--"} One:return this.Target(One.Of).Text+One.Operator;
            case Call or MethodCall:return this.Value(Item).Text;
            default:return "_="+this.Value(Item).Text;
        }
    }
    private static int Letter(char Item)=>Item switch{'x' or 'r' or 's'=>0,'y' or 'g' or 't'=>1,'z' or 'b' or 'p'=>2,'w' or 'a' or 'q'=>3,_=>-1};
    private static bool Swizzle(string Id,HlslType Type,out int[] Places){
        Places=[.. Id.Select(Letter)];
        return !Type.IsStruct&&!Type.IsMatrix&&Id.Length<=4&&Places.All(Place=>Place>=0&&Place<Math.Max(Type.Columns,1));
    }
    private const string Axes="XYZW";
    private string Assigned(Assign One){
        if(One.Value is Assign Inner){
            // 「a=b=…」は、内側から順に書く。
            this.Before.Add(this.Assigned(Inner)+";");
            One=One with{Value=Inner.To};
        }
        // 2 つ以上の成分へ、まとめて入れる。
        if(One.To is Member{Id.Length:>1} Part&&this.Target(Part.Of) is var Of&&Swizzle(Part.Id,Of.Type,out var Places)){
            var Type=Of.Type.With(Places.Length);
            var Value=One.Value;
            if(One.Operator!="="){Value=new Binary(One.Operator[..^1],One.To,Value);}
            var Name="t"+this.Extra++;
            this.Before.Add($"var {Name}={this.To(this.Value(Value),Type).Text};");
            var Lines=Places.Select((Place,Index)=>$"{Of.Text}.{Axes[Place]}={Name}.{Axes[Index]}").ToArray();
            this.After.InsertRange(0,Lines[1..].Select(static Line=>Line+";"));
            return Lines[0];
        }
        // 行列の 1 つの成分。
        if(One.To is Index{Of:Index{Of:{} Table} Line} Cell&&this.Target(Table) is{Type.IsMatrix:true} Grid){
            var Old=new Piece($"{Grid.Text}[{this.To(this.Value(Line.At),HlslType.Int).Text},{this.To(this.Value(Cell.At),HlslType.Int).Text}]",HlslType.Float);
            var New=this.Value(One.Value);
            if(One.Operator!="="){New=this.Two(One.Operator[..^1],Old,New);}
            return $"{Old.Text}={this.To(New,HlslType.Float).Text}";
        }
        // 行列の 1 行。
        if(One.To is Index{Of:{} Matrix} Row&&this.Target(Matrix) is{Type.IsMatrix:true} Whole){
            return $"SetRow(ref {Whole.Text},{this.To(this.Value(Row.At),HlslType.Int).Text},{this.To(this.Value(One.Value),new("float",Whole.Type.Columns)).Text})";
        }
        var To=this.Target(One.To);
        if(One.Operator=="="){return $"{To.Text}={this.To(this.Value(One.Value),To.Type).Text}";}
        return $"{To.Text}={this.To(this.Two(One.Operator[..^1],To,this.Value(One.Value)),To.Type).Text}";
    }
    /// <summary>書き込む先。</summary>
    private Piece Target(Expression Item){
        switch(Item){
            case Slot One:return new(Place(One),One.Type);
            case Name One:return this.Named(One.Id);
            case Member One:
                var Of=this.Target(One.Of);
                if(Of.Type.IsStruct){return this.Field(Of,One.Id);}
                if(One.Id.Length==1&&Swizzle(One.Id,Of.Type,out var Places)){
                    if(Of.Type.IsScalar){return Of;}
                    return new(Of.Text+"."+Axes[Places[0]],Of.Type.With(1));
                }
                break;
            case Index One:
                if(this.Double(One) is{} Both){return Both;}
                var Many=this.Target(One.Of);
                var At=this.To(this.Value(One.At),HlslType.Int).Text;
                return new($"{Many.Text}[{At}]",this.Part(Many));
        }
        throw new FormatException(T("書き込めない所へ入れています。","Assignment to a target that cannot be written.","Se asigna a un destino en el que no se puede escribir.","向无法写入的位置赋值。","쓸 수 없는 곳에 대입하고 있습니다."));
    }
    private Piece Named(string Id){
        if(this.Locals.TryGetValue(Id,out var Local)){return new(Local.Name,Local.Type);}
        switch(Id){
            case "GDispatchThreadId":return new("c.DispatchThreadId",new("int",3));
            case "GLinearThreadId":return new("c.LinearThreadId",HlslType.Int);
            case "View" or "PrimaryView":return new("c.E.View",new("FViewInfo"));
        }
        if(File.Constants.TryGetValue(Id,out var Type)&&Constant(Id,Type) is{} Text_){return new(Text_,Type);}
        if(File.Globals.TryGetValue(Id,out var Global)){
            this.Globals[Id]=Global;
            return new("this."+Id,Global.Type);
        }
        // 決まった乱数の並びの番号。粒 1 つごとに 0 へ戻す。
        if(Id=="RandomCounterDeterministic"){return new("c.RandomCounterDeterministic",HlslType.Int);}
        throw new FormatException(T($"「{Id}」が何か分かりません。",$"\"{Id}\" is unknown.",$"No se reconoce «{Id}».",$"无法识别“{Id}”。",$"'{Id}'이(가) 무엇인지 알 수 없습니다."));
    }
    private Piece Field(Piece Of,string Id){
        if(!File.Structs.TryGetValue(Of.Type.Name,out var Fields)||Fields.FirstOrDefault(Item=>Item.Id==Id) is not{} Found){throw new FormatException(T($"「{Of.Type.Name}」に「{Id}」がありません。",$"\"{Of.Type.Name}\" has no \"{Id}\".",$"«{Of.Type.Name}» no tiene «{Id}».",$"“{Of.Type.Name}”中没有“{Id}”。",$"'{Of.Type.Name}'에 '{Id}'이(가) 없습니다."));}
        this.Structs.Add(Of.Type.Name);
        return new(Of.At(100)+"."+Safe(Id),Found.Type);
    }
    /// <summary>数の文の結び付きの強さ。負の数は、符号の計算と同じ。</summary>
    private static int Strong(string Text){
        if(Text.StartsWith('-')){return 90;}
        return 100;
    }
    internal static string Safe(string Id){
        if(Words.Contains(Id)&&Id.Length>1&&char.IsLower(Id[0])){return "@"+Id;}
        return Id;
    }
    // ---- 値
    private Piece Value(Expression Item){
        switch(Item){
            case Literal One:return Number(One);
            case Slot One:return new(Place(One),One.Type);
            case Name One:return this.Named(One.Id);
            case Member One:return this.Part(One);
            case Index One:return this.Indexed(One);
            case Cast One:return this.To(this.Value(One.Of),One.Type);
            case Unary One:return this.Single(One);
            case Binary One:return this.Two(One.Operator,this.Value(One.Left),this.Value(One.Right));
            case Choice One:
                var (Yes,No)=this.Even(this.Value(One.Yes),this.Value(One.No));
                var Condition=this.Value(One.Condition);
                if(Condition.Type.IsVector){
                    (Yes,No)=(this.To(Yes,Yes.Type.With(Condition.Type.Columns)),this.To(No,No.Type.With(Condition.Type.Columns)));
                }else{Condition=this.To(Condition,HlslType.Bool);}
                return new($"Sel({Condition.Text},{Yes.Text},{No.Text})",Yes.Type);
            case Call One:return this.Called(One);
            case Assign One:throw new FormatException(T($"式の中の代入（{One.Operator}）は書けません。",$"Assignment inside an expression ({One.Operator}) cannot be written.",$"No se puede escribir una asignación dentro de una expresión ({One.Operator}).",$"无法生成表达式中的赋值（{One.Operator}）。",$"식 안의 대입({One.Operator})은 작성할 수 없습니다."));
            default:throw new FormatException(T($"書けない式があります（{Item.GetType().Name}）。",$"There is an expression that cannot be written ({Item.GetType().Name}).",$"Hay una expresión que no se puede escribir ({Item.GetType().Name}).",$"存在无法生成的表达式（{Item.GetType().Name}）。",$"작성할 수 없는 식이 있습니다({Item.GetType().Name})."));
        }
    }
    private static Piece Number(Literal One)=>One.Type.Name switch{
        "float"=>new(Real(One.Text),One.Type,Strong(One.Text)),
        "uint"=>new(One.Text+"u",One.Type),
        _=>new(One.Text,One.Type,Strong(One.Text)),
    };
    internal static string Real(string Text){
        var Value=float.Parse(Text,NumberStyles.Float,CultureInfo.InvariantCulture);
        if(float.IsPositiveInfinity(Value)){return "float.MaxValue";}
        return Value.ToString("R",CultureInfo.InvariantCulture)+"f";
    }
    private Piece Part(Member One){
        var Of=this.Value(One.Of);
        if(Of.Type.IsStruct){return this.Field(Of,One.Id);}
        if(Of.Type.IsMatrix){
            var Id=One.Id.TrimStart('_');
            var Zero=Id.StartsWith('m');
            if(Zero){Id=Id[1..];}
            if(Id.Length==2&&char.IsDigit(Id[0])&&char.IsDigit(Id[1])){
                var (Row,Column)=(Id[0]-'0',Id[1]-'0');
                if(Zero){(Row,Column)=(Row+1,Column+1);}
                return new($"{Of.At(100)}.M{Row}{Column}",HlslType.Float);
            }
        }
        if(!Swizzle(One.Id,Of.Type,out var Places)){throw new FormatException(T($"「.{One.Id}」が分かりません。",$"\".{One.Id}\" is unknown.",$"No se reconoce «.{One.Id}».",$"无法识别“.{One.Id}”。",$"'.{One.Id}'을(를) 알 수 없습니다."));}
        return Swizzled(Of,Places);
    }
    private static Piece Swizzled(Piece Of,int[] Places){
        var Type=Of.Type.With(Places.Length);
        if(Of.Type.IsScalar){
            if(Places.Length==1){return Of;}
            return new($"new {TypeName(Type)}({Of.Text})",Type);
        }
        if(Places.Length==1){
            var Text_=$"{Of.At(100)}.{Axes[Places[0]]}";
            if(Type.Name=="uint"){return new("(uint)"+Text_,Type,90);}
            return new(Text_,Type);
        }
        if(Places.Length==Of.Type.Columns&&Places.Select(static (Place,Index)=>Place==Index).All(static Yes=>Yes)){return Of;}
        return new($"{string.Concat(Places.Select(static Place=>Axes[Place]))}({Of.Text})",Type);
    }
    /// <summary>配列の変数の名前。ベクトルの成分の取り出しと見分ける。</summary>
    private readonly HashSet<string> Arrays=new(StringComparer.Ordinal);
    private HlslType Part(Piece Of){
        if(Of.Type.IsVector&&!this.Arrays.Contains(Of.Text)){return Of.Type.With(1);}
        return Of.Type;
    }
    /// <summary>2 段の配列の、内側の数。</summary>
    private readonly Dictionary<string,string> Wide=new(StringComparer.Ordinal);
    private Piece? Double(Index One){
        if(One.Of is not Index{Of:Name{Id:var Id}} Row||!this.Wide.TryGetValue(Id,out var Size)||!this.Locals.TryGetValue(Id,out var Local)){return null;}
        return new($"{Local.Name}[{this.To(this.Value(Row.At),HlslType.Int).At(80)}*{Size}+{this.To(this.Value(One.At),HlslType.Int).At(80)}]",Local.Type);
    }
    private Piece Indexed(Index One){
        if(this.Double(One) is{} Both){return Both;}
        var At=this.To(this.Value(One.At),HlslType.Int).Text;
        if(One.Of is Index Row&&this.Value(Row.Of) is{Type.IsMatrix:true} Matrix){return new($"{Matrix.At(100)}[{this.To(this.Value(Row.At),HlslType.Int).Text},{At}]",HlslType.Float);}
        var Of=this.Value(One.Of);
        if(Of.Type.IsMatrix){return new($"Row({Of.Text},{At})",new("float",Of.Type.Columns));}
        return new($"{Of.At(100)}[{At}]",this.Part(Of));
    }
    private Piece Single(Unary One){
        var Of=this.Value(One.Of);
        switch(One.Operator){
            case "-":
                if(Of.Type.Name=="bool"){Of=this.To(Of,Of.Type.As("int"));}
                if(Of.Type==HlslType.UInt){return new($"unchecked((uint)-(int){Of.At(90)})",Of.Type);}
                return new("-"+Of.At(91),Of.Type,90);
            case "!":
                if(Of.Type.IsVector){return new("!"+this.To(Of,Of.Type.As("bool")).At(90),Of.Type.As("bool"),90);}
                return new("!"+this.To(Of,HlslType.Bool).At(90),HlslType.Bool,90);
            case "~":return new("~"+Of.At(90),Of.Type,90);
            default:throw new FormatException(T($"式の中の「{One.Operator}」は書けません。",$"\"{One.Operator}\" inside an expression cannot be written.",$"No se puede escribir «{One.Operator}» dentro de una expresión.",$"无法生成表达式中的“{One.Operator}”。",$"식 안의 '{One.Operator}'은(는) 작성할 수 없습니다."));
        }
    }
    private static HlslType Common(HlslType A,HlslType B){
        var Name="int";
        if(A.Name=="float"||B.Name=="float"){Name="float";}else if(A.Name=="uint"||B.Name=="uint"){Name="uint";}
        if(A.IsMatrix){return A.As("float");}
        if(B.IsMatrix){return B.As("float");}
        if(A.IsScalar){return B.As(Name);}
        if(B.IsScalar){return A.As(Name);}
        return new(Name,Math.Min(A.Columns,B.Columns));
    }
    /// <summary>2 つの値の型をそろえる。</summary>
    private (Piece,Piece) Even(Piece A,Piece B){
        if(A.Type==B.Type){return (A,B);}
        if(A.Type.IsStruct||B.Type.IsStruct){throw new FormatException(T("構造体どうしの計算は書けません。","Operations between structs cannot be written.","No se pueden escribir operaciones entre estructuras.","无法生成结构体之间的运算。","구조체끼리의 계산은 작성할 수 없습니다."));}
        var Type=Common(A.Type,B.Type);
        return (this.To(A,Type),this.To(B,Type));
    }
    private Piece Two(string Sign,Piece A,Piece B){
        if(Sign is "&&" or "||"){
            var Wide=Math.Max(A.Type.Columns,B.Type.Columns);
            if(Wide>1){return new($"({this.To(A,new("bool",Wide)).At(40)}{Sign[0]}{this.To(B,new("bool",Wide)).At(40)})",new("bool",Wide));}
            var Level=20;
            if(Sign=="&&"){Level=30;}
            return new(this.To(A,HlslType.Bool).At(Level)+Sign+this.To(B,HlslType.Bool).At(Level+1),HlslType.Bool,Level);
        }
        if(Sign is "==" or "!=" or "<" or ">" or "<=" or ">="){
            // 「値==0」の形の、はい・いいえの値。
            if(A.Type==HlslType.Bool&&B.Type==HlslType.Bool){return new(A.At(46)+Sign+B.At(46),HlslType.Bool,45);}
            if(A.Type==HlslType.Bool&&B.Text is "0" or "1"&&Sign is "==" or "!="){
                if((B.Text=="0")==(Sign=="==")){return new("!"+A.At(90),A.Type,90);}
                return A;
            }
            if(A.Type.Name=="bool"){A=this.To(A,A.Type.As("int"));}
            if(B.Type.Name=="bool"){B=this.To(B,B.Type.As("int"));}
            var (Left,Right)=this.Even(A,B);
            if(Left.Type.IsVector){return new($"{Sign switch{ "=="=>"Eq","!="=>"Ne","<"=>"Lt",">"=>"Gt","<="=>"Le",_=>"Ge" }}({Left.Text},{Right.Text})",new("bool",Left.Type.Columns));}
            var Strength=50;
            if(Sign is "==" or "!="){Strength=45;}
            return new(Left.At(Strength+1)+Sign+Right.At(Strength+1),HlslType.Bool,Strength);
        }
        if(Sign is "<<" or ">>" or "&" or "|" or "^"){
            var Type=Common(A.Type,B.Type);
            if(Type.Name=="float"){throw new FormatException(T("小数のビットの計算があります。","There is a bit operation on a float.","Hay una operación de bits sobre un número decimal.","存在对浮点数的位运算。","실수의 비트 연산이 있습니다."));}
            var Second=Type;
            if(Sign is "<<" or ">>"&&Type.IsScalar){Second=HlslType.Int;}
            var (Left,Right)=(this.To(A,Type),this.To(B,Second));
            var Level=Sign switch{"&"=>40,"^"=>38,"|"=>36,_=>60};
            return new(Left.At(Level)+Sign+Right.At(Level+1),Type,Level);
        }
        if(Sign==","){throw new FormatException(T("式の中の「,」は書けません。","A comma operator inside an expression cannot be written.","No se puede escribir «,» dentro de una expresión.","无法生成表达式中的“,”。","식 안의 ','는 작성할 수 없습니다."));}
        if(A.Type.IsStruct||B.Type.IsStruct){throw new FormatException(T("構造体の計算は書けません。","Struct operations cannot be written.","No se pueden escribir operaciones con estructuras.","无法生成结构体运算。","구조체 계산은 작성할 수 없습니다."));}
        var Result=Common(A.Type,B.Type);
        // 小数のベクトルと 1 つの数の掛け算と割り算は、そのまま書ける。
        var Mixed=Result.Name=="float"&&(Result.IsVector||Result.IsMatrix)&&(Sign=="*"&&(A.Type.IsScalar||B.Type.IsScalar)||Sign=="/"&&B.Type.IsScalar);
        var (First,Next)=(Result,Result);
        if(Mixed&&A.Type.IsScalar){First=HlslType.Float;}
        if(Mixed&&B.Type.IsScalar){Next=HlslType.Float;}
        var (X,Y)=(this.To(A,First),this.To(B,Next));
        if(Sign=="%"&&Result.Name=="float"){return new($"fmod({X.Text},{Y.Text})",Result);}
        if(Result.IsMatrix&&!Mixed){return new($"{Sign switch{ "+"=>"Add","-"=>"Subtract","*"=>"Multiply",_=>"Divide" }}({X.Text},{Y.Text})",Result);}
        var Order=80;
        if(Sign is "+" or "-"){Order=70;}
        // 「a--b」のように、記号がつながって別の意味になるのを防ぐ。
        var Last=Y.At(Order+1);
        if(Last.StartsWith('-')){Last="("+Last+")";}
        return new(X.At(Order)+Sign+Last,Result,Order);
    }
    /// <summary>型を合わせる。HLSL と同じく、1 つの数は全部の成分に広げ、長いベクトルは後ろを捨てる。</summary>
    private Piece To(Piece Item,HlslType Type){
        if(Item.Type==Type){return Item;}
        if(Type.IsStruct){
            if(Item.Text is "0"){this.Structs.Add(Type.Name);return new("default",Type);}
            throw new FormatException(T($"「{Item.Type.Name}」を「{Type.Name}」に直せません。",$"Cannot convert \"{Item.Type.Name}\" to \"{Type.Name}\".",$"No se puede convertir «{Item.Type.Name}» en «{Type.Name}».",$"无法将“{Item.Type.Name}”转换为“{Type.Name}”。",$"'{Item.Type.Name}'을(를) '{Type.Name}'(으)로 변환할 수 없습니다."));
        }
        if(Item.Type.IsStruct){
            // 1 つだけの項目を持つ構造体は、その値として使われることがある。
            throw new FormatException(T($"構造体「{Item.Type.Name}」を数に直せません。",$"Cannot convert struct \"{Item.Type.Name}\" to a number.",$"No se puede convertir la estructura «{Item.Type.Name}» en un número.",$"无法将结构体“{Item.Type.Name}”转换为数值。",$"구조체 '{Item.Type.Name}'을(를) 숫자로 변환할 수 없습니다."));
        }
        if(Type.IsMatrix){
            if(Item.Type.IsMatrix){return new($"M{Type.Columns}({Item.Text})",Type);}
            if(Item.Type.IsScalar&&Item.Text is "0" or "0f"){return new($"default({TypeName(Type)})",Type);}
            throw new FormatException(T("数を行列に直せません。","Cannot convert a number to a matrix.","No se puede convertir un número en una matriz.","无法将数值转换为矩阵。","숫자를 행렬로 변환할 수 없습니다."));
        }
        if(Item.Type.IsMatrix){throw new FormatException(T("行列を数に直せません。","Cannot convert a matrix to a number.","No se puede convertir una matriz en un número.","无法将矩阵转换为数值。","행렬을 숫자로 변환할 수 없습니다."));}
        if(Item.Type.Columns>Type.Columns){return this.To(Swizzled(Item,[.. Enumerable.Range(0,Type.Columns)]),Type);}
        if(Item.Type.IsScalar){
            var One=Scalar(Item,Type.Name);
            if(Type.Columns==1){return One;}
            return new($"new {TypeName(Type)}({One.Text})",Type);
        }
        if(Item.Type.Columns<Type.Columns){throw new FormatException(T($"{Item.Type.Columns} 成分を {Type.Columns} 成分に広げられません（{Item.Text[..Math.Min(Item.Text.Length,60)]}）。",$"Cannot widen {Item.Type.Columns} components to {Type.Columns} components ({Item.Text[..Math.Min(Item.Text.Length,60)]}).",$"No se pueden ampliar {Item.Type.Columns} componentes a {Type.Columns} componentes ({Item.Text[..Math.Min(Item.Text.Length,60)]}).",$"无法将 {Item.Type.Columns} 个分量扩展为 {Type.Columns} 个分量（{Item.Text[..Math.Min(Item.Text.Length,60)]}）。",$"성분 {Item.Type.Columns}개를 {Type.Columns}개로 확장할 수 없습니다({Item.Text[..Math.Min(Item.Text.Length,60)]})."));}
        // 成分の数は同じで、種類だけが違う。int と uint の並びは、同じ型で書く。
        if(TypeName(Item.Type)==TypeName(Type)){return Item with{Type=Type};}
        return new($"{Type.Name switch{ "float"=>"F","bool"=>"B",_=>"I" }}({Item.Text})",Type);
    }
    private static Piece Scalar(Piece Item,string Name){
        var Type=new HlslType(Name);
        if(Item.Type.Name==Name){return Item;}
        var Digits=Item.Text.AsSpan().TrimStart('-').IndexOfAnyExcept("0123456789")<0;
        switch(Name){
            case "float":
                if(Item.Type.Name=="bool"){return new($"F({Item.Text})",Type);}
                if(Digits){return new(Real(Item.Text),Type,Item.Level);}
                return new("(float)"+Item.At(90),Type,90);
            case "bool":
                if(Item.Text=="0"){return new("false",Type);}
                if(Item.Text=="1"){return new("true",Type);}
                if(Item.Type.Name=="float"){return new(Item.At(46)+"!=0f",Type,45);}
                return new(Item.At(46)+"!=0",Type,45);
            default:
                if(Item.Type.Name=="bool"){Item=new($"I({Item.Text})",HlslType.Int);}
                if(Item.Type.Name==Name){return Item;}
                if(Digits&&Name=="uint"&&!Item.Text.StartsWith('-')){return new(Item.Text+"u",Type);}
                if(Name=="uint"){return new($"unchecked((uint){(Item.Type.Name=="float"?"(int)":"")}{Item.At(90)})",Type);}
                if(Item.Type.Name=="uint"){return new($"unchecked((int){Item.At(90)})",Type);}
                return new("(int)"+Item.At(90),Type,90);
        }
    }
    // ---- 呼び出し
    /// <summary>引数の全部を同じ型にそろえ、その型を返す関数。</summary>
    private static readonly HashSet<string> Alike=new(StringComparer.Ordinal){
        "abs","acos","asin","atan","atan2","ceil","clamp","cos","cosh","degrees","exp","exp2","floor","fmod","frac","lerp","log","log10","log2","mad","max","min","normalize","pow","radians","rcp","reflect","round","rsqrt","saturate","sign","sin","sinh",
        "smoothstep","sqrt","step","tan","tanh","trunc","Reciprocal","Modulo","ModuloPrecise","ddx","ddy","PositiveClampedPow","PseudoRandom",
    };
    private static readonly HashSet<string> Whole=new(StringComparer.Ordinal){"abs","clamp","max","min","sign","Modulo","ModuloPrecise"};
    private Piece Called(Call One){
        var Id=One.Function;
        if(Id.StartsWith("new ",StringComparison.Ordinal)){
            // 項目を順に並べた、構造体の始めの値。
            var Shape=File.Structs[Id[4..]];
            this.Structs.Add(Id[4..]);
            if(Shape.Count!=One.Arguments.Count){throw new FormatException(T($"「{Id[4..]}」の項目の数が合いません。",$"The number of fields for \"{Id[4..]}\" does not match.",$"El número de campos de «{Id[4..]}» no coincide.",$"“{Id[4..]}”的字段数量不匹配。",$"'{Id[4..]}'의 항목 수가 맞지 않습니다."));}
            return new($"new {Id[4..]}{{ {string.Join(',',Shape.Select((Part,Index)=>Safe(Part.Id)+"="+this.To(this.Value(One.Arguments[Index]),Part.Type).Text))} }}",new(Id[4..]));
        }
        if(HlslType.TryParse(Id,out var Built)){return this.Made(Built,One.Arguments);}
        if(Outside(Id) is{} Way){return this.Foreign(One,Way);}
        if(!Tidy.Functions.ContainsKey(Id)&&File.Functions.TryGetValue(Id,out var Many)&&Many.Count>1){
            // 引数の数が同じ物の中から、型の合う物を選ぶ。
            var Types=One.Arguments.Select(Item=>this.Value(Item).Type).ToArray();
            var Best=Many.Where(Item=>Tidy.Functions.ContainsKey(Tidy.Overload(Item))&&Tidy.Functions[Tidy.Overload(Item)].Parameters.Count==Types.Length)
                .OrderByDescending(Item=>Tidy.Functions[Tidy.Overload(Item)].Parameters.Where((Part,Index)=>Part.Type==Types[Index]).Count()).FirstOrDefault();
            if(Best is not null){Id=Tidy.Overload(Best);}
        }
        if(Tidy.Functions.TryGetValue(Id,out var Own)){return this.Invoke("this."+this.Method(Id),this.Given,Own.Parameters,One.Arguments,Own.Returns);}
        var Values=One.Arguments.Select(this.Value).ToArray();
        if(Alike.Contains(Id)){return this.Same(Id,Values);}
        string Join(params Piece[] Items)=>string.Join(',',Items.Select(static Item=>Item.Text));
        switch(Id){
            case "NiagaraAll":case "NiagaraAny":case "all":case "any":
                if(Values[0].Type.IsScalar){return this.To(Values[0],HlslType.Bool);}
                return new($"{(Id is "all" or "NiagaraAll"?"all":"any")}({this.To(Values[0],Values[0].Type.As("bool")).Text})",HlslType.Bool);
            case "length":return new($"length({this.To(Values[0],Values[0].Type.As("float")).Text})",HlslType.Float);
            case "dot" or "distance":
                var (A,B)=this.Even(this.To(Values[0],Values[0].Type.As("float")),this.To(Values[1],Values[1].Type.As("float")));
                return new($"{Id}({A.Text},{B.Text})",HlslType.Float);
            case "cross":return new($"cross({this.To(Values[0],new("float",3)).Text},{this.To(Values[1],new("float",3)).Text})",new("float",3));
            case "mul":return this.Product(Values[0],Values[1]);
            case "transpose":return new($"transpose({Values[0].Text})",Values[0].Type);
            case "determinant":return new($"determinant({Values[0].Text})",HlslType.Float);
            case "isnan" or "isinf" or "isfinite":return new($"{Id}({Values[0].Text})",Values[0].Type.As("bool"));
            case "asfloat":return new($"asfloat({Values[0].Text})",Values[0].Type.As("float"));
            case "asint":return new($"asint({Values[0].Text})",Values[0].Type.As("int"));
            case "asuint":return new($"asuint({Values[0].Text})",Values[0].Type.As("uint"));
            case "countbits" or "reversebits" or "firstbitlow" or "firstbithigh":return new($"{Id}({Values[0].Text})",Values[0].Type);
            case "select":
                var (Yes,No)=this.Even(Values[1],Values[2]);
                return new($"Sel({Join(this.To(Values[0],Values[0].Type.As("bool")),Yes,No)})",Yes.Type);
            // 種を渡さない乱数は、粒を動かす側の乱数の並びから取る。
            case "rand" when Values.Length==1:return new($"c.Rand({Values[0].Text})",Values[0].Type);
            case "rand_float" or "rand_int":
                // 小数の方は、渡した値と同じ数だけ、別々の乱数を作る。
                var Drawn=HlslType.Int;
                if(Id=="rand_float"){Drawn=Values[0].Type.As("float");}
                // 整数の方は、上の端を含まない別の決まり。
                var Draw="c.Rand";
                if(Drawn==HlslType.Int){Draw="c.RandInt";}
                if(Values.Length==1){return new($"{Draw}({this.To(Values[0],Drawn).Text})",Drawn);}
                return new($"{Draw}({Join([this.To(Values[0],Drawn),.. Values[1..].Select(Item=>this.To(Item,HlslType.Int))])})",Drawn);
            case "rand" when Values.Length==4:return new($"c.Rand({Join([Values[0],.. Values[1..].Select(Item=>this.To(Item,HlslType.Int))])})",Values[0].Type);
            case "rand3" or "rand4":return new($"{Id}({Join([.. Values.Select(Item=>this.To(Item,HlslType.Int))])})",new("float",Id[4]-'0'));
            case "hash" or "hash_single":return new($"{Id}({Join([.. Values.Select(Item=>this.To(Item,HlslType.Int))])})",HlslType.Int);
            case "ExecIndex":return new("c.ExecIndex",HlslType.Int);
            case "FastGradientPerlinNoise3D_TEX":return new($"粒の乱れ.勾配の乱れ({this.To(Values[0],new("float",3)).Text})",HlslType.Float);
            case "GetSpawnInterpolation":return new("c.SpawnInterp",HlslType.Float);
            case "SimulationStage_GetIterationIndex":return new("c.段の回",HlslType.Int);
            case "SimulationStage_GetNumIterations":return new("c.段の回数",HlslType.Int);
            case "SimulationStage_GetNormalizedIterationIndex":return new("c.段の進み",HlslType.Float);
            case "SimulationStage_GetLoopIndex":return new("0",HlslType.Int);
            case "SimulationStage_GetNumLoops":return new("1",HlslType.Int);
            case "SimulationStage_GetNormalizedLoopIndex":return new("0f",HlslType.Float);
            case "NiagaraQuatSLerp":return new($"NiagaraQuatSLerp({Join(this.To(Values[0],new("float",4)),this.To(Values[1],new("float",4)),this.To(Values[2],HlslType.Float))})",new("float",4));
            case "NiagaraGPU_QuatMul":return new($"NiagaraGPU_QuatMul({Join(this.To(Values[0],new("float",4)),this.To(Values[1],new("float",4)))})",new("float",4));
        }
        throw new FormatException(T($"関数「{Plain(One.Function)}」がありません。{File.Broken.GetValueOrDefault(One.Function)}",$"Function \"{Plain(One.Function)}\" does not exist. {File.Broken.GetValueOrDefault(One.Function)}",$"No existe la función «{Plain(One.Function)}». {File.Broken.GetValueOrDefault(One.Function)}",$"函数“{Plain(One.Function)}”不存在。{File.Broken.GetValueOrDefault(One.Function)}",$"함수 '{Plain(One.Function)}'이(가) 없습니다. {File.Broken.GetValueOrDefault(One.Function)}"));
    }
    private const string GivenText="ref p,ref w,c";
    /// <summary>自分のメソッドへ、いつも渡す引数。</summary>
    internal string Given{get;init;}=GivenText;
    private Piece Same(string Id,Piece[] Values){
        if(Id=="lerp"&&Values[2].Type.IsScalar&&Values[0].Type.IsMatrix){return new($"lerp({Values[0].Text},{Values[1].Text},{this.To(Values[2],HlslType.Float).Text})",Values[0].Type);}
        var Type=Values[0].Type;
        foreach(var Item in Values[1..]){Type=Common(Type,Item.Type);}
        if(Type.Name!="float"&&!Whole.Contains(Id)||Type.Name=="bool"){Type=Type.As("float");}
        return new($"{Id}({string.Join(',',Values.Select(Item=>this.To(Item,Type).Text))})",Type);
    }
    private Piece Product(Piece A,Piece B){
        if(!A.Type.IsMatrix&&!B.Type.IsMatrix){
            if(A.Type.IsVector&&B.Type.IsVector){
                if(this.Even(A,B) is var (X,Y)){return new($"dot({X.Text},{Y.Text})",HlslType.Float);}
                return A;
            }
            return this.Two("*",A,B);
        }
        if(A.Type.IsScalar||B.Type.IsScalar){return this.Two("*",A,B);}
        if(A.Type.IsMatrix&&B.Type.IsMatrix){
            var Smaller=B.Type;
            if(A.Type.Rows<=B.Type.Rows){Smaller=A.Type;}
            return new($"mul({A.Text},{B.Text})",Smaller);
        }
        if(A.Type.IsMatrix){return new($"mul({A.Text},{this.To(B,new("float",A.Type.Columns)).Text})",new("float",A.Type.Rows));}
        return new($"mul({this.To(A,new("float",B.Type.Rows)).Text},{B.Text})",new("float",B.Type.Columns));
    }
    /// <summary>「float3(…)」のような、値を並べて作る式。</summary>
    private Piece Made(HlslType Type,IReadOnlyList<Expression> Arguments){
        var Values=Arguments.Select(this.Value).ToArray();
        if(Values.Length==1){return this.To(Values[0],Type);}
        if(Type.IsMatrix){
            var Shape=TypeName(Type);
            if(Values.Length!=Type.Rows){
                // 行の途中で区切った並び。成分の 1 つずつに分ける。
                var Each=Values.SelectMany(static Item=>Item.Type.IsScalar?[Item]:Enumerable.Range(0,Item.Type.Columns).Select(Place=>Swizzled(Item,[Place]))).ToArray();
                if(Each.Length!=Type.Rows*Type.Columns){throw new FormatException(T("行列の成分の数が合いません。","The number of matrix components does not match.","El número de componentes de la matriz no coincide.","矩阵的分量数量不匹配。","행렬의 성분 수가 맞지 않습니다."));}
                return new($"new {Shape}({string.Join(',',Each.Select(Item=>this.To(Item,HlslType.Float).Text))})",Type);
            }
            if(Values.All(static Item=>Item.Type.IsScalar)){return new($"new {Shape}({string.Join(',',Values.Select(Item=>this.To(Item,HlslType.Float).Text))})",Type);}
            return new($"Rows({string.Join(',',Values.Select(Item=>this.To(Item,new("float",Type.Columns)).Text))})",Type);
        }
        if(Values.Sum(static Item=>Item.Type.Columns)!=Type.Columns){throw new FormatException(T($"{Type.Name}{Type.Columns} の成分の数が合いません。",$"The number of components of {Type.Name}{Type.Columns} does not match.",$"El número de componentes de {Type.Name}{Type.Columns} no coincide.",$"{Type.Name}{Type.Columns} 的分量数量不匹配。",$"{Type.Name}{Type.Columns}의 성분 수가 맞지 않습니다."));}
        var Parts=Values.Select(Item=>this.To(Item,Item.Type.As(Type.Name)).Text);
        if(Values.All(static Item=>Item.Type.IsScalar)){return new($"new {TypeName(Type)}({string.Join(',',Parts)})",Type);}
        return new($"{TypeName(Type)[0]}{Type.Columns}({string.Join(',',Parts)})",Type);
    }
    private Piece Foreign(Call One,Outside Way){
        var Shape=Tidy.Shape(One);
        var Returns=File.Prototypes.GetValueOrDefault(One.Function)?.Returns??File.Functions.GetValueOrDefault(One.Function)?[0].Returns??HlslType.Void;
        if(Shape is null){throw new FormatException(T($"外の口の関数「{One.Function}」の形が分かりません。",$"The signature of data interface function \"{One.Function}\" is unknown.",$"Se desconoce la firma de la función de interfaz de datos «{One.Function}».",$"无法确定数据接口函数“{One.Function}”的签名。",$"데이터 인터페이스 함수 '{One.Function}'의 형식을 알 수 없습니다."));}
        if(Shape.Count!=One.Arguments.Count){throw new FormatException(T($"外の口の関数「{One.Function}」の引数の数が合いません（{Shape.Count} と {One.Arguments.Count}）。",$"The argument count of data interface function \"{One.Function}\" does not match ({Shape.Count} and {One.Arguments.Count}).",$"El número de argumentos de la función de interfaz de datos «{One.Function}» no coincide ({Shape.Count} y {One.Arguments.Count}).",$"数据接口函数“{One.Function}”的参数数量不匹配（{Shape.Count} 与 {One.Arguments.Count}）。",$"데이터 인터페이스 함수 '{One.Function}'의 인수 개수가 맞지 않습니다({Shape.Count}개와 {One.Arguments.Count}개)."));}
        // どの口かを示す番号。口は名前で分けて持つので、要らない。
        var Number=Array.FindIndex([.. Shape],static Part=>Part.Id is "In_InstanceData" or "InstanceData");
        if(Number>=0){
            Shape=[.. Shape.Where((_,Index)=>Index!=Number)];
            One=One with{Arguments=[.. One.Arguments.Where((_,Index)=>Index!=Number)]};
        }
        if(!Way.Known){
            this.Missing.Add(Way.Target+"."+Way.Method+T(" がありません。"," does not exist."," no existe."," 不存在。","이(가) 없습니다."));
            for(var Index=0;Index<Shape.Count;Index++){
                if(Shape[Index].Direction!="in"){this.After.Add($"{this.Target(One.Arguments[Index]).Text}=default;");}
            }
            if(Returns==HlslType.Void){return new($"c.未対応(\"{Way.Target}.{Way.Method}\")",Returns);}
            return new($"c.未対応<{this.Struct(Returns)}>(\"{Way.Target}.{Way.Method}\")",Returns);
        }
        if(Loose.TryGetValue(Way.Method,out var Plain)){return this.Threaded(Way,Shape,One.Arguments,Plain);}
        return this.Invoke(Way.Target+"."+Way.Method,string.Join(',',Way.Words.Select(static Word=>"\""+Word+"\"")),Shape,One.Arguments,Returns);
    }
    /// <summary>渡す項目を、ゲームの作り手が自由に決められる関数と、いつもある引数の名前。</summary>
    private static readonly Dictionary<string,string[]> Loose=new(StringComparer.Ordinal){
        ["Read"]=["Index","Success"],["Append"]=["Emit","Success"],["SpawnConditional"]=["Enable","EmitterID","Mode","Operator","MinSpawnCount","MaxSpawnCount"],
    };
    /// <summary>自由な項目を、名前を付けて 1 つずつ渡す（足す）か、受け取る（値）。</summary>
    private Piece Threaded(Outside Way,IReadOnlyList<Parameter> Shape,IReadOnlyList<Expression> Arguments,string[] Plain){
        var (Kept,Given)=(new List<Parameter>(),new List<Expression>());
        var Later=new List<(Parameter Part,Expression Item,string Name)>();
        for(var Index=0;Index<Shape.Count;Index++){
            var Name=Shape[Index].Id;
            foreach(var Head in (string[])["In_","Out_"]){if(Name.StartsWith(Head,StringComparison.Ordinal)){Name=Name[Head.Length..];}}
            if(Plain.Contains(Name)){
                Kept.Add(Shape[Index]);
                Given.Add(Arguments[Index]);
            }else if(Shape[Index].Direction=="in"){
                this.Before.Add($"{Way.Target}.足す(\"{Name}\",{this.To(this.Value(Arguments[Index]),Shape[Index].Type).Text});");
            }else{Later.Add((Shape[Index],Arguments[Index],Name));}
        }
        var Result=this.Invoke(Way.Target+"."+Way.Method,"",Kept,Given,HlslType.Void);
        foreach(var (Part,Item,Name) in Later){
            var At=this.After.Count;
            var Line=this.Invoke(Way.Target+".値",$"\"{Name}\"",[Part],[Item],HlslType.Void);
            this.After.Insert(At,Line.Text+";");
        }
        return Result;
    }
    private Piece Invoke(string Name,string First,IReadOnlyList<Parameter> Shape,IReadOnlyList<Expression> Arguments,HlslType Returns){
        var Parts=new List<string>();
        if(First.Length>0){Parts.Add(First);}
        for(var Index=0;Index<Arguments.Count;Index++){
            var Part=Shape[Index];
            if(Part.Direction=="in"){Parts.Add(this.To(this.Value(Arguments[Index]),Part.Type).Text);continue;}
            var Word="ref ";
            if(Part.Direction=="out"){Word="out ";}
            if(Arguments[Index] is not Member{Id.Length:>1}&&this.Target(Arguments[Index]) is var To&&To.Type==Part.Type&&Arguments[Index] is not Particles.Index){
                Parts.Add(Word+To.Text);
                continue;
            }
            // 型が違うか、成分の一部に受け取る。
            var Kept="t"+this.Extra++;
            if(Part.Direction=="out"){this.Before.Add($"{this.Struct(Part.Type)} {Kept};");}else{this.Before.Add($"{this.Struct(Part.Type)} {Kept}={this.To(this.Value(Arguments[Index]),Part.Type).Text};");}
            Parts.Add(Word+Kept);
            this.Locals[Kept]=(Kept,Part.Type);
            var Count=this.Before.Count;
            var Line=this.Assigned(new Assign("=",Arguments[Index],new Name(Kept)));
            if(this.Before.Count>Count){
                // 成分ごとに分けて入れる文は、呼び出しの後へ回す。
                this.After.InsertRange(0,this.Before[Count..]);
                this.Before.RemoveRange(Count,this.Before.Count-Count);
                this.After.Insert(1,Line+";");
            }else{this.After.Add(Line+";");}
        }
        return new($"{Name}({string.Join(',',Parts)})",Returns);
    }
}
