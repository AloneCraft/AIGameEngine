using System.Numerics;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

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
            ??throw new InvalidDataException(T("姿勢の編集データではありません。","This is not pose edit data.","No son datos de edición de una pose.","不是姿势编辑数据。","자세 편집 데이터가 아닙니다."));
        if(!(Recipe.Height>0f)||!(Recipe.Width>0f)){throw new InvalidDataException(T("身長と幅は、正の値が必要です。","Height and width must be positive values.","La altura y el ancho deben ser positivos.","身高和宽度必须为正值。","키와 너비는 양수여야 합니다."));}
        return Recipe;
    }
}
