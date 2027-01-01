using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AIGameEngine.Studio;

internal enum CodeKind{
    Text,Keyword,Control,Class,Struct,Interface,Method,Variable,Field,Property,Constant,String,Number,Comment,Punctuation,Error,
}

/// <summary>
/// コード欄の色分け。文字ごとの種類を返す。まず構文だけで分け、言語サーバーの判定が届いたら名前の種類を上書きする。
/// </summary>
internal static class CodeColoring{
    /// <summary>構文だけで分ける。言語サーバーの準備を待たずに色を付けるために使う。</summary>
    internal static CodeKind[]FromSyntax(string Text){
        var Kinds=new CodeKind[Text.Length];
        var Root=CSharpSyntaxTree.ParseText(Text).GetRoot();
        foreach(var Token in Root.DescendantTokens()){
            foreach(var Trivia in Token.LeadingTrivia){Paint(Kinds,Trivia);}
            Fill(Kinds,Token.SpanStart,Token.Span.Length,KindOf(Token));
            foreach(var Trivia in Token.TrailingTrivia){Paint(Kinds,Trivia);}
        }
        return Kinds;
    }

    /// <summary>JSON の色分け。名前と値を分け、構文の誤りがあれば、その場所から行の終わりまでを赤くする。</summary>
    internal static CodeKind[]FromJson(string Text,JsonProblem?Problem){
        var Kinds=new CodeKind[Text.Length];
        var Tokens=JsonText.Tokens(Text);
        for(var Index=0;Index<Tokens.Count;Index++){
            var Token=Tokens[Index];
            var Kind=Token.Kind switch{
                JsonTokenKind.String=>CodeKind.String,
                JsonTokenKind.Number=>CodeKind.Number,
                JsonTokenKind.Literal=>CodeKind.Keyword,
                JsonTokenKind.Comment=>CodeKind.Comment,
                _=>CodeKind.Punctuation,
            };
            if(Kind==CodeKind.String&&Index+1<Tokens.Count&&Text[Tokens[Index+1].Start]==':'){Kind=CodeKind.Variable;}
            Fill(Kinds,Token.Start,Token.Length,Kind);
        }
        if(Problem!=null&&Text.Length>0){
            // 誤りが空白や末尾を指すときは、直前の文字を赤くする。
            var Start=Math.Min(Problem.Offset,Text.Length-1);
            while(Start>0&&char.IsWhiteSpace(Text[Start])){Start--;}
            var End=Text.IndexOf('\n',Start);
            Fill(Kinds,Start,(End<0?Text.Length:End)-Start,CodeKind.Error);
        }
        return Kinds;
    }

    /// <summary>LSP の semanticTokens（5 個で 1 語）で、名前の種類を上書きする。</summary>
    internal static void ApplySemantic(CodeKind[]Kinds,string Text,JsonElement Data,IReadOnlyList<string>Legend){
        var LineStarts=new List<int>{0};
        for(var Index=0;Index<Text.Length;Index++){
            if(Text[Index]=='\n'||Text[Index]=='\r'&&(Index+1==Text.Length||Text[Index+1]!='\n')){LineStarts.Add(Index+1);}
        }
        var Values=Data.EnumerateArray().Select(Item=>Item.GetInt32()).ToArray();
        int Line=0,Column=0;
        for(var Index=0;Index+4<Values.Length;Index+=5){
            if(Values[Index]!=0){Column=0;}
            Line+=Values[Index];
            Column+=Values[Index+1];
            var Type=Values[Index+3];
            if(Line>=LineStarts.Count||Type<0||Type>=Legend.Count){continue;}
            if(KindOf(Legend[Type])is{}Kind){Fill(Kinds,LineStarts[Line]+Column,Values[Index+2],Kind);}
        }
    }

    private static CodeKind?KindOf(string Type)=>Type switch{
        "class"or"recordClassName"or"delegate"or"type"or"typeParameter"=>CodeKind.Class,
        "struct"or"recordStructName"=>CodeKind.Struct,
        "interface"or"enum"=>CodeKind.Interface,
        "method"or"function"or"extensionMethodName"=>CodeKind.Method,
        "parameter"or"variable"=>CodeKind.Variable,
        "field"=>CodeKind.Field,
        "property"or"event"=>CodeKind.Property,
        "enumMember"or"constantName"=>CodeKind.Constant,
        "namespace"=>CodeKind.Punctuation,
        _=>null,
    };

    private static void Fill(CodeKind[]Kinds,int Start,int Length,CodeKind Kind){
        var End=Math.Min(Kinds.Length,Start+Length);
        for(var Index=Math.Max(0,Start);Index<End;Index++){Kinds[Index]=Kind;}
    }

