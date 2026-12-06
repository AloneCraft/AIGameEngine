using System.Text.Json;
namespace CodeStyle.Tool;
/// <summary>CodeStyle.Tool/codestyle.json の内容。ファイルが無いときは既定値を使う。</summary>
public sealed class 設定{
    public IReadOnlyList<string>日本語命名の対象外プロジェクト{get;init;}=new List<string>();
    public IReadOnlyList<string>日本語命名の許可名{get;init;}=new List<string>{"Program","Main","args"};
    public IReadOnlyList<string>試験分類{get;init;}=new List<string>{"Unit","Integration","External"};
    /// <summary>プロジェクト名と置き場所から決まる名前空間（SYN010）の、名指しの例外。</summary>
    public IReadOnlyList<名前空間の例外>名前空間の例外{get;init;}=new List<名前空間の例外>();
    /// <summary>除外フォルダーの中にあっても、試験の対象の型を探す先に加えるプロジェクト（ルートからの相対パス）。書式の検査はしない。</summary>
    public IReadOnlyList<string>試験の対象に加えるプロジェクト{get;init;}=new List<string>();
    public IReadOnlyList<string>除外フォルダー{get;init;}=new List<string>{"bin","obj",".git",".vs","Work","TestResults","node_modules","BenchmarkDotNet.Artifacts"};
    public static 設定 読み込む(string ルート){
        var パス=Path.Combine(ルート,"CodeStyle.Tool","codestyle.json");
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
/// <summary>決まった名前空間と違う名前を許す組。理由は文書の代わりに設定へ残す。</summary>
public sealed class 名前空間の例外{
    public string プロジェクト{get;init;}="";
    public IReadOnlyList<string>名前空間{get;init;}=new List<string>();
    public string 理由{get;init;}="";
}
