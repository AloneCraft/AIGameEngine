using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <summary>効果の値 1 つ。置いた物ごとに変えられる。</summary>
/// <param name="Default">宣言に書かれた始めの値。なければ空。</param>
/// <param name="Span"><paramref name="Default"/> の場所。</param>
public sealed record EffectValue(string Name,string Type,string Default,string Note,TextSpan Span);
/// <summary>ブロックの入力 1 つ。中身は C# の式で、ノードの図にもできる。</summary>
public sealed record EffectInput(string Name,string Text,TextSpan Span);
/// <summary>文 1 つ。上から順に動く。</summary>
/// <param name="Children"><c>if</c> と <c>for</c> の中の文。</param>
/// <param name="IsCode">ブロックの形で見せられず、C# のまま見せる文。</param>
public sealed record EffectBlock(string Title,string Note,IReadOnlyList<EffectInput>Inputs,IReadOnlyList<EffectBranch>Children,TextSpan Span,bool IsCode);
/// <summary>分かれ道の片方、または繰り返しの中身。</summary>
public sealed record EffectBranch(string Title,IReadOnlyList<EffectBlock>Blocks);
public enum EffectStageKind{Birth,Update,Grid,Draw}
/// <summary>段 1 つ。宣言した順に動く。</summary>
/// <param name="End">最後の文の後ろの場所。ここに新しい文を足す。</param>
public sealed record EffectColumn(string Name,EffectStageKind Kind,string Note,IReadOnlyList<EffectBlock>Blocks,int End){
    /// <summary>粒を受け取る引数の名前。</summary>
    public string Particle{get;internal init;}="Particle";
    /// <summary>1 刻みの情報を受け取る引数の名前。</summary>
    public string Frame{get;internal init;}="Frame";
    /// <summary>引数の名前と型。</summary>
    internal IReadOnlyList<(string Name,string Type)>Parameters{get;init;}=[];
}

/// <summary>
/// 効果の C# を、段、ブロック、入力に分けて読む。正本は C# だけで、この図は保存しない。
/// 書き換えは文字の範囲の置き換えで行うので、触っていない行は 1 文字も変わらない。
/// </summary>
public sealed class EffectDocument{
    private readonly CompilationUnitSyntax Root;
    private EffectDocument(string Source,CompilationUnitSyntax Root,TypeDeclarationSyntax Effect){
        this.Source=Source;
        this.Root=Root;
        this.Name=Effect.Identifier.Text;
        this.Values=[..Effect.Members.OfType<FieldDeclarationSyntax>().Where(static Field=>Field.Modifiers.Any(SyntaxKind.PublicKeyword)&&!Field.Modifiers.Any(SyntaxKind.StaticKeyword)&&!Field.Modifiers.Any(SyntaxKind.ConstKeyword)).SelectMany(static Field=>Field.Declaration.Variables.Select(Variable=>{
            var (Text,Span)=("",new TextSpan(Variable.Identifier.Span.End,0));
            if(Variable.Initializer is {} Initial){(Text,Span)=(Initial.Value.ToString(),Initial.Value.Span);}
            return new EffectValue(Variable.Identifier.Text,Field.Declaration.Type.ToString(),Text,SummaryOf(Field),Span);
        }))];
        this.Fields=Effect.Members.OfType<StructDeclarationSyntax>().ToDictionary(static Item=>Item.Identifier.Text,static Item=>Item.Members.OfType<FieldDeclarationSyntax>().SelectMany(static Field=>Field.Declaration.Variables).Select(static Item=>Item.Identifier.Text).ToArray(),StringComparer.Ordinal);
        var Helpers=Effect.Members.OfType<MethodDeclarationSyntax>().GroupBy(static Method=>Method.Identifier.Text).ToDictionary(static Group=>Group.Key,static Group=>Group.First(),StringComparer.Ordinal);
        this.Columns=[..Effect.Members.OfType<MethodDeclarationSyntax>().Where(static Method=>Method.Modifiers.Any(SyntaxKind.PublicKeyword)&&Method.Modifiers.Any(SyntaxKind.StaticKeyword)).Select(Method=>{
            var Parameters=Method.ParameterList.Parameters.Select(static Item=>(Item.Identifier.Text,Item.Type?.ToString()??"")).ToArray();
            var Column=new Reader(Helpers).Column(Method);
            return Column with{
                Parameters=Parameters,
                Particle=Parameters.FirstOrDefault(Item=>this.Fields.ContainsKey(Item.Item2)).Item1??Column.Particle,
                Frame=Parameters.FirstOrDefault(static Item=>Item.Item2.EndsWith("EffectFrame",StringComparison.Ordinal)).Item1??Column.Frame,
            };
        })];
    }

