using System.Numerics;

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
        if(ToonSteps is not(0 or 2 or 3)){throw new ArgumentException($"トゥーンの段は 0（なし）、2、3 のどれかです。指定された値: {ToonSteps}");}
        var GameDir=Workspace.GameDirectory(GameName);
        var Name=FreeSurfaceName(GameDir,DccAssetBridge.SanitizeFileStem(AssetName,"dcc_material"));
        var BaseColor=new Vector3(Math.Clamp(Red,0f,1f),Math.Clamp(Green,0f,1f),Math.Clamp(Blue,0f,1f));
        var Recipe=new DccMaterialRecipe{
            Name=Name,
            PhysicsMaterialTag=TagOf(PhysicsTag),
            AudioMaterialTag=TagOf(AudioTag),
            ToonSteps=ToonSteps,
            Layers=[new("土台",BaseColor,Math.Clamp(Roughness,0f,1f),Math.Clamp(Metallic,0f,1f),Vector3.Zero,DccMaskSource.Uniform,1f)]
        };
        if(AddWeatheringLayer){
            var TopTint=Vector3.Lerp(BaseColor,new Vector3(0.22f,0.42f,0.20f),0.55f);
            Recipe.Layers.Add(new("上面の汚れ",TopTint,0.82f,0f,Vector3.Zero,DccMaskSource.UpNormal,0.45f));
        }
        var Saved=DccAssetBridge.SaveMaterialRecipe(GameDir,Recipe);
        var Hash="";
        if(Recipe.Layers.Count>1){Hash=DccMaterialCompiler.BuildSurface(Recipe).StructureHash;}
        var Summary=$"材質を作りました: {Saved.RelativePath}（層 {Recipe.Layers.Count} 枚）。Studio の「材質」で「{Name}」を開くと、直したり、選んだ物に当てたりできます。"+
            $"物理の種類 {Recipe.PhysicsMaterialTag} と音の種類 {Recipe.AudioMaterialTag} は覚え書きで、ゲームは読みません";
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
        var Summary=$"ノードの材質を作りました: {Saved.SidecarRelativePaths[0]}（{Recipe.Nodes.Count} ノード）。Studio の「材質」の「ノード図」で「{Name}」を開くと、直したり、選んだ物に当てたりできます";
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
        var Summary=$"画面の仕上げ「{Name}」({Recipe.Preset}) を保存しました: {Saved.RelativePath}"+PlacedText(PlaceInScene,PlacedScene);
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
