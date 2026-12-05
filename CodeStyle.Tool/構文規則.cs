using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
namespace CodeStyle.Tool;
/// <summary>自動では直せない規則（三項演算子、波括弧の省略、名前空間とファイル名、テストの書き方、日本語の命名）を検査する。</summary>
public static class 構文規則{
    public static IReadOnlyList<違反>検査(string フルパス,string テキスト,プロジェクト目録 目録,設定 設定値){
        var パス=目録.相対パス化(フルパス);
        var 違反一覧=new List<違反>();
        var 構文木=CSharpSyntaxTree.ParseText(テキスト,new CSharpParseOptions(LanguageVersion.Preview));
        var エラー=構文木.GetDiagnostics().FirstOrDefault(項目=>項目.Severity==DiagnosticSeverity.Error);
        if(エラー is not null){
            違反一覧.Add(位置から違反を作る(パス,構文木,エラー.Location.SourceSpan.Start,"SYN000","構文エラーのため検査できません: "+エラー.GetMessage()));
            return 違反一覧;
        }
        var ルート=(CompilationUnitSyntax)構文木.GetRoot();
        三項演算子を検査(パス,構文木,ルート,違反一覧);
        波括弧を検査(パス,構文木,ルート,違反一覧);
        var プロジェクト=目録.所属プロジェクト(フルパス);
        if(プロジェクト is not null){
            配置を検査(パス,構文木,ルート,フルパス,プロジェクト,設定値,違反一覧);
            試験を検査(パス,構文木,ルート,プロジェクト,目録,設定値,違反一覧);
            if(!設定値.日本語命名の対象外プロジェクト.Contains(プロジェクト.相対フォルダー)){
                日本語命名を検査(パス,構文木,ルート,設定値,違反一覧);
            }
        }
        return 違反一覧;
    }
    private static void 三項演算子を検査(string パス,SyntaxTree 構文木,SyntaxNode ルート,List<違反>違反一覧){
        foreach(var ノード in ルート.DescendantNodes().OfType<ConditionalExpressionSyntax>()){
            違反一覧.Add(位置から違反を作る(パス,構文木,ノード.QuestionToken.SpanStart,"SYN001","三項演算子は使わず、if{}else{} で書きます。"));
        }
    }
    private static void 波括弧を検査(string パス,SyntaxTree 構文木,SyntaxNode ルート,List<違反>違反一覧){
        foreach(var ノード in ルート.DescendantNodes()){
            switch(ノード){
                case IfStatementSyntax if文:
                    if文を検査(パス,構文木,if文,違反一覧);
                    break;
                case ForStatementSyntax for文:
                    本体を検査(パス,構文木,for文.Statement,"for",違反一覧);
                    break;
                case CommonForEachStatementSyntax foreach文:
                    本体を検査(パス,構文木,foreach文.Statement,"foreach",違反一覧);
                    break;
                case WhileStatementSyntax while文:
                    本体を検査(パス,構文木,while文.Statement,"while",違反一覧);
                    break;
                case DoStatementSyntax do文:
                    本体を検査(パス,構文木,do文.Statement,"do",違反一覧);
                    break;
                case UsingStatementSyntax using文:
                    本体を検査(パス,構文木,using文.Statement,"using",違反一覧);
                    break;
                case LockStatementSyntax lock文:
                    本体を検査(パス,構文木,lock文.Statement,"lock",違反一覧);
                    break;
                case FixedStatementSyntax fixed文:
                    本体を検査(パス,構文木,fixed文.Statement,"fixed",違反一覧);
                    break;
            }
        }
    }
    /// <summary>else の無い単独の if だけ、本体が continue・break・return・throw の1文なら {} を省ける。</summary>
    private static void if文を検査(string パス,SyntaxTree 構文木,IfStatementSyntax if文,List<違反>違反一覧){
        var 連なりか=if文.Else is not null||if文.Parent is ElseClauseSyntax;
        if(連なりか){
            本体を検査(パス,構文木,if文.Statement,"if-else",違反一覧);
        }else if(if文.Statement is not BlockSyntax&&!ジャンプか(if文.Statement)){
            違反一覧.Add(位置から違反を作る(パス,構文木,if文.Statement.SpanStart,"SYN002","if の本体は {} で囲みます（continue・break・return・throw の1文だけ省けます）。"));
        }
        if(if文.Else is not null&&if文.Else.Statement is not BlockSyntax&&if文.Else.Statement is not IfStatementSyntax){
            違反一覧.Add(位置から違反を作る(パス,構文木,if文.Else.Statement.SpanStart,"SYN002","else の本体は {} で囲みます。"));
        }
    }
    private static void 本体を検査(string パス,SyntaxTree 構文木,StatementSyntax 本体,string 種類,List<違反>違反一覧){
        if(本体 is not BlockSyntax){
            違反一覧.Add(位置から違反を作る(パス,構文木,本体.SpanStart,"SYN002",種類+" の本体は {} で囲みます。"));
        }
    }
    private static bool ジャンプか(StatementSyntax 文){
        return 文 is ReturnStatementSyntax||文 is ContinueStatementSyntax||文 is BreakStatementSyntax||文 is ThrowStatementSyntax;
    }
    private static void 配置を検査(string パス,SyntaxTree 構文木,CompilationUnitSyntax ルート,string フルパス,プロジェクト情報 プロジェクト,設定 設定値,List<違反>違反一覧){
        var ファイル名=Path.GetFileName(フルパス);
        if(ファイル名=="GlobalUsings.cs"||ファイル名=="AssemblyInfo.cs"){
            return;
        }
        foreach(var ブロック in ルート.DescendantNodes().OfType<NamespaceDeclarationSyntax>().Take(1)){
            違反一覧.Add(位置から違反を作る(パス,構文木,ブロック.SpanStart,"SYN011","名前空間はファイルスコープ（namespace X;）で宣言します。"));
        }
        var ファイルスコープ=ルート.Members.OfType<FileScopedNamespaceDeclarationSyntax>().FirstOrDefault();
        IEnumerable<MemberDeclarationSyntax>型のメンバー=ルート.Members;
        if(ファイルスコープ is not null){
            型のメンバー=ファイルスコープ.Members;
        }
        var 型名一覧=new List<string>();
        foreach(var メンバー in 型のメンバー){
            if(メンバー is BaseTypeDeclarationSyntax 型){
                型名一覧.Add(型.Identifier.Text);
            }else if(メンバー is DelegateDeclarationSyntax 宣言されたデリゲート){
                型名一覧.Add(宣言されたデリゲート.Identifier.Text);
            }
        }
        if(型名一覧.Count==0){
            return;
        }
        if(ファイルスコープ is null){
            違反一覧.Add(位置から違反を作る(パス,構文木,0,"SYN012","型は名前空間の中に書きます（namespace X;）。"));
            return;
        }
        var 期待値=期待される名前空間(プロジェクト,フルパス);
        var 実際=ファイルスコープ.Name.ToString();
        foreach(var 例外 in 設定値.名前空間の例外){
            if(例外.プロジェクト==プロジェクト.名前){
                期待値.AddRange(例外.名前空間);
            }
        }
        if(!期待値.Contains(実際)){
            違反一覧.Add(位置から違反を作る(パス,構文木,ファイルスコープ.Name.SpanStart,"SYN010","名前空間は "+string.Join(" または ",期待値)+" にします（今は "+実際+"）。"));
        }
        var 拡張子なしの名前=Path.GetFileNameWithoutExtension(フルパス).Split('.')[0];
        if(型名一覧.Count==1&&型名一覧[0]!=拡張子なしの名前){
            違反一覧.Add(位置から違反を作る(パス,構文木,ファイルスコープ.Name.SpanStart,"SYN020","ファイル名は型名 "+型名一覧[0]+" に合わせます（今は "+拡張子なしの名前+"）。"));
        }
    }
    private static List<string>期待される名前空間(プロジェクト情報 プロジェクト,string フルパス){
        var 基本名=プロジェクト.名前;
        var 結果=new List<string>{基本名};
        var 相対=Path.GetRelativePath(プロジェクト.フォルダー絶対パス,Path.GetDirectoryName(フルパス)!);
        if(相対!="."){
            var 区間=相対.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            結果.Add(基本名+"."+string.Join(".",区間));
        }
        return 結果;
    }
    private static void 試験を検査(string パス,SyntaxTree 構文木,CompilationUnitSyntax ルート,プロジェクト情報 プロジェクト,プロジェクト目録 目録,設定 設定値,List<違反>違反一覧){
        var クラス群=ルート.DescendantNodes(ノード=>ノード is CompilationUnitSyntax||ノード is BaseNamespaceDeclarationSyntax).OfType<ClassDeclarationSyntax>();
        foreach(var 型 in クラス群){
            var メソッド群=型.Members.OfType<MethodDeclarationSyntax>().Where(試験メソッド.試験メソッドか).ToList();
            if(メソッド群.Count==0){
                continue;
            }
            foreach(var メソッド in メソッド群){
                if(!分類を持つか(メソッド,設定値)){
                    違反一覧.Add(位置から違反を作る(パス,構文木,メソッド.Identifier.SpanStart,"TST001","テストには Trait(\"Category\",\""+string.Join("|",設定値.試験分類)+"\") を付けます。"));
                }
            }
            if(!プロジェクト.名前.EndsWith(".Tests")){
                違反一覧.Add(位置から違反を作る(パス,構文木,型.Identifier.SpanStart,"TST002","テストを置くプロジェクトの名前は .Tests で終わらせます。"));
                continue;
            }
            var 短い名前=プロジェクト.名前.Substring(0,プロジェクト.名前.Length-".Tests".Length);
            var 対象物=目録.型を探す(new[]{短い名前},型.Identifier.Text);
            if(対象物 is null){
                違反一覧.Add(位置から違反を作る(パス,構文木,型.Identifier.SpanStart,"TST003","テストクラスの名前は対象のクラス名と同じにします。"+短い名前+" に "+型.Identifier.Text+" が見つかりません。"));
                continue;
            }
            var 名前一覧=公開メンバー名(対象物);
            var 最後=-1;
            foreach(var メソッド in メソッド群){
                var 番号=名前一覧.IndexOf(メソッド.Identifier.Text);
                if(番号<0){
                    continue;
                }
                if(番号<最後){
                    違反一覧.Add(位置から違反を作る(パス,構文木,メソッド.Identifier.SpanStart,"TST004","テストメソッドは、対象の public メンバーの宣言順に並べます: "+メソッド.Identifier.Text));
                }else{
                    最後=番号;
                }
            }
        }
    }
    private static bool 分類を持つか(MethodDeclarationSyntax メソッド,設定 設定値){
        foreach(var リスト in メソッド.AttributeLists){
            foreach(var 属性 in リスト.Attributes){
                if(試験メソッド.属性名(属性)!="Trait"||属性.ArgumentList is null){
                    continue;
                }
                var 引数一覧=属性.ArgumentList.Arguments;
                if(引数一覧.Count==2&&リテラル(引数一覧[0])=="Category"){
                    var 値=リテラル(引数一覧[1]);
                    if(値 is not null&&設定値.試験分類.Contains(値)){
                        return true;
                    }
                }
            }
        }
        return false;
    }
    private static string?リテラル(AttributeArgumentSyntax 引数値){
        if(引数値.Expression is LiteralExpressionSyntax リテラル&&リテラル.IsKind(SyntaxKind.StringLiteralExpression)){
            return リテラル.Token.ValueText;
        }
        return null;
    }
    private static List<string>公開メンバー名(TypeDeclarationSyntax 型){
        var 名前一覧=new List<string>();
        var インターフェースか=型 is InterfaceDeclarationSyntax;
        foreach(var メンバー in 型.Members){
            string?名前=null;
            var publicか=インターフェースか||メンバー.Modifiers.Any(項目=>項目.IsKind(SyntaxKind.PublicKeyword));
            if(publicか&&メンバー is MethodDeclarationSyntax メソッド){
                名前=メソッド.Identifier.Text;
            }else if(publicか&&メンバー is PropertyDeclarationSyntax プロパティ){
                名前=プロパティ.Identifier.Text;
            }
            if(名前 is not null&&!名前一覧.Contains(名前)){
                名前一覧.Add(名前);
            }
        }
        return 名前一覧;
    }
    private static void 日本語命名を検査(string パス,SyntaxTree 構文木,SyntaxNode ルート,設定 設定値,List<違反>違反一覧){
        var 許可=new HashSet<string>(設定値.日本語命名の許可名);
        foreach(var ノード in ルート.DescendantNodes()){
            switch(ノード){
                case BaseTypeDeclarationSyntax 型:
                    名前を検査(パス,構文木,型.Identifier,false,許可,違反一覧);
                    break;
                case DelegateDeclarationSyntax 宣言されたデリゲート:
                    名前を検査(パス,構文木,宣言されたデリゲート.Identifier,false,許可,違反一覧);
                    break;
                case MethodDeclarationSyntax メソッド:
                    if(!メソッド.Modifiers.Any(項目=>項目.IsKind(SyntaxKind.OverrideKeyword))){
                        名前を検査(パス,構文木,メソッド.Identifier,false,許可,違反一覧);
                    }
                    break;
                case LocalFunctionStatementSyntax ローカル関数:
                    名前を検査(パス,構文木,ローカル関数.Identifier,false,許可,違反一覧);
                    break;
                case PropertyDeclarationSyntax プロパティ:
                    名前を検査(パス,構文木,プロパティ.Identifier,boolか(プロパティ.Type),許可,違反一覧);
                    break;
                case EnumMemberDeclarationSyntax 列挙値:
                    名前を検査(パス,構文木,列挙値.Identifier,false,許可,違反一覧);
                    break;
                case VariableDeclarationSyntax 宣言:
                    foreach(var 宣言子 in 宣言.Variables){
                        名前を検査(パス,構文木,宣言子.Identifier,boolか(宣言.Type),許可,違反一覧);
                    }
                    break;
                case ParameterSyntax パラメーター:
                    名前を検査(パス,構文木,パラメーター.Identifier,boolか(パラメーター.Type),許可,違反一覧);
                    break;
                case SingleVariableDesignationSyntax 変数指定:
                    名前を検査(パス,構文木,変数指定.Identifier,false,許可,違反一覧);
                    break;
                case ForEachStatementSyntax foreach文:
                    名前を検査(パス,構文木,foreach文.Identifier,false,許可,違反一覧);
                    break;
                case CatchDeclarationSyntax キャッチ宣言:
                    名前を検査(パス,構文木,キャッチ宣言.Identifier,false,許可,違反一覧);
                    break;
            }
        }
    }
    private static bool boolか(TypeSyntax?型){
        return 型 is PredefinedTypeSyntax 組み込み型&&組み込み型.Keyword.IsKind(SyntaxKind.BoolKeyword);
    }
    private static void 名前を検査(string パス,SyntaxTree 構文木,SyntaxToken 識別子,bool boolか,HashSet<string>許可,List<違反>違反一覧){
        var 名前=識別子.Text;
        if(名前.Length==0||名前=="_"||許可.Contains(名前)){
            return;
        }
        if(!名前.Any(日本語か)){
            違反一覧.Add(位置から違反を作る(パス,構文木,識別子.SpanStart,"NAM001","宣言する名前は日本語にします: "+名前));
        }else if(boolか&&!名前.EndsWith("か")){
            違反一覧.Add(位置から違反を作る(パス,構文木,識別子.SpanStart,"NAM002","bool を表す名前は「～か」にします: "+名前));
        }
    }
    private static bool 日本語か(char 値){
        return(値>='぀'&&値<='ヿ')||(値>='一'&&値<='鿿')||(値>='ｦ'&&値<='ﾟ');
    }
    private static 違反 位置から違反を作る(string パス,SyntaxTree 構文木,int 位置,string 規則,string 説明){
        var 行=構文木.GetLineSpan(new TextSpan(位置,0)).StartLinePosition;
        return new 違反(パス,行.Line+1,行.Character+1,規則,説明);
    }
}