    /// <summary>効果の中で宣言した struct の、値の名前。</summary>
    private readonly Dictionary<string,string[]>Fields;
    public string Source{get;}
    public string Name{get;}
    public IReadOnlyList<EffectValue>Values{get;}
    public IReadOnlyList<EffectColumn>Columns{get;}

    /// <summary>ファイルにある効果を、書かれた順に返す。書きかけで読めない所があっても、読めた所までを返す。</summary>
    public static IReadOnlyList<EffectDocument>Read(string Source){
        var Root=CSharpSyntaxTree.ParseText(Source).GetCompilationUnitRoot();
        return [..Root.DescendantNodes().OfType<TypeDeclarationSyntax>().Where(static Type=>HasAttribute(Type.AttributeLists,"Effect")).Select(Type=>new EffectDocument(Source,Root,Type))];
    }
    /// <summary>この段の入力につなげられる値の名前。効果の値、粒の値、1 刻みの情報の順。</summary>
    public IEnumerable<string>NamesIn(EffectColumn Column){
        foreach(var (Name,Type) in Column.Parameters){
            if(Type==this.Name){
                foreach(var Value in this.Values){yield return Name+"."+Value.Name;}
            }else if(this.Fields.TryGetValue(Type,out var Fields)){
                foreach(var Field in Fields){yield return Name+"."+Field;}
            }else if(Type.EndsWith("EffectFrame",StringComparison.Ordinal)){
                foreach(var Field in new[]{"Step","Time","Origin","Right","Up","Forward"}){yield return Name+"."+Field;}
            }
        }
    }
    /// <summary>書き換える前に、構文の誤りがないか。誤りのあるファイルは、図では書き換えない。</summary>
    public bool HasMistakes=>this.Root.ContainsDiagnostics;

    /// <summary>入力や値の式を書き換えた、新しい C#。</summary>
    /// <exception cref="FormatException"><paramref name="Text"/> が式として読めない。</exception>
    public string Replace(TextSpan Span,string Text){
        var Expression=SyntaxFactory.ParseExpression(Text);
        if(Expression.ContainsDiagnostics||Expression.FullSpan.Length!=Text.Length||Text.Trim().Length==0){throw new FormatException(T($"「{Text}」は C# の式として読めません。",$"“{Text}” cannot be read as a C# expression.",$"«{Text}» no se puede leer como expresión de C#.",$"无法将“{Text}”作为 C# 表达式读取。",$"‘{Text}’은(는) C# 식으로 읽을 수 없습니다."));}
        return this.Source.Remove(Span.Start,Span.Length).Insert(Span.Start,Text);
    }
    /// <summary>始めの値を決める。まだ書いていない値には、足す。</summary>
    public string SetDefault(EffectValue Value,string Text){
        var Next=this.Replace(Value.Span,Text);
        if(Value.Default.Length>0){return Next;}
        return this.Source.Insert(Value.Span.Start,"="+Text);
    }
    /// <summary>同じ段の中で、隣のブロックと順番を入れ替える。</summary>
    public string Swap(EffectBlock First,EffectBlock Second){
        if(First.Span.Start>Second.Span.Start){(First,Second)=(Second,First);}
        var (A,B)=(this.Source.Substring(First.Span.Start,First.Span.Length),this.Source.Substring(Second.Span.Start,Second.Span.Length));
        var Text=this.Source.Remove(Second.Span.Start,Second.Span.Length).Insert(Second.Span.Start,A);
        return Text.Remove(First.Span.Start,First.Span.Length).Insert(First.Span.Start,B);
    }
    /// <summary>ブロックを消す。その行に何も残らなければ、行ごと消す。</summary>
    public string Remove(EffectBlock Block){
        var (Start,End)=(Block.Span.Start,Block.Span.End);
        var Line=Start;
        while(Line>0&&this.Source[Line-1] is ' ' or '\t'){Line--;}
        var Next=End;
        while(Next<this.Source.Length&&this.Source[Next] is ' ' or '\t' or '\r'){Next++;}
        if((Line==0||this.Source[Line-1]=='\n')&&Next<this.Source.Length&&this.Source[Next]=='\n'){(Start,End)=(Line,Next+1);}
        return this.Source.Remove(Start,End-Start);
    }
    /// <summary>段の最後に文を足す。</summary>
    public string Add(EffectColumn Column,string Statement){
        if(Column.End<0){throw new InvalidOperationException(T($"「{Column.Name}」は式 1 つで書かれているので、文を足せません。",$"“{Column.Name}” is written as a single expression, so statements cannot be added.",$"«{Column.Name}» está escrito como una sola expresión, así que no se pueden añadir sentencias.",$"“{Column.Name}”以单个表达式书写，无法添加语句。",$"‘{Column.Name}’은(는) 식 하나로 쓰여 있어 문을 추가할 수 없습니다."));}
        var Line=this.Source.LastIndexOf('\n',Math.Max(Column.End-1,0))+1;
        var Indent=new string([..this.Source.Skip(Line).TakeWhile(static Letter=>Letter is ' ' or '\t')]);
        var End="\n";
        if(this.Source.Contains("\r\n",StringComparison.Ordinal)){End="\r\n";}
        if(Column.Blocks.Count>0){return this.Source.Insert(Column.End,End+Indent+Statement);}
        return this.Source.Insert(Column.End,End+Indent+"    "+Statement+End+Indent);
    }

