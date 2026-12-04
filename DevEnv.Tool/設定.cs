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
