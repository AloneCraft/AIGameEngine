using static AIGameEngine.Contracts.UiText;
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
            T($"骨付きのモデルを作りました: {ModelPath} · {Result.Report.Summary}",$"Created a rigged model: {ModelPath} · {Result.Report.Summary}",$"Modelo con huesos creado: {ModelPath} · {Result.Report.Summary}",$"已生成带骨骼的模型: {ModelPath} · {Result.Report.Summary}",$"본이 있는 모델을 만들었습니다: {ModelPath} · {Result.Report.Summary}")+PlacedText(PlaceInScene,Placed));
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
            ??throw new InvalidOperationException(T($"足音の材質「{GroundMaterialTag}」は使えません。{string.Join("、",DccLocomotionGraph.GroundMaterials)} から選んでください。",$"Footstep material “{GroundMaterialTag}” is not available. Choose from {string.Join(", ",DccLocomotionGraph.GroundMaterials)}.",$"El material de pisadas «{GroundMaterialTag}» no está disponible. Elige entre {string.Join(", ",DccLocomotionGraph.GroundMaterials)}.",$"不能使用脚步声材质“{GroundMaterialTag}”。请从 {string.Join("、",DccLocomotionGraph.GroundMaterials)} 中选择。",$"발소리 재질 ‘{GroundMaterialTag}’은(는) 사용할 수 없습니다. {string.Join(", ",DccLocomotionGraph.GroundMaterials)} 중에서 고르세요."));
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccRecipeFiles.FreeName(GameDir,"Assets/Motions",".locomotion.json",DccAssetBridge.SanitizeFileStem(AssetName,"dcc_locomotion"));
        var Graph=DccLocomotionGraph.CreateDefault(SafeName);
        Graph.GroundMaterialTag=Ground;
        Graph.Model=Model??"";
        var Ear=DccAiEarInspector.Inspect(DccLocomotionPreviewSession.SynthesizeFootstep(Ground,6.5f),DccAudioSynthEngine.DefaultSampleRate,ExpectLoop:false);
        var Saved=DccAssetBridge.SaveLocomotionAsset(GameDir,Graph);
        string? Placed=null;
        if(PlaceInScene){Placed=PlaceInto(Workspace,GameName,ScenePath,Doc=>PlaceMotion(Doc,GameDir,Graph,Saved),OpenScene);}
        var Verdict=Ear.Passed?T("合格","passed","correcto","合格","합격"):T("注意","warning","atención","注意","주의");
        var Summary=T($"動きを作りました: {Saved.RelativePath} + {Saved.SidecarRelativePaths[0]}（待機・歩き・走り・攻撃、切り替え {Graph.Transitions.Count} 組、足音 {Ground}、足音の検査:{Verdict}）",$"Created motion: {Saved.RelativePath} + {Saved.SidecarRelativePaths[0]} (idle, walk, run, attack; {Graph.Transitions.Count} transitions; footsteps {Ground}; footstep check: {Verdict})",$"Movimiento creado: {Saved.RelativePath} + {Saved.SidecarRelativePaths[0]} (reposo, caminar, correr, atacar; {Graph.Transitions.Count} transiciones; pisadas {Ground}; prueba de pisadas: {Verdict})",$"已生成动作: {Saved.RelativePath} + {Saved.SidecarRelativePaths[0]}（待机・行走・奔跑・攻击，切换 {Graph.Transitions.Count} 组，脚步声 {Ground}，脚步声检查:{Verdict}）",$"동작을 만들었습니다: {Saved.RelativePath} + {Saved.SidecarRelativePaths[0]} (대기·걷기·달리기·공격, 전환 {Graph.Transitions.Count}개, 발소리 {Ground}, 발소리 검사: {Verdict})")+PlacedText(PlaceInScene,Placed);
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
            ??throw new InvalidOperationException(T($"衣装「{Outfit}」は使えません。{string.Join("、",Recipe.Outfits.Select(static Entry=>Entry.PresetName))} から選んでください。",$"Outfit “{Outfit}” is not available. Choose from {string.Join(", ",Recipe.Outfits.Select(static Entry=>Entry.PresetName))}.",$"El atuendo «{Outfit}» no está disponible. Elige entre {string.Join(", ",Recipe.Outfits.Select(static Entry=>Entry.PresetName))}.",$"不能使用服装“{Outfit}”。请从 {string.Join("、",Recipe.Outfits.Select(static Entry=>Entry.PresetName))} 中选择。",$"의상 ‘{Outfit}’은(는) 사용할 수 없습니다. {string.Join(", ",Recipe.Outfits.Select(static Entry=>Entry.PresetName))} 중에서 고르세요."));
        Recipe.Model=Model??"";
        var Body=DccAssetBridge.ReadCharacter(GameDir,Recipe.Model);
        Recipe.ClothesMaterial=Body.Materials.FirstOrDefault(static Name=>Name.Contains("cloth",StringComparison.OrdinalIgnoreCase)||Name.Contains('服'))??"";
        var (Saved,Files)=DccAssetBridge.SaveCharacterLook(GameDir,Recipe);
        string? Placed=null;
        if(PlaceInScene){Placed=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccCharacterScene.PlaceLook(Doc,Recipe,Body,Files),OpenScene);}
        var Faces=DccSampleBody.Expressions.Count(Name=>Recipe.MorphOf(Name,Body.MorphNames)!=null);
        var Notes=Faces==0?T("モデルに表情の差分がないため、表情は変わりません","The model has no facial blend shapes, so expressions will not change","El modelo no tiene variaciones faciales, así que la expresión no cambia","模型没有表情差分，表情不会变化","모델에 표정 차분이 없어 표정은 바뀌지 않습니다"):T($"使える表情 {Faces} 種",$"{Faces} expressions available",$"{Faces} expresiones disponibles",$"可用表情 {Faces} 种",$"사용할 수 있는 표정 {Faces}종");
        if(Recipe.ClothesMaterial.Length==0){Notes+=T("。服の材質を見つけられないため、体の色は変えていません",". No clothing material was found, so the body color was not changed",". No se encontró el material de la ropa; no se cambió el color del cuerpo","。找不到服装材质，因此未改变身体颜色",". 옷 재질을 찾을 수 없어 몸 색은 바꾸지 않았습니다");}
        return new(Saved.RelativePath,SafeName,Recipe.ActiveOutfit,Recipe.SpringChains.Count(static Chain=>Chain.Enabled),
            T($"見た目を作りました: {Saved.RelativePath}（衣装 {Recipe.ActiveOutfit}、揺れ物 {Recipe.SpringChains.Count(static Chain=>Chain.Enabled)} 本、{Notes}）",$"Created a look: {Saved.RelativePath} (outfit {Recipe.ActiveOutfit}, {Recipe.SpringChains.Count(static Chain=>Chain.Enabled)} spring chains, {Notes})",$"Aspecto creado: {Saved.RelativePath} (atuendo {Recipe.ActiveOutfit}, {Recipe.SpringChains.Count(static Chain=>Chain.Enabled)} cadenas elásticas, {Notes})",$"已生成外观: {Saved.RelativePath}（服装 {Recipe.ActiveOutfit}，摆动物 {Recipe.SpringChains.Count(static Chain=>Chain.Enabled)} 条，{Notes}）",$"외형을 만들었습니다: {Saved.RelativePath} (의상 {Recipe.ActiveOutfit}, 흔들림 {Recipe.SpringChains.Count(static Chain=>Chain.Enabled)}개, {Notes})")+PlacedText(PlaceInScene,Placed));
    }

    private static string FreeCharacterName(string GameDirectory,string Suffix,string AssetName,string Fallback)=>
        DccRecipeFiles.FreeName(GameDirectory,"Assets/Characters",Suffix,DccAssetBridge.SanitizeFileStem(AssetName,Fallback));
}