    internal static bool HasAttribute(SyntaxList<AttributeListSyntax>Lists,string Name)=>AttributeOf(Lists,Name) is not null;
    internal static AttributeSyntax?AttributeOf(SyntaxList<AttributeListSyntax>Lists,string Name)=>Lists.SelectMany(static List=>List.Attributes).FirstOrDefault(Item=>{
        var Written=Item.Name.ToString();
        Written=Written[(Written.LastIndexOf('.')+1)..];
        return Written==Name||Written==Name+"Attribute";
    });
    /// <summary>説明の文（<c>summary</c>）。</summary>
    internal static string SummaryOf(SyntaxNode Node){
        var Lines=Node.GetLeadingTrivia().ToFullString().Split('\n').Select(static Line=>Line.Trim()).Where(static Line=>Line.StartsWith("///",StringComparison.Ordinal)).Select(static Line=>Line[3..].Trim());
        var Text=string.Join(" ",Lines);
        var Start=Text.IndexOf("<summary>",StringComparison.Ordinal);
        var End=Text.IndexOf("</summary>",StringComparison.Ordinal);
        if(Start<0||End<Start){return "";}
        return System.Text.RegularExpressions.Regex.Replace(Text[(Start+9)..End],"<see cref=\"([^\"]*)\"\\s*/>|</?[a-z]+[^>]*>","$1").Trim();
    }

    /// <summary>段 1 つを読む。</summary>
    private sealed class Reader(IReadOnlyDictionary<string,MethodDeclarationSyntax>Helpers){
        internal EffectColumn Column(MethodDeclarationSyntax Method){
            var Birth=AttributeOf(Method.AttributeLists,"EffectBirth");
            var (Kind,Note)=(EffectStageKind.Update,"");
            if(Birth!=null||Method.Parameters().Any(static Item=>Item.Modifiers.Any(SyntaxKind.RefKeyword)&&Item.Type?.ToString().EndsWith("EffectRandom",StringComparison.Ordinal)==true)&&Method.Parameters().Any(static Item=>Item.Type?.ToString().EndsWith("Event",StringComparison.Ordinal)==true)){Kind=EffectStageKind.Birth;}
            if(Birth?.ArgumentList is {} Given){Note=string.Join(" ",Given.Arguments.Select(static Item=>Item.NameEquals?.Name+" = "+NameOf(Item.Expression)));}
            if(Method.ReturnType.ToString()!="void"){
                Kind=EffectStageKind.Draw;
                Note=T("光を足す","Add light","Sumar luz","叠加光","빛 더하기");
                if(AttributeOf(Method.AttributeLists,"EffectDraw")?.ArgumentList?.ToString().Contains("Smoke",StringComparison.Ordinal)==true){Note=T("奥から重ねる","Blend from back","Mezclar desde atrás","从后向前叠加","뒤에서부터 겹치기");}
            }else if(Method.Parameters().Any(static Item=>Item.Modifiers.Any(SyntaxKind.RefKeyword)&&Item.Type?.ToString().Contains("EffectGrid",StringComparison.Ordinal)==true)){
                Kind=EffectStageKind.Grid;
            }
            if(Method.Body is {} Body){
                var End=Body.OpenBraceToken.Span.End;
                if(Body.Statements.Count>0){End=Body.Statements[^1].Span.End;}
                return new(Method.Identifier.Text,Kind,Note,this.Blocks(Body.Statements),End);
            }
            if(Method.ExpressionBody is {} Arrow){return new(Method.Identifier.Text,Kind,Note,[this.Of(Arrow.Expression,Arrow.Expression.Span,Kind==EffectStageKind.Draw)],-1);}
            return new(Method.Identifier.Text,Kind,Note,[],-1);
        }
        private static string NameOf(ExpressionSyntax Value){
            if(Value is InvocationExpressionSyntax{Expression:IdentifierNameSyntax{Identifier.Text:"nameof"}} Named){return Named.ArgumentList.Arguments[0].ToString();}
            return Value.ToString().Trim('"');
        }
        private IReadOnlyList<EffectBlock>Blocks(IEnumerable<StatementSyntax>Statements)=>[..Statements.Where(static Item=>Item is not EmptyStatementSyntax).Select(this.Block)];
        private IReadOnlyList<EffectBlock>Inside(StatementSyntax Statement){
            if(Statement is BlockSyntax Body){return this.Blocks(Body.Statements);}
            return this.Blocks([Statement]);
        }
        private static EffectInput Input(string Name,SyntaxNode Value)=>new(Name,Value.ToString(),Value.Span);
        private static EffectBlock Raw(SyntaxNode Node,TextSpan Span)=>new("C#",Node.ToString(),[],[],Span,true);

