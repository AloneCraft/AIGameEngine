using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <summary>
/// グラフの操作を、C# の文字の書き換えにする。書き直すのは、触ったノードの、変わる所の文字だけにする。
/// ほかの行、コメント、空白には触らない。足す文字の空白は、周りの書き方に合わせる。
/// </summary>
internal static class BehaviorGraphText{
    private const string NodeType="BehaviorNode",FormerName="FormerName";

    private static string Apply(BehaviorGraphSyntax Source,IEnumerable<TextChange> Changes){
        var Text=SourceText.From(Source.Text).WithChanges(Changes.OrderBy(static Change=>Change.Span.Start)).ToString();
        // 書き換えたために読めなくなったら、元のままにする。
        var Before=Errors(Source.Root);
        if(Errors((CompilationUnitSyntax)CSharpSyntaxTree.ParseText(Text).GetRoot())>Before){throw new ArgumentException(T("その値を書くと、C# として読めなくなります。","Writing that value would make the code unreadable as C#.","Con ese valor, el código dejaría de ser C# válido.","写入该值后将无法作为 C# 读取。","그 값을 쓰면 C#으로 읽을 수 없게 됩니다."));}
        return Text;
        static int Errors(CompilationUnitSyntax Root)=>Root.GetDiagnostics().Count(static Item=>Item.Severity==DiagnosticSeverity.Error);
    }
    private static TextChange Insert(int At,string Text)=>new(new(At,0),Text);
    private static TextChange Replace(TextSpan Span,string Text)=>new(Span,Text);

    // ---- 周りの書き方 ----

    private static string LineEnd(string Text){
        var At=Text.IndexOf('\n');
        return At>0&&Text[At-1]=='\r'?"\r\n":"\n";
    }
    private static bool IsLineEnd(SyntaxTrivia Item)=>Item.IsKind(SyntaxKind.EndOfLineTrivia);
    private static bool IsComment(SyntaxTrivia Item)=>Item.IsKind(SyntaxKind.SingleLineCommentTrivia)||Item.IsKind(SyntaxKind.MultiLineCommentTrivia);
    /// <summary>行の始まりから、その場所までが空白だけなら、その空白。ほかの文字があれば null。</summary>
    private static string? IndentAt(string Text,int At){
        var Start=At;
        while(Start>0&&Text[Start-1] is not ('\n' or '\r')){Start--;}
        var Indent=Text[Start..At];
        return string.IsNullOrWhiteSpace(Indent)?Indent:null;
    }
    /// <summary>名前を並べる時に、カンマの後に空白を入れる書き方か。</summary>
    private static string Comma(BehaviorGraphPart Graph,BehaviorNodePart Node){
        bool? Spaced(IEnumerable<SyntaxNode> Nodes){
            var Commas=Nodes.SelectMany(static Item=>Item.DescendantTokens()).Where(static Token=>Token.IsKind(SyntaxKind.CommaToken)&&!Token.TrailingTrivia.Any(IsLineEnd)).ToArray();
            return Commas.Length==0?null:Commas.Count(static Token=>Token.TrailingTrivia.Count>0)*2>Commas.Length;
        }
        return Spaced([Node.Property])??Spaced(Graph.Types)??false?", ":",";
    }
    private static string NewNode(BehaviorGraphPart Graph,string Modifiers,string Name,string Code){
        var Like=Graph.Nodes.LastOrDefault(static Node=>Node.Property.ExpressionBody is not null)?.Property;
        var Arrow="=>";
        if(Like?.ExpressionBody is {} Body){
            var Before=Like.Identifier.TrailingTrivia.Any(SyntaxKind.WhitespaceTrivia)&&!Like.Identifier.TrailingTrivia.Any(IsLineEnd)?" ":"";
            var After=Body.ArrowToken.TrailingTrivia.Any(SyntaxKind.WhitespaceTrivia)&&!Body.ArrowToken.TrailingTrivia.Any(IsLineEnd)?" ":"";
            Arrow=Before+"=>"+After;
        }
        return $"{Modifiers} {Like?.Type.ToString()??NodeType} {Escape(Name)}{Arrow}{Code};";
    }
    /// <summary>C# の言葉と同じ名前は、<c>@</c> を付けて書く。</summary>
    internal static string Escape(string Name)=>SyntaxFacts.GetKeywordKind(Name)==SyntaxKind.None?Name:"@"+Name;

    // ---- 足す ----

