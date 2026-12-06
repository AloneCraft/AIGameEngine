using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
namespace CodeStyle.Tool;
public sealed record プロジェクト情報(string 名前,string フォルダー絶対パス,string 相対フォルダー,bool 共有か);
public sealed class プロジェクト目録{
    private readonly 設定 設定値;
    private readonly Dictionary<string,CompilationUnitSyntax>解析済み=new();
    private プロジェクト目録(string ルート,IReadOnlyList<プロジェクト情報>プロジェクト一覧,設定 設定値){
        this.ルート=ルート;
        this.プロジェクト一覧=プロジェクト一覧;
        this.設定値=設定値;
    }
    public string ルート{get;}
    public IReadOnlyList<プロジェクト情報>プロジェクト一覧{get;}
    public static プロジェクト目録 読み込む(string ルート,設定 設定値){
        var プロジェクト一覧=new List<プロジェクト情報>();
        foreach(var ファイル in ファイル走査.ファイル一覧(ルート,設定値.除外フォルダー)){
            var 拡張子=Path.GetExtension(ファイル);
            if(拡張子!=".csproj"&&拡張子!=".shproj"){
                continue;
            }
            var フォルダー=Path.GetDirectoryName(ファイル)!;
            var 相対=Path.GetRelativePath(ルート,フォルダー).Replace('\\','/');
            プロジェクト一覧.Add(new プロジェクト情報(Path.GetFileNameWithoutExtension(ファイル),フォルダー,相対,拡張子==".shproj"));
        }
        foreach(var 相対パス in 設定値.試験の対象に加えるプロジェクト){
            var ファイル=Path.GetFullPath(Path.Combine(ルート,相対パス));
            if(!File.Exists(ファイル)){
                throw new InvalidOperationException("試験の対象に加えるプロジェクトが見つかりません: "+相対パス);
            }
            var フォルダー=Path.GetDirectoryName(ファイル)!;
            プロジェクト一覧.Add(new プロジェクト情報(Path.GetFileNameWithoutExtension(ファイル),フォルダー,Path.GetRelativePath(ルート,フォルダー).Replace('\\','/'),Path.GetExtension(ファイル)==".shproj"));
        }
        return new プロジェクト目録(ルート,プロジェクト一覧,設定値);
    }
    /// <summary>ルートからの相対パス（区切りは /）。</summary>
    public string 相対パス化(string フルパス){
        return Path.GetRelativePath(this.ルート,フルパス).Replace('\\','/');
    }
    /// <summary>いちばん近い上の階層のプロジェクト。</summary>
    public プロジェクト情報?所属プロジェクト(string フルパス){
        プロジェクト情報?最良=null;
        var 正規化=Path.GetFullPath(フルパス);
        foreach(var プロジェクト in this.プロジェクト一覧){
            var 接頭辞=プロジェクト.フォルダー絶対パス+Path.DirectorySeparatorChar;
            if(!正規化.StartsWith(接頭辞,StringComparison.OrdinalIgnoreCase)){
                continue;
            }
            if(最良 is null||プロジェクト.フォルダー絶対パス.Length>最良.フォルダー絶対パス.Length){
                最良=プロジェクト;
            }
        }
        return 最良;
    }
    /// <summary>最上位の型だけが対象。</summary>
    public TypeDeclarationSyntax?型を探す(IReadOnlyCollection<string>プロジェクト名一覧,string 型名){
        foreach(var プロジェクト in this.プロジェクト一覧){
            if(!プロジェクト名一覧.Contains(プロジェクト.名前)){
                continue;
            }
            foreach(var ファイル in ファイル走査.ファイル一覧(プロジェクト.フォルダー絶対パス,this.設定値.除外フォルダー)){
                if(!ファイル.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){
                    continue;
                }
                var ルート=this.構文解析(ファイル);
                var 見つけた型=ルート.DescendantNodes(ノード=>ノード is CompilationUnitSyntax||ノード is BaseNamespaceDeclarationSyntax)
                    .OfType<TypeDeclarationSyntax>()
                    .FirstOrDefault(項目=>項目.Identifier.Text==型名);
                if(見つけた型 is not null){
                    return 見つけた型;
                }
            }
        }
        return null;
    }
    private CompilationUnitSyntax 構文解析(string ファイル){
        if(!this.解析済み.TryGetValue(ファイル,out var ルート)){
            var 構文木=CSharpSyntaxTree.ParseText(File.ReadAllText(ファイル),new CSharpParseOptions(LanguageVersion.Preview));
            ルート=(CompilationUnitSyntax)構文木.GetRoot();
            this.解析済み[ファイル]=ルート;
        }
        return ルート;
    }
}