        private EffectBlock Block(StatementSyntax Statement){
            switch(Statement){
                case ExpressionStatementSyntax Plain:return this.Of(Plain.Expression,Statement.Span,false);
                case LocalDeclarationStatementSyntax{Declaration.Variables:[{Initializer:{} Initial}Variable]}:
                    return new(Variable.Identifier.Text+T(" とおく"," as"," como"," 设为"," (으)로 둠"),"",[Input(T("値","Value","Valor","值","값"),Initial.Value)],[],Statement.Span,false);
                case ReturnStatementSyntax{Expression:{} Result}:return this.Of(Result,Statement.Span,true);
                case IfStatementSyntax If:{
                    var Branches=new List<EffectBranch>{new(T("合うとき","When true","Si se cumple","满足时","맞을 때"),this.Inside(If.Statement))};
                    if(If.Else is {} Else){Branches.Add(new(T("合わないとき","Otherwise","Si no","不满足时","맞지 않을 때"),this.Inside(Else.Statement)));}
                    return new(T("もし","If","Si","如果","만약"),"",[Input(T("条件","Condition","Condición","条件","조건"),If.Condition)],Branches,Statement.Span,false);
                }
                case ForStatementSyntax{Declaration.Variables:[{Initializer:{} Start}Counter],Condition:{} Condition}For:
                    return new(T("くり返す","Repeat","Repetir","重复","반복"),Counter.Identifier.Text,[Input(T("始め","Start","Inicio","起始","시작"),Start.Value),Input(T("続ける条件","Continue while","Continuar mientras","继续条件","계속 조건"),Condition)],[new(T("くり返す中身","Loop body","Cuerpo del bucle","循环内容","반복할 내용"),this.Inside(For.Statement))],Statement.Span,false);
                default:return Raw(Statement,Statement.Span);
            }
        }
        private EffectBlock Of(ExpressionSyntax Expression,TextSpan Span,bool IsResult){
            switch(Expression){
                case AssignmentExpressionSyntax Assign:{
                    var Verb=Assign.OperatorToken.Text switch{"="=>T(" を決める"," set"," fijar"," 设定"," 정하기"),"+="=>T(" に足す"," add to"," sumar a"," 加上"," 더하기"),"-="=>T(" から引く"," subtract from"," restar de"," 减去"," 빼기"),"*="=>T(" に掛ける"," multiply by"," multiplicar por"," 乘以"," 곱하기"),"/="=>T(" を割る"," divide by"," dividir entre"," 除以"," 나누기"),_=>" "+Assign.OperatorToken.Text};
                    return new(Short(Assign.Left)+Verb,"",[Input(T("値","Value","Valor","值","값"),Assign.Right)],[],Span,false);
                }
                case InvocationExpressionSyntax Call when!IsResult:return this.Call(Call,Span);
                case BaseObjectCreationExpressionSyntax Creation when IsResult:{
                    // 板 1 枚を返す式。値の名前は EffectSprite の宣言と同じ。
                    string[]Names=["Position","Size","Color","Opacity"];
                    var Inputs=(Creation.ArgumentList?.Arguments??[]).Select((Item,Index)=>Input(Item.NameColon?.Name.Identifier.Text??Names.ElementAtOrDefault(Index)??T("値","Value","Valor","值","값"),Item.Expression)).ToList();
                    foreach(var Item in Creation.Initializer?.Expressions.OfType<AssignmentExpressionSyntax>()??[]){Inputs.Add(Input(Item.Left.ToString(),Item.Right));}
                    return new(T("板を描く","Draw quad","Dibujar placa","绘制面片","판 그리기"),"",Inputs,[],Span,false);
                }
                default:
                    if(IsResult){return new(T("返す","Return","Devolver","返回","돌려주기"),"",[Input(T("値","Value","Valor","值","값"),Expression)],[],Span,false);}
                    return Raw(Expression,Span);
            }
        }
        private EffectBlock Call(InvocationExpressionSyntax Call,TextSpan Span){
            var Target=Call.Expression.ToString();
            var Name=Target[(Target.LastIndexOf('.')+1)..];
            var (Names,Note)=(Array.Empty<string>(),"");
            if(EffectParts.Find(Target,Call.ArgumentList.Arguments.Count) is {} Part){
                (Names,Note)=(Part.Inputs,Part.Note);
            }else if(!Target.Contains('.')&&Helpers.TryGetValue(Name,out var Helper)){
                (Names,Note)=([..Helper.Parameters().Select(static Item=>Item.Identifier.Text)],SummaryOf(Helper));
            }
            var Inputs=new List<EffectInput>();
            foreach(var (Item,Index) in Call.ArgumentList.Arguments.Select(static (Item,Index)=>(Item,Index))){
                // 書き換える相手は式ではないので、入力にしない。
                if(Item.RefKindKeyword.IsKind(SyntaxKind.RefKeyword)||Item.RefKindKeyword.IsKind(SyntaxKind.OutKeyword)){continue;}
                Inputs.Add(Input(Item.NameColon?.Name.Identifier.Text??Names.ElementAtOrDefault(Index)??T("入力 ","Input ","Entrada ","输入 ","입력 ")+(Index+1),Item.Expression));
            }
            return new(Name,Note,Inputs,[],Span,false);
        }
        /// <summary><c>Spark.Position.Y</c> の、粒の名前を除いた部分。</summary>
        private static string Short(ExpressionSyntax Target){
            var Text=Target.ToString();
            var Dot=Text.IndexOf('.');
            if(Dot<0){return Text;}
            return Text[(Dot+1)..];
        }
    }
}

