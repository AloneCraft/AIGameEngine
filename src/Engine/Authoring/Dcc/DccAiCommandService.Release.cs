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
            Screenshot=Folder+"/試遊の画面.png";
            File.Copy(Frame,Path.Combine(GameDirectory,Screenshot));
        }
        var Summary=Report.Summary+string.Join("",Report.Items.Where(static Item=>Item.State!=DccAuditState.Passed).Select(static Item=>$"{(Item.State==DccAuditState.NeedsCheck?"要確認":"未測定")}「{Item.Category}」: {Item.Message}"));
        Summary+=$"結果は {Audit} に保存しました。";
        if(Screenshot.Length>0){Summary+=$"試遊の画面を {Screenshot} に写しました。";}
        return new(Audit,Screenshot,Report.Ready,Report.Items,Summary+"題名入りの看板と予告映像は、Studio の「広報と監査」で、本物の画面から作れます。");
    }
}
