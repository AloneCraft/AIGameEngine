using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AIGameEngine.Studio;

internal sealed record SystemUse(string Component,bool Writes);
internal sealed record SystemInfo(string Name,string File,int Offset,int End,string?Phase,string[]After,string[]Before,SystemUse[]Uses);

/// <summary>
/// ゲームの C# の宣言から、システムがどの部品を読み書きするかと実行の順番を読む。
/// 書かれた名前だけを見るので、エンジンに内蔵されたシステムは含まない。
/// </summary>
internal static class CodeDependencies{
    /// <summary>部品ではなく、実行の文脈を渡す引数の型。</summary>
    private static readonly string[]Contexts=["State"];

    internal static SystemInfo[]Read(IEnumerable<(string File,string Text)>Sources)=>Sources.SelectMany(Source=>
        CSharpSyntaxTree.ParseText(Source.Text).GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Where(Type=>Type.BaseList?.Types.Any(Base=>Base.Type.ToString().Split('.').Last()=="ISystem")==true)
            .Select(Type=>ReadSystem(Source.File,Type))).ToArray();

    private static SystemInfo ReadSystem(string File,TypeDeclarationSyntax Type){
        var Attributes=Type.AttributeLists.SelectMany(List=>List.Attributes).ToArray();
        string[]Targets(string Name)=>Attributes.Where(A=>A.Name.ToString()==Name)
            .SelectMany(A=>A.ArgumentList?.Arguments.Select(Item=>Item.Expression)??[])
            .OfType<TypeOfExpressionSyntax>().Select(Item=>Item.Type.ToString()).ToArray();
        var Phase=Attributes.FirstOrDefault(A=>A.Name.ToString()=="SystemPhase")?.ArgumentList?.Arguments.FirstOrDefault()?.Expression.ToString().Split('.').Last();
        var Uses=Type.Members.OfType<MethodDeclarationSyntax>().Where(Method=>Method.Identifier.ValueText=="Update")
            .SelectMany(Method=>Method.ParameterList.Parameters)
            .Where(Parameter=>Parameter.Type!=null&&Parameter.Modifiers.Any(M=>M.IsKind(SyntaxKind.InKeyword)||M.IsKind(SyntaxKind.RefKeyword)))
            .Select(Parameter=>new SystemUse(Parameter.Type!.ToString(),Parameter.Modifiers.Any(M=>M.IsKind(SyntaxKind.RefKeyword))))
            .Where(Use=>!Contexts.Contains(Use.Component))
            .GroupBy(Use=>Use.Component).Select(Group=>new SystemUse(Group.Key,Group.Any(Use=>Use.Writes))).ToArray();
        return new(Type.Identifier.ValueText,File,Type.Identifier.SpanStart,Type.Span.End,Phase,Targets("RunsAfter"),Targets("RunsBefore"),Uses);
    }
}
