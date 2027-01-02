using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>地形の散布物と水面を、シーンに置く物へ直す。</summary>
public static class DccWorldScene{
    public static string ScatterName=>ToolNames.Scatter.Text;
    public static string WaterName=>ToolNames.Water.Text;

    public static (string Text,string Id) Place(Document Doc,DccWorldSculptRecipe Recipe,DccWorldScatterOutput Scatter,string TerrainPath){
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Scatter);
        var Made=new List<SceneGeneratedNode>();
        var Gone=new List<string>();
        if(Scatter.Instances.Count>0){Made.Add(ScatterNode(Scatter));}else{Gone.Add(ScatterName);}
        if(WaterVisible(Recipe,Scatter.Surface)){Made.Add(WaterNode(Recipe,Scatter.Surface));}else{Gone.Add(WaterName);}
        return SceneEditing.PlaceGenerated(Doc,Recipe.Name,TerrainPath,Made,Gone);
    }

    internal static bool WaterVisible(DccWorldSculptRecipe Recipe,DccWorldSurface Surface)=>Recipe.HasWater&&Surface.Heights.Any(Height=>Height<Recipe.WaterLevelMeters);

    private static SceneGeneratedNode ScatterNode(DccWorldScatterOutput Scatter){
        var Counts=new Dictionary<string,int>(StringComparer.Ordinal);
        var Nodes=new List<SceneGeneratedNode>();
        foreach(var Inst in Scatter.Instances){
            var Number=Counts[Inst.AssetName]=Counts.GetValueOrDefault(Inst.AssetName)+1;
            var Collision=new JsonObject();
            if(DccScatterModels.Create(Inst.AssetName).Collision!=null){Collision["CollisionMeshPath"]=DccScatterModels.CollisionPath(Inst.AssetName);}
            // GLB の Z は、読み込むと符号が逆の F になる。まわる向きも逆になる。
            Nodes.Add(new($"{Inst.AssetName} {Number}",[
                SceneEditing.TransformComponent(Inst.PositionMm.X/1000m,Inst.PositionMm.Y/1000m,-Inst.PositionMm.Z/1000m,
                    -Math.Round((decimal)Inst.YawDegrees/360m,5),Math.Round((decimal)Inst.Scale,3)),
                SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Windows.StaticMesh",new(){["AssetPath"]=DccScatterModels.ModelPath(Inst.AssetName)}),
                SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Physics.StaticMeshCollider",Collision)
            ],[]));
        }
        return new(ScatterName,[SceneEditing.TransformComponent(0,0,0)],Nodes);
    }

    private static SceneGeneratedNode WaterNode(DccWorldSculptRecipe Recipe,DccWorldSurface Surface){
        var Span=Math.Round((decimal)((Recipe.GridSize-1)*Recipe.CellSizeMeters),3);
        var Depth=Math.Round((decimal)(Recipe.WaterLevelMeters-Surface.Heights.Min()),3);
        return new(WaterName,[
            SceneEditing.TransformComponent(0,Math.Round((decimal)Recipe.WaterLevelMeters,3),0),
            SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Windows.WaterSurface",new(){["Width"]=Span,["Length"]=Span,["Depth"]=Depth}),
            SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Windows.SurfaceMaterial",new(){["Program"]=DccWaterMaterial.RelativePath,["TwoSided"]=true})
        ],[]);
    }
}
