using System.Globalization;
using System.Text.Json.Nodes;
using AIGameEngine.Contracts;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>調べた条件で、ゲームの道探し（Navigation）が使う範囲をシーンに置く。</summary>
public static class DccLevelFlowScene{
    public const string Plugin="Navigation";
    private const string BoundsType="AIGameEngine.Navigation.NavMeshBounds";

    /// <summary>始点と終点のまわりの範囲を置く。置いてあれば、場所と大きさと歩く人の値を今の条件に合わせる。</summary>
    public static (string Text,string Id) Place(Document Doc,DccLevelFlowRecipe Recipe,DccLevelFlowReport Report){
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Report);
        if(Report.IsSample){throw new InvalidOperationException(T("見本の迷路は、シーンに置けません。シーンを調べてから置いてください。","The sample maze cannot be placed in a scene. Inspect a scene before placing.","El laberinto de muestra no se puede colocar en la escena. Analiza una escena antes de colocar.","示例迷宫无法放入场景。请先检查场景再放置。","견본 미로는 씬에 놓을 수 없습니다. 씬을 조사한 뒤 놓으세요."));}
        var (Low,High)=(Report.Squares[0].Y,Report.Squares[0].Y);
        var (MinX,MinZ,MaxX,MaxZ)=(float.PositiveInfinity,float.PositiveInfinity,float.NegativeInfinity,float.NegativeInfinity);
        foreach(var Square in Report.Squares){
            (Low,High)=(Math.Min(Low,Square.Y),Math.Max(High,Square.Y));
            (MinX,MinZ,MaxX,MaxZ)=(Math.Min(MinX,Square.MinX),Math.Min(MinZ,Square.MinZ),Math.Max(MaxX,Square.MaxX),Math.Max(MaxZ,Square.MaxZ));
        }
        var Edge=Recipe.WalkerRadiusMeters+1f;
        var (Bottom,Top)=(Low-1f,High+Recipe.WalkerHeightMeters+1f);
        var Name=T("歩ける範囲 ","Walkable area ","Zona transitable ","可行走范围 ","보행 범위 ")+Recipe.Name;
        // シーンの角度は、1 を 1 周とする数で書く。
        var Members=new JsonObject{
            ["Id"]=IdOf(Recipe.Name),
            ["HalfExtents"]=new JsonObject{["R"]=Number((MaxX-MinX)*0.5f+Edge),["U"]=Number((Top-Bottom)*0.5f),["F"]=Number((MaxZ-MinZ)*0.5f+Edge)},
            ["AgentRadius"]=Number(Recipe.WalkerRadiusMeters),["AgentHeight"]=Number(Recipe.WalkerHeightMeters),["AgentMaxClimb"]=Number(Recipe.WalkerStepMeters),
            ["AgentMaxSlope"]=Math.Round((decimal)Recipe.WalkerSlopeDegrees/360,6),["CellSize"]=Number(Report.DetailMeters)
        };
        var Made=new SceneGeneratedNode(Name,[
            SceneEditing.TransformComponent(Number((MinX+MaxX)*0.5f),Number((Bottom+Top)*0.5f),Number((MinZ+MaxZ)*0.5f)),
            SceneEditing.GeneratedComponent(BoundsType,Members)
        ],[]);
        return SceneEditing.PlaceOrMerge(Doc,Node=>(string?)SceneEditing.MembersOf(Node,BoundsType)?["Id"]==IdOf(Recipe.Name),Made,_=>Made.Components);
    }

    /// <summary>範囲の名前はファイルの名前にもなり、英数字と「-_.」しか使えない。</summary>
    private static string IdOf(string Name){
        if(Name.Length<=64&&Name.All(static Letter=>char.IsAsciiLetterOrDigit(Letter)||Letter is '-' or '_' or '.')){return Name;}
        return "flow-"+Fnv1aHash64.ComputeString(Name).ToString("x16",CultureInfo.InvariantCulture);
    }
    private static decimal Number(float Value)=>Math.Round((decimal)Value,3);
}
