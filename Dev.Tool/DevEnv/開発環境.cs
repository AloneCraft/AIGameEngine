using System.Diagnostics;
using System.Text;
namespace Dev.Tool.DevEnv;
/// <summary>プロジェクト構成の検査（check）と、構成から作り直せるファイルの更新（sync）。
/// 作り直せるのは、台帳の slnx、Visual Studio の起動メニュー、VS Code の launch.json と tasks.json、各プロジェクトの launchSettings.json。</summary>
public static class 開発環境{
    public static IReadOnlyList<違反>検査(string ルート){
        var 設定値=設定.読み込む(ルート);
        var プロジェクト一覧=プロジェクト群.探す(ルート,設定値);
        var 違反一覧=new List<違反>();
        規則群.配置を検査(プロジェクト一覧,違反一覧);
        規則群.プロジェクトファイルを検査(ルート,プロジェクト一覧,設定値,違反一覧);
        規則群.共有プロジェクトを検査(ルート,プロジェクト一覧,設定値,違反一覧);
        規則群.パッケージを検査(ルート,違反一覧);
        規則群.ルート直下を検査(ルート,プロジェクト一覧,設定値,違反一覧);
        規則群.マシン固有パスを検査(ルート,設定値,違反一覧);
        ひな形.検査(ルート,設定値,違反一覧);
        foreach(var ファイル in 生成物.作る(ルート,設定値,プロジェクト一覧)){
            var フルパス=Path.Combine(ルート,ファイル.パス);
            if(!File.Exists(フルパス)){
                違反一覧.Add(new 違反(ファイル.パス,"DEV001","ありません。`DevEnv sync` で作ります。"));
            }else if(開発環境.読む(フルパス)!=ファイル.内容){
                違反一覧.Add(new 違反(ファイル.パス,"DEV001","現在のプロジェクト構成と合っていません。`DevEnv sync` で直します。"));
            }
        }
        return 違反一覧;
    }
    /// <summary>作り直したファイルのパス（ルートからの相対）を返す。内容が同じファイルは書き換えない。</summary>
    public static IReadOnlyList<string>同期(string ルート){
        var 設定値=設定.読み込む(ルート);
        var プロジェクト一覧=プロジェクト群.探す(ルート,設定値);
        var 変更=new List<string>();
        foreach(var ファイル in 生成物.作る(ルート,設定値,プロジェクト一覧)){
            var フルパス=Path.Combine(ルート,ファイル.パス);
            if(File.Exists(フルパス)&&開発環境.読む(フルパス)==ファイル.内容){
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(フルパス)!);
            File.WriteAllText(フルパス,ファイル.内容,new UTF8Encoding(false));
            変更.Add(ファイル.パス);
        }
        var 文書=ひな形.同期(ルート,設定値);
        if(文書 is not null){
            変更.Add(文書);
        }
        return 変更;
    }
    /// <summary>git のフック（.githooks）をこのクローンで有効にする。クローンし直したときに1回だけ行う。</summary>
    public static int フックを有効にする(string ルート,TextWriter 出力){
        var 情報=new ProcessStartInfo("git"){WorkingDirectory=ルート,RedirectStandardOutput=true,RedirectStandardError=true};
        情報.ArgumentList.Add("config");
        情報.ArgumentList.Add("core.hooksPath");
        情報.ArgumentList.Add(".githooks");
        using var プロセス=Process.Start(情報)!;
        プロセス.WaitForExit();
        if(プロセス.ExitCode!=0){
            出力.WriteLine("git config に失敗しました: "+プロセス.StandardError.ReadToEnd().Trim());
            return プロセス.ExitCode;
        }
        出力.WriteLine("git のフックを有効にしました（core.hooksPath = .githooks）。");
        return 0;
    }
    private static string 読む(string パス){
        return File.ReadAllText(パス).Replace("\r\n","\n");
    }
}
