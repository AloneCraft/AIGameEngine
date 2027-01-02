using System.Numerics;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAiCommandService{
    /// <summary>ゲームが読む材質を作る。色はリニア RGB（0〜1）。トゥーンの段は 0（なし）、2、3 のどれか。</summary>
    public static DccAiMaterialResult GenerateMaterial(
        GameWorkspace Workspace,
        string GameName,
        string AssetName,
        float Red=0.45f,
        float Green=0.40f,
        float Blue=0.68f,
        float Roughness=0.55f,
        float Metallic=0.10f,
        string PhysicsTag="Stone",
        string AudioTag="Stone",
        int ToonSteps=0,
        bool AddWeatheringLayer=true){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        if(ToonSteps is not(0 or 2 or 3)){throw new ArgumentException(T($"トゥーンの段は 0（なし）、2、3 のどれかです。指定された値: {ToonSteps}",$"Toon steps must be 0 (none), 2 or 3. Given: {ToonSteps}",$"Los niveles toon deben ser 0 (ninguno), 2 o 3. Valor indicado: {ToonSteps}",$"卡通色阶为 0（无）、2、3 之一。指定的值: {ToonSteps}",$"툰 단계는 0(없음), 2, 3 중 하나입니다. 지정한 값: {ToonSteps}"));}
        var GameDir=Workspace.GameDirectory(GameName);
        var Name=FreeSurfaceName(GameDir,DccAssetBridge.SanitizeFileStem(AssetName,"dcc_material"));
        var BaseColor=new Vector3(Math.Clamp(Red,0f,1f),Math.Clamp(Green,0f,1f),Math.Clamp(Blue,0f,1f));
        var Recipe=new DccMaterialRecipe{
            Name=Name,
            PhysicsMaterialTag=TagOf(PhysicsTag),
            AudioMaterialTag=TagOf(AudioTag),
            ToonSteps=ToonSteps,
            Layers=[new(T("土台","Base","Base","底层","바탕"),BaseColor,Math.Clamp(Roughness,0f,1f),Math.Clamp(Metallic,0f,1f),Vector3.Zero,DccMaskSource.Uniform,1f)]
        };
        if(AddWeatheringLayer){
            var TopTint=Vector3.Lerp(BaseColor,new Vector3(0.22f,0.42f,0.20f),0.55f);
            Recipe.Layers.Add(new(T("上面の汚れ","Top dirt","Suciedad superior","顶面污渍","윗면 얼룩"),TopTint,0.82f,0f,Vector3.Zero,DccMaskSource.UpNormal,0.45f));
        }
        var Saved=DccAssetBridge.SaveMaterialRecipe(GameDir,Recipe);
        var Hash="";
        if(Recipe.Layers.Count>1){Hash=DccMaterialCompiler.BuildSurface(Recipe).StructureHash;}
        var Summary=T($"材質を作りました: {Saved.RelativePath}（層 {Recipe.Layers.Count} 枚）。Studio の「材質」で「{Name}」を開くと、直したり、選んだ物に当てたりできます。",$"Created a material: {Saved.RelativePath} ({Recipe.Layers.Count} layers). Open “{Name}” in Studio's Material to edit it or apply it to the selection. ",$"Material creado: {Saved.RelativePath} ({Recipe.Layers.Count} capas). Abre «{Name}» en Material de Studio para editarlo o aplicarlo a la selección. ",$"已生成材质: {Saved.RelativePath}（{Recipe.Layers.Count} 层）。在 Studio 的“材质”中打开“{Name}”可修改或应用到所选物体。",$"재질을 만들었습니다: {Saved.RelativePath} (레이어 {Recipe.Layers.Count}개). Studio의 ‘재질’에서 ‘{Name}’을(를) 열면 고치거나 선택한 물체에 적용할 수 있습니다. ")+
            T($"物理の種類 {Recipe.PhysicsMaterialTag} と音の種類 {Recipe.AudioMaterialTag} は覚え書きで、ゲームは読みません",$"The physics type {Recipe.PhysicsMaterialTag} and sound type {Recipe.AudioMaterialTag} are notes; the game does not read them",$"El tipo físico {Recipe.PhysicsMaterialTag} y el de sonido {Recipe.AudioMaterialTag} son notas; el juego no los lee",$"物理类型 {Recipe.PhysicsMaterialTag} 和声音类型 {Recipe.AudioMaterialTag} 仅为备注，游戏不会读取",$"물리 종류 {Recipe.PhysicsMaterialTag}와 소리 종류 {Recipe.AudioMaterialTag}는 메모이며 게임이 읽지 않습니다");
        return new DccAiMaterialResult(
            Saved.RelativePath,
            [..Saved.SidecarRelativePaths.Where(static Path_=>Path_.EndsWith(".cgesurface",StringComparison.Ordinal))],
            Name,
            Hash,
            Recipe.PhysicsMaterialTag,
            Recipe.AudioMaterialTag,
            Summary);
    }

    public static DccAiShaderGraphResult GenerateShaderGraph(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="HologramEnergy",
        string Preset="hologram"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Name=FreeSurfaceName(GameDir,DccAssetBridge.SanitizeFileStem(AssetName,"dcc_shader"));
        var Recipe=DccShaderGraphRecipe.CreatePreset(Preset,Name);
        var Saved=DccAssetBridge.SaveShaderGraphAsset(GameDir,Recipe);
        var Summary=T($"ノードの材質を作りました: {Saved.SidecarRelativePaths[0]}（{Recipe.Nodes.Count} ノード）。Studio の「材質」の「ノード図」で「{Name}」を開くと、直したり、選んだ物に当てたりできます",$"Created a node material: {Saved.SidecarRelativePaths[0]} ({Recipe.Nodes.Count} nodes). Open “{Name}” in Studio's Material > Node graph to edit it or apply it to the selection",$"Material de nodos creado: {Saved.SidecarRelativePaths[0]} ({Recipe.Nodes.Count} nodos). Abre «{Name}» en Material > Grafo de nodos de Studio para editarlo o aplicarlo a la selección",$"已生成节点材质: {Saved.SidecarRelativePaths[0]}（{Recipe.Nodes.Count} 个节点）。在 Studio“材质”的“节点图”中打开“{Name}”可修改或应用到所选物体",$"노드 재질을 만들었습니다: {Saved.SidecarRelativePaths[0]} (노드 {Recipe.Nodes.Count}개). Studio ‘재질’의 ‘노드 그래프’에서 ‘{Name}’을(를) 열면 고치거나 선택한 물체에 적용할 수 있습니다");
        return new DccAiShaderGraphResult(Saved.RelativePath,Saved.SidecarRelativePaths,Name,Recipe.Preset,Recipe.Nodes.Count,DccShaderGraphCompiler.BuildSurface(Recipe).StructureHash,Summary);
    }

    /// <summary>画面の仕上げを作り、最初のシーンの <c>PostProcessVolume</c> に書く。</summary>
    public static DccAiPostProcessResult GeneratePostProcess(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="CinematicHdrPost",
        string Preset="cinematic",
        bool PlaceInScene=true,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Name=DccRecipeFiles.FreeName(GameDir,DccPostProcessRecipe.Folder,DccPostProcessRecipe.Suffix,DccAssetBridge.SanitizeFileStem(AssetName,"dcc_post"));
        var Recipe=DccPostProcessRecipe.CreatePreset(Preset,Name);
        var Saved=DccAssetBridge.SavePostProcessAsset(GameDir,Recipe);
        string? PlacedScene=null;
        if(PlaceInScene){PlacedScene=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccSurfaceScene.ApplyPostProcess(Doc,Recipe,Saved.SidecarRelativePaths.FirstOrDefault()),OpenScene);}
        var Hash=DccPostProcessCompiler.BuildScreen(Recipe)?.StructureHash??"";
        var Summary=T($"画面の仕上げ「{Name}」({Recipe.Preset}) を保存しました: {Saved.RelativePath}",$"Saved screen finish “{Name}” ({Recipe.Preset}): {Saved.RelativePath}",$"Acabado de pantalla «{Name}» ({Recipe.Preset}) guardado: {Saved.RelativePath}",$"已保存画面后处理“{Name}”({Recipe.Preset}): {Saved.RelativePath}",$"화면 마감 ‘{Name}’({Recipe.Preset})을 저장했습니다: {Saved.RelativePath}")+PlacedText(PlaceInScene,PlacedScene);
        return new DccAiPostProcessResult(Saved.RelativePath,Saved.SidecarRelativePaths,Name,Recipe.Preset,Recipe.TonemapMode.ToString(),Hash,Summary);
    }

    /// <summary>層の材質とノードの材質は、同じ名前の <c>.material.json</c> を書くので、どちらにも使っていない名前を選ぶ。</summary>
    private static string FreeSurfaceName(string GameDirectory,string Name){
        var Free=Name;
        for(var Number=2;new[]{DccMaterialRecipe.Suffix,DccShaderGraphRecipe.Suffix,".material.json"}
            .Any(Suffix=>File.Exists(DccRecipeFiles.Target(GameDirectory,DccMaterialRecipe.Folder,Suffix,Free)));Number++){
            Free=Name+Number;
        }
        return Free;
    }

    private static string TagOf(string? Tag){
        if(string.IsNullOrWhiteSpace(Tag)){return "Default";}
        return Tag.Trim();
    }
}
