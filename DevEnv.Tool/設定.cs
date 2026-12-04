using System.Text.Json;
namespace DevEnv.Tool;
/// <summary>DevEnv.Tool/devenv.json の内容。役割は、フォルダーでなくプロジェクト名の最後の区切り（接尾語）で決める。。</summary>
public sealed class 設定{
    public string ソリューション{get;init;}="AIGameEngine.slnx";
    public IReadOnlyDictionary<string,string>役割の接尾語{get;init;}=new Dictionary<string,string>{{".Tests","Tests"},{".Kit","Tests"},{".Tool","tools"},{".Benchmark","Benchmark"},{".Sample","Samples"}};
    public string 既定の役割{get;init;}="AIGameEngine";
    public string 書式ツール{get;init;}="CodeStyle.Tool";
    public string 構成ツール{get;init;}="DevEnv.Tool";
    public IReadOnlyList<string>起動対象の役割{get;init;}=new List<string>{"AIGameEngine","Samples","Benchmark"};
    public IReadOnlyDictionary<string,string[]>起動引数{get;init;}=new Dictionary<string,string[]>();
    public IReadOnlyList<string>ルート直下の許可名{get;init;}=new List<string>();
    public IReadOnlyList<string>共通プロパティ{get;init;}=new List<string>{"TargetFramework","Nullable","ImplicitUsings","TreatWarningsAsErrors"};
    public IReadOnlyList<string>禁止プロパティ{get;init;}=new List<string>{"AssemblyName","RootNamespace"};
    public string ひな形文書{get;init;}="";
    public IReadOnlyList<string>ひな形ファイル{get;init;}=new List<string>();
    public IReadOnlyList<string>除外フォルダー{get;init;}=new List<string>{"bin","obj",".git",".vs","Work","TestResults","node_modules","BenchmarkDotNet.Artifacts"};
    public IReadOnlyDictionary<string,プロジェクト別設定>プロジェクト別{get;init;}=new Dictionary<string,プロジェクト別設定>();
    public IReadOnlyList<台帳の追加項目>台帳の追加{get;init;}=new List<台帳の追加項目>();
    /// <summary>DEV004 の例外として VersionOverride を許す参照。名指しした組だけを許し、Version 属性はどの組でも許さない。</summary>
    public IReadOnlyList<版の上書きの例外>版の上書きの例外{get;init;}=new List<版の上書きの例外>();
    /// <summary>VS Code の launch.json に、プロジェクトごとの構成の後ろへそのまま足す構成。</summary>
    public IReadOnlyList<JsonElement>追加の起動構成{get;init;}=new List<JsonElement>();
    /// <summary>VS Code の tasks.json に、既定のタスクの後ろへそのまま足すタスク。</summary>
    public IReadOnlyList<JsonElement>追加のタスク{get;init;}=new List<JsonElement>();
    /// <summary>Visual Studio の slnLaunch に、プロジェクトごとの項目の後ろへそのまま足す項目。</summary>
    public IReadOnlyList<JsonElement>追加の複数起動{get;init;}=new List<JsonElement>();
    public プロジェクト別設定?別設定(string プロジェクト名){
        if(this.プロジェクト別.TryGetValue(プロジェクト名,out var 値)){
            return 値;
        }
        return null;
    }
    public static 設定 読み込む(string ルート){
        var パス=Path.Combine(ルート,"DevEnv.Tool","devenv.json");
        if(!File.Exists(パス)){
            return new 設定();
        }
        var オプション=new JsonSerializerOptions{PropertyNameCaseInsensitive=true,ReadCommentHandling=JsonCommentHandling.Skip};
        var 設定値=JsonSerializer.Deserialize<設定>(File.ReadAllText(パス),オプション);
        if(設定値 is null){
            return new 設定();
        }
        return 設定値;
    }
}
