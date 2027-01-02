using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring.Dcc;

/// <param name="ChangedFiles">直したゲームのファイル。</param>
/// <param name="LowestContrastRatio">一番読みにくい字の、明るさの比。測れる字が無ければ <see langword="null"/>。</param>
public sealed record DccAiAccessibilityResult(
    IReadOnlyList<string> ChangedFiles,
    float? LowestContrastRatio,
    int Failed,
    int Unmeasured,
    IReadOnlyList<DccAccessibilityFinding> Findings,
    string Summary);

public static partial class DccAiCommandService{
    /// <summary>ゲームの画面、見た目、操作の割り当てを調べる。</summary>
    /// <param name="AutoRemediate">直せる物を直して、ゲームのファイルに書く。</param>
    public static DccAiAccessibilityResult AuditAccessibility(GameWorkspace Workspace,string GameName,bool AutoRemediate=false){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        IReadOnlyList<string> Changed=[];
        DccAccessibilityReport Report;
        var Summary=T("見やすさと操作を調べました: ","Checked readability and controls: ","Revisadas la legibilidad y los controles: ","已检查易读性和操作：","보기 편의와 조작을 확인했습니다: ");
        if(AutoRemediate){
            var Fixes=DccAccessibilityAuditor.PlanFixes(GameDir,Workspace.EngineRoot);
            Fixes.Apply();
            (Changed,Report)=(Fixes.Files,Fixes.After);
            Summary=T($"{Fixes.Changes.Count} か所を直して、調べ直しました: ",$"Fixed {Fixes.Changes.Count} items and checked again: ",$"Corregidos {Fixes.Changes.Count} puntos y revisado de nuevo: ",$"已修复 {Fixes.Changes.Count} 处并重新检查：",$"{Fixes.Changes.Count}곳을 고치고 다시 확인했습니다: ");
        }else{Report=DccAccessibilityAuditor.Audit(GameDir,Workspace.EngineRoot);}
        Summary+=Report.Summary;
        foreach(var Finding in Report.Findings.Where(static Finding=>Finding.State==DccAccessibilityState.Failed).Take(5)){Summary+=T("\n・","\n• ","\n• ","\n・","\n• ")+Finding.Message;}
        return new(Changed,Report.LowestContrast,Report.Count(DccAccessibilityState.Failed),Report.Count(DccAccessibilityState.Unmeasured),Report.Findings,Summary);
    }
}
