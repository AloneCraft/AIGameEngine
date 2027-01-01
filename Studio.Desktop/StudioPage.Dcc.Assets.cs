using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Studio;

/// <summary>造形、絵、材質、画面の仕上げの保存と、開いているシーンへの配置。</summary>
public sealed partial class StudioPage{
    private (DccSavedAssetResult Saved,bool Placed) SaveShapeToScene(DccShapeRecipe Recipe){
        var Saved=DccAssetBridge.SaveShapeAsset(this.CurrentGameDirectory(),Recipe);
        var Model=Saved.SidecarRelativePaths[0];
        var At=(Meters(Recipe.Anchor.X),Meters(Recipe.Anchor.Y),Meters(Recipe.Anchor.Z));
        var Placed=this.PlaceInOpenScene(Recipe.Name,Model,Scene=>SceneEditing.PlaceGenerated(Scene,Recipe.Name,Model,At:At));
        this.RecordDccHistory("Geometry","形の保存: "+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Model,["Kind"]=Recipe.Kind.ToString()});
        return (Saved,Placed);
    }

    private (DccSavedAssetResult Saved,bool Placed) SavePixelToScene(DccPixelRecipe Recipe,bool Place){
        var Saved=DccAssetBridge.SavePixelAsset(this.CurrentGameDirectory(),Recipe);
        var Placed=false;
        if(Place){Placed=this.PlaceInOpenScene(Recipe.Name,Saved.RelativePath,Scene=>DccSurfaceScene.PlaceSprite(Scene,Recipe.Name,Saved.RelativePath,Recipe));}
        else{this.RefreshFilesIfOpen();}
        this.RecordDccHistory("Pixel2D","ドット絵の保存: "+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Frames"]=Recipe.Frames.Count.ToString()});
        return (Saved,Placed);
    }

    private DccSavedAssetResult SaveTextureStudio(DccTextureStudioRecipe Recipe,DccGeneratedTextureSet Set){
        var Saved=DccAssetBridge.SaveTextureStudioAsset(this.CurrentGameDirectory(),Recipe,Set);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("TextureStudio","画像の保存: "+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Kind"]=Recipe.Kind.ToString()});
        return Saved;
    }

    private DccSavedAssetResult SaveLayerMaterial(DccMaterialRecipe Recipe){
        var Saved=DccAssetBridge.SaveMaterialRecipe(this.CurrentGameDirectory(),Recipe);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Material","材質の保存: "+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    private DccSavedAssetResult SaveShaderGraph(DccShaderGraphRecipe Recipe){
        var Saved=DccAssetBridge.SaveShaderGraphAsset(this.CurrentGameDirectory(),Recipe);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("ShaderGraph","ノードの保存: "+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Preset"]=Recipe.Preset});
        return Saved;
    }

    private (DccSavedAssetResult Saved,bool Placed) SavePostProcessToScene(DccPostProcessRecipe Recipe){
        var Saved=DccAssetBridge.SavePostProcessAsset(this.CurrentGameDirectory(),Recipe);
        var Placed=this.PlaceInOpenScene(Recipe.Name,Saved.RelativePath,Scene=>DccSurfaceScene.ApplyPostProcess(Scene,Recipe,Saved.SidecarRelativePaths.FirstOrDefault()));
        this.RecordDccHistory("PostProcess","画面の仕上げの保存: "+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Preset"]=Recipe.Preset});
        return (Saved,Placed);
    }

    /// <summary>保存した材質を、シーンで選んでいる物に当てる。</summary>
    /// <returns>画面に出す文。</returns>
    private string ApplyMaterialToSelection(string MaterialPath){
        if(this.ActiveNodeId is not {} Id){throw new InvalidOperationException("材質は保存しました。当てる物が選ばれていないので、シーンで物を選んでから、もう一度押してください。");}
        IReadOnlyList<string> Names=[];
        var Placed=this.PlaceInOpenScene(Path.GetFileName(MaterialPath),MaterialPath,Scene=>{
            var (Text,Found)=DccSurfaceScene.ApplyMaterial(Scene,this.CurrentGameDirectory(),Id,MaterialPath);
            Names=Found;
            return (Text,Id);
        });
        if(!Placed){return $"保存しました · {MaterialPath}。シーンを開いていないので、まだ当てていません";}
        return $"保存し、{Names.Count} 個の物に当てました（{string.Join("、",Names.Take(3))}） · {MaterialPath}";
    }

    /// <summary>シーンの文字が長くならないよう、1 mm で丸める。</summary>
    private static decimal Meters(float Value)=>decimal.Round((decimal)Value,3);

    /// <summary>AI が作った物を、手で置くときと同じ道で、開いているシーンに置く。元に戻せて、保存していない編集も残る。</summary>
    private DccOpenScenePlacer OpenSceneFor(string Title)=>Place=>{
        if(!this.PlaceInOpenScene(Title,"",Place)){return null;}
        return this.OpenScenePath??this.Current?.Path;
    };
}
