using System.Text;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    /// <summary>計算の値と、ゲームのデータとの結び付けを保存する。ゲームのデータは変えない。</summary>
    public static DccSavedAssetResult SaveBalanceAsset(string GameDirectory,DccBalanceRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        DccBalanceValues.Validate(Recipe);
        var Full=DccRecipeFiles.Target(GameDirectory,DccBalanceRecipe.Folder,DccBalanceRecipe.Suffix,Recipe.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        return new($"{DccBalanceRecipe.Folder}/{Path.GetFileName(Full)}",Full,[]);
    }
}
