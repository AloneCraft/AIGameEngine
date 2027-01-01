using System.Globalization;

namespace AIGameEngine.Authoring.Dcc;

/// <param name="IsSample">ゲームの値を使わず、見本の数値だけで計算したか。</param>
/// <param name="LinkedValues">ゲームのデータから読んだ値の数。</param>
/// <param name="Changes">調整の案。書き戻していれば、書いた値。</param>
public sealed record DccAiBalanceResult(
    string RelativePath,
    string AssetName,
    bool IsSample,
    int LinkedValues,
    int TestLevel,
    float WinRate,
    float AverageKillSeconds,
    bool IsBalanced,
    bool WroteBack,
    IReadOnlyList<DccBalanceChange> Changes,
    string Summary);

public static partial class DccAiCommandService{
    /// <summary>
    /// ゲームのデータの値で、模擬の戦いを計算する。保存した設定がなければ、名前から結び付けて新しく作る。
    /// </summary>
    /// <param name="Difficulty">結び付ける値がない所に使う、見本の難しさ。</param>
    /// <param name="AutoTune">目安に入るように、敵の値を変える案を出す。</param>
    /// <param name="WriteBack">案をゲームのデータへ書き戻す。</param>
    public static DccAiBalanceResult SimulateGameBalance(GameWorkspace Workspace,string GameName,string AssetName="",string Difficulty="standard",int TestLevel=5,bool AutoTune=false,bool WriteBack=false){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        if(WriteBack&&!AutoTune){throw new ArgumentException("書き戻すのは、調整した値だけです。autoTune も指定してください。",nameof(WriteBack));}
        var GameDirectory=Workspace.GameDirectory(GameName);
        var Link=new DccBalanceLink(GameDirectory);
        var Saved=DccRecipeFiles.List(GameDirectory,DccBalanceRecipe.Folder,DccBalanceRecipe.Suffix);
        var Name=AssetName.Trim();
        DccRecipeFile? Opened=null;
        if(Name.Length>0){
            Name=DccAssetBridge.SanitizeFileStem(Name,"バランス");
            Opened=Saved.FirstOrDefault(Entry=>Entry.Name.Equals(Name,StringComparison.OrdinalIgnoreCase));
        }else if(Saved.Count==1){
            Opened=Saved[0];
        }else if(Saved.Count>1){
            throw new InvalidOperationException($"バランスの設定が {Saved.Count} 個あります。どれを使うか、名前を指定してください: {Listed(Saved)}。");
        }
        DccBalanceRecipe Recipe;
        string Relative;
        var Note="";
        if(Opened!=null){
            Recipe=DccBalanceRecipe.ReadJson(File.ReadAllText(Opened.FullPath));
            Relative=$"{DccBalanceRecipe.Folder}/{Path.GetFileName(Opened.FullPath)}";
        }else{
            Recipe=DccBalanceRecipe.CreatePreset(Difficulty,Name.Length==0?"バランス":Name);
            if(Link.Suggest(Recipe)>0){Note="データの名前から仮に結び付けました。Studio のバランスの画面で確かめてください。";}
            Relative="";
        }
        var Problems=Link.Read(Recipe);
        if(Relative.Length==0){Relative=DccAssetBridge.SaveBalanceAsset(GameDirectory,Recipe).RelativePath;}
        var Report=DccBalanceSimulator.SimulateBattles(Recipe,TestLevel);
        var IsSample=Recipe.Sources.Count==0;
        var Summary=IsSample?"【見本の数値】ゲームのデータと結び付いていないため、このゲームの結果ではありません。":$"ゲームのデータから {Recipe.Sources.Count-Problems.Count} 個の値を読みました。ほかの値は設定の数値です。";
        Summary+=Note+string.Join("",Problems)+Report.Summary+"。";
        IReadOnlyList<DccBalanceChange> Changes=[];
        if(AutoTune){
            var Tuned=Recipe.Copy();
            var After=DccBalanceSimulator.AutoTune(Tuned,TestLevel);
            Changes=[..DccBalanceValues.All.Where(Value=>Value.Get(Recipe)!=Value.Get(Tuned))
                .Select(Value=>new DccBalanceChange(Value.Label,Recipe.Sources.GetValueOrDefault(Value.Key,""),(decimal)Value.Get(Recipe),Math.Round((decimal)Value.Get(Tuned),3)))];
            if(Changes.Count==0){
                Summary+="目安の中なので、変える案はありません。";
            }else{
                Summary+=$"調整の案: {string.Join("、",Changes.Select(static Change=>string.Create(CultureInfo.InvariantCulture,$"{Change.Label} {Change.Before:0.##}→{Change.After:0.##}")))}。案での結果: {After.Summary}。";
                if(WriteBack){
                    if(Problems.Count>0){throw new InvalidOperationException("読めない値があるため、書き戻していません。"+string.Join("",Problems));}
                    if(Changes.All(static Change=>Change.Source.Length==0)){throw new InvalidOperationException("変える値がゲームのデータと結び付いていないため、書き戻せません。Studio のバランスの画面で結び付けてください。");}
                    Changes=Link.WriteBack(Tuned);
                    DccAssetBridge.SaveBalanceAsset(GameDirectory,Tuned);
                    Report=DccBalanceSimulator.SimulateBattles(Tuned,TestLevel);
                    Summary+=$"ゲームのデータの {Changes.Count} か所へ書き戻しました。";
                }else{
                    Summary+="まだ書き戻していません。";
                }
            }
        }
        Summary+="前提: "+DccBalanceSimulator.Assumptions;
        return new(Relative,Recipe.Name,IsSample,Recipe.Sources.Count-Problems.Count,Report.TestLevel,Report.WinRate,Report.AverageKillSeconds,Report.IsBalanced,WriteBack&&Changes.Count>0,Changes,Summary);
    }
}
