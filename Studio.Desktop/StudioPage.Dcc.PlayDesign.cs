using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Studio;

/// <summary>クエスト、ボス、動線、植物の保存と、開いているシーンへの配置。どれも、画面に出す文を返す。</summary>
public sealed partial class StudioPage{
    private const string NoScene=" · シーンを開いていないため、置いていません";

    private string SaveQuestToScene(DccQuestGraphRecipe Recipe,bool Place){
        var Saved=DccAssetBridge.SaveQuestGraphAsset(this.CurrentGameDirectory(),Recipe);
        var Note="";
        var Text=this.PlaceSaved(Recipe.Name,Saved,Place,Scene=>DccQuestScene.Place(Scene,Recipe,this.CurrentGameDirectory(),out Note,this.Workspace.EngineRoot))+DccAssetBridge.NoteText(Note);
        this.RecordDccHistory("Quest","クエストの保存: "+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Text;
    }

    private string SaveBossToScene(DccBossPatternRecipe Recipe,bool Place){
        var Saved=DccAssetBridge.SaveBossPatternAsset(this.CurrentGameDirectory(),Recipe);
        var Note="";
        var Text=this.PlaceSaved(Recipe.Name,Saved,Place,Scene=>DccBossScene.Place(Scene,Recipe,this.CurrentGameDirectory(),out Note))+DccAssetBridge.NoteText(Note);
        this.RecordDccHistory("BossAI","ボスの保存: "+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Text;
    }

    private string SaveLevelFlow(DccLevelFlowRecipe Recipe,DccLevelFlowReport? Report){
        var Saved=DccAssetBridge.SaveLevelFlowAsset(this.CurrentGameDirectory(),Recipe,Report);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("NavFlow","動線の保存: "+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        if(Report==null){return $"条件を保存しました · {Saved.RelativePath} · 今のシーンの結果がないので、結果は保存していません";}
        return $"条件と結果を保存しました · {Saved.RelativePath}";
    }

    /// <summary>ゲームの道探しが使う範囲を置き、道探しの部品をゲームで使えるようにする。</summary>
    private string PlaceLevelFlow(DccLevelFlowRecipe Recipe,DccLevelFlowReport Report){
        if(!this.PlaceInOpenScene("歩ける範囲 "+Recipe.Name,"",Scene=>DccLevelFlowScene.Place(Scene,Recipe,Report))){throw new InvalidOperationException("シーンを開いてから置いてください。");}
        DccAssetBridge.EnablePlugin(this.CurrentGameDirectory(),DccLevelFlowScene.Plugin);
        return "歩ける範囲を置きました。Ctrl+S でシーンも保存してください。この範囲を歩かせる相手には、NavAgent を付けます";
    }

    private string SaveFoliageToScene(DccFoliageRecipe Recipe,bool Place){
        var Saved=DccAssetBridge.SaveFoliageAsset(this.CurrentGameDirectory(),Recipe);
        DccFoliageScatterResult? Scattered=null;
        var Text=this.PlaceSaved(Recipe.Name,Saved,Place,Scene=>DccFoliageScene.Place(Scene,Recipe,this.CurrentGameDirectory(),out Scattered));
        if(Scattered!=null){Text+=" · "+DccFoliageScene.Describe(Scattered);}
        this.RecordDccHistory("Foliage","植物の保存: "+Recipe.Name,"Author",new Dictionary<string,string>{["LastAsset"]=Saved.SidecarRelativePaths[0]});
        return Text;
    }

    private string PlaceSaved(string Title,DccSavedAssetResult Saved,bool Place,Func<Document,(string Text,string Id)> Work){
        var Text="保存しました · "+Saved.RelativePath;
        if(!Place){
            this.RefreshFilesIfOpen();
            return Text;
        }
        if(!this.PlaceInOpenScene(Title,Saved.RelativePath,Work)){return Text+NoScene;}
        return Text+" · シーンに置きました。Ctrl+S でシーンも保存してください";
    }

    private string SaveQuestDialogue(DccDialogueScript Script){
        Script.Title=DccRecipeFiles.FreeName(this.CurrentGameDirectory(),DccTimelineDocument.Folder,DccDialogueScript.Suffix,Script.Title);
        var Saved=DccAssetBridge.SaveDialogueScriptAsset(this.CurrentGameDirectory(),Script);
        this.RefreshFilesIfOpen();
        return $"会話の台本を保存しました · {Saved.RelativePath} · 会話の画面で開けます";
    }

    private void QuestDialogueToTimeline(DccDialogueScript Script,FrameworkElement Anchor){
        void Apply()=>this.ApplyDialogueToTimeline(DccDialogueCutsceneBuilder.Build(Script,GameDirectory:this.CurrentGameDirectory()));
        if(this.Timeline.IsEmpty){Apply();}
        else{DccAsk.Show(Anchor,$"タイムラインの「{this.Timeline.Sequence.SequenceId}」が、この会話に替わります。保存したファイルは変わりません。","置き換える",Text=>this.Status.Text=Text,Apply);}
    }

    /// <summary>AI の指示にある、終点の物の名前。数だけの指定は昔の「調べる細かさ」なので、名前として扱わない。</summary>
    private static string FlowGoalOf(string Variant){
        if(int.TryParse(Variant,out _)){return "";}
        return Variant;
    }
}
