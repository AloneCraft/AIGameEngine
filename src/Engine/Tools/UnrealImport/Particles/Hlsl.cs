using System.Globalization;
using System.Text;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Particles;
/// <summary>HLSL の型。行列は行の数も持つ。</summary>
internal readonly record struct HlslType(string Name,int Columns=1,int Rows=0){
    internal static readonly HlslType Float=new("float"),Int=new("int"),Bool=new("bool"),Void=new("void"),UInt=new("uint");
    internal bool IsStruct=>this.Name is not("float" or "int" or "uint" or "bool" or "void");
    internal bool IsMatrix=>this.Rows>0;
    internal bool IsScalar=>!this.IsStruct&&this.Rows==0&&this.Columns==1&&this.Name!="void";
    internal bool IsVector=>!this.IsStruct&&this.Rows==0&&this.Columns>1;
    internal HlslType With(int Columns)=>new(this.Name,Columns);
    internal HlslType As(string Name)=>this with{Name=Name};
    /// <summary>始めからある型の名前なら読む。</summary>
    internal static bool TryParse(string Text,out HlslType Type){
        Type=default;
        foreach(var (Word,Name) in ((string,string)[])[("float","float"),("half","float"),("double","float"),("min16float","float"),("uint","uint"),("dword","uint"),("int","int"),("bool","bool")]){
            if(!Text.StartsWith(Word,StringComparison.Ordinal)){continue;}
            var Rest=Text[Word.Length..];
            if(Rest.Length==0){Type=new(Name);return true;}
            if(Rest.Length==1&&Rest[0] is >='1' and <='4'){Type=new(Name,Rest[0]-'0');return true;}
            if(Rest.Length==3&&Rest[1]=='x'&&Rest[0] is >='1' and <='4'&&Rest[2] is >='1' and <='4'){Type=new(Name,Rest[2]-'0',Rest[0]-'0');return true;}
        }
        if(Text=="void"){Type=Void;return true;}
        return false;
    }
}
internal abstract record Expression;
internal sealed record Literal(string Text,HlslType Type):Expression;
internal sealed record Name(string Id):Expression;
internal sealed record Member(Expression Of,string Id):Expression;
internal sealed record Index(Expression Of,Expression At):Expression;
internal sealed record Call(string Function,IReadOnlyList<Expression> Arguments):Expression;
internal sealed record MethodCall(Expression Of,string Function,IReadOnlyList<Expression> Arguments):Expression;
internal sealed record Binary(string Operator,Expression Left,Expression Right):Expression;
internal sealed record Unary(string Operator,Expression Of,bool After=false):Expression;
internal sealed record Choice(Expression Condition,Expression Yes,Expression No):Expression;
internal sealed record Assign(string Operator,Expression To,Expression Value):Expression;
internal sealed record Cast(HlslType Type,Expression Of):Expression;
internal sealed record Items(IReadOnlyList<Expression> Values):Expression;
internal abstract record Statement;
internal sealed record Declare(HlslType Type,string Id,IReadOnlyList<Expression> Sizes,Expression? Value):Statement;
internal sealed record Do(Expression Of):Statement;
internal sealed record If(Expression Condition,Block Yes,Block? No):Statement;
internal sealed record Loop(Statement? First,Expression? While,Expression? Next,Block Body,bool TestLast=false):Statement;
internal sealed record Return(Expression? Value):Statement;
internal sealed record Leave(string Word):Statement;
internal sealed record Block(IReadOnlyList<Statement> Lines):Statement;
internal sealed record Parameter(string Direction,HlslType Type,string Id);
internal sealed record Function(string Id,HlslType Returns,IReadOnlyList<Parameter> Parameters,Block Body);
internal sealed record Field(HlslType Type,string Id,int Count);
/// <summary>読み取った文の全部。外から渡る値（cbuffer）は <see cref="Constants"/>、ファイルの中の変数は <see cref="Globals"/>。</summary>
internal sealed class HlslFile{
    internal Dictionary<string,IReadOnlyList<Field>> Structs{get;}=new(StringComparer.Ordinal);
    internal Dictionary<string,List<Function>> Functions{get;}=new(StringComparer.Ordinal);
    /// <summary>中身の無い宣言だけの関数（外の口の関数）。</summary>
    internal Dictionary<string,Function> Prototypes{get;}=new(StringComparer.Ordinal);
    internal Dictionary<string,HlslType> Constants{get;}=new(StringComparer.Ordinal);
    internal Dictionary<string,(HlslType Type,Expression? Value)> Globals{get;}=new(StringComparer.Ordinal);
    /// <summary>読めなかった関数と、その理由。使われるまでは困らない。</summary>
    internal Dictionary<string,string> Broken{get;}=new(StringComparer.Ordinal);
}
internal readonly record struct Token(char Kind,string Text,int Line);
/// <summary>HLSL の文を、条件つきの行（#if など）を片付けながら読む。</summary>
internal sealed class HlslReader{
    private readonly List<Token> Tokens=[];
    private readonly HlslFile File=new();
    private readonly Dictionary<string,(string[]? Parameters,string Body)> Macros;
    private int At;
    private HlslReader(IReadOnlyDictionary<string,string> Defined){
        this.Macros=Defined.ToDictionary(static Pair=>Pair.Key,static Pair=>((string[]?)null,Pair.Value),StringComparer.Ordinal);
    }
    internal static HlslFile Read(string Text,IReadOnlyDictionary<string,string> Defined){
        var Reader=new HlslReader(Defined);
        Reader.Prepare(Text);
        Reader.Tokens.Add(new('$',"",0));
        while(Reader.Now.Kind!='$'){Reader.Top();}
        return Reader.File;
    }
    // ---- 行の片付け
    private static string WithoutComments(string Text){
        var Result=new StringBuilder(Text.Length);
        for(var Index=0;Index<Text.Length;Index++){
            if(Text[Index]=='/'&&Index+1<Text.Length&&Text[Index+1]=='/'){
                while(Index<Text.Length&&Text[Index]!='\n'){Index++;}
                Result.Append('\n');
            }else if(Text[Index]=='/'&&Index+1<Text.Length&&Text[Index+1]=='*'){
                var End=Text.IndexOf("*/",Index+2,StringComparison.Ordinal);
                if(End<0){break;}
                for(var Inside=Index;Inside<End;Inside++){if(Text[Inside]=='\n'){Result.Append('\n');}}
                Result.Append(' ');
                Index=End+1;
            }else{Result.Append(Text[Index]);}
        }
        return Result.ToString();
    }
    private void Prepare(string Text){
        // どの段も、「今は読むか」と「もう読んだ枝があるか」を持つ。
        var Levels=new Stack<(bool Reads,bool Taken,bool Outer)>();
        var Reads=true;
        var Number=0;
        var Lines=WithoutComments(Text).Replace("\r","",StringComparison.Ordinal).Split('\n');
        for(var Index=0;Index<Lines.Length;Index++){
            Number=Index+1;
            var Line=Lines[Index];
            while(Line.EndsWith('\\')&&Index+1<Lines.Length){Line=Line[..^1]+" "+Lines[++Index];}
            var Trimmed=Line.AsSpan().TrimStart();
            if(Trimmed.Length==0||Trimmed[0]!='#'){
                if(Reads){this.Cut(Line,Number,this.Tokens,null);}
                continue;
            }
            var Rest=Trimmed[1..].TrimStart().ToString();
            var Space=Rest.AsSpan().IndexOfAny(' ','\t','(');
            var (Word,After)=(Rest.Trim(),"");
            if(Space>0){(Word,After)=(Rest[..Space],Rest[Space..].Trim());}
            switch(Word){
                case "if":case "ifdef":case "ifndef":
                    var Yes=Reads&&this.Holds(Word,After);
                    Levels.Push((Yes,Yes,Reads));
                    Reads=Yes;
                    break;
                case "elif":case "else":
                    var Level=Levels.Pop();
                    var Now=Level.Outer&&!Level.Taken&&(Word=="else"||this.Holds("if",After));
                    Levels.Push((Now,Level.Taken||Now,Level.Outer));
                    Reads=Now;
                    break;
                case "endif":Reads=Levels.Pop().Outer;break;
                case "define" when Reads:this.Define(After);break;
                case "undef" when Reads:this.Macros.Remove(After);break;
            }
        }
    }
    private void Define(string Text){
        var End=0;
        while(End<Text.Length&&(char.IsLetterOrDigit(Text[End])||Text[End]=='_')){End++;}
        var Id=Text[..End];
        if(End<Text.Length&&Text[End]=='('){
            var Close=Text.IndexOf(')',End);
            this.Macros[Id]=(Text[(End+1)..Close].Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries),Text[(Close+1)..].Trim());
        }else{this.Macros[Id]=(null,Text[End..].Trim());}
    }
    private bool Holds(string Word,string Text){
        if(Word!="if"){return this.Macros.ContainsKey(Text.Trim())==(Word=="ifdef");}
        var Parts=new List<Token>();
        this.Cut(Text,0,Parts,null,Expand:false);
        // defined(X) を先に数にし、残りの名前は、決めてあればその値、無ければ 0 にする。
        var Ready=new List<Token>();
        for(var Index=0;Index<Parts.Count;Index++){
            if(Parts[Index].Text=="defined"){
                var Bracket=Parts[Index+1].Text=="(";
                var (At,Length)=(1,1);
                if(Bracket){(At,Length)=(2,3);}
                var Id=Parts[Index+At].Text;
                var Known="0";
                if(this.Macros.ContainsKey(Id)){Known="1";}
                Ready.Add(new('0',Known,0));
                Index+=Length;
            }else if(Parts[Index].Kind=='a'){
                var Value=new List<Token>();
                this.Cut(Parts[Index].Text,0,Value,null);
                if(Value.Count==0||Value.Exists(static Item=>Item.Kind=='a')){Ready.Add(new('0',"0",0));}else{Ready.AddRange(Value);}
            }else{Ready.Add(Parts[Index]);}
        }
        var Inner=new HlslReader(new Dictionary<string,string>());
        Inner.Tokens.AddRange(Ready);
        Inner.Tokens.Add(new('$',"",0));
        return Solve(Inner.Whole())!=0;
    }
    private static long Solve(Expression Item){
        static long Number(bool Yes){
            if(Yes){return 1;}
            return 0;
        }
        switch(Item){
            case Literal One:
                if(One.Text.StartsWith("0x",StringComparison.OrdinalIgnoreCase)){return long.Parse(One.Text.AsSpan(2),NumberStyles.HexNumber,CultureInfo.InvariantCulture);}
                return (long)float.Parse(One.Text,CultureInfo.InvariantCulture);
            case Unary{Operator:"!"} Not:return Number(Solve(Not.Of)==0);
            case Unary{Operator:"-"} Minus:return -Solve(Minus.Of);
            case Binary Two:
                var (A,B)=(Solve(Two.Left),Solve(Two.Right));
                return Two.Operator switch{
                    "/" or "%" when B==0=>0,"+"=>A+B,"-"=>A-B,"*"=>A*B,"/"=>A/B,"%"=>A%B,"&"=>A&B,"|"=>A|B,
                    "=="=>Number(A==B),"!="=>Number(A!=B),"<"=>Number(A<B),">"=>Number(A>B),"<="=>Number(A<=B),">="=>Number(A>=B),
                    "&&"=>Number(A!=0&&B!=0),"||"=>Number(A!=0||B!=0),_=>0,
                };
            default:return 0;
        }
    }
    private static readonly string[] Signs=["<<=",">>=","++","--","<<",">>","<=",">=","==","!=","&&","||","+=","-=","*=","/=","%=","&=","|=","^=","::"];
    private void Cut(string Text,int Line,List<Token> To,HashSet<string>? Open,bool Expand=true){
        for(var Index=0;Index<Text.Length;){
            var Letter=Text[Index];
            if(char.IsWhiteSpace(Letter)){Index++;continue;}
            var Start=Index;
            if(char.IsLetter(Letter)||Letter=='_'){
                while(Index<Text.Length&&(char.IsLetterOrDigit(Text[Index])||Text[Index]=='_')){Index++;}
                var Id=Text[Start..Index];
                if(Expand&&this.Macros.TryGetValue(Id,out var Macro)&&Open?.Contains(Id)!=true){
                    HashSet<string> Inside=[.. Open??[],Id];
                    if(Macro.Parameters is not{}Names){this.Cut(Macro.Body,Line,To,Inside);continue;}
                    var After=Index;
                    while(After<Text.Length&&char.IsWhiteSpace(Text[After])){After++;}
                    if(After<Text.Length&&Text[After]=='('&&Arguments(Text,ref After) is{}Given){
                        Index=After;
                        this.Cut(Fill(Macro.Body,Names,Given),Line,To,Inside);
                        continue;
                    }
                }
                To.Add(new('a',Id,Line));
            }else if(char.IsDigit(Letter)||Letter=='.'&&Index+1<Text.Length&&char.IsDigit(Text[Index+1])){
                Index=NumberEnd(Text,Index);
                To.Add(new('0',Text[Start..Index],Line));
            }else if(Letter=='"'){
                Index=Text.IndexOf('"',Index+1)+1;
                if(Index==0){return;}
                To.Add(new('"',Text[Start..Index],Line));
            }else{
                var Sign=Array.Find(Signs,Item=>string.CompareOrdinal(Text,Start,Item,0,Item.Length)==0)??Letter.ToString();
                Index+=Sign.Length;
                To.Add(new('+',Sign,Line));
            }
        }
    }
    private static int NumberEnd(string Text,int Index){
        if(Text[Index]=='0'&&Index+1<Text.Length&&Text[Index+1] is 'x' or 'X'){
            Index+=2;
            while(Index<Text.Length&&char.IsAsciiHexDigit(Text[Index])){Index++;}
        }else{
            while(Index<Text.Length&&(char.IsDigit(Text[Index])||Text[Index]=='.')){Index++;}
            if(Index<Text.Length&&Text[Index] is 'e' or 'E'){
                Index++;
                if(Index<Text.Length&&Text[Index] is '+' or '-'){Index++;}
                while(Index<Text.Length&&char.IsDigit(Text[Index])){Index++;}
            }
        }
        while(Index<Text.Length&&Text[Index] is 'f' or 'F' or 'h' or 'H' or 'u' or 'U' or 'l' or 'L'){Index++;}
        return Index;
    }
    private static List<string>? Arguments(string Text,ref int At){
        var Result=new List<string>();
        var Depth=0;
        var Start=At+1;
        for(var Index=At;Index<Text.Length;Index++){
            if(Text[Index]=='('){Depth++;}
            if(Text[Index]==','&&Depth==1){Result.Add(Text[Start..Index].Trim());Start=Index+1;}
            if(Text[Index]==')'&&--Depth==0){
                Result.Add(Text[Start..Index].Trim());
                At=Index+1;
                return Result;
            }
        }
        return null;
    }
    private static string Fill(string Body,string[] Names,List<string> Given){
        var Result=new StringBuilder();
        for(var Index=0;Index<Body.Length;){
            var Start=Index;
            if(char.IsLetter(Body[Index])||Body[Index]=='_'){
                while(Index<Body.Length&&(char.IsLetterOrDigit(Body[Index])||Body[Index]=='_')){Index++;}
                var Slot=Array.IndexOf(Names,Body[Start..Index]);
                if(Slot>=0&&Slot<Given.Count){Result.Append(Given[Slot]);}else{Result.Append(Body,Start,Index-Start);}
            }else{Result.Append(Body[Index++]);}
        }
        return Result.Replace("##","").ToString();
    }
    // ---- 一番外の宣言
    private Token Now=>this.Tokens[this.At];
    private Token Next(int Ahead=1)=>this.Tokens[Math.Min(this.At+Ahead,this.Tokens.Count-1)];
    private bool Is(string Text)=>this.Now.Text==Text&&this.Now.Kind!='$';
    private bool Take(string Text){
        if(!this.Is(Text)){return false;}
        this.At++;
        return true;
    }
    private void Need(string Text){
        if(!this.Take(Text)){throw new FormatException(T($"{this.Now.Line} 行目で「{Text}」が要る所に「{this.Now.Text}」があります。",$"Line {this.Now.Line}: expected \"{Text}\" but found \"{this.Now.Text}\".",$"Línea {this.Now.Line}: se esperaba «{Text}» pero se encontró «{this.Now.Text}».",$"第 {this.Now.Line} 行：此处需要“{Text}”，但出现了“{this.Now.Text}”。",$"{this.Now.Line}행: '{Text}'이(가) 필요한 곳에 '{this.Now.Text}'이(가) 있습니다."));}
    }
    private string Identifier(){
        if(this.Now.Kind!='a'){throw new FormatException(T($"{this.Now.Line} 行目に、名前の無い宣言があります（{this.Now.Text}）。",$"Line {this.Now.Line}: declaration without a name ({this.Now.Text}).",$"Línea {this.Now.Line}: declaración sin nombre ({this.Now.Text}).",$"第 {this.Now.Line} 行存在没有名称的声明（{this.Now.Text}）。",$"{this.Now.Line}행에 이름 없는 선언이 있습니다({this.Now.Text})."));}
        return this.Tokens[this.At++].Text;
    }
    /// <summary>かっこの組を、中身を読まずに飛ばす。</summary>
    private void SkipGroup(string Open,string Close){
        var Depth=0;
        do{
            if(this.Is(Open)){Depth++;}
            if(this.Is(Close)){Depth--;}
            this.At++;
        }while(Depth>0&&this.Now.Kind!='$');
    }
    private void SkipToEnd(){
        while(this.Now.Kind!='$'&&!this.Is(";")){
            if(this.Is("{")){this.SkipGroup("{","}");if(!this.Is(";")){return;}continue;}
            this.At++;
        }
        this.Take(";");
    }
    private bool IsType(Token Item,out HlslType Type){
        Type=default;
        if(Item.Kind!='a'){return false;}
        if(HlslType.TryParse(Item.Text,out Type)){return true;}
        if(!this.File.Structs.ContainsKey(Item.Text)){return false;}
        Type=new(Item.Text);
        return true;
    }
    private bool SkipQualifiers(){
        var Static=false;
        while(this.Now.Text is "static" or "const" or "precise" or "uniform" or "groupshared" or "inline" or "row_major" or "column_major" or "globallycoherent" or "nointerpolation"){
            Static|=this.Now.Text is "static" or "const" or "groupshared";
            this.At++;
        }
        return Static;
    }
    private void Top(){
        if(this.Take(";")){return;}
        if(this.Is("[")){this.SkipGroup("[","]");return;}
        if(this.Take("struct")){this.Struct();return;}
        if(this.Take("cbuffer")){
            this.At++;
            if(this.Take(":")){this.At++;if(this.Is("(")){this.SkipGroup("(",")");}}
            this.Need("{");
            foreach(var Item in this.Fields()){this.File.Constants[Item.Id]=Item.Type;}
            this.Take(";");
            return;
        }
        var Static=this.SkipQualifiers();
        if(!this.IsType(this.Now,out var Type)||this.Next().Kind!='a'){this.SkipToEnd();return;}
        this.At++;
        var Id=this.Identifier();
        if(this.Is("(")){this.Function(Type,Id);return;}
        // 変数。配列や、置き場の指定の付いた物は、外の口の持ち物なので読まない。
        if(this.Is("[")||this.Is(":")){this.SkipToEnd();return;}
        do{
            Expression? Value=null;
            if(this.Take("=")){Value=this.Assignment();}
            if(Static){this.File.Globals[Id]=(Type,Value);}else{this.File.Constants[Id]=Type;}
        }while(this.Take(",")&&(Id=this.Identifier()) is not null);
        this.SkipToEnd();
    }
    private void Struct(){
        var Id=this.Identifier();
        var Start=this.At;
        try{
            this.Need("{");
            this.File.Structs[Id]=this.Fields();
        }catch(FormatException Error){
            // 外の口だけが使う構造体。使う関数も、型が分からないので読めない扱いになる。
            this.File.Broken[Id]=Error.Message;
            this.At=Start;
        }
        this.SkipToEnd();
    }
    private List<Field> Fields(){
        var Result=new List<Field>();
        while(!this.Take("}")){
            this.SkipQualifiers();
            if(!this.IsType(this.Now,out var Type)){throw new FormatException(T($"{this.Now.Line} 行目の型「{this.Now.Text}」が分かりません。",$"Line {this.Now.Line}: unknown type \"{this.Now.Text}\".",$"Línea {this.Now.Line}: tipo desconocido «{this.Now.Text}».",$"第 {this.Now.Line} 行的类型“{this.Now.Text}”无法识别。",$"{this.Now.Line}행의 형식 '{this.Now.Text}'을(를) 알 수 없습니다."));}
            this.At++;
            do{
                var Id=this.Identifier();
                if(this.Is("(")){throw new FormatException(T("関数を持つ構造体は読めません。","Structs with functions cannot be read.","No se pueden leer estructuras con funciones.","无法读取带函数的结构体。","함수가 있는 구조체는 읽을 수 없습니다."));}
                var Count=0;
                while(this.Take("[")){Count=Math.Max(Count,1)*(int)Solve(this.Whole());this.Need("]");}
                if(this.Take(":")){this.At++;}
                Result.Add(new(Type,Id,Count));
            }while(this.Take(","));
            this.Need(";");
        }
        return Result;
    }
    private void Function(HlslType Returns,string Id){
        var Start=this.At;
        var Parameters=new List<Parameter>();
        var Reason="";
        try{
            this.Need("(");
            while(!this.Take(")")){
                var Direction="in";
                while(true){
                    this.SkipQualifiers();
                    if(this.Now.Text is not("in" or "out" or "inout")){break;}
                    Direction=this.Identifier();
                }
                if(!this.IsType(this.Now,out var Type)){throw new FormatException(T($"引数の型「{this.Now.Text}」が分かりません。",$"Unknown parameter type \"{this.Now.Text}\".",$"Tipo de parámetro desconocido «{this.Now.Text}».",$"无法识别参数类型“{this.Now.Text}”。",$"매개변수 형식 '{this.Now.Text}'을(를) 알 수 없습니다."));}
                this.At++;
                var Word=this.Identifier();
                if(this.Is("[")){throw new FormatException(T("配列の引数は読めません。","Array parameters cannot be read.","No se pueden leer parámetros de tipo matriz.","无法读取数组参数。","배열 매개변수는 읽을 수 없습니다."));}
                if(this.Take(":")){this.At++;}
                if(this.Take("=")){this.Assignment();}
                Parameters.Add(new(Direction,Type,Word));
                this.Take(",");
            }
        }catch(FormatException Error){
            Reason=Error.Message;
            this.At=Start;
            this.SkipGroup("(",")");
        }
        if(this.Take(":")){this.At++;}
        var Shape=new Function(Id,Returns,Parameters,new([]));
        if(this.Take(";")){this.File.Prototypes[Id]=Shape;return;}
        var Body=this.At;
        try{
            if(Reason.Length>0){throw new FormatException(Reason);}
            var Made=Shape with{Body=this.Block()};
            if(!this.File.Functions.TryGetValue(Id,out var Same)){this.File.Functions[Id]=Same=[];}
            Same.Add(Made);
        }catch(FormatException Error){
            this.File.Broken[Id]=Error.Message;
            this.File.Prototypes.TryAdd(Id,Shape);
            this.At=Body;
            if(!this.Is("{")){this.SkipToEnd();}else{this.SkipGroup("{","}");}
        }
    }
    // ---- 文
    private Block Block(){
        this.Need("{");
        var Lines=new List<Statement>();
        while(!this.Take("}")){
            if(this.Now.Kind=='$'){throw new FormatException(T("かっこが閉じていません。","A bracket is not closed.","Hay un paréntesis sin cerrar.","括号未闭合。","괄호가 닫히지 않았습니다."));}
            this.Line(Lines);
        }
        return new(Lines);
    }
    private Block Body(){
        if(this.Is("{")){return this.Block();}
        var Lines=new List<Statement>();
        this.Line(Lines);
        return new(Lines);
    }
    private void Line(List<Statement> To){
        while(this.Is("[")){this.SkipGroup("[","]");}
        while(this.Now.Text is "BRANCH" or "FLATTEN" or "LOOP" or "UNROLL" or "ISOLATE"){this.At++;}
        if(this.Take(";")){return;}
        if(this.Is("{")){To.Add(this.Block());return;}
        switch(this.Now.Text){
            case "if":
                this.At++;
                this.Need("(");
                var Condition=this.Whole();
                this.Need(")");
                var Yes=this.Body();
                Block? No=null;
                if(this.Take("else")){No=this.Body();}
                To.Add(new If(Condition,Yes,No));
                return;
            case "for":
                this.At++;
                this.Need("(");
                var First=new List<Statement>();
                if(!this.Take(";")){this.Line(First);}
                Expression? While=null,Next=null;
                if(!this.Is(";")){While=this.Whole();}
                this.Need(";");
                if(!this.Is(")")){Next=this.Whole();}
                this.Need(")");
                Statement? Start=null;
                if(First.Count==1){Start=First[0];}else if(First.Count>1){Start=new Block(First);}
                To.Add(new Loop(Start,While,Next,this.Body()));
                return;
            case "while":
                this.At++;
                this.Need("(");
                var Test=this.Whole();
                this.Need(")");
                To.Add(new Loop(null,Test,null,this.Body()));
                return;
            case "do":
                this.At++;
                var Inside=this.Body();
                this.Need("while");
                this.Need("(");
                var Last=this.Whole();
                this.Need(")");
                this.Need(";");
                To.Add(new Loop(null,Last,null,Inside,true));
                return;
            case "return":
                this.At++;
                Expression? Value=null;
                if(!this.Is(";")){Value=this.Whole();}
                this.Need(";");
                To.Add(new Return(Value));
                return;
            case "break":case "continue":
                To.Add(new Leave(this.Now.Text));
                this.At++;
                this.Need(";");
                return;
            case "discard":case "switch":throw new FormatException(T($"「{this.Now.Text}」の文は読めません。",$"\"{this.Now.Text}\" statements cannot be read.",$"No se pueden leer instrucciones «{this.Now.Text}».",$"无法读取“{this.Now.Text}”语句。",$"'{this.Now.Text}' 문은 읽을 수 없습니다."));
        }
        var Fixed=this.SkipQualifiers();
        if(this.IsType(this.Now,out var Type)&&this.Next().Kind=='a'){
            this.At++;
            do{
                var Id=this.Identifier();
                var Sizes=new List<Expression>();
                while(this.Take("[")){
                    if(this.Is("]")){throw new FormatException(T("大きさの無い配列は読めません。","Arrays without a size cannot be read.","No se pueden leer matrices sin tamaño.","无法读取没有大小的数组。","크기가 없는 배열은 읽을 수 없습니다."));}
                    Sizes.Add(this.Whole());
                    this.Need("]");
                }
                Expression? Value=null;
                if(this.Take("=")){
                    if(this.Is("{")){Value=this.List();}else{Value=this.Assignment();}
                }
                // 「float3 x={ 1,2,3 };」は「float3(1,2,3)」と同じ。
                if(Value is Items Whole&&Sizes.Count==0&&Type.IsStruct){Value=new Call("new "+Type.Name,Whole.Values);}
                if(Value is Items List&&Sizes.Count==0&&!Type.IsStruct){
                    var Maker=Type.Name;
                    if(Type.Columns>1){Maker+=Type.Columns.ToString(CultureInfo.InvariantCulture);}
                    Value=new Call(Maker,List.Values);
                }
                To.Add(new Declare(Type,Id,Sizes,Value));
            }while(this.Take(","));
            this.Need(";");
            return;
        }
        if(Fixed){throw new FormatException(T($"型「{this.Now.Text}」が分かりません。",$"Unknown type \"{this.Now.Text}\".",$"Tipo desconocido «{this.Now.Text}».",$"无法识别类型“{this.Now.Text}”。",$"형식 '{this.Now.Text}'을(를) 알 수 없습니다."));}
        To.Add(new Do(this.Whole()));
        this.Need(";");
    }
    private Items List(){
        this.Need("{");
        var Values=new List<Expression>();
        while(!this.Take("}")){
            if(this.Is("{")){Values.Add(this.List());}else{Values.Add(this.Assignment());}
            this.Take(",");
        }
        return new(Values);
    }
    // ---- 式
    private Expression Whole(){
        var Left=this.Assignment();
        while(this.Take(",")){Left=new Binary(",",Left,this.Assignment());}
        return Left;
    }
    private Expression Assignment(){
        var Left=this.Chosen();
        if(this.Now.Kind=='+'&&this.Now.Text is "=" or "+=" or "-=" or "*=" or "/=" or "%=" or "&=" or "|=" or "^=" or "<<=" or ">>="){
            var Sign=this.Tokens[this.At++].Text;
            return new Assign(Sign,Left,this.Assignment());
        }
        return Left;
    }
    private Expression Chosen(){
        var Condition=this.Two(0);
        if(!this.Take("?")){return Condition;}
        var Yes=this.Assignment();
        this.Need(":");
        return new Choice(Condition,Yes,this.Assignment());
    }
    private static readonly string[][] Levels=[["||"],["&&"],["|"],["^"],["&"],["==","!="],["<",">","<=",">="],["<<",">>"],["+","-"],["*","/","%"]];
    private Expression Two(int Level){
        if(Level==Levels.Length){return this.One();}
        var Left=this.Two(Level+1);
        while(this.Now.Kind=='+'&&Array.IndexOf(Levels[Level],this.Now.Text)>=0){
            var Sign=this.Tokens[this.At++].Text;
            Left=new Binary(Sign,Left,this.Two(Level+1));
        }
        return Left;
    }
    private Expression One(){
        if(this.Now.Kind=='+'&&this.Now.Text is "-" or "+" or "!" or "~" or "++" or "--"){
            var Sign=this.Tokens[this.At++].Text;
            var Of=this.One();
            if(Sign=="+"){return Of;}
            if(Sign=="-"&&Of is Literal Number&&!Number.Text.StartsWith('-')){return Number with{Text="-"+Number.Text};}
            return new Unary(Sign,Of);
        }
        if(this.Is("(")&&this.IsType(this.Next(),out var Type)&&this.Next(2).Text==")"){
            this.At+=3;
            return new Cast(Type,this.One());
        }
        var Result=this.Basic();
        while(true){
            if(this.Take(".")){
                var Id=this.Identifier();
                if(this.Is("(")){Result=new MethodCall(Result,Id,this.Given());}else{Result=new Member(Result,Id);}
            }else if(this.Take("[")){
                Result=new Index(Result,this.Whole());
                this.Need("]");
            }else if(this.Now.Text is "++" or "--"){Result=new Unary(this.Tokens[this.At++].Text,Result,true);}else{return Result;}
        }
    }
    private List<Expression> Given(){
        this.Need("(");
        var Result=new List<Expression>();
        while(!this.Take(")")){
            Result.Add(this.Assignment());
            if(!this.Is(")")){this.Need(",");}
        }
        return Result;
    }
    private Expression Basic(){
        var Item=this.Now;
        if(this.Take("(")){
            var Inside=this.Whole();
            this.Need(")");
            return Inside;
        }
        this.At++;
        if(Item.Kind=='0'){return Number(Item.Text);}
        if(Item.Kind!='a'){throw new FormatException(T($"{Item.Line} 行目の「{Item.Text}」が読めません。",$"Line {Item.Line}: cannot read \"{Item.Text}\".",$"Línea {Item.Line}: no se puede leer «{Item.Text}».",$"无法读取第 {Item.Line} 行的“{Item.Text}”。",$"{Item.Line}행의 '{Item.Text}'을(를) 읽을 수 없습니다."));}
        if(Item.Text is "true" or "false"){return new Literal(Item.Text,HlslType.Bool);}
        if(this.Is("(")){return new Call(Item.Text,this.Given());}
        return new Name(Item.Text);
    }
    private static Literal Number(string Text){
        if(Text.StartsWith("0x",StringComparison.OrdinalIgnoreCase)){return new(Text.TrimEnd('u','U','l','L'),HlslType.UInt);}
        var Plain=Text.TrimEnd('f','F','h','H','l','L','u','U');
        if(Plain.AsSpan().IndexOfAny('.','e','E')>=0||Text[^1] is 'f' or 'F' or 'h' or 'H'){return new(Plain,HlslType.Float);}
        if(Text[^1] is 'u' or 'U'){return new(Plain,HlslType.UInt);}
        return new(Plain,HlslType.Int);
    }
}
