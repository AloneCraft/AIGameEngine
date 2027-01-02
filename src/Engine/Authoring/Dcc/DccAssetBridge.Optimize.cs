using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <param name="ModelPath">軽くしたモデル。</param>
/// <param name="CollisionPath">当たり判定のモデル。作らなければ空。</param>
public sealed record DccSavedModel(string RecipePath,string ModelPath,string CollisionPath);

public static partial class DccAssetBridge{
    /// <summary>軽くしたモデルと当たり判定を、元とは別の名前で保存する。次に保存するときは、手で直した物があれば断る。</summary>
    public static DccSavedModel SaveOptimizedModel(string GameDirectory,DccModelOptimizeRecipe Recipe,DccOptimizedModel Result){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Result);
        var Full=DccRecipeFiles.Target(GameDirectory,DccModelOptimizeRecipe.Folder,DccModelOptimizeRecipe.Suffix,Recipe.Name);
        var Stem=Path.GetFileName(Full)[..^DccModelOptimizeRecipe.Suffix.Length];
        var Model=$"{DccModelOptimizeRecipe.Folder}/{Stem}.glb";
        var Collision=$"{DccModelOptimizeRecipe.Folder}/{Stem}_{T("当たり","collision","colision","碰撞","충돌")}.glb";
        if(Model.Equals(Recipe.Source,StringComparison.OrdinalIgnoreCase)){throw new InvalidOperationException(T("元のモデルと同じ名前です。元を残すため、別の名前にしてください。","This is the same name as the source model. Use a different name to keep the original.","Es el mismo nombre que el modelo de origen. Usa otro nombre para conservar el original.","与原模型同名。为保留原模型，请换一个名称。","원본 모델과 같은 이름입니다. 원본을 남기기 위해 다른 이름을 사용하세요."));}
        var Files=new DccOutputFiles(GameDirectory,Full);
        Files.RequireOwn(Model);
        Files.RequireOwn(Collision);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllBytes(Path.Combine(GameDirectory,Model),Result.Glb);
        List<string> Written=[Model];
        if(Result.Collision!=null){
            File.WriteAllBytes(Path.Combine(GameDirectory,Collision),Result.Collision);
            Written.Add(Collision);
        }else{
            // シーンが前の当たり判定を使っていることがあるので、消さない
            if(File.Exists(Path.Combine(GameDirectory,Collision))){Written.Add(Collision);}
            Collision="";
        }
        Files.SaveRecipe(Recipe.ToJson(),Written);
        return new($"{DccModelOptimizeRecipe.Folder}/{Stem}{DccModelOptimizeRecipe.Suffix}",Model,Collision);
    }
}
