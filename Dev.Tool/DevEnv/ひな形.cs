using System.Text;
namespace Dev.Tool.DevEnv;
/// <summary>SOLUTION_RULES.md の付録（ひな形）。実ファイルの中身をそのまま載せるので、手で直さなくても実ファイルと食い違わない。</summary>
internal static class ひな形{
    private const string 開始マーカー="<!-- BEGIN"+" templates: Dev.Tool の env sync が実ファイルから書き直します。手で直さないでください。 -->";
    private const string 終了マーカー="<!-- END"+" templates -->";
    /// <summary>付録のあるべき中身を載せた文書全体。マーカーが無いときは null。</summary>
    public static string?適用(string ルート,設定 設定値,string 文書){
        var 始まり=文書.IndexOf(開始マーカー,StringComparison.Ordinal);
        var 終わり=文書.LastIndexOf(終了マーカー,StringComparison.Ordinal);
        if(始まり<0||終わり<始まり){
            return null;
        }
        return 文書.Substring(0,始まり+開始マーカー.Length)+"\n\n"+ひな形.書き出す(ルート,設定値)+文書.Substring(終わり);
    }
    public static void 検査(string ルート,設定 設定値,List<違反>違反一覧){
        if(設定値.ひな形文書.Length==0){
            return;
        }
        var パス=Path.Combine(ルート,設定値.ひな形文書);
        if(!File.Exists(パス)){
            //文書は任意。コピーして作った新しいソリューションに文書が無くても、違反にしない
            return;
        }
        foreach(var ファイル in 設定値.ひな形ファイル.Where(項目=>!File.Exists(Path.Combine(ルート,項目)))){
            違反一覧.Add(new 違反(設定値.ひな形文書,"DEV009","付録に載せるファイルがありません: "+ファイル));
        }
        var 現在=File.ReadAllText(パス).Replace("\r\n","\n");
        var 期待値=ひな形.適用(ルート,設定値,現在);
        if(期待値 is null){
            違反一覧.Add(new 違反(設定値.ひな形文書,"DEV009","付録の開始・終了のマーカーがありません。"));
        }else if(期待値!=現在){
            違反一覧.Add(new 違反(設定値.ひな形文書,"DEV009","付録が実ファイルと合っていません。`DevEnv sync` で直します。"));
        }
    }
    /// <summary>書き直したときだけ、文書のパスを返す。</summary>
    public static string?同期(string ルート,設定 設定値){
        if(設定値.ひな形文書.Length==0){
            return null;
        }
        var パス=Path.Combine(ルート,設定値.ひな形文書);
        if(!File.Exists(パス)){
            return null;
        }
        var 現在=File.ReadAllText(パス).Replace("\r\n","\n");
        var 期待値=ひな形.適用(ルート,設定値,現在);
        if(期待値 is null||期待値==現在){
            return null;
        }
        File.WriteAllText(パス,期待値,new UTF8Encoding(false));
        return 設定値.ひな形文書;
    }
    private static string 書き出す(string ルート,設定 設定値){
        var ビルダー=new StringBuilder();
        foreach(var パス in 設定値.ひな形ファイル){
            var フルパス=Path.Combine(ルート,パス);
            if(!File.Exists(フルパス)){
                continue;
            }
            var テキスト=File.ReadAllText(フルパス).Replace("\r\n","\n");
            ビルダー.Append("#### `").Append(パス).Append("`\n\n");
            ビルダー.Append("````").Append(ひな形.言語(パス)).Append('\n');
            ビルダー.Append(テキスト);
            if(!テキスト.EndsWith('\n')){
                ビルダー.Append('\n');
            }
            ビルダー.Append("````\n\n");
        }
        return ビルダー.ToString();
    }
    private static string 言語(string パス){
        var 拡張子=Path.GetExtension(パス).ToLowerInvariant();
        switch(拡張子){
            case".cs":
                return"csharp";
            case".csproj":
            case".shproj":
            case".projitems":
            case".props":
            case".targets":
            case".slnx":
            case".config":
                return"xml";
            case".json":
                return"json";
            case".yml":
            case".yaml":
                return"yaml";
            case".md":
                return"markdown";
            case".editorconfig":
                return"ini";
            case"":
                return"sh";
        }
        return"text";
    }
}
