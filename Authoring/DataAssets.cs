using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

public sealed partial class GameWorkspace {
    /// <summary>ゲームの素材のうち、JSON で書くデータ（演出、動きの表、状態の木など）の一覧。</summary>
    public string[] DataAssets(string Game){
        var Root=this.GameDirectory(Game);
        var Assets=Path.Combine(Root,"Assets");
        if(!Directory.Exists(Assets)){return [];}
        return Directory.EnumerateFiles(Assets,"*.json",SearchOption.AllDirectories)
            .Select(Item=>Path.GetRelativePath(Root,Item).Replace('\\','/')).Order(StringComparer.Ordinal).ToArray();
    }

    public JsonNode ReadDataAsset(string Game,string Relative)=>
        JsonNode.Parse(File.ReadAllText(this.DataAssetPath(Game,Relative)))??throw new InvalidDataException("素材が空です。");

    public void SaveDataAsset(string Game,string Relative,JsonNode Data){
        var PathName=this.DataAssetPath(Game,Relative);
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        var Text=Data.ToJsonString(new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        File.WriteAllText(PathName,Text+"\n",new UTF8Encoding(false));
    }

    private string DataAssetPath(string Game,string Relative){
        var Root=Path.GetFullPath(this.GameDirectory(Game));
        var PathName=Path.GetFullPath(Path.Combine(Root,Relative));
        if(!PathName.StartsWith(Path.Combine(Root,"Assets")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)
            ||!PathName.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){
            throw new ArgumentException("ゲームの Assets 以下の JSON を指定してください。");
        }
        return PathName;
    }
}
