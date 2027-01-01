using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
namespace AIGameEngine.SceneAnalysis.Json;
/// <summary>
/// 宣言の上のコメントから、言語ごとの文を読む。<c>&lt;summary xml:lang="en"&gt;</c> のように言語を書く。書かない文は日本語。
/// </summary>
internal static class LanguageTexts{
    internal const string DefaultLanguage="ja";
    /// <summary>
    /// コメントの中身。ゲームは XML 文書を出力しない設定でビルドするため、コンパイラーは説明文を普通のコメントとして扱う。
    /// その場合は宣言の前にあるコメントから読む。
    /// </summary>
    internal static string CommentOf(ISymbol Symbol){
        var Text=Symbol.GetDocumentationCommentXml()??string.Empty;
        if(Text.Length>0||Symbol is IParameterSymbol){return Text;}
        var Declaration=Symbol.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax()
            .AncestorsAndSelf().FirstOrDefault(static Node=>Node is MemberDeclarationSyntax);
        if(Declaration is null){return string.Empty;}
        return string.Join("\n",Declaration.GetLeadingTrivia().ToFullString().Split('\n')
            .Select(static Line=>Line.Trim()).Where(static Line=>Line.StartsWith("///",StringComparison.Ordinal)).Select(static Line=>Line.Substring(3)));
    }
    /// <summary><paramref name="Tag"/> の文を、言語ごとに 1 行にして返す。同じ言語が重なれば、最初の 1 つ。</summary>
    internal static IEnumerable<(string Language,string Text)>Read(string Comment,string Tag){
        var Found=new HashSet<string>(StringComparer.Ordinal);
        foreach(Match Item in Regex.Matches(Comment,"<"+Tag+"(?:\\s+xml:lang=\"(?<language>[^\"]+)\")?\\s*>(?<text>.*?)</"+Tag+">",RegexOptions.Singleline)){
            var Language=Item.Groups["language"].Success?Item.Groups["language"].Value:DefaultLanguage;
            var Text=Plain(Item.Groups["text"].Value);
            if(Text.Length>0&&Found.Add(Language)){yield return (Language,Text);}
        }
    }
    private static string Plain(string Text){
        // <see cref="T:Name.Space.Type"/> は、最後の名前だけを残す。
        Text=Regex.Replace(Text,"<[a-z]+ (?:cref|langword|name|href)=\"(?:[^\"]*[.:])?([^\".:]+)\"\\s*/>","$1");
        Text=Regex.Replace(Text,"<[^>]+>",string.Empty);
        // 日本語と中国語の行は詰め、ほかの行は空白でつなぐ。
        Text=Regex.Replace(Text.Trim(),"(?<=[\u3000-\u9fff\uff00-\uffef])\\s*\n\\s*|\\s*\n\\s*(?=[\u3000-\u9fff\uff00-\uffef])",string.Empty);
        Text=Regex.Replace(Text,"\\s*\n\\s*"," ");
        return Text.Replace("&lt;","<").Replace("&gt;",">").Replace("&quot;","\"").Replace("&amp;","&").Trim();
    }
}
