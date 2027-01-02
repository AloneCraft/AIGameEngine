using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>造形、絵、材質、画面の仕上げの保存と、開いているシーンへの配置。</summary>
public sealed partial class StudioPage{
    private (DccSavedAssetResult Saved,bool Placed) SaveShapeToScene(DccShapeRecipe Recipe){
        var Saved=DccAssetBridge.SaveShapeAsset(this.CurrentGameDirectory(),Recipe);
        var Model=Saved.SidecarRelativePaths[0];
        var At=(Meters(Recipe.Anchor.X),Meters(Recipe.Anchor.Y),Meters(Recipe.Anchor.Z));
        var Placed=this.PlaceInOpenScene(Recipe.Name,Model,Scene=>SceneEditing.PlaceGenerated(Scene,Recipe.Name,Model,At:At));
        this.RecordDccHistory("Geometry",T("形の保存: ","Save shape: ","Guardar forma: ","保存形状：","형태 저장: ")+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Model,["Kind"]=Recipe.Kind.ToString()});
        return (Saved,Placed);
    }

    private (DccSavedAssetResult Saved,bool Placed) SavePixelToScene(DccPixelRecipe Recipe,bool Place){
        var Saved=DccAssetBridge.SavePixelAsset(this.CurrentGameDirectory(),Recipe);
        var Placed=false;
        if(Place){Placed=this.PlaceInOpenScene(Recipe.Name,Saved.RelativePath,Scene=>DccSurfaceScene.PlaceSprite(Scene,Recipe.Name,Saved.RelativePath,Recipe));}
        else{this.RefreshFilesIfOpen();}
        this.RecordDccHistory("Pixel2D",T("ドット絵の保存: ","Save pixel art: ","Guardar pixel art: ","保存像素画：","도트 그림 저장: ")+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Frames"]=Recipe.Frames.Count.ToString()});
        return (Saved,Placed);
    }

    private DccSavedAssetResult SaveTextureStudio(DccTextureStudioRecipe Recipe,DccGeneratedTextureSet Set){
        var Saved=DccAssetBridge.SaveTextureStudioAsset(this.CurrentGameDirectory(),Recipe,Set);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("TextureStudio",T("画像の保存: ","Save image: ","Guardar imagen: ","保存图像：","이미지 저장: ")+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Kind"]=Recipe.Kind.ToString()});
        return Saved;
    }

    private DccSavedAssetResult SaveLayerMaterial(DccMaterialRecipe Recipe){
        var Saved=DccAssetBridge.SaveMaterialRecipe(this.CurrentGameDirectory(),Recipe);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Material",T("材質の保存: ","Save material: ","Guardar material: ","保存材质：","재질 저장: ")+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    private DccSavedAssetResult SaveShaderGraph(DccShaderGraphRecipe Recipe){
        var Saved=DccAssetBridge.SaveShaderGraphAsset(this.CurrentGameDirectory(),Recipe);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("ShaderGraph",T("ノードの保存: ","Save nodes: ","Guardar nodos: ","保存节点：","노드 저장: ")+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Preset"]=Recipe.Preset});
        return Saved;
    }

    private (DccSavedAssetResult Saved,bool Placed) SavePostProcessToScene(DccPostProcessRecipe Recipe){
        var Saved=DccAssetBridge.SavePostProcessAsset(this.CurrentGameDirectory(),Recipe);
        var Placed=this.PlaceInOpenScene(Recipe.Name,Saved.RelativePath,Scene=>DccSurfaceScene.ApplyPostProcess(Scene,Recipe,Saved.SidecarRelativePaths.FirstOrDefault()));
        this.RecordDccHistory("PostProcess",T("画面の仕上げの保存: ","Save post-processing: ","Guardar posprocesado: ","保存画面后期处理：","화면 후처리 저장: ")+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Preset"]=Recipe.Preset});
        return (Saved,Placed);
    }

    /// <summary>保存した材質を、シーンで選んでいる物に当てる。</summary>
    /// <returns>画面に出す文。</returns>
    private string ApplyMaterialToSelection(string MaterialPath){
        if(this.ActiveNodeId is not {} Id){throw new InvalidOperationException(T("材質は保存しました。当てる物が選ばれていないので、シーンで物を選んでから、もう一度押してください。","Material saved. No target is selected; select an object in the scene and press again.","Material guardado. No hay objeto elegido; elige uno en la escena y vuelve a pulsar.","材质已保存。尚未选择应用对象，请在场景中选择后再按一次。","재질은 저장했습니다. 적용할 대상이 없으니 씬에서 선택한 뒤 다시 누르세요."));}
        IReadOnlyList<string> Names=[];
        var Placed=this.PlaceInOpenScene(Path.GetFileName(MaterialPath),MaterialPath,Scene=>{
            var (Text,Found)=DccSurfaceScene.ApplyMaterial(Scene,this.CurrentGameDirectory(),Id,MaterialPath);
            Names=Found;
            return (Text,Id);
        });
        if(!Placed){return T($"保存しました · {MaterialPath}。シーンを開いていないので、まだ当てていません",$"Saved · {MaterialPath}. Not applied yet because no scene is open",$"Guardado · {MaterialPath}. Aún sin aplicar porque no hay escena abierta",$"已保存 · {MaterialPath}。未打开场景，尚未应用",$"저장했습니다 · {MaterialPath}. 씬을 열지 않아 아직 적용하지 않았습니다");}
        return T($"保存し、{Names.Count} 個の物に当てました（{string.Join("、",Names.Take(3))}） · {MaterialPath}",$"Saved and applied to {Names.Count} objects ({string.Join(", ",Names.Take(3))}) · {MaterialPath}",$"Guardado y aplicado a {Names.Count} objetos ({string.Join(", ",Names.Take(3))}) · {MaterialPath}",$"已保存并应用到 {Names.Count} 个对象（{string.Join("、",Names.Take(3))}） · {MaterialPath}",$"저장하고 {Names.Count}개 대상에 적용했습니다({string.Join(", ",Names.Take(3))}) · {MaterialPath}");
    }

    /// <summary>シーンの文字が長くならないよう、1 mm で丸める。</summary>
    private static decimal Meters(float Value)=>decimal.Round((decimal)Value,3);

    /// <summary>AI が作った物を、手で置くときと同じ道で、開いているシーンに置く。元に戻せて、保存していない編集も残る。</summary>
    private DccOpenScenePlacer OpenSceneFor(string Title)=>Place=>{
        if(!this.PlaceInOpenScene(Title,"",Place)){return null;}
        return this.OpenScenePath??this.Current?.Path;
    };
}
