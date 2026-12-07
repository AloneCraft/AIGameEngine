using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
namespace Dev.Tool.DevEnv;
internal sealed record 生成ファイル(string パス,string 内容);
/// <summary>ディスク上のプロジェクトから作り直せるファイル（台帳 slnx、起動メニュー、VS Code の設定）の、あるべき中身。</summary>
internal static class 生成物{
    public static List<生成ファイル>作る(string ルート,設定 設定値,List<プロジェクト項目>プロジェクト一覧){
        var 共通=プロジェクト群.共通の値(ルート,設定値);
        var 起動可能=new List<プロジェクト項目>();
        foreach(var 役割 in 設定値.起動対象の役割){
            foreach(var プロジェクト in プロジェクト一覧.Where(項目=>項目.役割==役割).OrderBy(項目=>項目.相対パス,StringComparer.Ordinal)){
                if(プロジェクト群.起動できるか(ルート,プロジェクト,設定値)){
                    起動可能.Add(プロジェクト);
                }
            }
        }
        var 結果=new List<生成ファイル>();
        結果.Add(new 生成ファイル(設定値.ソリューション,生成物.台帳を作る(設定値,プロジェクト一覧)));
        結果.Add(new 生成ファイル(Path.GetFileNameWithoutExtension(設定値.ソリューション)+".slnLaunch",生成物.複数起動設定(設定値,起動可能)));
        結果.Add(new 生成ファイル(".vscode/launch.json",生成物.VSCode起動設定(ルート,設定値,起動可能,共通)));
        結果.Add(new 生成ファイル(".vscode/tasks.json",生成物.VSCodeタスク(設定値,起動可能)));
        foreach(var プロジェクト in 起動可能){
            結果.Add(new 生成ファイル(プロジェクト.相対フォルダー+"/Properties/launchSettings.json",生成物.起動設定(設定値,プロジェクト)));
        }
        return 結果;
    }
    /// <summary>フォルダーは作らず、プロジェクトだけをプロジェクト名の順に並べる（AIGameEngine.Core が AIGameEngine.Core.Tests より先になる）。
    /// devenv.json の 台帳の追加 は、その後ろに書いた順で並べる。</summary>
    private static string 台帳を作る(設定 設定値,List<プロジェクト項目>プロジェクト一覧){
        var ビルダー=new StringBuilder();
        ビルダー.Append("<Solution>\n");
        foreach(var プロジェクト in プロジェクト一覧.OrderBy(項目=>項目.名前,StringComparer.Ordinal)){
            var プラットフォーム=設定値.別設定(プロジェクト.名前)?.台帳のプラットフォーム;
            if(プラットフォーム is null){
                ビルダー.Append("  <Project Path=\"").Append(プロジェクト.相対パス).Append("\" />\n");
            }else{
                ビルダー.Append("  <Project Path=\"").Append(プロジェクト.相対パス).Append("\">\n");
                ビルダー.Append("    <Platform Project=\"").Append(プラットフォーム).Append("\" />\n");
                ビルダー.Append("  </Project>\n");
            }
        }
        foreach(var 追加 in 設定値.台帳の追加){
            if(追加.ビルドするか){
                ビルダー.Append("  <Project Path=\"").Append(追加.パス).Append("\" />\n");
            }else{
                ビルダー.Append("  <Project Path=\"").Append(追加.パス).Append("\">\n");
                ビルダー.Append("    <Build Project=\"false\" />\n");
                ビルダー.Append("  </Project>\n");
            }
        }
        ビルダー.Append("</Solution>\n");
        return ビルダー.ToString();
    }
    /// <summary>Visual Studio の「複数のスタートアップ プロジェクト」。区切りは Visual Studio が書く形式（\）に合わせる。</summary>
    private static string 複数起動設定(設定 設定値,List<プロジェクト項目>起動可能){
        return 生成物.JSONにする(ライター=>{
            ライター.WriteStartArray();
            foreach(var プロジェクト in 起動可能){
                ライター.WriteStartObject();
                ライター.WriteString("Name",プロジェクト.名前);
                ライター.WriteStartArray("Projects");
                ライター.WriteStartObject();
                ライター.WriteString("Path",プロジェクト.相対パス.Replace('/','\\'));
                ライター.WriteString("Action","Start");
                ライター.WriteString("DebugTarget",プロジェクト.名前);
                ライター.WriteEndObject();
                ライター.WriteEndArray();
                ライター.WriteEndObject();
            }
            foreach(var 追加 in 設定値.追加の複数起動){
                追加.WriteTo(ライター);
            }
            ライター.WriteEndArray();
        });
    }
    private static string VSCode起動設定(string ルート,設定 設定値,List<プロジェクト項目>起動可能,Dictionary<string,string>共通){
        return 生成物.JSONにする(ライター=>{
            ライター.WriteStartObject();
            ライター.WriteString("version","0.2.0");
            ライター.WriteStartArray("configurations");
            var 順番=1;
            foreach(var プロジェクト in 起動可能){
                var フレームワーク=プロジェクト群.対象フレームワーク(ルート,プロジェクト,共通);
                ライター.WriteStartObject();
                ライター.WriteString("name",プロジェクト.名前);
                ライター.WriteString("type","coreclr");
                ライター.WriteString("request","launch");
                ライター.WriteString("preLaunchTask","build "+プロジェクト.名前);
                var 起動ファイル=設定値.別設定(プロジェクト.名前)?.起動ファイル;
                if(起動ファイル is null){
                    起動ファイル="bin/Debug/"+フレームワーク+"/"+プロジェクト.名前+".dll";
                }
                ライター.WriteString("program","${workspaceFolder}/"+プロジェクト.相対フォルダー+"/"+起動ファイル);
                ライター.WriteStartArray("args");
                foreach(var 引数値 in 生成物.引数一覧(設定値,プロジェクト)){
                    ライター.WriteStringValue(引数値);
                }
                ライター.WriteEndArray();
                ライター.WriteString("cwd","${workspaceFolder}/"+プロジェクト.相対フォルダー);
                ライター.WriteString("console","integratedTerminal");
                ライター.WriteStartObject("presentation");
                ライター.WriteNumber("order",順番);
                ライター.WriteEndObject();
                ライター.WriteEndObject();
                順番++;
            }
            foreach(var 追加 in 設定値.追加の起動構成){
                追加.WriteTo(ライター);
            }
            ライター.WriteEndArray();
            ライター.WriteEndObject();
        });
    }
    private static string VSCodeタスク(設定 設定値,List<プロジェクト項目>起動可能){
        return 生成物.JSONにする(ライター=>{
            ライター.WriteStartObject();
            ライター.WriteString("version","2.0.0");
            ライター.WriteStartArray("tasks");
            foreach(var プロジェクト in 起動可能){
                生成物.タスク(ライター,"build "+プロジェクト.名前,"build",new[]{"${workspaceFolder}/"+プロジェクト.相対パス,"-c","Debug"},"$msCompile");
            }
            生成物.タスク(ライター,"テスト","test",new[]{"${workspaceFolder}/"+設定値.ソリューション,"--settings","${workspaceFolder}/test.runsettings"},"$msCompile");
            生成物.タスク(ライター,"書式を検査","run",new[]{"--project","${workspaceFolder}/"+設定値.書式ツール,"--","style","check"},null);
            生成物.タスク(ライター,"書式を整形","run",new[]{"--project","${workspaceFolder}/"+設定値.書式ツール,"--","style","fix"},null);
            生成物.タスク(ライター,"開発環境を検査","run",new[]{"--project","${workspaceFolder}/"+設定値.構成ツール,"--","env","check"},null);
            生成物.タスク(ライター,"開発環境を同期","run",new[]{"--project","${workspaceFolder}/"+設定値.構成ツール,"--","env","sync"},null);
            foreach(var 追加 in 設定値.追加のタスク){
                追加.WriteTo(ライター);
            }
            ライター.WriteEndArray();
            ライター.WriteEndObject();
        });
    }
    private static void タスク(Utf8JsonWriter ライター,string ラベル,string コマンド,string[]引数一覧,string?問題マッチャー){
        ライター.WriteStartObject();
        ライター.WriteString("label",ラベル);
        ライター.WriteString("type","process");
        ライター.WriteString("command","dotnet");
        ライター.WriteStartArray("args");
        ライター.WriteStringValue(コマンド);
        foreach(var 引数値 in 引数一覧){
            ライター.WriteStringValue(引数値);
        }
        ライター.WriteEndArray();
        if(問題マッチャー is not null){
            ライター.WriteString("problemMatcher",問題マッチャー);
        }else{
            ライター.WriteStartArray("problemMatcher");
            ライター.WriteEndArray();
        }
        ライター.WriteEndObject();
    }
    private static string 起動設定(設定 設定値,プロジェクト項目 プロジェクト){
        return 生成物.JSONにする(ライター=>{
            ライター.WriteStartObject();
            ライター.WriteStartObject("profiles");
            ライター.WriteStartObject(プロジェクト.名前);
            ライター.WriteString("commandName","Project");
            var 引数一覧=生成物.引数一覧(設定値,プロジェクト);
            if(引数一覧.Length>0){
                ライター.WriteString("commandLineArgs",string.Join(" ",引数一覧));
            }
            ライター.WriteEndObject();
            var 別設定=設定値.別設定(プロジェクト.名前);
            if(別設定 is not null){
                foreach(var 組 in 別設定.追加の起動プロファイル){
                    ライター.WritePropertyName(組.Key);
                    組.Value.WriteTo(ライター);
                }
            }
            ライター.WriteEndObject();
            ライター.WriteEndObject();
        });
    }
    private static string[]引数一覧(設定 設定値,プロジェクト項目 プロジェクト){
        if(設定値.起動引数.TryGetValue(プロジェクト.名前,out var 引数一覧)){
            return 引数一覧;
        }
        return Array.Empty<string>();
    }
    private static string JSONにする(Action<Utf8JsonWriter>書き込み処理){
        using var ストリーム=new MemoryStream();
        var オプション=new JsonWriterOptions{Indented=true,IndentSize=2,NewLine="\n",Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
        using(var ライター=new Utf8JsonWriter(ストリーム,オプション)){
            書き込み処理(ライター);
        }
        return Encoding.UTF8.GetString(ストリーム.ToArray())+"\n";
    }
}
