using System.Text.RegularExpressions;
using System.Xml.Linq;
namespace Dev.Tool.DevEnv;
/// <summary>プロジェクト構成の検査（DEV002〜DEV008）。自動では直さず、違反として報告する。</summary>
internal static class 規則群{
    private static readonly Regex ドライブ文字=new(@"(?<![A-Za-z0-9])[A-Za-z]:[\\/]");
    private static readonly HashSet<string>マシン固有パスの拡張子=new(StringComparer.OrdinalIgnoreCase){
        ".cs",".csproj",".shproj",".projitems",".props",".targets",".json",".yml",".yaml",".sh",".runsettings",".slnx",".config"
    };
    /// <summary>プロジェクトは、ルート直下の <名前>/<名前>.csproj の形に置き（フラット）、入れ子にしない。役割はフォルダーでなく名前の接尾語で表す。</summary>
    public static void 配置を検査(List<プロジェクト項目>プロジェクト一覧,List<違反>違反一覧){
        foreach(var プロジェクト in プロジェクト一覧){
            var 部分=プロジェクト.相対パス.Split('/');
            if(部分.Length!=2||部分[0]!=プロジェクト.名前){
                違反一覧.Add(new 違反(プロジェクト.相対パス,"DEV002","プロジェクトは、ルート直下の <プロジェクト名>/<プロジェクト名>.csproj の形に置きます（役割のフォルダーは作りません）。"));
            }
            foreach(var 他 in プロジェクト一覧){
                if(他!=プロジェクト&&プロジェクト.相対フォルダー.StartsWith(他.相対フォルダー+"/",StringComparison.Ordinal)){
                    違反一覧.Add(new 違反(プロジェクト.相対パス,"DEV003",他.相対パス+" のフォルダーの中にあります。プロジェクトを入れ子にしません。"));
                }
            }
        }
    }
    /// <summary>csproj に書いてはいけないもの（AssemblyName など、版付きの参照、絶対パス、\ 区切り、共通設定と同じ値）。</summary>
    public static void プロジェクトファイルを検査(string ルート,List<プロジェクト項目>プロジェクト一覧,設定 設定値,List<違反>違反一覧){
        var 共通=プロジェクト群.共通の値(ルート,設定値);
        foreach(var プロジェクト in プロジェクト一覧.Where(項目=>!項目.共有か)){
            var フルパス=Path.Combine(ルート,プロジェクト.相対パス);
            var 文書=XDocument.Load(フルパス);
            var 共有取り込み数=0;
            foreach(var 要素 in 文書.Descendants()){
                var 名前=要素.Name.LocalName;
                if(設定値.禁止プロパティ.Contains(名前)){
                    違反一覧.Add(new 違反(プロジェクト.相対パス,"DEV004",名前+" は書きません（ファイル名がそのまま使われます）。"));
                }
                var 例外の上書きか=要素.Attribute("Version")is null&&要素.Element("Version")is null&&要素.Attribute("VersionOverride")is not null&&
                    設定値.版の上書きの例外.Any(例外=>例外.プロジェクト==プロジェクト.名前&&例外.パッケージ==(string?)要素.Attribute("Include")&&例外.理由.Trim().Length>0);
                if(名前=="PackageReference"&&!例外の上書きか&&(要素.Attribute("Version")is not null||要素.Attribute("VersionOverride")is not null||要素.Element("Version")is not null)){
                    違反一覧.Add(new 違反(プロジェクト.相対パス,"DEV004","PackageReference に版を書きません。版は Directory.Packages.props に書きます。"));
                }
                if(要素.Parent is not null&&要素.Parent.Name.LocalName=="PropertyGroup"&&共通.TryGetValue(名前,out var 共通値)&&要素.Value.Trim()==共通値){
                    違反一覧.Add(new 違反(プロジェクト.相対パス,"DEV004",名前+" は Directory.Build.props と同じ値（"+共通値+"）なので書きません。"));
                }
                foreach(var 属性 in 要素.Attributes()){
                    if(属性.Value.Contains('\\')){
                        違反一覧.Add(new 違反(プロジェクト.相対パス,"DEV004","パスの区切りは / にします（\\ は使いません）: "+属性.Value));
                    }
                    if(ドライブ文字.IsMatch(属性.Value)){
                        違反一覧.Add(new 違反(プロジェクト.相対パス,"DEV004","ドライブ文字付きの絶対パスは書きません: "+属性.Value));
                    }
                }
                if(名前=="Import"&&(string?)要素.Attribute("Label")=="Shared"){
                    共有取り込み数++;
                    var 対象物=(string?)要素.Attribute("Project")??"";
                    if(!File.Exists(Path.Combine(Path.GetDirectoryName(フルパス)!,対象物))){
                        違反一覧.Add(new 違反(プロジェクト.相対パス,"DEV005","共有プロジェクトの取り込み先が見つかりません: "+対象物));
                    }
                }
            }
            if(共有取り込み数>1){
                違反一覧.Add(new 違反(プロジェクト.相対パス,"DEV005","共有プロジェクトの取り込み（Label=\"Shared\"）は1本だけにします。複数あるときは、まとめる .projitems を作ります。"));
            }
        }
    }
    /// <summary>共有プロジェクトは .shproj と .projitems を対にし、GUID をそろえ、ファイルを1つずつ載せる。</summary>
    public static void 共有プロジェクトを検査(string ルート,List<プロジェクト項目>プロジェクト一覧,設定 設定値,List<違反>違反一覧){
        foreach(var プロジェクト in プロジェクト一覧.Where(項目=>項目.共有か)){
            var フォルダー=Path.Combine(ルート,プロジェクト.相対フォルダー.Replace('/',Path.DirectorySeparatorChar));
            var projitemsパス=Path.Combine(フォルダー,プロジェクト.名前+".projitems");
            if(!File.Exists(projitemsパス)){
                違反一覧.Add(new 違反(プロジェクト.相対パス,"DEV005",プロジェクト.名前+".projitems が同じフォルダーにありません。"));
                continue;
            }
            var 共有プロジェクト文書=XDocument.Load(Path.Combine(ルート,プロジェクト.相対パス));
            var 共有項目文書=XDocument.Load(projitemsパス);
            var プロジェクトGUID=共有プロジェクト文書.Descendants().FirstOrDefault(項目=>項目.Name.LocalName=="ProjectGuid")?.Value.Trim();
            var 共有GUID=共有項目文書.Descendants().FirstOrDefault(項目=>項目.Name.LocalName=="SharedGUID")?.Value.Trim();
            if(!string.Equals(プロジェクトGUID,共有GUID,StringComparison.OrdinalIgnoreCase)){
                違反一覧.Add(new 違反(プロジェクト.相対パス,"DEV005","ProjectGuid と、projitems の SharedGUID が一致しません。"));
            }
            var 取り込み=共有プロジェクト文書.Descendants().FirstOrDefault(項目=>項目.Name.LocalName=="Import"&&(string?)項目.Attribute("Label")=="Shared");
            if(取り込み is null||(string?)取り込み.Attribute("Project")!=プロジェクト.名前+".projitems"){
                違反一覧.Add(new 違反(プロジェクト.相対パス,"DEV005","Label=\"Shared\" の Import が "+プロジェクト.名前+".projitems を指していません。"));
            }
            var 載っているもの=共有項目文書.Descendants().Where(項目=>項目.Name.LocalName=="Compile").Select(項目=>((string?)項目.Attribute("Include")??"").Replace("$(MSBuildThisFileDirectory)","").Replace('\\','/')).ToList();
            foreach(var 名前 in 載っているもの){
                if(!File.Exists(Path.Combine(フォルダー,名前))){
                    違反一覧.Add(new 違反(プロジェクト.相対フォルダー+"/"+プロジェクト.名前+".projitems","DEV005","載っているファイルがありません: "+名前));
                }
            }
            foreach(var ファイル in ファイル走査.ファイル一覧(フォルダー,設定値.除外フォルダー).Where(項目=>項目.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))){
                var 相対=Path.GetRelativePath(フォルダー,ファイル).Replace('\\','/');
                if(!載っているもの.Contains(相対)){
                    違反一覧.Add(new 違反(プロジェクト.相対フォルダー+"/"+相対,"DEV005","projitems に載っていません。共有プロジェクトのファイルは1つずつ載せます。"));
                }
            }
        }
    }
    /// <summary>パッケージの版は Directory.Packages.props だけに書き、浮動版（*）を使わない。</summary>
    public static void パッケージを検査(string ルート,List<違反>違反一覧){
        var パス=Path.Combine(ルート,"Directory.Packages.props");
        if(!File.Exists(パス)){
            違反一覧.Add(new 違反("Directory.Packages.props","DEV006","パッケージの版を1か所で管理する Directory.Packages.props がありません。"));
            return;
        }
        foreach(var 要素 in XDocument.Load(パス).Descendants().Where(項目=>項目.Name.LocalName=="PackageVersion")){
            var 版=(string?)要素.Attribute("Version")??"";
            if(版.Contains('*')){
                違反一覧.Add(new 違反("Directory.Packages.props","DEV006","浮動版は使いません: "+(string?)要素.Attribute("Include")+" "+版));
            }
        }
    }
    /// <summary>ルート直下に置いてよいものを決める（プロジェクトのフォルダーは自動で許可）。ログ・画像・メモなどで散らからないようにする。</summary>
    public static void ルート直下を検査(string ルート,List<プロジェクト項目>プロジェクト一覧,設定 設定値,List<違反>違反一覧){
        var プロジェクトのフォルダー=プロジェクト一覧.Select(項目=>項目.相対パス.Split('/')[0]).ToHashSet();
        foreach(var 項目 in Directory.EnumerateFileSystemEntries(ルート).OrderBy(項目=>項目,StringComparer.Ordinal)){
            var 名前=Path.GetFileName(項目);
            if(!設定値.ルート直下の許可名.Contains(名前)&&!プロジェクトのフォルダー.Contains(名前)){
                違反一覧.Add(new 違反(名前,"DEV007","ルート直下に置いてよい名前ではありません。置き場所を決めるか、Dev.Tool/devenv.json の ルート直下の許可名 に足します（プロジェクトのフォルダーは自動で許可されます）。"));
            }
        }
    }
    /// <summary>設定・ソースにドライブ文字付きのパスを書かない（マシンごとに変わるため）。文書（.md）は対象外。</summary>
    public static void マシン固有パスを検査(string ルート,設定 設定値,List<違反>違反一覧){
        foreach(var ファイル in ファイル走査.ファイル一覧(ルート,設定値.除外フォルダー)){
            var 拡張子=Path.GetExtension(ファイル);
            var 名前=Path.GetFileName(ファイル);
            if(!マシン固有パスの拡張子.Contains(拡張子)&&名前!="commit-msg"&&名前!="pre-commit"){
                continue;
            }
            var 行一覧=File.ReadAllLines(ファイル);
            for(var 番号=0;番号<行一覧.Length;番号++){
                if(ドライブ文字.IsMatch(行一覧[番号])){
                    var 相対=Path.GetRelativePath(ルート,ファイル).Replace('\\','/');
                    違反一覧.Add(new 違反(相対+":"+(番号+1),"DEV008","ドライブ文字付きのパスは書きません。相対パスか環境変数にします。"));
                    break;
                }
            }
        }
    }
}
