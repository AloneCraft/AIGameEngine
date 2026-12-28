using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccGraphInput(string Name,string Expression,int StartOffset,int Length,bool IsLiteral);

public sealed record DccGraphBlock(string Id,string OperationName,int LineNumber,IReadOnlyList<DccGraphInput> Inputs);

public sealed class DccGraphDocument {
    private readonly Dictionary<(string BlockId,string InputName),string> PendingEdits;

    public required string SourceText { get; init; }
    public required IReadOnlyList<DccGraphBlock> Blocks { get; init; }

    public DccGraphDocument(){
        this.PendingEdits=new Dictionary<(string,string),string>();
    }

    private DccGraphDocument(Dictionary<(string BlockId,string InputName),string> PendingEdits){
        this.PendingEdits=PendingEdits;
    }

    public static DccGraphDocument ParseFromCSharp(string CSharpSource){
        ArgumentNullException.ThrowIfNull(CSharpSource);
        var Tree=CSharpSyntaxTree.ParseText(CSharpSource);
        var Root=Tree.GetRoot();
        var Blocks=new List<DccGraphBlock>();
        var BlockIndex=0;
        foreach(var Statement in Root.DescendantNodes().OfType<ExpressionStatementSyntax>()){
            if(Statement.Expression is not InvocationExpressionSyntax Invocation){
                continue;
            }
            var OperationName=ExtractOperationName(Invocation.Expression);
            if(string.IsNullOrEmpty(OperationName)){
                continue;
            }
            var Inputs=new List<DccGraphInput>();
            var Arguments=Invocation.ArgumentList.Arguments;
            for(var ArgIndex=0;ArgIndex<Arguments.Count;ArgIndex++){
                var Arg=Arguments[ArgIndex];
                string InputName;
                if(Arg.NameColon is not null){
                    InputName=Arg.NameColon.Name.Identifier.ValueText;
                }else{
                    InputName=$"arg{ArgIndex}";
                }
                var Expr=Arg.Expression;
                Inputs.Add(new DccGraphInput(
                    InputName,
                    Expr.ToString(),
                    Expr.SpanStart,
                    Expr.Span.Length,
                    IsLiteralExpression(Expr)));
            }
            var Line=Statement.GetLocation().GetLineSpan().StartLinePosition.Line+1;
            Blocks.Add(new DccGraphBlock($"block-{BlockIndex}",OperationName,Line,Inputs));
            BlockIndex++;
        }
        return new DccGraphDocument{
            SourceText=CSharpSource,
            Blocks=Blocks
        };
    }

    public DccGraphDocument WithInputExpression(string BlockId,string InputName,string NewExpression){
        if(string.IsNullOrWhiteSpace(NewExpression)){
            throw new ArgumentException("Expression must not be empty.",nameof(NewExpression));
        }
        var Found=false;
        foreach(var Block in this.Blocks){
            if(!string.Equals(Block.Id,BlockId,StringComparison.Ordinal)){
                continue;
            }
            foreach(var Input in Block.Inputs){
                if(string.Equals(Input.Name,InputName,StringComparison.Ordinal)){
                    Found=true;
                    break;
                }
            }
        }
        if(!Found){
            throw new KeyNotFoundException($"Input '{InputName}' on block '{BlockId}' was not found.");
        }
        var NextEdits=new Dictionary<(string,string),string>(this.PendingEdits){
            [(BlockId,InputName)]=NewExpression
        };
        return new DccGraphDocument(NextEdits){
            SourceText=this.SourceText,
            Blocks=this.Blocks
        };
    }

    public string ApplyToCSharp(){
        if(this.PendingEdits.Count==0){
            return this.SourceText;
        }
        var Spans=new List<(int Start,int Length,string Replacement)>();
        foreach(var Block in this.Blocks){
            foreach(var Input in Block.Inputs){
                if(this.PendingEdits.TryGetValue((Block.Id,Input.Name),out var Replacement)){
                    Spans.Add((Input.StartOffset,Input.Length,Replacement));
                }
            }
        }
        Spans.Sort(static (Left,Right)=>Right.Start.CompareTo(Left.Start));
        var Builder=new StringBuilder(this.SourceText);
        foreach(var (Start,Length,Replacement) in Spans){
            Builder.Remove(Start,Length);
            Builder.Insert(Start,Replacement);
        }
        return Builder.ToString();
    }

    public static bool RequiresRecompile(string BeforeCSharp,string AfterCSharp){
        ArgumentNullException.ThrowIfNull(BeforeCSharp);
        ArgumentNullException.ThrowIfNull(AfterCSharp);
        var BeforeTokens=CSharpSyntaxTree.ParseText(BeforeCSharp).GetRoot().DescendantTokens().ToList();
        var AfterTokens=CSharpSyntaxTree.ParseText(AfterCSharp).GetRoot().DescendantTokens().ToList();
        if(BeforeTokens.Count!=AfterTokens.Count){
            return true;
        }
        for(var Index=0;Index<BeforeTokens.Count;Index++){
            var Left=BeforeTokens[Index];
            var Right=AfterTokens[Index];
            if(!Left.IsKind(Right.Kind())){
                if(IsBoolLiteralToken(Left)&&IsBoolLiteralToken(Right)){
                    continue;
                }
                return true;
            }
            if(!string.Equals(Left.ValueText,Right.ValueText,StringComparison.Ordinal)){
                if(IsEditableLiteralToken(Left)){
                    continue;
                }
                return true;
            }
        }
        return false;
    }

    private static string ExtractOperationName(ExpressionSyntax Expression){
        if(Expression is MemberAccessExpressionSyntax MemberAccess){
            return MemberAccess.Name.Identifier.ValueText;
        }
        if(Expression is IdentifierNameSyntax Identifier){
            return Identifier.Identifier.ValueText;
        }
        return "";
    }

    private static bool IsLiteralExpression(ExpressionSyntax Expression){
        if(Expression is LiteralExpressionSyntax){
            return true;
        }
        if(Expression is PrefixUnaryExpressionSyntax Prefix&&Prefix.Operand is LiteralExpressionSyntax){
            return true;
        }
        return false;
    }

    private static bool IsBoolLiteralToken(SyntaxToken Token)=>Token.IsKind(SyntaxKind.TrueKeyword)||Token.IsKind(SyntaxKind.FalseKeyword);

    private static bool IsEditableLiteralToken(SyntaxToken Token)=>Token.IsKind(SyntaxKind.NumericLiteralToken)||Token.IsKind(SyntaxKind.StringLiteralToken)||Token.IsKind(SyntaxKind.CharacterLiteralToken);
}
