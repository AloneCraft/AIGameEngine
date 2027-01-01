using System.Text;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    /// <summary>結果の文の後ろに付ける注意。空なら何も付けない。</summary>
    internal static string NoteText(string Note){
        if(Note.Length==0){return "";}
        return " · "+Note;
    }

    /// <summary>クエストの編集データと、ゲームで進めるための C# を保存する。</summary>
    public static DccSavedAssetResult SaveQuestGraphAsset(string GameDirectory,DccQuestGraphRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Code=DccQuestSource.Write(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"main_quest");
        var Source=DccQuestSource.FileName(Stem);
        DccGeneratedSource.RequireNotEdited(GameDirectory,Source);
        var Rel=$"{DccQuestGraphRecipe.Folder}/{Stem}{DccQuestGraphRecipe.Suffix}";
        var Full=Path.Combine(GameDirectory,DccQuestGraphRecipe.Folder,Stem+DccQuestGraphRecipe.Suffix);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        DccGeneratedSource.Write(GameDirectory,Source,Code);
        DccGeneratedSource.WriteShared(GameDirectory,DccQuestSource.SharedFile,DccQuestSource.SharedCode);
        return new DccSavedAssetResult(Rel,Full,[Source,DccQuestSource.SharedFile]);
    }
}
