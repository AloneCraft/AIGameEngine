using System.Text;
namespace Dev.Tool.CodeStyle;
/// <summary>リポジトリ全体に対して、書式の検査（check）または自動整形（fix）を行う。</summary>
public static class 実行器{
    public const string ルート目印="AIGameEngine.slnx";
    /// <summary>開始位置から上へたどって、目印のファイル（AIGameEngine.slnx）があるフォルダーを返す。</summary>
    public static string?ルートを探す(string?開始位置){
        var フォルダー=new DirectoryInfo(開始位置??Directory.GetCurrentDirectory());
        while(フォルダー is not null){
            if(File.Exists(Path.Combine(フォルダー.FullName,ルート目印))){
                return フォルダー.FullName;
            }
            フォルダー=フォルダー.Parent;
        }
        return null;
    }
    /// <summary>違反が残っていなければ 0、あれば 1 を返す。fix のときは直せるものを書き換える。</summary>
    public static int 実行(string ルート,bool 整形するか,TextWriter 出力){
        var 設定値=設定.読み込む(ルート);
        var 目録=プロジェクト目録.読み込む(ルート,設定値);
        var 違反一覧=new List<違反>();
        var 変更=0;
        foreach(var ファイル in ファイル走査.ファイル一覧(ルート,設定値.除外フォルダー)){
            if(!整形器.テキストファイルか(ファイル)||生成物か(ファイル)){
                continue;
            }
            var 相対=目録.相対パス化(ファイル);
            var 元=new UTF8Encoding(false).GetString(File.ReadAllBytes(ファイル));
            整形結果 結果;
            try{
                結果=整形器.整形(相対,元);
            }catch(InvalidOperationException 例外){
                違反一覧.Add(new 違反(相対,1,1,"FMT900",例外.Message));
                continue;
            }
            if(結果.テキスト!=元){
                if(整形するか){
                    File.WriteAllText(ファイル,結果.テキスト,new UTF8Encoding(false));
                    変更++;
                    出力.WriteLine("整形しました: "+相対);
                }else{
                    違反一覧.AddRange(結果.直した所);
                }
            }
            違反一覧.AddRange(結果.残り);
            if(ファイル.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){
                違反一覧.AddRange(構文規則.検査(ファイル,結果.テキスト,目録,設定値));
            }
        }
        foreach(var 違反 in 違反一覧.OrderBy(項目=>項目.パス,StringComparer.Ordinal).ThenBy(項目=>項目.行番号).ThenBy(項目=>項目.列)){
            出力.WriteLine(違反);
        }
        if(整形するか){
            出力.WriteLine("整形したファイル: "+変更+" 件");
        }
        出力.WriteLine("残っている違反: "+違反一覧.Count+" 件");
        if(違反一覧.Count==0){
            return 0;
        }
        return 1;
    }
    private static bool 生成物か(string ファイル){
        return ファイル.EndsWith(".g.cs",StringComparison.OrdinalIgnoreCase)||ファイル.EndsWith(".Designer.cs",StringComparison.OrdinalIgnoreCase);
    }
}
