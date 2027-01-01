using System.Text;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    /// <summary>ボスの編集データと、ゲームで動かすための C# を保存する。</summary>
    public static DccSavedAssetResult SaveBossPatternAsset(string GameDirectory,DccBossPatternRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Code=DccBossSource.Write(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"boss_pattern");
        var Source=DccBossSource.FileName(Stem);
        DccGeneratedSource.RequireNotEdited(GameDirectory,Source);
        var Rel=$"{DccBossPatternRecipe.Folder}/{Stem}{DccBossPatternRecipe.Suffix}";
        var Full=Path.Combine(GameDirectory,DccBossPatternRecipe.Folder,Stem+DccBossPatternRecipe.Suffix);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        DccGeneratedSource.Write(GameDirectory,Source,Code);
        DccGeneratedSource.WriteShared(GameDirectory,DccBossSource.SharedFile,DccBossSource.SharedCode);
        return new DccSavedAssetResult(Rel,Full,[Source,DccBossSource.SharedFile]);
    }
}
