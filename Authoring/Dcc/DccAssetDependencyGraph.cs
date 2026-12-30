using System.Text;
using System.Text.RegularExpressions;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccAssetDependencyEdge(string SourceRelativePath,string TargetRelativePath,bool TargetExists);

public sealed record DccBrokenReference(string SourceRelativePath,string MissingRelativePath,string? SuggestedRepairPath);

public sealed record DccAssetDependencyReport(
    int TotalAssets,
    int TotalEdges,
    IReadOnlyList<DccAssetDependencyEdge> Edges,
    IReadOnlyList<DccBrokenReference> BrokenReferences,
    IReadOnlyList<string> UnusedAssets,
    string Summary);

public sealed record DccAssetCleanupResult(
    int RepairedReferenceCount,
    int QuarantinedUnusedCount,
    string QuarantineDirectory,
    string? HistoryCommitId,
    string Summary);

/// <summary>
/// シーン↔GLB/材質/音声/VFX/.cgeui 等の依存グラフを構築し、
/// 参照切れの自動修復およびマルチバース履歴バックアップ付きの未使用素材クリーンアップを行う。
/// </summary>
public static partial class DccAssetDependencyAnalyzer{
    private static readonly string[] ScanTextExtensions=[".json",".cgeui",".cgeuitheme",".cs"];
    private static readonly string[] AssetExtensions=[".glb",".png",".wav",".wgsl",".hlsl",".glsl",".cgeui",".cgeuitheme",".json"];

    public static DccAssetDependencyReport Scan(string GameDirectory){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        if(!Directory.Exists(GameDirectory)){
            return new DccAssetDependencyReport(0,0,[],[],[],"ゲームディレクトリが存在しません。");
        }

        var AssetsRoot=Path.Combine(GameDirectory,"Assets");
        var AllAssets=Directory.Exists(AssetsRoot)
            ?Directory.EnumerateFiles(AssetsRoot,"*",SearchOption.AllDirectories)
                .Where(F=>AssetExtensions.Contains(Path.GetExtension(F),StringComparer.OrdinalIgnoreCase))
                .Select(F=>Path.GetRelativePath(GameDirectory,F).Replace('\\','/'))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToArray()
            :[];

        var AssetSet=new HashSet<string>(AllAssets,StringComparer.OrdinalIgnoreCase);
        var ByFileName=AllAssets
            .GroupBy(static P=>Path.GetFileName(P),StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static G=>G.Key,static G=>G.First(),StringComparer.OrdinalIgnoreCase);

        var Edges=new List<DccAssetDependencyEdge>();
        var Broken=new List<DccBrokenReference>();
        var Referenced=new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        IEnumerable<string> CandidateSources(){
            var ScenesDir=Path.Combine(GameDirectory,"Scenes");
            if(Directory.Exists(ScenesDir)){
                foreach(var F in Directory.EnumerateFiles(ScenesDir,"*",SearchOption.AllDirectories)){yield return F;}
            }
            if(Directory.Exists(AssetsRoot)){
                foreach(var F in Directory.EnumerateFiles(AssetsRoot,"*",SearchOption.AllDirectories)){yield return F;}
            }
        }

        foreach(var SourceFull in CandidateSources()){
            var Ext=Path.GetExtension(SourceFull);
            if(!ScanTextExtensions.Contains(Ext,StringComparer.OrdinalIgnoreCase)){continue;}
            var SourceRel=Path.GetRelativePath(GameDirectory,SourceFull).Replace('\\','/');
            string Content;
            try{Content=File.ReadAllText(SourceFull,Encoding.UTF8);}
            catch{continue;}

            var SeenInFile=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(Match M in AssetRefRegex().Matches(Content)){
                var Target=M.Value.Replace('\\','/');
                if(!SeenInFile.Add(Target)||string.Equals(Target,SourceRel,StringComparison.OrdinalIgnoreCase)){continue;}
                var Exists=AssetSet.Contains(Target)||File.Exists(Path.Combine(GameDirectory,Target));
                Edges.Add(new(SourceRel,Target,Exists));
                if(Exists){
                    Referenced.Add(Target);
                }else{
                    var FileName=Path.GetFileName(Target);
                    ByFileName.TryGetValue(FileName,out var Suggested);
                    Broken.Add(new(SourceRel,Target,Suggested));
                }
            }
        }

        // サイドカー（同じステムの .shadergraph.json と .graph.wgsl 等）は親レシピがあれば使用中扱い
        var Unused=AllAssets
            .Where(A=>!Referenced.Contains(A)&&!IsAutoSidecarOfExistingRecipe(A,AssetSet))
            .ToArray();

        var Summary=$"依存グラフ監査: 全素材 {AllAssets.Length}件 / 参照エッジ {Edges.Count}本 / 参照切れ {Broken.Count}件 / 未使用候補 {Unused.Length}件";
        return new DccAssetDependencyReport(AllAssets.Length,Edges.Count,Edges,Broken,Unused,Summary);
    }

