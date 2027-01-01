namespace AIGameEngine.Authoring.Dcc;

/// <param name="UnknownAssets">使っているか決められなかった素材と理由。</param>
public sealed record DccAiDependencyAuditResult(
    int TotalAssets,
    int TotalEdges,
    int BrokenCount,
    int UnusedCount,
    int RepairedCount,
    string Summary,
    IReadOnlyList<DccBrokenReference> BrokenReferences,
    IReadOnlyList<string> UnusedAssets,
    IReadOnlyList<string> UnknownAssets);

public static partial class DccAiCommandService{
    /// <summary>1 つの返事に並べる素材の数。全部の数は件数で返す。</summary>
    private const int ListedAssets=100;

    /// <param name="RepairBroken">true のときだけ、切れた参照を直す。前の中身は退避に残す。</param>
    public static DccAiDependencyAuditResult AuditAssetDependencies(GameWorkspace Workspace,string GameName,bool RepairBroken=false){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDirectory=Workspace.GameDirectory(GameName);
        var Report=DccAssetDependencyAnalyzer.Scan(GameDirectory);
        var (Repaired,Note)=(0,"");
        if(RepairBroken){
            (Repaired,var Batch)=DccAssetTrash.Repair(GameDirectory,Report.BrokenReferences);
            if(Batch!=null){
                Report=DccAssetDependencyAnalyzer.Scan(GameDirectory);
                Note=$"参照を {Repaired} 件直しました。直す前の中身は {DccAssetTrash.FolderName}/{Batch.Id} にあります。";
            }else{
                Note="自動で直せる参照はありませんでした。";
            }
        }
        return new(Report.TotalAssets,Report.TotalEdges,Report.BrokenReferences.Count,Report.UnusedAssets.Count,Repaired,Note+Report.Summary,
            [..Report.BrokenReferences.Take(ListedAssets)],
            [..Report.UnusedAssets.Take(ListedAssets)],
            [..Report.Assets.Where(static Item=>Item.Use==DccAssetUse.Unknown).Take(ListedAssets).Select(static Item=>Item.RelativePath+"："+Item.Reason)]);
    }
}
