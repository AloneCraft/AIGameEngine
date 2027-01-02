using System.Numerics;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>シーンを歩いて通れるかを調べるときの条件。</summary>
public sealed class DccLevelFlowRecipe{
    public const string Folder="Assets/Worlds";
    public const string Suffix=".navflow.json";

    public required string Name{get;set;}
    /// <summary>歩き始める物の番号と名前。番号の物がなければ、名前で探す。</summary>
    public string StartId{get;set;}="";
    public string StartName{get;set;}="";
    public string GoalId{get;set;}="";
    public string GoalName{get;set;}="";
    /// <summary>歩く人の大きさと動き。初めの値は、標準のキャラクターと同じ。</summary>
    public float WalkerRadiusMeters{get;set;}=0.35f;
    public float WalkerHeightMeters{get;set;}=1.8f;
    public float WalkerStepMeters{get;set;}=0.45f;
    public float WalkerSlopeDegrees{get;set;}=44.77f;
    /// <summary>これより幅が狭い所を「狭い所」として出す。</summary>
    public float NarrowMeters{get;set;}=1.5f;
    /// <summary>始点と終点のまわりの、調べる広さ。</summary>
    public float AroundMeters{get;set;}=60f;
    /// <summary>調べる細かさ。広くて調べきれないときは、自動で粗くする。</summary>
    public float DetailMeters{get;set;}=0.15f;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccLevelFlowRecipe);

    public static DccLevelFlowRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccLevelFlowRecipe)??throw new InvalidDataException(T("動線の条件ではありません。","These are not flow conditions.","No son condiciones de recorrido.","不是动线条件。","동선 조건이 아닙니다."));
    }

    public static DccLevelFlowRecipe CreateDefault(string? Name=null){
        if(string.IsNullOrWhiteSpace(Name)){Name="StageFlow";}
        return new(){Name=Name};
    }

    /// <summary>シーンの物から、始点と終点の見当を付ける。終点が分からなければ空のままにする。</summary>
    public void Guess(DccSceneSolids Scene){
        ArgumentNullException.ThrowIfNull(Scene);
        if(this.StartId.Length==0&&this.StartName.Length==0
            &&(Scene.Points.FirstOrDefault(static Point=>Point.Kind==DccScenePointKind.PlayerStart)??Scene.Points.FirstOrDefault(static Point=>Point.Kind==DccScenePointKind.Character)) is {} Player){
            (this.StartId,this.StartName)=(Player.Id,Player.Name);
        }
        if(this.GoalId.Length>0||this.GoalName.Length>0){return;}
        string[] Words=["goal","ゴール","終点","出口","exit","salida","终点","도착점","출구"];
        if(Scene.Points.FirstOrDefault(Point=>Words.Any(Word=>Point.Name.Contains(Word,StringComparison.OrdinalIgnoreCase))) is {} Goal){(this.GoalId,this.GoalName)=(Goal.Id,Goal.Name);}
    }

    public DccScenePoint? StartIn(DccSceneSolids Scene)=>Find(Scene,this.StartId,this.StartName);
    public DccScenePoint? GoalIn(DccSceneSolids Scene)=>Find(Scene,this.GoalId,this.GoalName);

    private static DccScenePoint? Find(DccSceneSolids Scene,string Id,string Name){
        ArgumentNullException.ThrowIfNull(Scene);
        if(Id.Length>0&&Scene.Points.FirstOrDefault(Point=>Point.Id==Id) is {} Same){return Same;}
        if(Name.Length==0){return null;}
        return Scene.Points.FirstOrDefault(Point=>Point.Name==Name);
    }
}

/// <summary>歩ける面の、四角い 1 枚。体の中心が入れる範囲なので、壁から半径の分だけ離れている。</summary>
/// <param name="IsReached">始点から歩いて行けるか。</param>
/// <param name="IsRaised">行けない理由が、段差より高い所にあるためか。</param>
public readonly record struct DccFlowSquare(float MinX,float MinZ,float MaxX,float MaxZ,float Y,bool IsReached,bool IsRaised=false);
public sealed record DccFlowNarrow(Vector3 Place,float WidthMeters);
/// <summary>床はあるが、始点から歩いて行けない、ひとつながりの場所。</summary>
/// <param name="RiseMeters">一番近い歩ける床からの高さの差。壁や屋根の上のように、段差より高ければ登れない所。</param>
public sealed record DccFlowIsland(Vector3 Place,float AreaSquareMeters,float RiseMeters,bool IsRaised);

public enum DccFlowAnswer{NoGoal,Reached,NotReached}

/// <param name="IsSample">練習用の迷路の結果か。シーンの結果ではない。</param>
/// <param name="LengthMeters">始点から終点までの道の長さ。着けなければ null。</param>
/// <param name="Route">通る点。着けなければ、一番近くまでの道。</param>
/// <param name="DetailMeters">実際に調べた細かさ。</param>
public sealed record DccLevelFlowReport(
    bool IsSample,
    DccFlowAnswer Answer,
    float? LengthMeters,
    IReadOnlyList<Vector3> Route,
    IReadOnlyList<DccFlowNarrow> Narrows,
    IReadOnlyList<DccFlowIsland> Islands,
    IReadOnlyList<DccFlowSquare> Squares,
    Vector3 Start,
    Vector3? Goal,
    float ReachedSquareMeters,
    float DetailMeters,
    IReadOnlyList<string> Notes,
    string Summary);