    /// <summary>新しいグラフを、ファイルの終わりに足す。</summary>
    internal static string AddGraph(BehaviorGraphSyntax Source,string Name){
        var End=LineEnd(Source.Text);
        var Space=Source.Root.Members.OfType<BaseNamespaceDeclarationSyntax>().LastOrDefault();
        var Indent=Space is NamespaceDeclarationSyntax?"    ":"";
        var Code=string.Join(End,$"{Indent}public partial struct {Escape(Name)}:IBehaviorGraph{{",$"{Indent}    public static {NodeType} {BehaviorGraphView.RootName}=>Selector();",$"{Indent}}}")+End;
        List<TextChange> Changes=[];
        const string Behaviour="AIGameEngine.Runtime.Behaviour";
        var Usings=Source.Root.DescendantNodes(static Node=>Node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<UsingDirectiveSyntax>().ToArray();
        var Missing="";
        if(!Usings.Any(Item=>Item.StaticKeyword==default&&Item.Alias is null&&Item.Name?.ToString()==Behaviour)){Missing+=$"using {Behaviour};{End}";}
        if(!Usings.Any(Item=>Item.StaticKeyword!=default&&Item.Name?.ToString()==Behaviour+".BehaviorNodes")){Missing+=$"using static {Behaviour}.BehaviorNodes;{End}";}
        if(Missing.Length>0){
            // ファイルの始めの説明より後、ほかの using の次に置く。
            var After=Source.Root.Usings.LastOrDefault();
            if(After is null){Changes.Add(Insert(Source.Root.GetFirstToken(includeZeroWidth:true).SpanStart,Missing));}
            else if(After.GetTrailingTrivia().Any(IsLineEnd)){Changes.Add(Insert(After.FullSpan.End,Missing));}
            else{Changes.Add(Insert(After.Span.End,End+Missing));}
        }
        if(Space is NamespaceDeclarationSyntax Block){
            Changes.Add(IndentAt(Source.Text,Block.CloseBraceToken.SpanStart) is {} Outer
                ?Insert(Block.CloseBraceToken.SpanStart-Outer.Length,Code):Insert(Block.CloseBraceToken.SpanStart,End+Code));
        }else{
            var Last=Source.Text.Length;
            Changes.Add(Insert(Last,(Last==0||Source.Text[Last-1]=='\n'?"":End)+Code));
        }
        return Apply(Source,Changes);
    }

    /// <summary>最後のノードの次の行に、宣言を 1 つ足す。</summary>
    internal static string AddNode(BehaviorGraphSyntax Source,BehaviorGraphPart Graph,string Name,string Code){
        var End=LineEnd(Source.Text);
        var Modifiers=Name==BehaviorGraphView.RootName?"public static":"static";
        if(Graph.Nodes.LastOrDefault()?.Property is {} Last){
            var Indent=IndentAt(Source.Text,Last.SpanStart)??"    ";
            var Line=Indent+NewNode(Graph,Modifiers,Name,Code);
            return Apply(Source,[Last.GetTrailingTrivia().Any(IsLineEnd)?Insert(Last.FullSpan.End,Line+End)
                // 同じ行に、ほかの文字が続いている。
                :Insert(Last.Span.End,End+Line+End)]);
        }
        var Type=Graph.Types[0];
        var Outer=IndentAt(Source.Text,Type.SpanStart)??"";
        var First=Outer+"    "+NewNode(Graph,Modifiers,Name,Code)+End;
        var Close=Type.CloseBraceToken.SpanStart;
        return Apply(Source,[IndentAt(Source.Text,Close) is {} Before?Insert(Close-Before.Length,First):Insert(Close,End+First+Outer)]);
    }

    // ---- 線 ----

    /// <summary><paramref name="Child"/> を、何番目かの子として足す。</summary>
    internal static string Connect(BehaviorGraphSyntax Source,BehaviorGraphPart Graph,BehaviorNodePart Parent,string Child,int Index)=>
        Apply(Source,Connecting(Graph,Parent,Child,Index));
    private static IEnumerable<TextChange> Connecting(BehaviorGraphPart Graph,BehaviorNodePart Parent,string Child,int Index){
        var List=Parent.Call!.ArgumentList;
        var Name=Escape(Child);
        if(Parent.Shape!.Children==BehaviorChildren.One){
            // 前の子があれば、名前だけを替える。
            if(Parent.ChildArguments is [var Old,..]){return [Replace(Old.Expression.Span,Name)];}
            return [Insert(List.OpenParenToken.Span.End,List.Arguments.Count==0?Name:Name+Comma(Graph,Parent))];
        }
        var Children=Parent.ChildArguments;
        if(Index<Children.Count){return [Insert(Children[Index].SpanStart,Name+(BreakBefore(List,Children[Index])??Comma(Graph,Parent)))];}
        if(List.Arguments.Count==0){return [Insert(List.OpenParenToken.Span.End,Name)];}
        var Last=List.Arguments[^1];
        if(BreakBefore(List,Last) is {} Break){
            // 1 行に 1 つ書いてある。行の終わりのコメントは、前の子の物なので、その後に足す。
            var Comment=Last.GetTrailingTrivia().LastOrDefault(IsComment);
            return Comment==default?[Insert(Last.Span.End,Break+Name)]:[Insert(Last.Span.End,","),Insert(Comment.Span.End,Break[1..]+Name)];
        }
        return [Insert(Last.Span.End,Comma(Graph,Parent)+Name)];
    }
    /// <summary>引数の前で行を替えていれば、カンマから次の行の空白まで。替えていなければ null。</summary>
    private static string? BreakBefore(ArgumentListSyntax List,ArgumentSyntax Argument){
        var Text=List.SyntaxTree.GetText().ToString();
        if(IndentAt(Text,Argument.SpanStart) is not {} Indent||List.SyntaxTree.GetLineSpan(List.OpenParenToken.Span).StartLinePosition.Line==List.SyntaxTree.GetLineSpan(Argument.Span).StartLinePosition.Line){return null;}
        return ","+LineEnd(Text)+Indent;
    }

    /// <summary>子を 1 つ外す。</summary>
    internal static string Disconnect(BehaviorGraphSyntax Source,BehaviorNodePart Parent,string Child)=>Apply(Source,Removing(Source.Text,Parent,Parent.Call!.ArgumentList,
        Parent.ChildArguments.First(Item=>Item.Expression is IdentifierNameSyntax Name&&Name.Identifier.ValueText==Child)));
    /// <summary>引数を 1 つ消す。後ろに名前を付けずに書いた引数があれば、意味が変わらないように名前を付ける。</summary>
    private static IEnumerable<TextChange> Removing(string Text,BehaviorNodePart? Node,ArgumentListSyntax List,ArgumentSyntax Argument){
        var Arguments=List.Arguments;
        var Index=Arguments.IndexOf(Argument);
        if(Node is not null&&Argument.NameColon is null){
            foreach(var Next in Arguments.Skip(Index+1).Where(static Item=>Item.NameColon is null)){
                if(Node.ParameterOf(Next) is {Length:>0} Parameter and not "Children"){yield return Insert(Next.SpanStart,Parameter+":");}
            }
        }
        if(Index<Arguments.Count-1){
            var Separator=Arguments.GetSeparator(Index);
            var Own=IndentAt(Text,Argument.SpanStart);
            var LineEnds=Separator.TrailingTrivia.Any(IsLineEnd);
            if(Own is not null&&LineEnds){
                yield return Replace(TextSpan.FromBounds(Argument.SpanStart-Own.Length,Separator.FullSpan.End),"");
            }else{
                yield return Replace(TextSpan.FromBounds(Argument.SpanStart,LineEnds?Separator.Span.End:Separator.FullSpan.End),"");
            }
        }else if(Index>0){
            var Separator=Arguments.GetSeparator(Index-1);
            yield return Replace(Separator.Span,"");
            var Break=Separator.TrailingTrivia.FirstOrDefault(IsLineEnd);
            yield return Replace(TextSpan.FromBounds(Break==default?Separator.Span.End:Break.SpanStart,Argument.Span.End),"");
        }else{
            yield return Replace(Argument.Span,"");
        }
    }
    /// <summary>子の順番を変える。名前だけを入れ替えるので、行とコメントはその場に残る。</summary>
    internal static string MoveChild(BehaviorGraphSyntax Source,BehaviorNodePart Parent,string Child,int Index){
        var Names=Parent.ChildArguments.Select(static Argument=>Argument.Expression.ToString()).ToList();
        var From=Parent.ChildNames.ToList().IndexOf(Child);
        var Moved=Names[From];
        Names.RemoveAt(From);
        Names.Insert(Math.Clamp(Index,0,Names.Count),Moved);
        return Apply(Source,Parent.ChildArguments.Select((Argument,At)=>Replace(Argument.Expression.Span,Names[At])).Where(Change=>Source.Text[Change.Span.Start..Change.Span.End]!=Change.NewText));
    }

    // ---- 消す ----

    /// <summary>宣言を消す。線は先に外しておく。</summary>
    internal static string Delete(BehaviorGraphSyntax Source,BehaviorNodePart Node)=>Apply(Source,[Replace(Lines(Source.Text,Node.Property),"")]);
    /// <summary>宣言の行。すぐ上の <c>///</c> の説明と、同じ行の終わりのコメントも含む。</summary>
    private static TextSpan Lines(string Text,PropertyDeclarationSyntax Property){
        var Start=Property.SpanStart;
        var Indent=IndentAt(Text,Start);
        if(Indent is not null){
            Start-=Indent.Length;
            foreach(var Item in Property.GetLeadingTrivia().Reverse()){
                if(Item.IsKind(SyntaxKind.WhitespaceTrivia)){continue;}
                if(!Item.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)&&!Item.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)){break;}
                Start=Item.FullSpan.Start;
                while(Start>0&&Text[Start-1] is ' ' or '\t'){Start--;}
            }
        }
        var Ends=Property.GetTrailingTrivia().Any(IsLineEnd);
        return TextSpan.FromBounds(Start,Ends&&Indent is not null?Property.FullSpan.End:Property.Span.End);
    }

    // ---- 名前と値 ----

    /// <summary>名前を変え、線の名前も合わせる。</summary>
    /// <param name="Keep">前の名前の保存を引き継ぐ印を付けるか。</param>
    internal static string Rename(BehaviorGraphSyntax Source,BehaviorGraphPart Graph,BehaviorNodePart Node,string Name,bool Keep){
        var (Old,New)=(Node.Name,Escape(Name));
        List<TextChange> Changes=[Replace(Node.Property.Identifier.Span,New)];
        Changes.AddRange(Graph.Nodes.SelectMany(static Item=>Item.ChildArguments).Select(static Item=>Item.Expression).OfType<IdentifierNameSyntax>()
            .Where(Item=>Item.Identifier.ValueText==Old).Select(Item=>Replace(Item.Span,New)));
        // 前の名前に戻した時は、要らなくなった印を外す。付ける印があれば、その場で書き換える。
        foreach(var (Attribute,_) in BehaviorNodePart.FormerAttributes(Node.Property).Where(Item=>Item.Name==Name)){
            if(Keep){
                Changes.Add(Replace(Attribute.ArgumentList!.Arguments[0].Expression.Span,Quote(Old)));
                Keep=false;
            }else{
                Changes.Add(Replace(WithoutAttribute(Source.Text,Attribute),""));
            }
        }
        if(Keep){
            var Indent=IndentAt(Source.Text,Node.Property.SpanStart);
            var Qualifier=Node.Property.Type is QualifiedNameSyntax Qualified?Qualified.Left+".":"";
            Changes.Add(Insert(Node.Property.SpanStart,$"[{Qualifier}{FormerName}({Quote(Old)})]"+(Indent is null?" ":LineEnd(Source.Text)+Indent)));
        }
        return Apply(Source,Changes);
    }
    private static string Quote(string Name)=>SymbolDisplay.FormatLiteral(Name,quote:true);
    private static TextSpan WithoutAttribute(string Text,AttributeSyntax Attribute){
        var List=(AttributeListSyntax)Attribute.Parent!;
        if(List.Attributes.Count>1){
            var Index=List.Attributes.IndexOf(Attribute);
            return Index>0?TextSpan.FromBounds(List.Attributes[Index-1].Span.End,Attribute.Span.End):TextSpan.FromBounds(Attribute.SpanStart,List.Attributes[1].SpanStart);
        }
        // 次の宣言の字下げは残し、印の行だけを消す。
        var Indent=IndentAt(Text,List.SpanStart);
        return List.GetTrailingTrivia().Any(IsLineEnd)&&Indent is not null?TextSpan.FromBounds(List.SpanStart-Indent.Length,List.FullSpan.End):TextSpan.FromBounds(List.SpanStart,List.FullSpan.End);
    }

    /// <summary>設定を書く。<paramref name="Value"/> が空なら、書いてある設定を消す。</summary>
    internal static string SetValue(BehaviorGraphSyntax Source,BehaviorGraphPart Graph,BehaviorNodePart Node,string Key,string Value)=>Apply(Source,Key switch{
        BehaviorNodeShape.WhenKey or BehaviorNodeShape.AbortKey=>Conditions(Source.Text,Graph,Node,Key,Value),
        BehaviorNodeShape.ActionKey=>Actions(Node,Value),
        BehaviorNodeShape.GraphKey=>[Replace(Node.TypeArgument!.Span,Value)],
        BehaviorNodeShape.StartKey=>Starts(Source.Text,Node,Value),
        _=>Setting(Source.Text,Graph,Node,Key,Value),
    });
    private static IEnumerable<TextChange> Setting(string Text,BehaviorGraphPart Graph,BehaviorNodePart Node,string Key,string Value){
        var List=Node.Call!.ArgumentList;
        if(Node.Argument(Key) is {} Argument){return Value.Length==0?Removing(Text,Node,List,Argument):[Replace(Argument.Expression.Span,Value)];}
        if(Value.Length==0){return [];}
        if(Key==BehaviorNodeShape.TargetKey){Value="ref "+Value;}
        if(Node.Shape!.Word=="Parallel"){
            // 終わる数は、子の前に 2 つそろえて書く。
            var Comma_=Comma(Graph,Node);
            var Both=string.Join(Comma_,Node.Shape.Values.Select(Item=>Item.Key==Key?Value:Node.ValueOf(Item.Key) is {Length:>0} Now?Now:Item.Default));
            var Rest=Node.HasCounts?throw new InvalidOperationException(T("成功の数と失敗の数を、2 つとも書いてください。","Write both the success count and the failure count.","Escribe tanto el número de éxitos como el de fallos.","请同时填写成功数和失败数。","성공 수와 실패 수를 모두 쓰세요.")):List.Arguments.Count>0?Comma_:"";
            return [Insert(List.OpenParenToken.Span.End,Both+Rest)];
        }
        var Order=Node.ParameterNames;
        var Next=List.Arguments.All(static Item=>Item.NameColon is null)&&List.Arguments.Count<Order.Count&&Order[List.Arguments.Count]==Key;
        return [Insert(List.Arguments.Count==0?List.OpenParenToken.Span.End:List.Arguments[^1].Span.End,(List.Arguments.Count==0?"":Comma(Graph,Node))+(Next?"":Key+":")+Value)];
    }
    private static IEnumerable<TextChange> Actions(BehaviorNodePart Node,string Type){
        if(Node.TypeArgument is {} Argument){yield return Replace(Argument.Span,Type);}
        if(Node.StartType is {} Start){yield return Replace(Start.Span,Type);}
        if(Node.TypeArgument is null&&Node.StartType is null){yield return Insert(Node.Call!.Expression.Span.End,$"<{Type}>");}
    }
    private static IEnumerable<TextChange> Starts(string Text,BehaviorNodePart Node,string Value){
        var Call=Node.Call!;
        var Action=Node.ValueOf(BehaviorNodeShape.ActionKey);
        var Now=Node.Argument(BehaviorNodeShape.StartKey);
        var Made=(SyntaxFactory.ParseExpression(Value) as ObjectCreationExpressionSyntax)?.Type.ToString();
        if(Value.Length==0){
            if(Now is null){yield break;}
            yield return Replace(Now.Span,"");
            if(Node.TypeArgument is null){yield return Insert(Call.Expression.Span.End,$"<{Action}>");}
            yield break;
        }
        // 書く値から型が分かる時は、型を 2 回書かない。
        if(Now is not null){yield return Replace(Now.Expression.Span,Value);}else{yield return Insert(Call.ArgumentList.OpenParenToken.Span.End,Value);}
        if(Now is null&&Made==Action&&Node.TypeArgument?.Parent is {} Types){yield return Replace(Types.Span,"");}
        if(Node.TypeArgument is null&&Made is null&&Action.Length>0){yield return Insert(Call.Expression.Span.End,$"<{Action}>");}
    }
    private static IEnumerable<TextChange> Conditions(string Text,BehaviorGraphPart Graph,BehaviorNodePart Node,string Key,string Value){
        var IsCondition=Key==BehaviorNodeShape.WhenKey;
        if(Node.When is not {} When){
            if(Value.Length==0){return [];}
            return IsCondition?[Insert(Node.Call!.Span.End,$".When({Value})")]:throw new InvalidOperationException(T("先に、行う条件を入れてください。","Enter the run condition first.","Introduce primero la condición de ejecución.","请先填写执行条件。","먼저 실행 조건을 입력하세요."));
        }
        // 条件が無ければ、変わった時の決まりも要らない。
        if(IsCondition&&Value.Length==0){return [Replace(TextSpan.FromBounds(Node.Call!.Span.End,When.Span.End),"")];}
        var List=When.ArgumentList;
        if(Node.WhenArgument(IsCondition?"Condition":"Abort") is {} Argument){
            return Value.Length==0?Removing(Text,null,List,Argument):[Replace(Argument.Expression.Span,Value)];
        }
        if(Value.Length==0){return [];}
        return IsCondition?[Insert(List.OpenParenToken.Span.End,List.Arguments.Count==0?Value:"Condition:"+Value+Comma(Graph,Node))]
            :[Insert(List.Arguments[^1].Span.End,Comma(Graph,Node)+(List.Arguments[0].NameColon is null?"":"Abort:")+Value)];
    }
}
