using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>効果・天候・手触りの道具と、シーン・タイムライン・3D 画面の橋渡し。</summary>
public sealed partial class StudioPage{
    private (DccSavedAssetResult Saved,bool Placed) SaveDccVfxToAssets(DccVfxRecipe Recipe,float[] Pcm,int SampleRate){
        var Saved=DccAssetBridge.SaveVfxAsset(this.CurrentGameDirectory(),Recipe,Pcm,SampleRate);
        var Placed=this.PlaceInOpenScene(Recipe.Name,Saved.RelativePath,Scene=>DccVfxScene.Place(Scene,Recipe));
        this.RecordDccHistory("Vfx",T($"VFX 保存: {Recipe.Name} ({Recipe.Kind})",$"Save VFX: {Recipe.Name} ({Recipe.Kind})",$"Guardar VFX: {Recipe.Name} ({Recipe.Kind})",$"保存 VFX：{Recipe.Name} ({Recipe.Kind})",$"VFX 저장: {Recipe.Name} ({Recipe.Kind})"),"Author",new Dictionary<string,string>{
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
        this.TimelineSummary.Text=T($"効果の合図を追加しました · {CueName} @ {this.TimelineTick} tick（動画に、この効果の音が入ります）",$"Effect cue added · {CueName} @ {this.TimelineTick} tick (the video includes this effect's sound)",$"Señal de efecto añadida · {CueName} @ {this.TimelineTick} tick (el vídeo incluye su sonido)",$"已添加特效提示 · {CueName} @ {this.TimelineTick} tick（视频中包含该特效声音）",$"효과 신호를 추가했습니다 · {CueName} @ {this.TimelineTick} tick(동영상에 이 효과 소리가 들어갑니다)");
        this.Status.Text=T($"タイムラインへ効果の合図を追加しました · {CueName}",$"Effect cue added to timeline · {CueName}",$"Señal de efecto en la línea de tiempo · {CueName}",$"已向时间轴添加特效提示 · {CueName}",$"타임라인에 효과 신호를 추가했습니다 · {CueName}");
    }
    private string AddTimelineCue(string CueName,string Payload){
        DccTimelineEdits.AddNotify(this.TimelineSequence,new DccMotionNotify(this.TimelineTick,CueName,Payload));
        this.TimelineSelection=null;
        this.CloseSheets();
        this.SetCenter(Center.Timeline);
        this.TimelineEdited(T("合図を追加: ","Add cue: ","Añadir señal: ","添加提示点：","신호 추가: ")+CueName);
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
        this.TimelineEdited(T("天候のキーを登録","Add weather key","Añadir clave de clima","添加天气关键帧","날씨 키 등록"));
        this.RecordDccHistory("Lookdev",T($"ルックデブキー登録: {Settings.Name}@{this.TimelineTick}t",$"Add lookdev key: {Settings.Name}@{this.TimelineTick}t",$"Añadir clave de lookdev: {Settings.Name}@{this.TimelineTick}t",$"添加外观开发关键帧：{Settings.Name}@{this.TimelineTick}t",$"룩뎁 키 등록: {Settings.Name}@{this.TimelineTick}t"),"Author",DccLookdevDirector.ToHistoryParameters(Settings));
        this.TimelineSummary.Text=T($"天候をタイムラインへ登録しました · {Settings.Name} @ {this.TimelineTick}t（太陽・時刻・霧・露出。雲・にじみ・雨は入りません）",$"Weather added to timeline · {Settings.Name} @ {this.TimelineTick}t (sun, time, fog, exposure; clouds, bloom and rain excluded)",$"Clima añadido a la línea de tiempo · {Settings.Name} @ {this.TimelineTick}t (sol, hora, niebla, exposición; sin nubes, halo ni lluvia)",$"已将天气登记到时间轴 · {Settings.Name} @ {this.TimelineTick}t（太阳、时间、雾、曝光；不含云、泛光、雨）",$"날씨를 타임라인에 등록했습니다 · {Settings.Name} @ {this.TimelineTick}t(태양·시각·안개·노출. 구름·번짐·비는 제외)");
        this.Status.Text=T($"ルックデブキーを登録しました · {Settings.Name}",$"Lookdev key added · {Settings.Name}",$"Clave de lookdev registrada · {Settings.Name}",$"已登记外观开发关键帧 · {Settings.Name}",$"룩뎁 키를 등록했습니다 · {Settings.Name}");
    }

    private void BranchLookdevPresetsToMultiverse(IReadOnlyList<DccLookdevSettings> Presets){
        // 先に前の変更を記録する。案の枝に、ほかの道具のファイルが混ざらない。
        this.OpenDccHistory().Settle();
        var Tree=this.EnsureDccHistory();
        var Anchor=Tree.CurrentNodeId;
        foreach(var Preset in Presets){
            Tree.SwitchTo(Anchor);
            this.RecordDccHistory("Lookdev",T($"ルックデブ案: {Preset.Name}",$"Lookdev variant: {Preset.Name}",$"Variante de lookdev: {Preset.Name}",$"外观开发方案：{Preset.Name}",$"룩뎁 안: {Preset.Name}"),"Author",DccLookdevDirector.ToHistoryParameters(Preset));
        }
        this.Status.Text=T($"ルックデブ {Presets.Count} 案を履歴の枝に入れました。履歴の画面で切り替えると、天候も替わります。",$"{Presets.Count} lookdev options added to history branches. Switching in the history screen also changes the weather.",$"{Presets.Count} opciones de lookdev añadidas a ramas del historial. Al cambiar en el historial cambia también el clima.",$"已将 {Presets.Count} 个外观方案放入历史分支。在历史画面切换时天气也会改变。",$"룩뎁 {Presets.Count}안을 기록 가지에 넣었습니다. 기록 화면에서 전환하면 날씨도 바뀝니다.");
    }

    private (DccSavedAssetResult Saved,bool Placed) SaveLookdevToAssets(DccLookdevSettings Settings){
        var Saved=DccAssetBridge.SaveLookdevAsset(this.CurrentGameDirectory(),Settings);
        var Placed=this.PlaceInOpenScene(Settings.Name,Saved.RelativePath,Scene=>DccLookdevScene.Place(Scene,Settings));
        // 置いた後は、シーンの値がそのまま出る。
        if(Placed){this.ShowToolLook(null);}
        this.RecordDccHistory("Lookdev",T($"ルックデブ保存: {Settings.Name}",$"Save lookdev: {Settings.Name}",$"Guardar lookdev: {Settings.Name}",$"保存外观开发：{Settings.Name}",$"룩뎁 저장: {Settings.Name}"),"Author",DccLookdevDirector.ToHistoryParameters(Settings));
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
        this.RecordDccHistory("GameFeel",T($"ゲームフィール保存: {Recipe.Name}",$"Save game feel: {Recipe.Name}",$"Guardar sensación de juego: {Recipe.Name}",$"保存打击感演出：{Recipe.Name}",$"게임 필 저장: {Recipe.Name}"),"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    private void ApplyGameFeelToTimeline(DccGameFeelRecipe Recipe,float[] Pcm,int SampleRate){
        DccAssetBridge.SaveGameFeelAsset(this.CurrentGameDirectory(),Recipe,Pcm,SampleRate);
        var Copy=DccGameFeelRecipe.ReadJson(Recipe.ToJson());
        var CueName=this.AddTimelineCue("GameFeel:"+Copy.Name,Copy.AudioMaterialTag);
        this.TimelineSummary.Text=T($"手触りの合図を追加しました · {CueName} @ {this.TimelineTick}t（止め {Copy.HitstopFrames} コマ / 揺れ {Copy.ShakeAmplitudeMeters:0.00} m。再生と動画に出ます）",$"Game feel cue added · {CueName} @ {this.TimelineTick}t (hit stop {Copy.HitstopFrames} frames / shake {Copy.ShakeAmplitudeMeters:0.00} m; shown in playback and video)",$"Señal de sensación añadida · {CueName} @ {this.TimelineTick}t (pausa {Copy.HitstopFrames} fotogramas / sacudida {Copy.ShakeAmplitudeMeters:0.00} m; visible al reproducir y en vídeo)",$"已添加手感提示 · {CueName} @ {this.TimelineTick}t（顿帧 {Copy.HitstopFrames} 帧 / 震动 {Copy.ShakeAmplitudeMeters:0.00} m，播放和视频中生效）",$"손맛 신호를 추가했습니다 · {CueName} @ {this.TimelineTick}t(정지 {Copy.HitstopFrames}프레임 / 흔들림 {Copy.ShakeAmplitudeMeters:0.00} m. 재생과 동영상에 나타남)");
        this.Status.Text=T($"タイムラインへゲームフィールを登録しました · {CueName}",$"Game feel added to timeline · {CueName}",$"Sensación de juego añadida · {CueName}",$"已向时间轴登记手感 · {CueName}",$"타임라인에 게임 필을 등록했습니다 · {CueName}");
    }
}
