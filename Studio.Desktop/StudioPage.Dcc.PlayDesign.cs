using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>クエスト、ボス、動線、植物の保存と、開いているシーンへの配置。どれも、画面に出す文を返す。</summary>
public sealed partial class StudioPage{
    private static string NoScene=>T(" · シーンを開いていないため、置いていません"," · Not placed because no scene is open"," · No se colocó: no hay escena abierta"," · 未打开场景，未放置"," · 씬이 열려 있지 않아 놓지 않았습니다");

    private string SaveQuestToScene(DccQuestGraphRecipe Recipe,bool Place){
        var Saved=DccAssetBridge.SaveQuestGraphAsset(this.CurrentGameDirectory(),Recipe);
        var Note="";
        var Text=this.PlaceSaved(Recipe.Name,Saved,Place,Scene=>DccQuestScene.Place(Scene,Recipe,this.CurrentGameDirectory(),out Note,this.Workspace.EngineRoot))+DccAssetBridge.NoteText(Note);
        this.RecordDccHistory("Quest",T("クエストの保存: ","Save quest: ","Guardar misión: ","保存任务：","퀘스트 저장: ")+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Text;
    }

    private string SaveBossToScene(DccBossPatternRecipe Recipe,bool Place){
        var Saved=DccAssetBridge.SaveBossPatternAsset(this.CurrentGameDirectory(),Recipe);
        var Note="";
        var Text=this.PlaceSaved(Recipe.Name,Saved,Place,Scene=>DccBossScene.Place(Scene,Recipe,this.CurrentGameDirectory(),out Note))+DccAssetBridge.NoteText(Note);
        this.RecordDccHistory("BossAI",T("ボスの保存: ","Save boss: ","Guardar jefe: ","保存首领：","보스 저장: ")+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Text;
    }

    private string SaveLevelFlow(DccLevelFlowRecipe Recipe,DccLevelFlowReport? Report){
        var Saved=DccAssetBridge.SaveLevelFlowAsset(this.CurrentGameDirectory(),Recipe,Report);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("NavFlow",T("動線の保存: ","Save flow: ","Guardar flujo: ","保存动线：","동선 저장: ")+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        if(Report==null){return T($"条件を保存しました · {Saved.RelativePath} · 今のシーンの結果がないので、結果は保存していません",$"Settings saved · {Saved.RelativePath} · no result for the current scene, so results were not saved",$"Condiciones guardadas · {Saved.RelativePath} · no hay resultado de la escena actual, así que no se guardó",$"已保存条件 · {Saved.RelativePath} · 当前场景没有结果，未保存结果",$"조건을 저장했습니다 · {Saved.RelativePath} · 현재 씬의 결과가 없어 결과는 저장하지 않았습니다");}
        return T($"条件と結果を保存しました · {Saved.RelativePath}",$"Settings and results saved · {Saved.RelativePath}",$"Condiciones y resultados guardados · {Saved.RelativePath}",$"已保存条件和结果 · {Saved.RelativePath}",$"조건과 결과를 저장했습니다 · {Saved.RelativePath}");
    }

    /// <summary>ゲームの道探しが使う範囲を置き、道探しの部品をゲームで使えるようにする。</summary>
    private string PlaceLevelFlow(DccLevelFlowRecipe Recipe,DccLevelFlowReport Report){
        if(!this.PlaceInOpenScene(T("歩ける範囲 ","Walkable area ","Zona transitable ","可行走范围 ","보행 범위 ")+Recipe.Name,"",Scene=>DccLevelFlowScene.Place(Scene,Recipe,Report))){throw new InvalidOperationException(T("シーンを開いてから置いてください。","Open a scene before placing it.","Abre una escena antes de colocarlo.","请打开场景后再放置。","씬을 연 뒤에 놓으세요."));}
        DccAssetBridge.EnablePlugin(this.CurrentGameDirectory(),DccLevelFlowScene.Plugin);
        return T("歩ける範囲を置きました。Ctrl+S でシーンも保存してください。この範囲を歩かせる相手には、NavAgent を付けます","Walkable area placed. Save the scene too with Ctrl+S. Add NavAgent to whoever should walk this area","Zona transitable colocada. Guarda la escena con Ctrl+S. Añade NavAgent a quien deba recorrerla","已放置可行走范围。请用 Ctrl+S 保存场景。要在此范围行走的对象需添加 NavAgent","보행 범위를 놓았습니다. Ctrl+S로 씬도 저장하세요. 이 범위를 걷게 할 대상에는 NavAgent를 붙입니다");
    }

    private string SaveFoliageToScene(DccFoliageRecipe Recipe,bool Place){
        var Saved=DccAssetBridge.SaveFoliageAsset(this.CurrentGameDirectory(),Recipe);
        DccFoliageScatterResult? Scattered=null;
        var Text=this.PlaceSaved(Recipe.Name,Saved,Place,Scene=>DccFoliageScene.Place(Scene,Recipe,this.CurrentGameDirectory(),out Scattered));
        if(Scattered!=null){Text+=" · "+DccFoliageScene.Describe(Scattered);}
        this.RecordDccHistory("Foliage",T("植物の保存: ","Save plant: ","Guardar planta: ","保存植物：","식물 저장: ")+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.SidecarRelativePaths[0]});
        return Text;
    }

    private string PlaceSaved(string Title,DccSavedAssetResult Saved,bool Place,Func<Document,(string Text,string Id)> Work){
        var Text=T("保存しました · ","Saved · ","Guardado · ","已保存 · ","저장했습니다 · ")+Saved.RelativePath;
        if(!Place){
            this.RefreshFilesIfOpen();
            return Text;
        }
        if(!this.PlaceInOpenScene(Title,Saved.RelativePath,Work)){return Text+NoScene;}
        return Text+T(" · シーンに置きました。Ctrl+S でシーンも保存してください"," · Placed in the scene. Save the scene too with Ctrl+S"," · Colocado en la escena. Guárdala con Ctrl+S"," · 已放入场景。请用 Ctrl+S 保存场景"," · 씬에 놓았습니다. Ctrl+S로 씬도 저장하세요");
    }

    private string SaveQuestDialogue(DccDialogueScript Script){
        Script.Title=DccRecipeFiles.FreeName(this.CurrentGameDirectory(),DccTimelineDocument.Folder,DccDialogueScript.Suffix,Script.Title);
        var Saved=DccAssetBridge.SaveDialogueScriptAsset(this.CurrentGameDirectory(),Script);
        this.RefreshFilesIfOpen();
        return T($"会話の台本を保存しました · {Saved.RelativePath} · 会話の画面で開けます",$"Dialogue script saved · {Saved.RelativePath} · open it on the dialogue screen",$"Guion guardado · {Saved.RelativePath} · ábrelo en la pantalla de diálogo",$"已保存对话脚本 · {Saved.RelativePath} · 可在对话画面打开",$"대화 대본을 저장했습니다 · {Saved.RelativePath} · 대화 화면에서 열 수 있습니다");
    }

    private void QuestDialogueToTimeline(DccDialogueScript Script,FrameworkElement Anchor){
        void Apply()=>this.ApplyDialogueToTimeline(DccDialogueCutsceneBuilder.Build(Script,GameDirectory:this.CurrentGameDirectory()));
        if(this.Timeline.IsEmpty){Apply();}
        else{DccAsk.Show(Anchor,T($"タイムラインの「{this.Timeline.Sequence.SequenceId}」が、この会話に替わります。保存したファイルは変わりません。",$"Timeline “{this.Timeline.Sequence.SequenceId}” will be replaced by this conversation. Saved files don't change.",$"La línea de tiempo «{this.Timeline.Sequence.SequenceId}» se sustituirá por esta conversación. Los archivos guardados no cambian.",$"时间轴“{this.Timeline.Sequence.SequenceId}”将被此对话替换。已保存的文件不变。",$"타임라인 “{this.Timeline.Sequence.SequenceId}”이(가) 이 대화로 바뀝니다. 저장한 파일은 바뀌지 않습니다."),T("置き換える","Replace","Sustituir","替换","바꾸기"),Text=>this.Status.Text=Text,Apply);}
    }

    /// <summary>AI の指示にある、終点の物の名前。数だけの指定は昔の「調べる細かさ」なので、名前として扱わない。</summary>
    private static string FlowGoalOf(string Variant){
        if(int.TryParse(Variant,out _)){return "";}
        return Variant;
    }
}
