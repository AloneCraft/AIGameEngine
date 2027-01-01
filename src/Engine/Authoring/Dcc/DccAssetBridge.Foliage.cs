using System.Text;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>植物の、ゲームで使うファイルの場所。季節ごとに分けるので、別の季節を保存しても前の季節は残る。</summary>
public sealed record DccFoliageFiles(string Recipe,string Model,string Collision,string Placements,IReadOnlyList<string> Materials){
    public static DccFoliageFiles Of(DccFoliageRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=DccAssetBridge.SanitizeFileStem(Recipe.Name,"foliage");
        var Season=Stem+"_"+Recipe.Season.ToString().ToLowerInvariant();
        return new($"{DccFoliageRecipe.Folder}/{Stem}{DccFoliageRecipe.Suffix}",$"Assets/Models/{Season}.glb",$"Assets/Models/{Stem}_collision.glb",$"{DccFoliageRecipe.Folder}/{Stem}.cgeplaces",
            [$"Assets/Materials/{Season}_trunk.material.json",$"Assets/Materials/{Season}_leaves.material.json"]);
    }
}

public static partial class DccAssetBridge{
    /// <summary>植物の編集データ、色の付いた形、幹の当たり、風で揺れる材質を保存する。</summary>
    public static DccSavedAssetResult SaveFoliageAsset(string GameDirectory,DccFoliageRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Model=DccFoliageGenerator.Generate(Recipe);
        var Files=DccFoliageFiles.Of(Recipe);
        string Full(string Relative){
            var PathName=Path.Combine(GameDirectory,Relative);
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            return PathName;
        }
        var Plain=new UTF8Encoding(false);
        File.WriteAllText(Full(Files.Recipe),Recipe.ToJson()+"\n",Plain);
        WriteGlbParts(Model.Parts,Full(Files.Model));
        var Written=new List<string>{Files.Model};
        if(Model.Collision!=null){
            WriteGlbParts([Model.Collision],Full(Files.Collision));
            Written.Add(Files.Collision);
        }
        for(var Index=0;Index<Model.Parts.Count;Index++){
            File.WriteAllText(Full(Files.Materials[Index]),DccFoliageWind.Material(Recipe,Model,Model.Parts[Index]),Plain);
            Written.Add(Files.Materials[Index]);
        }
        if(!File.Exists(Full(DccFoliageWind.RelativePath))){File.WriteAllText(Full(DccFoliageWind.RelativePath),DccFoliageWind.Code,Plain);}
        return new DccSavedAssetResult(Files.Recipe,Full(Files.Recipe),Written);
    }
}
