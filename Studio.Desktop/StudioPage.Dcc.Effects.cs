using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Studio;

/// <summary>効果・天候・手触りの道具と、シーン・タイムライン・3D 画面の橋渡し。</summary>
public sealed partial class StudioPage{
    private (DccSavedAssetResult Saved,bool Placed) SaveDccVfxToAssets(DccVfxRecipe Recipe,float[] Pcm,int SampleRate){
        var Saved=DccAssetBridge.SaveVfxAsset(this.CurrentGameDirectory(),Recipe,Pcm,SampleRate);
        var Placed=this.PlaceInOpenScene(Recipe.Name,Saved.RelativePath,Scene=>DccVfxScene.Place(Scene,Recipe));
        this.RecordDccHistory("Vfx",$"VFX 保存: {Recipe.Name} ({Recipe.Kind})","Author",new Dictionary<string,string>{
            ["LastAsset"]=Saved.RelativePath,
            ["VfxKind"]=Recipe.Kind.ToString(),
            ["AudioTag"]=Recipe.AudioMaterialTag
        });
        return (Saved,Placed);
    }

    /// <summary>合図は名前だけを持つ。中身は Assets/Effects に保存した設定から読むので、Studio を開き直しても同じ音になる。</summary>
    private void AddVfxCueToTimeline(DccVfxRecipe Recipe,float[] Pcm,int SampleRate){
        DccAssetBridge.SaveVfxAsset(this.CurrentGameDirectory(),Recipe,Pcm,SampleRate);
        var Copy=DccVfxRecipe.ReadJson(Recipe.ToJson());
        this.TimelineVfxRecipes[Copy.Name]=Copy;
        var CueName=this.AddTimelineCue("VFX:"+Copy.Name,Copy.AudioMaterialTag);
        this.TimelineSummary.Text=$"効果の合図を追加しました · {CueName} @ {this.TimelineTick} tick（動画に、この効果の音が入ります）";
        this.Status.Text=$"タイムラインへ効果の合図を追加しました · {CueName}";
    }
    private string AddTimelineCue(string CueName,string Payload){
        DccTimelineEdits.AddNotify(this.TimelineSequence,new DccMotionNotify(this.TimelineTick,CueName,Payload));
        this.TimelineSelection=null;
        this.CloseSheets();
        this.SetCenter(Center.Timeline);
        this.TimelineEdited("合図を追加: "+CueName);
        this.RefreshFilesIfOpen();
        return CueName;
    }

    private void RegisterLookdevTimelineKeys(DccLookdevSettings Settings){
        var Eval=DccLookdevDirector.EvaluateAtmosphere(Settings);
        void UpsertKey(string PathName,double Value)=>DccTimelineEdits.SetKey(this.TimelineSequence,PathName,this.TimelineTick,Math.Round(Value,3));
        UpsertKey("Sun.Intensity",Eval.SunIntensity);
        UpsertKey("Sun.Azimuth",Settings.SunAzimuthDegrees);
        UpsertKey("Sky.Hour",Settings.HourOfDay);
        UpsertKey("Fog.Density",Settings.FogDensity);
        UpsertKey("Exposure.Ev",Settings.ExposureEv);
        this.CloseSheets();
        this.SetCenter(Center.Timeline);
        this.TimelineSelection=null;
        this.TimelineEdited("天候のキーを登録");
        this.RecordDccHistory("Lookdev",$"ルックデブキー登録: {Settings.Name}@{this.TimelineTick}t","Author",DccLookdevDirector.ToHistoryParameters(Settings));
        this.TimelineSummary.Text=$"天候をタイムラインへ登録しました · {Settings.Name} @ {this.TimelineTick}t（太陽・時刻・霧・露出。雲・にじみ・雨は入りません）";
        this.Status.Text=$"ルックデブキーを登録しました · {Settings.Name}";
    }

    private void BranchLookdevPresetsToMultiverse(IReadOnlyList<DccLookdevSettings> Presets){
        // 先に前の変更を記録する。案の枝に、ほかの道具のファイルが混ざらない。
        this.OpenDccHistory().Settle();
        var Tree=this.EnsureDccHistory();
        var Anchor=Tree.CurrentNodeId;
        foreach(var Preset in Presets){
            Tree.SwitchTo(Anchor);
            this.RecordDccHistory("Lookdev",$"ルックデブ案: {Preset.Name}","Author",DccLookdevDirector.ToHistoryParameters(Preset));
        }
        this.Status.Text=$"ルックデブ {Presets.Count} 案を履歴の枝に入れました。履歴の画面で切り替えると、天候も替わります。";
    }

    private (DccSavedAssetResult Saved,bool Placed) SaveLookdevToAssets(DccLookdevSettings Settings){
        var Saved=DccAssetBridge.SaveLookdevAsset(this.CurrentGameDirectory(),Settings);
        var Placed=this.PlaceInOpenScene(Settings.Name,Saved.RelativePath,Scene=>DccLookdevScene.Place(Scene,Settings));
        // 置いた後は、シーンの値がそのまま出る。
        if(Placed){this.ShowToolLook(null);}
        this.RecordDccHistory("Lookdev",$"ルックデブ保存: {Settings.Name}","Author",DccLookdevDirector.ToHistoryParameters(Settings));
        return (Saved,Placed);
    }
    private DccLookdevPane OpenLookdevPane()=>this.LookdevWorkspace??=new DccLookdevPane(
        Msg=>this.Status.Text=Msg,
        this.CurrentGameDirectory,
        Settings=>this.ShowToolLook(DccLookdevScene.Environment(Settings)),
        this.RegisterLookdevTimelineKeys,
        this.BranchLookdevPresetsToMultiverse,
        this.SaveLookdevToAssets);
    /// <summary>履歴の天候を、道具の画面と 3D 画面に戻す。シーンは、保存するまで変えない。</summary>
    private void RestoreLookdev(DccProjectState State){
        if(!State.Sections.TryGetValue("Lookdev",out var Saved)||!Saved.TryGetValue("SettingsJson",out var Json)){
            this.ShowToolLook(null);
            return;
        }
        this.OpenLookdevPane().Show(DccLookdevSettings.ReadJson(Json));
    }

    private DccSavedAssetResult SaveGameFeelToAssets(DccGameFeelRecipe Recipe,float[] Pcm,int SampleRate){
        var Saved=DccAssetBridge.SaveGameFeelAsset(this.CurrentGameDirectory(),Recipe,Pcm,SampleRate);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("GameFeel",$"ゲームフィール保存: {Recipe.Name}","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    private void ApplyGameFeelToTimeline(DccGameFeelRecipe Recipe,float[] Pcm,int SampleRate){
        DccAssetBridge.SaveGameFeelAsset(this.CurrentGameDirectory(),Recipe,Pcm,SampleRate);
        var Copy=DccGameFeelRecipe.ReadJson(Recipe.ToJson());
        var CueName=this.AddTimelineCue("GameFeel:"+Copy.Name,Copy.AudioMaterialTag);
        this.TimelineSummary.Text=$"手触りの合図を追加しました · {CueName} @ {this.TimelineTick}t（止め {Copy.HitstopFrames} コマ / 揺れ {Copy.ShakeAmplitudeMeters:0.00} m。再生と動画に出ます）";
        this.Status.Text=$"タイムラインへゲームフィールを登録しました · {CueName}";
    }
}
