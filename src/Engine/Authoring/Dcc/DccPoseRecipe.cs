using System.Numerics;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>直接編集で動かした骨の姿勢。動かした量だけを、骨の名前ごとに持つ。</summary>
public sealed class DccPoseRecipe{
    public const string Folder="Assets/Animations";
    public const string Suffix=".pose.json";

    public required string Name{get;set;}
    public float Height{get;set;}=1.75f;
    public float Width{get;set;}=0.68f;
    public bool GroundFeet{get;set;}=true;
    public Dictionary<string,Vector3> Offsets{get;set;}=new(StringComparer.Ordinal);

    public string ToJson()=>JsonSerializer.Serialize(this,DccShapeJsonContext.Default.DccPoseRecipe);

    public static DccPoseRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        var Recipe=JsonSerializer.Deserialize(Json,DccShapeJsonContext.Default.DccPoseRecipe)
            ??throw new InvalidDataException("姿勢の編集データではありません。");
        if(!(Recipe.Height>0f)||!(Recipe.Width>0f)){throw new InvalidDataException("身長と幅は、正の値が必要です。");}
        return Recipe;
    }
}