/// <summary>エンジンが最初から持つ、粒を動かす部品。</summary>
/// <param name="Name"><c>Motion.Drag</c> のような、呼ぶ名前。</param>
/// <param name="Code">段に足すときの文。</param>
public sealed record EffectPart(string Name,string Note,string[]Inputs,string Code){
    internal int Count=>this.Inputs.Length;
}
public static class EffectParts{
    /// <summary>エンジンのソースから読むので、部品を足せば、ここにも出る。</summary>
    public static IReadOnlyList<EffectPart>All{get;}=Read();
    internal static EffectPart?Find(string Name,int Count)=>All.FirstOrDefault(Item=>Item.Name==Name&&Item.Count==Count);

    private static EffectPart[]Read(){
        using var Reader=new StreamReader(typeof(EffectParts).Assembly.GetManifestResourceStream("Motion.cs")!);
        var Type=CSharpSyntaxTree.ParseText(Reader.ReadToEnd()).GetCompilationUnitRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().First();
        return [..Type.Members.OfType<MethodDeclarationSyntax>().Where(static Method=>Method.Modifiers.Any(SyntaxKind.PublicKeyword)&&Method.ReturnType.ToString()=="void").Select(Method=>{
            var Parameters=Method.Parameters();
            return new EffectPart(Type.Identifier.Text+"."+Method.Identifier.Text,EffectDocument.SummaryOf(Method),[..Parameters.Select(static Item=>Item.Identifier.Text)],$"{Type.Identifier.Text}.{Method.Identifier.Text}({string.Join(",",Parameters.Select(Sample))});");
        })];
    }
    /// <summary>足した直後の値。粒と刻みは、よくある名前を入れておく。</summary>
    private static string Sample(ParameterSyntax Parameter){
        var Name=Parameter.Identifier.Text;
        if(Parameter.Modifiers.Any(SyntaxKind.RefKeyword)){return "ref {particle}."+Name;}
        return Name switch{"Step"=>"{frame}.Step","Position" or "Velocity"=>"{particle}."+Name,_=>Parameter.Type!.ToString() switch{"Vector3"=>"Vector3.Zero",_=>"1f"}};
    }
    /// <summary>この段の引数の名前で、足す文を作る。</summary>
    public static string CodeFor(EffectPart Part,string Particle,string Frame)=>Part.Code.Replace("{particle}",Particle,StringComparison.Ordinal).Replace("{frame}",Frame,StringComparison.Ordinal);
}
file static class Syntax{
    internal static SeparatedSyntaxList<ParameterSyntax>Parameters(this MethodDeclarationSyntax Method)=>Method.ParameterList.Parameters;
}
