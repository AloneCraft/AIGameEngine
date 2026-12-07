using System.Xml.Linq;
namespace Dev.Tool.DevEnv;
internal static class プロジェクト群{
    public static List<プロジェクト項目>探す(string ルート,設定 設定値){
        var 結果=new List<プロジェクト項目>();
        foreach(var ファイル in ファイル走査.ファイル一覧(ルート,設定値.除外フォルダー)){
            var 拡張子=Path.GetExtension(ファイル);
            if(拡張子!=".csproj"&&拡張子!=".shproj"){
                continue;
            }
            var 相対=Path.GetRelativePath(ルート,ファイル).Replace('\\','/');
            var フォルダー=Path.GetDirectoryName(相対)!.Replace('\\','/');
            var 名前=Path.GetFileNameWithoutExtension(ファイル);
            結果.Add(new プロジェクト項目(名前,相対,フォルダー,プロジェクト群.役割を決める(名前,拡張子==".shproj",設定値),拡張子==".shproj"));
        }
        return 結果;
    }
    /// <summary>共有プロジェクトは Shared。それ以外は、名前の最後の区切りが接尾語に当たる役割。どれにも当たらなければ既定の役割（製品）。</summary>
    public static string 役割を決める(string 名前,bool 共有か,設定 設定値){
        if(共有か){
            return"Shared";
        }
        foreach(var 組 in 設定値.役割の接尾語){
            if(名前.EndsWith(組.Key,StringComparison.Ordinal)){
                return 組.Value;
            }
        }
        return 設定値.既定の役割;
    }
    /// <summary>Directory.Build.props のうち、条件なしで書かれた共通の値。</summary>
    public static Dictionary<string,string>共通の値(string ルート,設定 設定値){
        var 値一覧=new Dictionary<string,string>();
        var パス=Path.Combine(ルート,"Directory.Build.props");
        if(!File.Exists(パス)){
            return 値一覧;
        }
        var 文書=XDocument.Load(パス);
        foreach(var グループ in 文書.Descendants().Where(項目=>項目.Name.LocalName=="PropertyGroup"&&項目.Attribute("Condition")is null)){
            foreach(var 要素 in グループ.Elements()){
                if(設定値.共通プロパティ.Contains(要素.Name.LocalName)&&要素.Attribute("Condition")is null){
                    値一覧[要素.Name.LocalName]=要素.Value.Trim();
                }
            }
        }
        return 値一覧;
    }
    /// <summary>OutputType が Exe で、起動の対象にする役割のフォルダーにあるプロジェクト。</summary>
    public static bool 起動できるか(string ルート,プロジェクト項目 プロジェクト,設定 設定値){
        if(プロジェクト.共有か||!設定値.起動対象の役割.Contains(プロジェクト.役割)){
            return false;
        }
        var 文書=XDocument.Load(Path.Combine(ルート,プロジェクト.相対パス));
        var 出力種別=文書.Descendants().FirstOrDefault(項目=>項目.Name.LocalName=="OutputType");
        return 出力種別 is not null&&(出力種別.Value.Trim()=="Exe"||出力種別.Value.Trim()=="WinExe");
    }
    public static string 対象フレームワーク(string ルート,プロジェクト項目 プロジェクト,Dictionary<string,string>共通){
        var 文書=XDocument.Load(Path.Combine(ルート,プロジェクト.相対パス));
        var 自身=文書.Descendants().FirstOrDefault(項目=>項目.Name.LocalName=="TargetFramework");
        if(自身 is not null){
            return 自身.Value.Trim();
        }
        if(共通.TryGetValue("TargetFramework",out var 値)){
            return 値;
        }
        return"net10.0";
    }
}
