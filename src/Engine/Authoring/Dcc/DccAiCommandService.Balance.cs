using System.Globalization;
using static AIGameEngine.Contracts.UiText;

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
        if(WriteBack&&!AutoTune){throw new ArgumentException(T("書き戻すのは、調整した値だけです。autoTune も指定してください。","Only tuned values are written back. Specify autoTune too.","Solo se escriben los valores ajustados. Indica también autoTune.","只写回调整过的值。请同时指定 autoTune。","되써 넣는 것은 조정한 값뿐입니다. autoTune도 지정하세요."),nameof(WriteBack));}
        var GameDirectory=Workspace.GameDirectory(GameName);
        var Link=new DccBalanceLink(GameDirectory);
        var Saved=DccRecipeFiles.List(GameDirectory,DccBalanceRecipe.Folder,DccBalanceRecipe.Suffix);
        var Name=AssetName.Trim();
        DccRecipeFile? Opened=null;
        if(Name.Length>0){
            Name=DccAssetBridge.SanitizeFileStem(Name,T("バランス","Balance","Equilibrio","平衡","밸런스"));
            Opened=Saved.FirstOrDefault(Entry=>Entry.Name.Equals(Name,StringComparison.OrdinalIgnoreCase));
        }else if(Saved.Count==1){
            Opened=Saved[0];
        }else if(Saved.Count>1){
            throw new InvalidOperationException(T($"バランスの設定が {Saved.Count} 個あります。どれを使うか、名前を指定してください: {Listed(Saved)}。",$"There are {Saved.Count} balance settings. Specify which one by name: {Listed(Saved)}.",$"Hay {Saved.Count} ajustes de equilibrio. Indica por nombre cuál usar: {Listed(Saved)}.",$"有 {Saved.Count} 个平衡设置。请指定要使用的名称: {Listed(Saved)}。",$"밸런스 설정이 {Saved.Count}개 있습니다. 사용할 이름을 지정하세요: {Listed(Saved)}."));
        }
        DccBalanceRecipe Recipe;
        string Relative;
        var Note="";
        if(Opened!=null){
            Recipe=DccBalanceRecipe.ReadJson(File.ReadAllText(Opened.FullPath));
            Relative=$"{DccBalanceRecipe.Folder}/{Path.GetFileName(Opened.FullPath)}";
        }else{
            Recipe=DccBalanceRecipe.CreatePreset(Difficulty,Name.Length==0?T("バランス","Balance","Equilibrio","平衡","밸런스"):Name);
            if(Link.Suggest(Recipe)>0){Note=T("データの名前から仮に結び付けました。Studio のバランスの画面で確かめてください。","Provisionally linked by data names. Check in Studio's balance screen. ","Vinculado provisionalmente por el nombre de los datos. Compruébalo en la pantalla de equilibrio de Studio. ","已按数据名称临时关联。请在 Studio 的平衡画面确认。","데이터 이름으로 임시 연결했습니다. Studio의 밸런스 화면에서 확인하세요. ");}
            Relative="";
        }
        var Problems=Link.Read(Recipe);
        if(Relative.Length==0){Relative=DccAssetBridge.SaveBalanceAsset(GameDirectory,Recipe).RelativePath;}
        var Report=DccBalanceSimulator.SimulateBattles(Recipe,TestLevel);
        var IsSample=Recipe.Sources.Count==0;
        var Summary=IsSample?T("【見本の数値】ゲームのデータと結び付いていないため、このゲームの結果ではありません。","[Sample values] Not linked to game data, so this is not this game's result. ","[Valores de muestra] Sin vínculo con los datos del juego; no es el resultado de este juego. ","【示例数值】未与游戏数据关联，并非本游戏的结果。","[예시 수치] 게임 데이터와 연결되어 있지 않아 이 게임의 결과가 아닙니다. "):T($"ゲームのデータから {Recipe.Sources.Count-Problems.Count} 個の値を読みました。ほかの値は設定の数値です。",$"Read {Recipe.Sources.Count-Problems.Count} values from game data. Other values come from the settings. ",$"Se leyeron {Recipe.Sources.Count-Problems.Count} valores de los datos del juego. Los demás son los de la configuración. ",$"已从游戏数据读取 {Recipe.Sources.Count-Problems.Count} 个值。其他为设置中的数值。",$"게임 데이터에서 값 {Recipe.Sources.Count-Problems.Count}개를 읽었습니다. 나머지는 설정 수치입니다. ");
        Summary+=Note+string.Join("",Problems)+Report.Summary+T("。",". ",". ","。",". ");
        IReadOnlyList<DccBalanceChange> Changes=[];
        if(AutoTune){
            var Tuned=Recipe.Copy();
            var After=DccBalanceSimulator.AutoTune(Tuned,TestLevel);
            Changes=[..DccBalanceValues.All.Where(Value=>Value.Get(Recipe)!=Value.Get(Tuned))
                .Select(Value=>new DccBalanceChange(Value.Label,Recipe.Sources.GetValueOrDefault(Value.Key,""),(decimal)Value.Get(Recipe),Math.Round((decimal)Value.Get(Tuned),3)))];
            if(Changes.Count==0){
                Summary+=T("目安の中なので、変える案はありません。","Within the guideline, so no changes are proposed. ","Está dentro de lo recomendado; no se proponen cambios. ","在参考范围内，没有修改建议。","권장 범위 안이라 바꿀 안이 없습니다. ");
            }else{
                Summary+=T($"調整の案: {string.Join("、",Changes.Select(static Change=>string.Create(CultureInfo.InvariantCulture,$"{Change.Label} {Change.Before:0.##}→{Change.After:0.##}")))}。案での結果: {After.Summary}。",$"Proposed changes: {string.Join(", ",Changes.Select(static Change=>string.Create(CultureInfo.InvariantCulture,$"{Change.Label} {Change.Before:0.##}→{Change.After:0.##}")))}. Result with them: {After.Summary}. ",$"Cambios propuestos: {string.Join(", ",Changes.Select(static Change=>string.Create(CultureInfo.InvariantCulture,$"{Change.Label} {Change.Before:0.##}→{Change.After:0.##}")))}. Resultado con ellos: {After.Summary}. ",$"调整方案: {string.Join("、",Changes.Select(static Change=>string.Create(CultureInfo.InvariantCulture,$"{Change.Label} {Change.Before:0.##}→{Change.After:0.##}")))}。方案结果: {After.Summary}。",$"조정안: {string.Join(", ",Changes.Select(static Change=>string.Create(CultureInfo.InvariantCulture,$"{Change.Label} {Change.Before:0.##}→{Change.After:0.##}")))}. 조정안 결과: {After.Summary}. ");
                if(WriteBack){
                    if(Problems.Count>0){throw new InvalidOperationException(T("読めない値があるため、書き戻していません。","Not written back because some values could not be read. ","No se escribió porque hay valores que no se pueden leer. ","有无法读取的值，因此未写回。","읽을 수 없는 값이 있어 되써 넣지 않았습니다. ")+string.Join("",Problems));}
                    if(Changes.All(static Change=>Change.Source.Length==0)){throw new InvalidOperationException(T("変える値がゲームのデータと結び付いていないため、書き戻せません。Studio のバランスの画面で結び付けてください。","Cannot write back because the values to change are not linked to game data. Link them in Studio's balance screen.","No se puede escribir porque los valores a cambiar no están vinculados a los datos del juego. Vincúlalos en la pantalla de equilibrio de Studio.","要修改的值未与游戏数据关联，无法写回。请在 Studio 的平衡画面进行关联。","바꿀 값이 게임 데이터와 연결되어 있지 않아 되써 넣을 수 없습니다. Studio의 밸런스 화면에서 연결하세요."));}
                    Changes=Link.WriteBack(Tuned);
                    DccAssetBridge.SaveBalanceAsset(GameDirectory,Tuned);
                    Report=DccBalanceSimulator.SimulateBattles(Tuned,TestLevel);
                    Summary+=T($"ゲームのデータの {Changes.Count} か所へ書き戻しました。",$"Wrote back to {Changes.Count} places in game data. ",$"Se escribió en {Changes.Count} puntos de los datos del juego. ",$"已写回游戏数据的 {Changes.Count} 处。",$"게임 데이터 {Changes.Count}곳에 되써 넣었습니다. ");
                }else{
                    Summary+=T("まだ書き戻していません。","Not written back yet. ","Aún no se ha escrito. ","尚未写回。","아직 되써 넣지 않았습니다. ");
                }
            }
        }
        Summary+=T("前提: ","Assumptions: ","Supuestos: ","前提: ","전제: ")+DccBalanceSimulator.Assumptions;
        return new(Relative,Recipe.Name,IsSample,Recipe.Sources.Count-Problems.Count,Report.TestLevel,Report.WinRate,Report.AverageKillSeconds,Report.IsBalanced,WriteBack&&Changes.Count>0,Changes,Summary);
    }
}
