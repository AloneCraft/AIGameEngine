using System.Text;
using static AIGameEngine.Contracts.UiText;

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
            throw new InvalidOperationException(T($"「{Table}」は、この道具の外で書かれています。先に「ゲームの表を取り込む」を押すか、別の名前で保存してください。",$"“{Table}” was written outside this tool. Press “Import game table” first, or save with a different name.",$"“{Table}” se escribió fuera de esta herramienta. Pulsa primero “Importar tabla del juego” o guarda con otro nombre.",$"“{Table}”是在此工具之外编写的。请先按“导入游戏表格”，或用其他名称保存。",$"'{Table}'은(는) 이 도구 밖에서 작성되었습니다. 먼저 '게임 표 가져오기'를 누르거나 다른 이름으로 저장하세요."));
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
        if(!File.Exists(Table)){throw new InvalidOperationException(T($"ゲームに「{DccLocalizationRecipe.Folder}/{Stem}.json」がありません。",$"The game has no “{DccLocalizationRecipe.Folder}/{Stem}.json”.",$"El juego no tiene “{DccLocalizationRecipe.Folder}/{Stem}.json”.",$"游戏中没有“{DccLocalizationRecipe.Folder}/{Stem}.json”。",$"게임에 '{DccLocalizationRecipe.Folder}/{Stem}.json'이 없습니다."));}
        var Json=File.ReadAllText(Table);
        DccLocalizationRecipe Recipe;
        try{Recipe=DccLocalizationEngine.FromTable(Stem,Json);}
        catch(FormatException Error){throw new InvalidOperationException(T($"「{Stem}.json」を読めません。{Error.Message}",$"Cannot read “{Stem}.json”. {Error.Message}",$"No se puede leer “{Stem}.json”. {Error.Message}",$"无法读取“{Stem}.json”。{Error.Message}",$"'{Stem}.json'을 읽을 수 없습니다. {Error.Message}"),Error);}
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
