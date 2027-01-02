using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <summary>標準ルールに合わない行。Rule は space、trailing-space、blank-line、final-newline、tab、this、syntax。</summary>
public sealed record LintViolation(string Path,int Line,string Rule,bool Fixable,string Message);
/// <summary><see cref="Counts"/> は全部の数。<see cref="Violations"/> は先頭だけで、残りの数が <see cref="Omitted"/> に入る。</summary>
public sealed record LintResult(bool Clean,SortedDictionary<string,int> Counts,LintViolation[] Violations,int Omitted,string[] Skipped);
public sealed record LintChange([property:JsonPropertyName("path")]string Path,[property:JsonPropertyName("revision")]string Revision,[property:JsonPropertyName("text")]string Text);
/// <summary>自動で直せるものを直した変更案。review と apply にそのまま渡せる。</summary>
public sealed record LintPlan([property:JsonPropertyName("game")]string Game,[property:JsonPropertyName("changes")]LintChange[] Changes);

internal static class 標準ルール{
    private const int 示す数=200;
    /// <summary>dotnet run --file で動かす道具（#:project など）も読む。</summary>
    internal static readonly CSharpParseOptions 読み方=new CSharpParseOptions(LanguageVersion.Preview).WithFeatures([new("FileBasedProgram","true")]);
    /// <summary>自分のメンバーか、ほかの型の名前かを見分けるためだけの参照。ゲームのビルドには使わない。</summary>
    private static readonly Lazy<MetadataReference[]> 標準の型=new(()=>[..(AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string??"")
        .Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries).Where(File.Exists).Select(PathName=>MetadataReference.CreateFromFile(PathName))]);
    private sealed record 直し(string Rule,int Line,TextChange Change);

    internal static (LintResult Result,LintPlan Plan) 実行(GameWorkspace Workspace,string Game){
        var Sources=Workspace.Inspect(Game).Files.Where(PathName=>PathName.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal)
            .Select(PathName=>Workspace.Read(Game,PathName)).Select(Doc=>(Doc,Tree:CSharpSyntaxTree.ParseText(Doc.Text,読み方,Doc.Path))).ToArray();
        const string Usings="global using System;global using System.Collections.Generic;global using System.IO;global using System.Linq;global using System.Threading;global using System.Threading.Tasks;";
        var Compilation=CSharpCompilation.Create(Game,Sources.Select(Item=>Item.Tree).Prepend(CSharpSyntaxTree.ParseText(Usings,読み方)),標準の型.Value,new(OutputKind.DynamicallyLinkedLibrary,allowUnsafe:true));
        var Found=new List<LintViolation>();
        var Changes=new List<LintChange>();
        var Skipped=new List<string>();
        foreach(var (Doc,Tree) in Sources){
            if(手を入れない(Doc)){Skipped.Add(Doc.Path);continue;}
            var Lines=Tree.GetText().Lines;
            if(Tree.GetDiagnostics().FirstOrDefault(Item=>Item.Severity==DiagnosticSeverity.Error) is {} Error){
                Found.Add(new(Doc.Path,Lines.GetLineFromPosition(Error.Location.SourceSpan.Start).LineNumber+1,"syntax",false,T("構文の誤りがあるので、このファイルのほかの規則は調べていません。 ","There is a syntax error, so other rules were not checked for this file. ","Hay un error de sintaxis, así que no se revisaron otras reglas en este archivo. ","存在语法错误，因此未检查此文件的其他规则。","구문 오류가 있어 이 파일의 다른 규칙은 확인하지 않았습니다. ")+Error.GetMessage()));
                continue;
            }
            var Names=this付け(Tree,Compilation.GetSemanticModel(Tree));
            foreach(var Item in Names.Concat(整形(Tree)).DistinctBy(Item=>(Item.Line,Item.Rule))){
                Found.Add(new(Doc.Path,Item.Line,Item.Rule,true,説明(Item.Rule)));
            }
            var Named=CSharpSyntaxTree.ParseText(Tree.GetText().WithChanges(Names.Select(Item=>Item.Change)),読み方);
            var Fixed=Named.GetText().WithChanges(整形(Named).Select(Item=>Item.Change));
            // 空白を詰めて読み方が変わるなら、直さずに止める。
            if(!SyntaxFactory.AreEquivalent(Named,CSharpSyntaxTree.ParseText(Fixed,読み方),topLevel:false)){
                throw new InvalidDataException(T("空白を直すと C# の意味が変わります。標準ルールの処理を直してください。 ","Fixing the spacing would change the meaning of the C#. Fix the standard rule handling. ","Corregir los espacios cambiaría el significado del C#. Corrija el tratamiento de la regla estándar. ","修正空格会改变 C# 的含义。请修正标准规则的处理。","공백을 고치면 C#의 의미가 바뀝니다. 표준 규칙 처리를 고치세요. ")+Doc.Path);
            }
            var Text=Fixed.ToString();
            if(Text!=Doc.Text){Changes.Add(new(Doc.Path,Doc.Revision,Text));}
        }
        var Counts=new SortedDictionary<string,int>(Found.CountBy(Item=>Item.Rule).ToDictionary(),StringComparer.Ordinal);
        var Shown=Found.OrderBy(Item=>Item.Path,StringComparer.Ordinal).ThenBy(Item=>Item.Line).ThenBy(Item=>Item.Rule,StringComparer.Ordinal).Take(示す数).ToArray();
        return (new(Found.Count==0,Counts,Shown,Found.Count-Shown.Length,Skipped.ToArray()),new(Game,Changes.ToArray()));
    }

    /// <summary>生成したコードと、Plugins に取り込んだコード。</summary>
    private static bool 手を入れない(Document Doc)=>Doc.Path.StartsWith("Plugins/",StringComparison.OrdinalIgnoreCase)
        ||Doc.Path.EndsWith(".g.cs",StringComparison.OrdinalIgnoreCase)||Doc.Path.EndsWith(".generated.cs",StringComparison.OrdinalIgnoreCase)
        ||Doc.Text.TrimStart().Split('\n',2)[0] is var First&&First.StartsWith("//",StringComparison.Ordinal)&&First.Contains("<auto-generated",StringComparison.Ordinal);

    private static string 説明(string Rule)=>Rule switch{
        "space"=>T("余分な空白があります。","Extra space.","Hay espacios de más.","有多余的空格。","불필요한 공백이 있습니다."),
        "trailing-space"=>T("行の終わりに空白があります。","Trailing space at the end of a line.","Hay espacios al final de la línea.","行尾有空格。","줄 끝에 공백이 있습니다."),
        "blank-line"=>T("余分な空行があります。","Extra blank line.","Hay líneas en blanco de más.","有多余的空行。","불필요한 빈 줄이 있습니다."),
        "final-newline"=>T("ファイルの末尾に改行がありません。","No newline at the end of the file.","Falta el salto de línea final.","文件末尾没有换行。","파일 끝에 줄바꿈이 없습니다."),
        "tab"=>T("字下げにタブがあります。","Tab used for indentation.","Hay tabuladores en la sangría.","缩进中有制表符。","들여쓰기에 탭이 있습니다."),
        _=>T("インスタンスのメンバーに this. がありません。","Instance member is missing this.","Falta this. en un miembro de instancia.","实例成员缺少 this.。","인스턴스 멤버에 this.가 없습니다."),
    };

    private static List<直し> 整形(SyntaxTree Tree){
        var Text=Tree.GetText();
        var Root=Tree.GetRoot();
        var Kept=中身(Root);
        var Edits=new List<直し>();
        語の間(Text,Root,Edits);
        行(Text,Root,Kept,Edits);
        return Edits;
    }

    /// <summary>空白と空行がデータか文になっている範囲。</summary>
    private static List<TextSpan> 中身(SyntaxNode Root)=>[
        ..Root.DescendantTokens().Where(文字列).Select(Token=>Token.Span),
        ..Root.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>().Select(Node=>Node.Span),
        ..Root.DescendantTrivia().Where(Trivia=>Trivia.Kind() is SyntaxKind.DisabledTextTrivia or SyntaxKind.MultiLineCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia).Select(Trivia=>Trivia.FullSpan)];

    private static bool 文字列(SyntaxToken Token)=>Token.Kind() is SyntaxKind.StringLiteralToken or SyntaxKind.Utf8StringLiteralToken or SyntaxKind.SingleLineRawStringLiteralToken
        or SyntaxKind.MultiLineRawStringLiteralToken or SyntaxKind.Utf8SingleLineRawStringLiteralToken or SyntaxKind.Utf8MultiLineRawStringLiteralToken or SyntaxKind.CharacterLiteralToken;

    private static void 語の間(SourceText Text,SyntaxNode Root,List<直し> Edits){
        var A=default(SyntaxToken);
        foreach(var B in Root.DescendantTokens()){
            var Gap=TextSpan.FromBounds(A.Span.End,Math.Max(A.Span.End,B.SpanStart));
            if(A!=default&&Gap.Length>0&&A.TrailingTrivia.Concat(B.LeadingTrivia).All(Item=>Item.IsKind(SyntaxKind.WhitespaceTrivia))&&!埋め込み(A,B)){
                var Between=" ";
                if(要らない(A,B)){Between="";}
                if(B.IsKind(SyntaxKind.EndOfFileToken)){Between=Text.ToString(Gap);}
                if(Text.ToString(Gap)!=Between){Edits.Add(new("space",Text.Lines.GetLineFromPosition(Gap.Start).LineNumber+1,new(Gap,Between)));}
            }
            A=B;
        }
    }

    private static bool 埋め込み(SyntaxToken A,SyntaxToken B)=>A.Parent!.AncestorsAndSelf().OfType<InterpolatedStringExpressionSyntax>().Any(Node=>Node.Span.Contains(B.Span));

    private static bool 語(SyntaxToken Token)=>char.IsLetterOrDigit(Token.Text[0])||Token.Text[0] is '_' or '@' or '"' or '\'' or '$';

    /// <summary>空白を取っても同じ語に分かれ、書き方の決まりでも空けない所。</summary>
    private static bool 要らない(SyntaxToken A,SyntaxToken B){
        if(A.Text.Length==0||B.Text.Length==0){return false;}
        var (First,Second)=(語(A),語(B));
        if(First&&Second){return false;}
        // 文字列は、記号と並べても別の語のままになる。
        var Quoted=A.Text[^1] is '"' or '\''||B.Text[0] is '"' or '\'' or '$' or '@';
        if(!Quoted){
            var Joined=SyntaxFactory.ParseTokens(A.Text+B.Text,options:読み方).Take(2).Select(Token=>Token.Text);
            if(!Joined.SequenceEqual([A.Text,B.Text])){return false;}
        }
        if(First){return 語の後(A,B);}
        if(Second){return 記号の後(A,B);}
        return true;
    }

    private static bool 語の後(SyntaxToken A,SyntaxToken B){
        if(A.IsKind(SyntaxKind.IdentifierToken)){
            // var (a,b) の形は、呼び出しと見分けられるように空ける。
            return !(A.Text=="var"&&B.IsKind(SyntaxKind.OpenParenToken)&&B.Parent is ParenthesizedVariableDesignationSyntax);
        }
        if(!SyntaxFacts.IsKeywordKind(A.Kind())||SyntaxFacts.IsPredefinedType(A.Kind())){return true;}
        if(A.Kind() is SyntaxKind.IfKeyword or SyntaxKind.ElseKeyword or SyntaxKind.ForKeyword or SyntaxKind.ForEachKeyword or SyntaxKind.WhileKeyword or SyntaxKind.DoKeyword
            or SyntaxKind.SwitchKeyword or SyntaxKind.TryKeyword or SyntaxKind.CatchKeyword or SyntaxKind.FinallyKeyword or SyntaxKind.LockKeyword or SyntaxKind.FixedKeyword or SyntaxKind.UsingKeyword or SyntaxKind.WhenKeyword
            or SyntaxKind.ThisKeyword or SyntaxKind.BaseKeyword or SyntaxKind.NullKeyword or SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword or SyntaxKind.DefaultKeyword or SyntaxKind.TypeOfKeyword or SyntaxKind.SizeOfKeyword
            or SyntaxKind.NewKeyword or SyntaxKind.WithKeyword or SyntaxKind.GlobalKeyword or SyntaxKind.GetKeyword or SyntaxKind.SetKeyword or SyntaxKind.InitKeyword or SyntaxKind.AddKeyword or SyntaxKind.RemoveKeyword){
            return true;
        }
        return B.Kind() is SyntaxKind.CloseParenToken or SyntaxKind.CloseBracketToken or SyntaxKind.CloseBraceToken or SyntaxKind.CommaToken or SyntaxKind.SemicolonToken
            or SyntaxKind.DotToken or SyntaxKind.ColonToken or SyntaxKind.EqualsToken or SyntaxKind.EqualsGreaterThanToken;
    }

    private static bool 記号の後(SyntaxToken A,SyntaxToken B)=>A.Kind() switch{
        SyntaxKind.CloseParenToken=>A.Parent is CastExpressionSyntax,
        SyntaxKind.CloseBracketToken=>false,
        SyntaxKind.CloseBraceToken=>B.Kind() is SyntaxKind.ElseKeyword or SyntaxKind.CatchKeyword or SyntaxKind.FinallyKeyword||B.IsKind(SyntaxKind.WhileKeyword)&&B.Parent is DoStatementSyntax,
        SyntaxKind.GreaterThanToken=>A.Parent is BinaryExpressionSyntax or RelationalPatternSyntax,
        SyntaxKind.QuestionToken=>A.Parent is not NullableTypeSyntax,
        SyntaxKind.AsteriskToken=>A.Parent is not (PointerTypeSyntax or FunctionPointerTypeSyntax),
        _=>A.Parent is not PostfixUnaryExpressionSyntax,
    };

    private static void 行(SourceText Text,SyntaxNode Root,List<TextSpan> Kept,List<直し> Edits){
        bool Inside(int Position)=>Kept.Any(Span=>Span.Start<=Position&&Position<Span.End);
        bool Brace(int Position,SyntaxKind Kind){
            var Token=Root.FindToken(Position);
            return Token.IsKind(Kind)&&Token.Span.Contains(Position);
        }
        void Add(string Rule,int Line,int Start,int End,string After)=>Edits.Add(new(Rule,Line+1,new(TextSpan.FromBounds(Start,End),After)));
        var Lines=Text.Lines;
        // 空行が続く間の、最初の行。
        var First=-1;
        // 直前の、空でない行の最後の文字。
        var Last=-1;
        void Close(int Next,int Position){
            if(First<0){return;}
            var Start=Lines[First].Start;
            var End=Lines[Next-1].EndIncludingLineBreak;
            var Tight=Last<0||Position<0||Brace(Last,SyntaxKind.OpenBraceToken)||Brace(Position,SyntaxKind.CloseBraceToken);
            if(Tight||Next-First>1){
                var Rest=Start;
                if(!Tight){Rest=Lines[First].EndIncludingLineBreak;}
                if(Rest<End){Add("blank-line",First,Rest,End,"");}
            }
            if(!Tight&&Lines[First].Span.Length>0){Add("trailing-space",First,Start,Lines[First].End,"");}
            First=-1;
        }
        for(var Index=0;Index<Lines.Count;Index++){
            var Line=Lines[Index];
            var (Start,End)=(Line.Start,Line.End);
            while(Start<Line.End&&(Text[Start] is ' ' or '\t')){Start++;}
            while(End>Start&&(Text[End-1] is ' ' or '\t')){End--;}
            if(Start==Line.End&&!Inside(Line.Start)){
                if(Line.EndIncludingLineBreak>Line.Start&&First<0){First=Index;}
                if(Index==Lines.Count-1){
                    // 改行で終わるファイルの、最後の長さのない行は数えない。
                    var Next=Index;
                    if(Line.EndIncludingLineBreak>Line.Start){Next++;}
                    Close(Next,-1);
                }
                continue;
            }
            Close(Index,Start);
            if(End<Line.End&&!Inside(End)){Add("trailing-space",Index,End,Line.End,"");}
            var Indent=Text.ToString(TextSpan.FromBounds(Line.Start,Start));
            if(Indent.Contains('\t')&&!Inside(Line.Start)){Add("tab",Index,Line.Start,Start,Indent.Replace("\t","    "));}
            Last=End-1;
            if(Index==Lines.Count-1){Add("final-newline",Index,Line.End,Line.End,改行(Text));}
        }
    }

    private static string 改行(SourceText Text){
        var Line=Text.Lines[0];
        if(Line.EndIncludingLineBreak==Line.End){return "\n";}
        return Text.ToString(TextSpan.FromBounds(Line.End,Line.EndIncludingLineBreak));
    }

    private static List<直し> this付け(SyntaxTree Tree,SemanticModel Model)=>[..Tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>()
        .Where(Name=>裸の名前(Name)&&使える(Name)&&自分のメンバー(Name,Model))
        .Select(Name=>new 直し("this",Tree.GetText().Lines.GetLineFromPosition(Name.SpanStart).LineNumber+1,new(new(Name.SpanStart,0),"this.")))];

    /// <summary>前に何も付いていない、値としての名前。</summary>
    private static bool 裸の名前(SimpleNameSyntax Name){
        var Bare=Name.Parent switch{
            MemberAccessExpressionSyntax Access=>Access.Name!=Name,
            MemberBindingExpressionSyntax or QualifiedNameSyntax or AliasQualifiedNameSyntax or NameColonSyntax or NameEqualsSyntax=>false,
            AssignmentExpressionSyntax{Parent:InitializerExpressionSyntax{RawKind:(int)SyntaxKind.ObjectInitializerExpression or (int)SyntaxKind.WithInitializerExpression}} Assignment=>Assignment.Left!=Name,
            _=>true,
        };
        return Bare&&!Name.Ancestors().Any(Node=>Node is AttributeSyntax or ExpressionColonSyntax
            ||Node is InvocationExpressionSyntax{Expression:IdentifierNameSyntax{Identifier.Text:"nameof"}});
    }

    /// <summary>this が書ける場所。初期値と static の中では書けない。</summary>
    private static bool 使える(SimpleNameSyntax Name){
        var Member=Name.FirstAncestorOrSelf<MemberDeclarationSyntax>();
        if(Member is null or BaseFieldDeclarationSyntax or BaseTypeDeclarationSyntax or GlobalStatementSyntax or EnumMemberDeclarationSyntax||Member.Modifiers.Any(SyntaxKind.StaticKeyword)){return false;}
        return !(Member is PropertyDeclarationSyntax{Initializer:{} Value}&&Value.Span.Contains(Name.Span)||Member is ConstructorDeclarationSyntax{Initializer:{} Base}&&Base.Span.Contains(Name.Span));
    }

    private static bool 自分のメンバー(SimpleNameSyntax Name,SemanticModel Model){
        var Info=Model.GetSymbolInfo(Name);
        ISymbol[] Symbols=[];
        if(Info.Symbol is {} Symbol){Symbols=[Symbol];}
        // 引数の型がこのゲームの外にあって決めきれなくても、候補が全部メンバーなら分かる。
        else if(Info.CandidateReason==CandidateReason.OverloadResolutionFailure){Symbols=[..Info.CandidateSymbols];}
        var Owner=Model.GetEnclosingSymbol(Name.SpanStart)?.ContainingType;
        return Symbols.Length>0&&Symbols.All(Item=>!Item.IsStatic&&(Item is IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol{MethodKind:MethodKind.Ordinary})&&継ぐ(Owner,Item.ContainingType));
    }

    private static bool 継ぐ(INamedTypeSymbol? Type,INamedTypeSymbol? Owner){
        for(;Type!=null;Type=Type.BaseType){
            if(SymbolEqualityComparer.Default.Equals(Type.OriginalDefinition,Owner?.OriginalDefinition)){return true;}
        }
        return false;
    }
}
