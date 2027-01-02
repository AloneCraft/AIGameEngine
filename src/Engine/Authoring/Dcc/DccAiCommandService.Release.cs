using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring.Dcc;

/// <param name="ScreenshotPath">写した、いちばん新しい試遊の画面。なければ空。</param>
/// <param name="Ready">全部の項目を測り、全部が合格した時だけ true。</param>
public sealed record DccAiReleaseResult(
    string AuditReportPath,
    string ScreenshotPath,
    bool Ready,
    IReadOnlyList<DccAuditItem> Items,
    string Summary);

public static partial class DccAiCommandService{
    /// <summary>公開の前の検査をして、結果を残す。試遊の画面があれば、広報に使えるように写す。題名入りの絵と予告は、Studio で作る。</summary>
    public static DccAiReleaseResult GenerateReleasePackage(GameWorkspace Workspace,string GameName,int TargetFps=60,string GuideName=""){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDirectory=Workspace.GameDirectory(GameName);
        var Report=DccReleaseAudit.Run(Workspace,GameName,TargetFps,GuideName);
        var Folder=DccPublicityRecipe.Load(GameDirectory,GameName).NewFolder(GameDirectory);
        var Audit=DccReleaseAudit.Save(GameDirectory,Report,Folder);
        var Screenshot="";
        if(DccReleaseAudit.LatestPlaytest(GameDirectory) is {} Played&&Path.Combine(Path.GetDirectoryName(Played)!,"frame.png") is var Frame&&File.Exists(Frame)){
            Screenshot=Folder+T("/試遊の画面.png","/playtest.png","/captura_de_prueba.png","/试玩画面.png","/플레이_화면.png");
            File.Copy(Frame,Path.Combine(GameDirectory,Screenshot));
        }
        var Summary=Report.Summary+string.Join("",Report.Items.Where(static Item=>Item.State!=DccAuditState.Passed).Select(static Item=>$"{StateLine(Item)}"));
        Summary+=T($"結果は {Audit} に保存しました。",$"The result was saved to {Audit}. ",$"El resultado se guardó en {Audit}. ",$"结果已保存到 {Audit}。",$"결과는 {Audit}에 저장했습니다. ");
        if(Screenshot.Length>0){Summary+=T($"試遊の画面を {Screenshot} に写しました。",$"A playtest screenshot was saved to {Screenshot}. ",$"Se capturó la pantalla de prueba en {Screenshot}. ",$"试玩画面已截取到 {Screenshot}。",$"플레이 화면을 {Screenshot}에 캡처했습니다. ");}
        return new(Audit,Screenshot,Report.Ready,Report.Items,Summary+T("題名入りの看板と予告映像は、Studio の「広報と監査」で、本物の画面から作れます。","Title key art and trailers can be made from real screens in Studio's “Promotion & audit”.","El cartel con título y el tráiler se pueden crear con pantallas reales en «Promoción y auditoría» de Studio.","带标题的宣传图和预告片可在 Studio 的“宣传与审核”中用真实画面制作。","제목이 들어간 포스터와 예고 영상은 Studio의 ‘홍보와 감사’에서 실제 화면으로 만들 수 있습니다."));
    }

    private static string StateLine(DccAuditItem Item){
        var State=Item.State==DccAuditState.NeedsCheck?T("要確認","Check","Revisar","需确认","확인 필요"):T("未測定","Unmeasured","Sin medir","未测量","미측정");
        return T($"{State}「{Item.Category}」: {Item.Message}",$"{State} “{Item.Category}”: {Item.Message}",$"{State} «{Item.Category}»: {Item.Message}",$"{State}“{Item.Category}”: {Item.Message}",$"{State} ‘{Item.Category}’: {Item.Message}");
    }
}
