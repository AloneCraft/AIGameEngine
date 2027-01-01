using System.Globalization;
using System.Text.Json.Nodes;
using AIGameEngine.Contracts;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>効果、壊れる物、水をシーンに置く。置き直しても増えない。</summary>
public static class DccVfxScene{
    /// <summary>置いた直後に見えるように、この間隔で繰り返す（秒）。</summary>
    private const decimal RepeatSeconds=2;
    /// <summary>水を張る範囲の、1 辺のマスの数。見本の絵と同じ。</summary>
    private const int WaterCells=28;
    private const decimal WaterDepth=0.18m;

    public static (string Text,string Id) Place(Document Doc,DccVfxRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Player=DccVfxSource.PlayerType(Recipe.Name);
        List<JsonObject> Parts=Recipe.Kind switch{
            DccVfxKind.Destruction=>[
                SceneEditing.TransformComponent(0,0.5m,0),
                SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Physics.Collider",new(){["Shape"]="Box",["HalfExtents"]=new JsonObject{["R"]=0.5,["U"]=0.5,["F"]=0.5}}),
                SceneEditing.GeneratedComponent("AIGameEngine.Destruction.Destructible",Destructible(Recipe)),
                SceneEditing.GeneratedComponent(Player,new(){["BreakAfterSeconds"]=0})],
            DccVfxKind.FluidSplash=>[
                SceneEditing.TransformComponent(0,0,0),
                SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Windows.WaterFlow",Water(Recipe)),
                Repeating(Player)],
            _=>[SceneEditing.TransformComponent(0,0,0),Repeating(Player)]
        };
        // 繰り返しの間隔は、置いた後にシーンで変えるので、置き直しても残す。
        if(SceneEditing.PlacedComponent(Doc,Recipe.Name,Player) is {} Kept){Parts[^1]=Kept;}
        return SceneEditing.PlaceNode(Doc,new(Recipe.Name,Parts,[]));
    }

    /// <summary>割った形のファイルの名前。英数字と「-_.」しか使えないので、ほかの文字があれば番号にする。</summary>
    internal static string FractureName(string Name){
        if(Name.Length<=64&&Name.All(static Ch=>char.IsAsciiLetterOrDigit(Ch)||Ch is '-' or '_' or '.')){return Name;}
        return "vfx-"+Fnv1aHash64.ComputeString(Name).ToString("x16",CultureInfo.InvariantCulture);
    }

    private static JsonObject Repeating(string Player)=>SceneEditing.GeneratedComponent(Player,new(){["PlayAtStart"]=true,["RepeatSeconds"]=RepeatSeconds});
    private static JsonObject Destructible(DccVfxRecipe Recipe){
        var (R,G,B)=(Math.Clamp(Recipe.LinearColorR,0f,1f),Math.Clamp(Recipe.LinearColorG,0f,1f),Math.Clamp(Recipe.LinearColorB,0f,1f));
        return new(){
            ["FractureAsset"]=FractureName(Recipe.Name),
            ["FragmentCount"]=Math.Clamp(Recipe.Count,4,128),
            ["Seed"]=(int)(Recipe.Seed&0x7fffffff),
            ["BreakStrain"]=Number(DccVfxSource.BreakStrain*Math.Clamp(Recipe.BondStrength,0.05f,1f)),
            // どの結合も同じ強さにする。見本の割れ方と合わせるため。
            ["ClusterStrengthScale"]=1,
            ["OuterColorR"]=Number(R),["OuterColorG"]=Number(G),["OuterColorB"]=Number(B),
            ["InteriorColorR"]=Number(R*0.7f),["InteriorColorG"]=Number(G*0.7f),["InteriorColorB"]=Number(B*0.7f)
        };
    }
    private static JsonObject Water(DccVfxRecipe Recipe){
        var Span=Number(WaterCells*Recipe.FluidCellSizeMeters);
        return new(){
            ["Width"]=Span,["Length"]=Span,["CellSize"]=Number(Recipe.FluidCellSizeMeters),
            ["MaximumDepth"]=Math.Max(2,Number(Recipe.FluidInflowDepthMeters*1.5f)),
            ["StartsWithWater"]=true,["StartLevel"]=WaterDepth,["Friction"]=Number(Recipe.FluidFriction)
        };
    }
    private static decimal Number(float Value)=>Math.Round((decimal)Value,3);
}