    public static DccAssetCleanupResult RepairAndClean(
        string GameDirectory,
        DccAssetDependencyReport Report,
        bool RepairBroken=true,
        bool QuarantineUnused=false,
        DccHistoryTree? History=null){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Report);

        var Repaired=0;
        if(RepairBroken){
            foreach(var Group in Report.BrokenReferences.Where(static B=>!string.IsNullOrWhiteSpace(B.SuggestedRepairPath)).GroupBy(static B=>B.SourceRelativePath,StringComparer.OrdinalIgnoreCase)){
                var Full=Path.Combine(GameDirectory,Group.Key);
                if(!File.Exists(Full)){continue;}
                var Text=File.ReadAllText(Full,Encoding.UTF8);
                var Updated=Text;
                foreach(var Item in Group){
                    Updated=Updated.Replace(Item.MissingRelativePath,Item.SuggestedRepairPath!,StringComparison.Ordinal);
                    Repaired++;
                }
                if(!string.Equals(Text,Updated,StringComparison.Ordinal)){
                    File.WriteAllText(Full,Updated,new UTF8Encoding(false));
                }
            }
        }

        var UnusedList=Report.UnusedAssets;
        if(Repaired>0&&QuarantineUnused){
            UnusedList=Scan(GameDirectory).UnusedAssets;
        }

        var Quarantined=0;
        var TrashDir=Path.Combine(GameDirectory,".aige-trash");
        string? CommitId=null;
        if(QuarantineUnused&&UnusedList.Count>0){
            if(History!=null){
                CommitId=History.Commit($"未使用素材クリーンアップ ({UnusedList.Count}件)","Author",S=>{
                    S.Sections["AssetCleanup"]=new(StringComparer.Ordinal){
                        ["QuarantinedCount"]=UnusedList.Count.ToString(),
                        ["FirstAsset"]=UnusedList[0]
                    };
                });
            }
            Directory.CreateDirectory(TrashDir);
            foreach(var Rel in UnusedList){
                var Src=Path.Combine(GameDirectory,Rel);
                if(!File.Exists(Src)){continue;}
                var Dst=Path.Combine(TrashDir,Rel);
                Directory.CreateDirectory(Path.GetDirectoryName(Dst)!);
                File.Move(Src,Dst,overwrite:true);
                Quarantined++;
            }
        }

        var Summary=$"アセット整理完了: 参照切れ自動修復 {Repaired}件 / 未使用素材安全隔離 {Quarantined}件";
        return new DccAssetCleanupResult(Repaired,Quarantined,TrashDir,CommitId,Summary);
    }

    private static bool IsAutoSidecarOfExistingRecipe(string AssetRel,HashSet<string> AssetSet){
        if(AssetRel.EndsWith(".wgsl",StringComparison.OrdinalIgnoreCase)
            ||AssetRel.EndsWith(".hlsl",StringComparison.OrdinalIgnoreCase)
            ||AssetRel.EndsWith(".glsl",StringComparison.OrdinalIgnoreCase)){
            return true;
        }
        if(AssetRel.EndsWith(".cgeuitheme",StringComparison.OrdinalIgnoreCase)){
            var Stem=AssetRel[..^".cgeuitheme".Length];
            return AssetSet.Contains(Stem+".cgeui");
        }
        return false;
    }

    [GeneratedRegex(@"Assets/[A-Za-z0-9_\-./]+\.(?:glb|png|wav|wgsl|hlsl|glsl|cgeui|cgeuitheme|json)",RegexOptions.IgnoreCase)]
    private static partial Regex AssetRefRegex();
}
