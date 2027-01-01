using System.Text;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    /// <summary>編集データ、色を分けた地面、並べる物の形を保存する。並べる物の形が既にあれば、差し替えた物かもしれないので残す。</summary>
    public static DccSavedAssetResult SaveWorldTerrainAsset(string GameDirectory,DccWorldSculptRecipe Recipe,DccWorldScatterOutput Scatter){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Scatter);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_terrain");
        var WorldsDir=Path.Combine(GameDirectory,"Assets","Worlds");
        Directory.CreateDirectory(WorldsDir);

        var RelJson=$"Assets/Worlds/{Stem}.terrain.json";
        var FullJson=Path.Combine(WorldsDir,$"{Stem}.terrain.json");
        File.WriteAllText(FullJson,Recipe.ToJson()+"\n",new UTF8Encoding(false));

        var RelGlb=$"Assets/Models/{Stem}_terrain.glb";
        WriteGlbParts(DccWorldSculptEngine.BuildTerrainParts(Recipe),Path.Combine(GameDirectory,RelGlb));
        var Sidecars=new List<string>{RelGlb};
        foreach(var Name in Scatter.Instances.Select(static Inst=>Inst.AssetName).Distinct(StringComparer.Ordinal)){
            var Model=DccScatterModels.Create(Name);
            foreach(var (Path_,Parts) in new[]{(DccScatterModels.ModelPath(Name),Model.Parts),(DccScatterModels.CollisionPath(Name),Model.Collision)}){
                if(Parts==null){continue;}
                var Full=Path.Combine(GameDirectory,Path_);
                if(!File.Exists(Full)){WriteGlbParts(Parts,Full);}
                Sidecars.Add(Path_);
            }
        }
        if(DccWorldScene.WaterVisible(Recipe,Scatter.Surface)){
            var Water=Path.Combine(GameDirectory,DccWaterMaterial.RelativePath);
            if(!File.Exists(Water)){
                Directory.CreateDirectory(Path.GetDirectoryName(Water)!);
                File.WriteAllText(Water,DccWaterMaterial.Code,new UTF8Encoding(false));
            }
            Sidecars.Add(DccWaterMaterial.RelativePath);
        }
        return new DccSavedAssetResult(RelJson,FullJson,Sidecars);
    }

    /// <summary>間取りの元のデータ、色を分けた建物、扉の形を保存する。</summary>
    public static DccSavedAssetResult SaveDungeonAsset(string GameDirectory,DccDungeonRecipe Recipe,DccDungeonBuildResult Built){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Built);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_dungeon");
        var Rel=$"Assets/Worlds/{Stem}.dungeon.json";
        var Full=Path.Combine(GameDirectory,"Assets","Worlds",$"{Stem}.dungeon.json");
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        var Model=$"Assets/Models/{Stem}_dungeon.glb";
        WriteGlbParts(Built.Parts,Path.Combine(GameDirectory,Model));
        var Sidecars=new List<string>{Model};
        foreach(var AlongX in Built.Doors.Select(static Door=>Door.AlongX).Distinct()){
            var DoorPath=DccDungeonScene.DoorPath(Model,AlongX);
            WriteGlbParts([DccDungeonMesh.DoorPart(Built.CellSize,Built.WallHeight,AlongX)],Path.Combine(GameDirectory,DoorPath));
            Sidecars.Add(DoorPath);
        }
        if(Built.Doors.Count>0){
            DccGeneratedSource.WriteShared(GameDirectory,DccDungeonDoorSource.RelativePath,DccDungeonDoorSource.Code);
            Sidecars.Add(DccDungeonDoorSource.RelativePath);
        }
        return new DccSavedAssetResult(Rel,Full,Sidecars);
    }
}
