using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
namespace Dev.Tool.CodeStyle;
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
    /// <summary>
    /// 試験の対象の型を探すプロジェクト。試験プロジェクトの名前から <c>.Tests</c> を除いたプロジェクトと、その csproj が
    /// 参照（ProjectReference）・共有プロジェクトの取り込み（Import）・ソースの取り込み（Compile Include）をしているプロジェクト。
    /// </summary>
    public IReadOnlyList<string>試験の対象のプロジェクト(プロジェクト情報 試験){
        var 結果=new List<string>{試験.名前.Substring(0,試験.名前.Length-".Tests".Length)};
        var ファイル=Path.Combine(試験.フォルダー絶対パス,試験.名前+".csproj");
        if(!File.Exists(ファイル)){
            return 結果;
        }
        System.Xml.Linq.XDocument 文書;
        try{
            文書=System.Xml.Linq.XDocument.Load(ファイル);
        }catch(System.Xml.XmlException){
            return 結果;
        }
        var パス一覧=new List<string>();
        foreach(var 要素 in 文書.Descendants()){
            string?値=null;
            if(要素.Name.LocalName is"ProjectReference"or"Compile"){
                値=(string?)要素.Attribute("Include");
            }else if(要素.Name.LocalName=="Import"&&(string?)要素.Attribute("Label")=="Shared"){
                値=(string?)要素.Attribute("Project");
            }
            if(値 is null){
                continue;
            }
            foreach(var 項目 in 値.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
                if(項目.Contains("$(")){
                    continue;
                }
                // ワイルドカードの前までをフォルダーとして扱う。
                var 星=項目.IndexOf('*');
                string 相対;
                if(星>=0){
                    相対=項目.Substring(0,星)+"x";
                }else{
                    相対=項目;
                }
                パス一覧.Add(Path.GetFullPath(Path.Combine(試験.フォルダー絶対パス,相対)));
            }
        }
        foreach(var パス in パス一覧){
            if(this.所属プロジェクト(パス)is{}先&&先.名前!=試験.名前&&!結果.Contains(先.名前)){
                結果.Add(先.名前);
            }
        }
        return 結果;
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
