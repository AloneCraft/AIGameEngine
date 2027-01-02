using static AIGameEngine.Contracts.UiText;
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
                Note=T($"参照を {Repaired} 件直しました。直す前の中身は {DccAssetTrash.FolderName}/{Batch.Id} にあります。",$"Repaired {Repaired} references. The previous contents are in {DccAssetTrash.FolderName}/{Batch.Id}.",$"Se corrigieron {Repaired} referencias. El contenido anterior está en {DccAssetTrash.FolderName}/{Batch.Id}.",$"已修复 {Repaired} 处引用。修复前的内容在 {DccAssetTrash.FolderName}/{Batch.Id}。",$"참조 {Repaired}건을 고쳤습니다. 고치기 전 내용은 {DccAssetTrash.FolderName}/{Batch.Id}에 있습니다.");
            }else{
                Note=T("自動で直せる参照はありませんでした。","There were no references that could be fixed automatically.","No había referencias que corregir automáticamente.","没有可自动修复的引用。","자동으로 고칠 수 있는 참조가 없었습니다.");
            }
        }
        return new(Report.TotalAssets,Report.TotalEdges,Report.BrokenReferences.Count,Report.UnusedAssets.Count,Repaired,Note+Report.Summary,
            [..Report.BrokenReferences.Take(ListedAssets)],
            [..Report.UnusedAssets.Take(ListedAssets)],
            [..Report.Assets.Where(static Item=>Item.Use==DccAssetUse.Unknown).Take(ListedAssets).Select(static Item=>Item.RelativePath+"："+Item.Reason)]);
    }
}