    private static void Paint(CodeKind[]Kinds,SyntaxTrivia Trivia){
        if(Trivia.IsKind(SyntaxKind.WhitespaceTrivia)||Trivia.IsKind(SyntaxKind.EndOfLineTrivia)){return;}
        var Kind=CodeKind.Comment;
        if(Trivia.IsDirective){Kind=CodeKind.Punctuation;}
        Fill(Kinds,Trivia.FullSpan.Start,Trivia.FullSpan.Length,Kind);
    }

    private static CodeKind KindOf(SyntaxToken Token){
        var Kind=Token.Kind();
        if(Kind==SyntaxKind.IdentifierToken){return IdentifierKind(Token);}
        if(Kind is SyntaxKind.NumericLiteralToken){return CodeKind.Number;}
        if(Kind is SyntaxKind.StringLiteralToken or SyntaxKind.CharacterLiteralToken or SyntaxKind.InterpolatedStringTextToken
            or SyntaxKind.InterpolatedStringStartToken or SyntaxKind.InterpolatedStringEndToken or SyntaxKind.InterpolatedVerbatimStringStartToken
            or SyntaxKind.SingleLineRawStringLiteralToken or SyntaxKind.MultiLineRawStringLiteralToken or SyntaxKind.Utf8StringLiteralToken){
            return CodeKind.String;
        }
        if(Kind is SyntaxKind.IfKeyword or SyntaxKind.ElseKeyword or SyntaxKind.ForKeyword or SyntaxKind.ForEachKeyword or SyntaxKind.WhileKeyword
            or SyntaxKind.DoKeyword or SyntaxKind.SwitchKeyword or SyntaxKind.CaseKeyword or SyntaxKind.BreakKeyword or SyntaxKind.ContinueKeyword
            or SyntaxKind.ReturnKeyword or SyntaxKind.ThrowKeyword or SyntaxKind.TryKeyword or SyntaxKind.CatchKeyword or SyntaxKind.FinallyKeyword
            or SyntaxKind.GotoKeyword or SyntaxKind.YieldKeyword){
            return CodeKind.Control;
        }
        if(Token.IsKeyword()||SyntaxFacts.IsContextualKeyword(Kind)){return CodeKind.Keyword;}
        return CodeKind.Punctuation;
    }

    private static CodeKind IdentifierKind(SyntaxToken Token){
        var Node=Token.Parent;
        if(Token.ValueText=="var"&&Node is IdentifierNameSyntax{Parent:VariableDeclarationSyntax or DeclarationExpressionSyntax or ForEachStatementSyntax}){return CodeKind.Keyword;}
        switch(Node){
            case ClassDeclarationSyntax or RecordDeclarationSyntax or DelegateDeclarationSyntax or TypeParameterSyntax:return CodeKind.Class;
            case StructDeclarationSyntax:return CodeKind.Struct;
            case InterfaceDeclarationSyntax or EnumDeclarationSyntax:return CodeKind.Interface;
            case MethodDeclarationSyntax or LocalFunctionStatementSyntax:return CodeKind.Method;
            case PropertyDeclarationSyntax:return CodeKind.Property;
            case EnumMemberDeclarationSyntax:return CodeKind.Constant;
            case ParameterSyntax or SingleVariableDesignationSyntax or ForEachStatementSyntax:return CodeKind.Variable;
            case VariableDeclaratorSyntax{Parent.Parent:FieldDeclarationSyntax}:return CodeKind.Field;
            case VariableDeclaratorSyntax:return CodeKind.Variable;
        }
        if(Node is not SimpleNameSyntax Name){return CodeKind.Text;}
        SyntaxNode Whole=Name;
        while(Whole.Parent is QualifiedNameSyntax Qualified){
            if(Qualified.Left==Whole){return CodeKind.Punctuation;}
            Whole=Qualified;
        }
        if(Whole.Parent is BaseNamespaceDeclarationSyntax or UsingDirectiveSyntax){return CodeKind.Punctuation;}
        if(Whole.Parent is AttributeSyntax){return CodeKind.Class;}
        if(Whole.Parent is InvocationExpressionSyntax Call&&Call.Expression==Whole
            ||Whole.Parent is MemberAccessExpressionSyntax Member&&Member.Name==Whole&&Member.Parent is InvocationExpressionSyntax){
            return CodeKind.Method;
        }
        if(SyntaxFacts.IsInTypeOnlyContext((ExpressionSyntax)Whole)){return CodeKind.Class;}
        return CodeKind.Text;
    }
}
