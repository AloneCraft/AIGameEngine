namespace AIGameEngine.Authoring.Dcc;

public sealed record DccAiRigResult(string RelativePath,string ModelRelativePath,string AssetName,bool Passed,int VertexCount,int BoneCount,string Summary);

public static partial class DccAiCommandService{
    /// <summary>骨の無いモデルに、人の形の骨と重みを付ける。</summary>
    public static DccAiRigResult GenerateCharacterRig(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="Hero",
        string SourceModel="",
        float HeightMeters=0f,
        bool FacesBack=false,
        bool PlaceInScene=false,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=FreeCharacterName(GameDir,".rig.json",AssetName,"dcc_rig");
        var (Saved,Result)=DccAssetBridge.SaveRigAsset(GameDir,new(){Name=SafeName,SourceModel=SourceModel??"",HeightMeters=HeightMeters,FacesBack=FacesBack});
        var ModelPath=Saved.SidecarRelativePaths[0];
        string? Placed=null;
        if(PlaceInScene){Placed=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccCharacterScene.PlaceModel(Doc,ModelPath),OpenScene);}
        return new(Saved.RelativePath,ModelPath,SafeName,Result.Report.Passed,Result.Report.VertexCount,Result.Report.BoneCount,
            $"骨付きのモデルを作りました: {ModelPath} · {Result.Report.Summary}"+PlacedText(PlaceInScene,Placed));
    }

    public static DccAiLocomotionResult GenerateLocomotionGraph(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="HeroLocomotion",
        string GroundMaterialTag="Stone",
        string Model="",
        bool PlaceInScene=false,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var Asked=(GroundMaterialTag??"").Trim();
        var Ground=DccLocomotionGraph.GroundMaterials.FirstOrDefault(Name=>Name.Equals(Asked,StringComparison.OrdinalIgnoreCase))
            ??throw new InvalidOperationException($"足音の材質「{GroundMaterialTag}」は使えません。{string.Join("、",DccLocomotionGraph.GroundMaterials)} から選んでください。");
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccRecipeFiles.FreeName(GameDir,"Assets/Motions",".locomotion.json",DccAssetBridge.SanitizeFileStem(AssetName,"dcc_locomotion"));
        var Graph=DccLocomotionGraph.CreateDefault(SafeName);
        Graph.GroundMaterialTag=Ground;
        Graph.Model=Model??"";
        var Ear=DccAiEarInspector.Inspect(DccLocomotionPreviewSession.SynthesizeFootstep(Ground,6.5f),DccAudioSynthEngine.DefaultSampleRate,ExpectLoop:false);
        var Saved=DccAssetBridge.SaveLocomotionAsset(GameDir,Graph);
        string? Placed=null;
        if(PlaceInScene){Placed=PlaceInto(Workspace,GameName,ScenePath,Doc=>PlaceMotion(Doc,GameDir,Graph,Saved),OpenScene);}
        var Summary=$"動きを作りました: {Saved.RelativePath} + {Saved.SidecarRelativePaths[0]}（待機・歩き・走り・攻撃、切り替え {Graph.Transitions.Count} 組、足音 {Ground}、足音の検査:{(Ear.Passed?"合格":"注意")}）"+PlacedText(PlaceInScene,Placed);
        return new(Saved.RelativePath,SafeName,Ground,Graph.Transitions.Count,Ear.Passed,Summary);
    }

    /// <summary>保存した動きを、シーンのキャラクターに付ける。</summary>
    public static (string Text,string Id) PlaceMotion(Document Doc,string GameDirectory,DccLocomotionGraph Graph,DccSavedAssetResult Saved){
        ArgumentNullException.ThrowIfNull(Graph);
        ArgumentNullException.ThrowIfNull(Saved);
        var Stride=new DccCharacterPoser(DccAssetBridge.ReadCharacter(GameDirectory,Graph.Model).Skeleton!).StrideScale;
        return DccCharacterScene.PlaceMotion(Doc,Graph,Saved.SidecarRelativePaths[^1],Saved.SidecarRelativePaths[0],Stride);
    }

    public static DccAiCharacterLookResult GenerateCharacterLook(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="HeroLook",
        string Outfit="Knight",
        string Model="",
        bool PlaceInScene=false,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=FreeCharacterName(GameDir,".look.json",AssetName,"dcc_look");
        var Recipe=DccCharacterLookRecipe.CreateDefault(SafeName);
        var Asked=(Outfit??"").Trim();
        Recipe.ActiveOutfit=Recipe.Outfits.FirstOrDefault(Entry=>Entry.PresetName.Equals(Asked,StringComparison.OrdinalIgnoreCase))?.PresetName
            ??throw new InvalidOperationException($"衣装「{Outfit}」は使えません。{string.Join("、",Recipe.Outfits.Select(static Entry=>Entry.PresetName))} から選んでください。");
        Recipe.Model=Model??"";
        var Body=DccAssetBridge.ReadCharacter(GameDir,Recipe.Model);
        Recipe.ClothesMaterial=Body.Materials.FirstOrDefault(static Name=>Name.Contains("cloth",StringComparison.OrdinalIgnoreCase)||Name.Contains('服'))??"";
        var (Saved,Files)=DccAssetBridge.SaveCharacterLook(GameDir,Recipe);
        string? Placed=null;
        if(PlaceInScene){Placed=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccCharacterScene.PlaceLook(Doc,Recipe,Body,Files),OpenScene);}
        var Faces=DccSampleBody.Expressions.Count(Name=>Recipe.MorphOf(Name,Body.MorphNames)!=null);
        var Notes=Faces==0?"モデルに表情の差分がないため、表情は変わりません":$"使える表情 {Faces} 種";
        if(Recipe.ClothesMaterial.Length==0){Notes+="。服の材質を見つけられないため、体の色は変えていません";}
        return new(Saved.RelativePath,SafeName,Recipe.ActiveOutfit,Recipe.SpringChains.Count(static Chain=>Chain.Enabled),
            $"見た目を作りました: {Saved.RelativePath}（衣装 {Recipe.ActiveOutfit}、揺れ物 {Recipe.SpringChains.Count(static Chain=>Chain.Enabled)} 本、{Notes}）"+PlacedText(PlaceInScene,Placed));
    }

    private static string FreeCharacterName(string GameDirectory,string Suffix,string AssetName,string Fallback)=>
        DccRecipeFiles.FreeName(GameDirectory,"Assets/Characters",Suffix,DccAssetBridge.SanitizeFileStem(AssetName,Fallback));
}
