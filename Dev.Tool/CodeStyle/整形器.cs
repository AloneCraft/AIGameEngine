using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
namespace Dev.Tool.CodeStyle;
/// <summary>残りは、自動では直せない所。</summary>
public sealed record 整形結果(string テキスト,IReadOnlyList<違反>直した所,IReadOnlyList<違反>残り);
/// <summary>空白・改行・波括弧の位置を規則どおりに整える。
/// 字句と字句の間の空白は、消すと字句が変わる所の1個だけ残す。波括弧は K&amp;R（前の行の末尾に続ける）。</summary>
public static class 整形器{
    private static readonly HashSet<string>テキスト拡張子=new(StringComparer.OrdinalIgnoreCase){
        ".cs",".md",".json",".yml",".yaml",".props",".targets",".csproj",".shproj",".projitems",".slnx",".config",".runsettings",".editorconfig",".gitattributes",".gitignore",".sh",".slnLaunch"
    };
    private static readonly HashSet<string>テキストファイル名=new(StringComparer.Ordinal){"commit-msg","pre-commit"};
    private static readonly ConcurrentDictionary<(string,string),bool>空白判定の記憶=new();
    public static bool テキストファイルか(string パス){
        return テキスト拡張子.Contains(Path.GetExtension(パス))||テキストファイル名.Contains(Path.GetFileName(パス));
    }
    /// <summary>構文の構造が変わる整形は行わず、例外にする。</summary>
    public static 整形結果 整形(string パス,string テキスト){
        var 直した所=new List<違反>();
        var 残り=new List<違反>();
        var 現在=テキスト;
        if(現在.Length>0&&現在[0]=='\uFEFF'){
            現在=現在.Substring(1);
            直した所.Add(new 違反(パス,1,1,"FMT001","BOM を付けません（BOM 無しの UTF-8 にします）。"));
        }
        if(現在.Contains('\r')){
            現在=現在.Replace("\r\n","\n");
            直した所.Add(new 違反(パス,1,1,"FMT002","改行は LF にします。"));
        }
        if(パス.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){
            現在=CSharpを整形(パス,現在,直した所,残り);
        }else{
            現在=テキストを整形(パス,現在,直した所);
        }
        if(現在.Length<=0||現在.EndsWith('\n'))return new 整形結果(現在,直した所,残り);
        現在+="\n";
        直した所.Add(new 違反(パス,現在.Count(項目=>項目=='\n'),1,"FMT006","ファイルの末尾に改行を入れます。"));
        return new 整形結果(現在,直した所,残り);
    }
    private static string テキストを整形(string パス,string テキスト,List<違反>直した所){
        var 行一覧=テキスト.Split('\n');
        var 変更=false;
        for(var 番号=0;番号<行一覧.Length;番号++){
            var 削った後=行一覧[番号].TrimEnd(' ','\t');
            if(削った後!=行一覧[番号]){
                直した所.Add(new 違反(パス,番号+1,削った後.Length+1,"FMT007","行末の空白を消します。"));
                行一覧[番号]=削った後;
                変更=true;
            }
        }
        if(!変更){
            return テキスト;
        }
        return string.Join("\n",行一覧);
    }
    private static string CSharpを整形(string パス,string テキスト,List<違反>直した所,List<違反>残り){
        var 現在=テキスト;
        for(var 回=0;回<4;回++){
            var 編集一覧=編集を集める(パス,現在,残り);
            if(編集一覧.Count==0){
                break;
            }
            var ビルダー=new StringBuilder(現在);
            foreach(var 編集 in 編集一覧.OrderByDescending(項目=>項目.開始位置)){
                ビルダー.Remove(編集.開始位置,編集.長さ);
                ビルダー.Insert(編集.開始位置,編集.テキスト);
                直した所.AddRange(編集.違反一覧);
            }
            現在=ビルダー.ToString();
        }
        if(現在!=テキスト){
            構造が同じか確認(パス,テキスト,現在);
        }
        return 現在;
    }
    private static void 構造が同じか確認(string パス,string 前,string 後){
        if(!種類一覧(前).SequenceEqual(種類一覧(後))){
            throw new InvalidOperationException(パス+": 整形すると構文の構造が変わるため、書き換えを取りやめました。");
        }
    }
    private static List<SyntaxKind>種類一覧(string テキスト){
        var 構文木=CSharpSyntaxTree.ParseText(テキスト,new CSharpParseOptions(LanguageVersion.Preview));
        return 構文木.GetRoot().DescendantNodesAndTokens().Select(項目=>項目.Kind()).ToList();
    }
    private sealed record 編集(int 開始位置,int 長さ,string テキスト,IReadOnlyList<違反>違反一覧);
    private static List<編集>編集を集める(string パス,string テキスト,List<違反>残り){
        残り.Clear();
        var 編集一覧=new List<編集>();
        var 構文木=CSharpSyntaxTree.ParseText(テキスト,new CSharpParseOptions(LanguageVersion.Preview));
        var ソーステキスト=構文木.GetText();
        var エラー=構文木.GetDiagnostics().FirstOrDefault(項目=>項目.Severity==DiagnosticSeverity.Error);
        if(エラー is not null){
            残り.Add(位置から違反を作る(パス,ソーステキスト,エラー.Location.SourceSpan.Start,"FMT009","構文エラーがあるため整形できません: "+エラー.GetMessage()));
            return 編集一覧;
        }
        var トークン一覧=構文木.GetRoot().DescendantTokens().ToList();
        for(var 番号=0;番号<トークン一覧.Count;番号++){
            var 前があるか=番号>0;
            var 前=default(SyntaxToken);
            if(前があるか){
                前=トークン一覧[番号-1];
            }
            var 編集=編集を作る(パス,ソーステキスト,前,トークン一覧[番号],前があるか,残り);
            if(編集 is not null){
                編集一覧.Add(編集);
            }
        }
        return 編集一覧;
    }
    private static 編集?編集を作る(string パス,SourceText ソーステキスト,SyntaxToken 前,SyntaxToken 次,bool 前があるか,List<違反>残り){
        var トリビア=new List<SyntaxTrivia>();
        if(前があるか){
            トリビア.AddRange(前.TrailingTrivia);
        }
        トリビア.AddRange(次.LeadingTrivia);
        if(トリビア.Count==0){
            return null;
        }
        if(前があるか){
            var 所有者=補間文字列の所有者(前);
            if(所有者 is not null&&所有者==補間文字列の所有者(次)){
                return null;
            }
        }
        var 開始位置=次.FullSpan.Start;
        if(前があるか){
            開始位置=前.Span.End;
        }
        var 終わり=次.SpanStart;
        var 元=ソーステキスト.ToString(TextSpan.FromBounds(開始位置,終わり));
        var 違反一覧=new List<違反>();
        var 書き換え後=元;
        var 空白だけか=トリビア.All(項目=>項目.IsKind(SyntaxKind.WhitespaceTrivia));
        var 空白と改行だけか=トリビア.All(項目=>項目.IsKind(SyntaxKind.WhitespaceTrivia)||項目.IsKind(SyntaxKind.EndOfLineTrivia));
        var ファイル末尾か=次.IsKind(SyntaxKind.EndOfFileToken);
        if(前があるか&&空白だけか&&!ファイル末尾か){
            書き換え後=" ";
            if(!空白が要るか(前,次)){
                書き換え後="";
            }
            if(書き換え後!=元){
                違反一覧.Add(位置から違反を作る(パス,ソーステキスト,開始位置,"FMT003",空白の説明(書き換え後)));
            }
        }else if(前があるか&&続けて書くか(前,次)&&空白と改行だけか){
            書き換え後=" ";
            if(!空白が要るか(前,次)){
                書き換え後="";
            }
            違反一覧.Add(位置から違反を作る(パス,ソーステキスト,開始位置,"FMT004","波括弧・else・catch・finally は、前の行の末尾に続けて書きます。"));
        }else{
            書き換え後=トリビアを整える(パス,ソーステキスト,トリビア,前があるか,ファイル末尾か,違反一覧);
            if(前があるか&&続けて書くか(前,次)){
                残り.Add(位置から違反を作る(パス,ソーステキスト,次.SpanStart,"FMT005","前の行がコメントなどで終わるため、同じ行へ移せません。手で直してください。"));
            }
        }
        if(書き換え後==元){
            return null;
        }
        return new 編集(開始位置,終わり-開始位置,書き換え後,違反一覧);
    }
    private static string 空白の説明(string 書き換え後){
        if(書き換え後==""){
            return"字句の間の空白は不要です。";
        }
        return"字句の間の空白は1個にします。";
    }
    /// <summary>行末の空白、インデントのタブ、空行だけを直す。</summary>
    private static string トリビアを整える(string パス,SourceText ソーステキスト,List<SyntaxTrivia>トリビア,bool 前があるか,bool ファイル末尾か,List<違反>違反一覧){
        var ビルダー=new StringBuilder();
        var 行頭=!前があるか;
        for(var 番号=0;番号<トリビア.Count;番号++){
            var 項目=トリビア[番号];
            var テキスト=項目.ToFullString();
            if(項目.IsKind(SyntaxKind.EndOfLineTrivia)){
                if(行頭){
                    違反一覧.Add(位置から違反を作る(パス,ソーステキスト,項目.SpanStart,"FMT010","空行は入れません。"));
                    continue;
                }
                行頭=true;
                ビルダー.Append(テキスト);
                continue;
            }
            if(項目.IsKind(SyntaxKind.WhitespaceTrivia)){
                var 最後か=番号+1==トリビア.Count;
                var 行末の前か=(番号+1<トリビア.Count&&トリビア[番号+1].IsKind(SyntaxKind.EndOfLineTrivia))||(最後か&&ファイル末尾か);
                var 行頭か=(番号==0&&!前があるか)||(番号>0&&トリビア[番号-1].ToFullString().EndsWith('\n'));
                if(行末の前か){
                    違反一覧.Add(位置から違反を作る(パス,ソーステキスト,項目.SpanStart,"FMT007","行末の空白を消します。"));
                    continue;
                }
                if(行頭か&&テキスト.Contains('\t')){
                    テキスト=テキスト.Replace("\t","    ");
                    違反一覧.Add(位置から違反を作る(パス,ソーステキスト,項目.SpanStart,"FMT008","インデントはタブでなく空白4個にします。"));
                }
            }else if(項目.IsKind(SyntaxKind.SingleLineCommentTrivia)){
                var 削った後=テキスト.TrimEnd(' ','\t');
                if(削った後!=テキスト){
                    違反一覧.Add(位置から違反を作る(パス,ソーステキスト,項目.SpanStart,"FMT007","行末の空白を消します。"));
                    テキスト=削った後;
                }
            }else if(項目.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)){
                var 削った後=Regex.Replace(テキスト,"[ \t]+(?=\n)","");
                if(削った後!=テキスト){
                    違反一覧.Add(位置から違反を作る(パス,ソーステキスト,項目.SpanStart,"FMT007","行末の空白を消します。"));
                    テキスト=削った後;
                }
            }
            if(!項目.IsKind(SyntaxKind.WhitespaceTrivia)){
                行頭=テキスト.EndsWith('\n');
            }
            ビルダー.Append(テキスト);
        }
        return ビルダー.ToString();
    }
    private static bool 続けて書くか(SyntaxToken 前,SyntaxToken 次){
        if(次.IsKind(SyntaxKind.OpenBraceToken)){
            if(前.IsKind(SyntaxKind.CommaToken)||前.IsKind(SyntaxKind.OpenBraceToken)||前.IsKind(SyntaxKind.OpenParenToken)){
                return false;
            }
            var 親=次.Parent;
            if(親 is BlockSyntax ブロック){
                return!(ブロック.Parent is BlockSyntax||ブロック.Parent is SwitchSectionSyntax||ブロック.Parent is GlobalStatementSyntax||ブロック.Parent is LabeledStatementSyntax);
            }
            return 親 is BaseTypeDeclarationSyntax||親 is AccessorListSyntax||親 is SwitchStatementSyntax||親 is SwitchExpressionSyntax||親 is InitializerExpressionSyntax;
        }
        if(前.IsKind(SyntaxKind.CloseBraceToken)){
            if(次.IsKind(SyntaxKind.ElseKeyword)||次.IsKind(SyntaxKind.CatchKeyword)||次.IsKind(SyntaxKind.FinallyKeyword)){
                return true;
            }
            return 次.IsKind(SyntaxKind.WhileKeyword)&&次.Parent is DoStatementSyntax;
        }
        if(前.IsKind(SyntaxKind.CloseBracketToken)&&前.Parent is AttributeListSyntax リスト&&リスト.Parent is MethodDeclarationSyntax メソッド){
            return 試験メソッド.試験メソッドか(メソッド);
        }
        return false;
    }
    private static SyntaxNode?補間文字列の所有者(SyntaxToken トークン){
        SyntaxNode?所有者=null;
        var 親=トークン.Parent;
        while(親 is not null){
            if(親 is InterpolatedStringExpressionSyntax){
                所有者=親;
            }
            親=親.Parent;
        }
        return 所有者;
    }
    /// <summary>つなげて読み直すと字句が変わるとき、または単語どうしのとき要る。</summary>
    private static bool 空白が要るか(SyntaxToken 前,SyntaxToken 次){
        var 左=前.Text;
        var 右=次.Text;
        if(左.Length==0||右.Length==0){
            return false;
        }
        if(空白判定の記憶.TryGetValue((左,右),out var 記憶済み)){
            return 記憶済み;
        }
        var 必要か=単語の文字か(左[左.Length-1])&&(単語の文字か(右[0])||右[0]=='@');
        if(!必要か&&!補間文字列の境界か(前,次)){
            var 解析済み=SyntaxFactory.ParseTokens(左+右).Where(項目=>!項目.IsKind(SyntaxKind.EndOfFileToken)).ToList();
            必要か=解析済み.Count!=2||解析済み[0].Text!=左||解析済み[1].Text!=右;
        }
        空白判定の記憶[(左,右)]=必要か;
        return 必要か;
    }
    /// <summary>補間文字列の前後は、つなげて読み直せない（閉じていない文字列になる）ので、読み直しの判定から外す。</summary>
    private static bool 補間文字列の境界か(SyntaxToken 前,SyntaxToken 次){
        return 次.IsKind(SyntaxKind.InterpolatedStringStartToken)||次.IsKind(SyntaxKind.InterpolatedVerbatimStringStartToken)||次.IsKind(SyntaxKind.InterpolatedSingleLineRawStringStartToken)||次.IsKind(SyntaxKind.InterpolatedMultiLineRawStringStartToken)||前.IsKind(SyntaxKind.InterpolatedStringEndToken)||前.IsKind(SyntaxKind.InterpolatedRawStringEndToken);
    }
    private static bool 単語の文字か(char 値){
        return char.IsLetterOrDigit(値)||値=='_';
    }
    private static 違反 位置から違反を作る(string パス,SourceText ソーステキスト,int 位置,string 規則,string 説明){
        var 行=ソーステキスト.Lines.GetLinePosition(位置);
        return new 違反(パス,行.Line+1,行.Character+1,規則,説明);
    }
}
