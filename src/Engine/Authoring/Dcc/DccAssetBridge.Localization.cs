using System.Text;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    /// <summary>言葉の編集データと、ゲームが読む表、翻訳を頼むときの CSV を保存する。道具の外で書いた表は上書きしない。</summary>
    public static DccSavedAssetResult SaveLocalizationAsset(string GameDirectory,DccLocalizationRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"game_strings");
        var Table=$"{DccLocalizationRecipe.Folder}/{Stem}.json";
        var Edited=$"{DccLocalizationRecipe.Folder}/{Stem}{DccLocalizationRecipe.Suffix}";
        var Csv=$"{DccLocalizationRecipe.Folder}/{Stem}.csv";
        var FullTable=Path.Combine(GameDirectory,Table);
        var FullEdited=Path.Combine(GameDirectory,Edited);
        if(File.Exists(FullTable)&&!IsExported(FullTable,FullEdited)){
            throw new InvalidOperationException($"「{Table}」は、この道具の外で書かれています。先に「ゲームの表を取り込む」を押すか、別の名前で保存してください。");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(FullTable)!);
        var Utf8=new UTF8Encoding(false);
        File.WriteAllText(FullEdited,Recipe.ToJson()+"\n",Utf8);
        File.WriteAllText(FullTable,DccLocalizationEngine.ExportTable(Recipe),Utf8);
        File.WriteAllText(Path.Combine(GameDirectory,Csv),DccLocalizationEngine.ExportCsv(Recipe),Utf8);
        return new DccSavedAssetResult(Table,FullTable,[Edited,Csv]);
    }
    /// <summary>今ある表が、今ある編集データから書き出したままか。</summary>
    private static bool IsExported(string Table,string Edited)=>File.Exists(Edited)
        &&File.ReadAllText(Table).ReplaceLineEndings("\n")==DccLocalizationEngine.ExportTable(DccLocalizationRecipe.ReadJson(File.ReadAllText(Edited)));

    /// <summary>ゲームの表を編集データに取り込む。編集データがあれば、幅などの指定を引き継ぐ。次の保存から、この道具で直せる。</summary>
    public static DccLocalizationRecipe AdoptTextTable(string GameDirectory,string Name){
        var Stem=SanitizeFileStem(Name,"game_strings");
        var Folder=Path.Combine(GameDirectory,DccLocalizationRecipe.Folder);
        var Table=Path.Combine(Folder,Stem+".json");
        if(!File.Exists(Table)){throw new InvalidOperationException($"ゲームに「{DccLocalizationRecipe.Folder}/{Stem}.json」がありません。");}
        var Json=File.ReadAllText(Table);
        DccLocalizationRecipe Recipe;
        try{Recipe=DccLocalizationEngine.FromTable(Stem,Json);}
        catch(FormatException Error){throw new InvalidOperationException($"「{Stem}.json」を読めません。{Error.Message}",Error);}
        var Edited=Path.Combine(Folder,Stem+DccLocalizationRecipe.Suffix);
        if(File.Exists(Edited)){
            var Known=DccLocalizationRecipe.ReadJson(File.ReadAllText(Edited)).Entries.ToDictionary(static Entry=>Entry.Key,StringComparer.Ordinal);
            foreach(var Entry in Recipe.Entries){
                if(Known.TryGetValue(Entry.Key,out var Old)){(Entry.Context,Entry.MaxWidthPxDesktop,Entry.MaxWidthPxMobile)=(Old.Context,Old.MaxWidthPxDesktop,Old.MaxWidthPxMobile);}
            }
        }
        var Utf8=new UTF8Encoding(false);
        File.WriteAllText(Edited,Recipe.ToJson()+"\n",Utf8);
        File.WriteAllText(Table,DccLocalizationEngine.ExportTable(Recipe),Utf8);
        return Recipe;
    }

    /// <summary>ゲームにある言葉の表の道。</summary>
    internal static IReadOnlyList<string> TextTablesIn(string GameDirectory){
        var Folder=Path.Combine(GameDirectory,DccLocalizationRecipe.Folder);
        if(!Directory.Exists(Folder)){return [];}
        return [..Directory.EnumerateFiles(Folder,"*.json").Select(static Full=>Path.GetFileName(Full))
            .Where(static Name=>!Name.EndsWith(DccLocalizationRecipe.Suffix,StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal)
            .Select(static Name=>DccLocalizationRecipe.Folder+"/"+Name)];
    }
}
