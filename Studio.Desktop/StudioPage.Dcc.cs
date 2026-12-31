using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// DCC 統合の共通 UI 状態（<see cref="DccUiShellState"/>）、視覚タイムライン（<see cref="DccSequenceAsset"/>）、
/// および各 DCC ワークスペースシート（<see cref="DccSheet"/>）への接続をまとめる。
/// </summary>
public sealed partial class StudioPage{
    private readonly DccUiShellState DccShell=new();
    private readonly DccMusicMap TimelineMusic=new(){Title="StudioTimeline",Bpm=120,BeatsPerBar=4};
    private DccSequenceAsset TimelineSequence=CreateInitialSequence();
    private readonly List<DccCameraCut> TimelineCameraCuts=[
        new(0,90,"MainCamera",55f),
        new(90,180,"CloseUpCam",42f),
    ];
    private DispatcherQueueTimer? TimelineTimer;
    private long TimelineTick;
    private bool UpdatingTimelineSlider;
    private bool UpdatingKeyValue;
    private bool DccCompactMode;

    // 視覚タイムライン描画＆ポインター操作状態
    private Image? TimelineVisualImage;
    private bool TimelineScrubbing;
    private (int TrackIndex,int KeyIndex)? SelectedTimelineKey;
    private bool DraggingSelectedKey;
    private const float TimelineLabelWidth=126f;
    private const float TimelineRulerHeight=24f;
    private const float TimelineCutHeight=22f;
    private const float TimelineRowHeight=28f;

    // ワークスペースの永続インスタンス（閉じても編集状態を保持）
    private DccGeometryPane? GeometryWorkspace;
    private DccPixelPane? PixelWorkspace;
    private DccMaterialPane? MaterialWorkspace;
    private DccRigPane? RigWorkspace;
    private DccAudioPane? AudioWorkspace;
    private DccCapturePane? CaptureWorkspace;
    private DccExternalGenPane? ExternalGenWorkspace;
    private DccHistoryPane? HistoryWorkspace;
    private DccStylePane? StyleWorkspace;
    private DccOptimizePane? OptimizeWorkspace;
    private DccVfxPane? VfxWorkspace;
    private DccWorldSculptPane? WorldSculptWorkspace;
    private DccLookdevPane? LookdevWorkspace;
    private DccUiHudPane? UiHudWorkspace;
    private DccGameFeelPane? GameFeelWorkspace;
    private DccReleasePackagePane? ReleaseWorkspace;
    private DccNextGenSuitePane? NextGenSuiteWorkspace;
    private readonly Dictionary<string,DccVfxRecipe> TimelineVfxRecipes=new(StringComparer.Ordinal);
    private readonly List<DccAudioTrackClip> TimelineDialogueTracks=[];

    private static readonly SKTypeface? JapaneseTypeface=SKFontManager.Default.MatchCharacter('あ');

    internal static SKFont MakeUiFont(float Size)=>JapaneseTypeface is { } Face?new SKFont(Face,Size):new SKFont{Size=Size};

    internal static WriteableBitmap ToBitmap(SKBitmap Source){
        var Result=new WriteableBitmap(Source.Width,Source.Height);
        using(var Stream=Result.PixelBuffer.AsStream()){Stream.Write(Source.GetPixelSpan());}
        Result.Invalidate();
        return Result;
    }

    private static DccSequenceAsset CreateInitialSequence()=>new(){
        SequenceId="studio-main-sequence",
        LengthTicks=180,
        ScalarTracks=[
            new DccScalarTrack{
                TargetPath="Camera.Fov",
                Keys=[new DccScalarKey(0,55.0),new DccScalarKey(90,42.0),new DccScalarKey(180,55.0)],
            },
            new DccScalarTrack{
                TargetPath="Sun.Intensity",
                Keys=[new DccScalarKey(0,1.0),new DccScalarKey(180,1.25)],
            },
        ],
        Notifies=[
            new DccMotionNotify(0,"SceneStart",""),
            new DccMotionNotify(60,"BeatAccent",""),
            new DccMotionNotify(120,"HighlightCue",""),
        ],
    };

    private void InitializeDcc(){
        this.ViewportDock.SizeChanged+=(_,_)=>{
            var Compact=this.ViewportDock.ActualWidth is >0 and <560;
            if(Compact!=this.DccCompactMode){
                this.DccCompactMode=Compact;
                this.RebuildDccContextTools();
            }
        };
        this.InitializeVisualTimeline();
        this.UpdateDccContext(DccSelectionKind.SceneObject);
        this.RefreshTimelineView();
    }

    private void StopDcc(){
        this.SaveDccHistoryToDisk();
        this.TimelineTimer?.Stop();
        this.TimelineTimer=null;
    }

    private void UpdateDccContextFromTypes(IReadOnlyList<string> ComponentTypes){
        var Kind=DccSelectionKind.SceneObject;
        if(ComponentTypes.Any(static T=>T.Contains("Effect",StringComparison.Ordinal)||T.Contains("Particle",StringComparison.Ordinal)||T.Contains("Destruct",StringComparison.Ordinal)||T.Contains("Water",StringComparison.Ordinal)||T.Contains("Fluid",StringComparison.Ordinal))){
            Kind=DccSelectionKind.VfxPhysics;
        }else if(ComponentTypes.Any(static T=>T.Contains("Skeletal",StringComparison.Ordinal)||T.Contains("Locomotion",StringComparison.Ordinal)||T.Contains("Pose",StringComparison.Ordinal))){
            Kind=DccSelectionKind.RigMotion;
        }else if(ComponentTypes.Any(static T=>T.Contains("Audio",StringComparison.Ordinal))){
            Kind=DccSelectionKind.Audio;
        }else if(ComponentTypes.Any(static T=>T.Contains("Sprite",StringComparison.Ordinal)||T.Contains("Pixel",StringComparison.Ordinal))){
            Kind=DccSelectionKind.Pixel2D;
        }else if(ComponentTypes.Any(static T=>T.Contains("Material",StringComparison.Ordinal)||T.Contains("Light",StringComparison.Ordinal))){
            Kind=DccSelectionKind.Material;
        }else if(ComponentTypes.Any(static T=>T.Contains("Mesh",StringComparison.Ordinal)||T.Contains("Terrain",StringComparison.Ordinal))){
            Kind=DccSelectionKind.Geometry3D;
        }
        this.UpdateDccContext(Kind);
    }

    private void UpdateDccContext(DccSelectionKind Kind){
        this.DccShell.Select(Kind);
        this.DccCompactMode=this.ViewportDock?.ActualWidth is >0 and <560;
        this.RebuildDccContextTools();
    }

    private void RebuildDccContextTools(){
        if(this.DccContextTools==null){return;}
        this.DccContextTools.Children.Clear();
        // SceneObject の基本 3 道具（移動・回転・拡縮）は常設トグルと重複させない。
        if(this.DccShell.SelectionKind==DccSelectionKind.SceneObject){return;}
        foreach(var Tool in this.DccShell.GetVisibleTools().Take(3)){
            var Button=this.DccCompactMode
                ?Ui.IconButton(DccToolIcon(Tool.Id),Tool.Label,()=>this.RunDccCommand(Tool))
                :Ui.Button(DccToolIcon(Tool.Id),DccToolShortLabel(Tool.Id,Tool.Label),()=>this.RunDccCommand(Tool));
            AutomationProperties.SetName(Button,Tool.Label);
            ToolTipService.SetToolTip(Button,$"{Tool.Label}（選択連動ツール）");
            this.DccContextTools.Children.Add(Button);
        }
    }

    private static string DccToolShortLabel(string CommandId,string FullLabel)=>CommandId switch{
        "geo.sculpt"=>"粘土",
        "geo.curve"=>"カーブ",
        "geo.csg"=>"合体",
        "mat.layer-add"=>"材質層",
        "mat.open-graph"=>"材質図",
        "pixel.brush"=>"ドット筆",
        "pixel.fill"=>"塗る",
        "pixel.palette"=>"パレット",
        "rig.autorig"=>"自動リグ",
        "rig.preview-physics"=>"物理確認",
        "audio.piano-roll"=>"ピアノ",
        "audio.hum-to-music"=>"鼻歌作曲",
        "vfx.particles"=>"粒子",
        "vfx.destruction"=>"破壊",
        "vfx.fluid"=>"流体",
        "seq.add-key"=>"キー登録",
        "seq.export-video"=>"動画出力",
        _=>FullLabel,
    };

    private void RunDccCommand(DccToolCommand Tool){
        if(!this.DccShell.TryExecuteCommand(Tool.Id,out var Error)){
            this.Status.Text=Error;
            return;
        }
        if(Tool.Id=="seq.add-key"){
            this.SetCenter(Center.Timeline);
            this.AddTimelineKey(this.TimelineAddKeyButton,new RoutedEventArgs());
            return;
        }
        if(Tool.Id=="seq.export-video"){
            this.SetCenter(Center.Timeline);
            this.WriteTimelineVideoFiles(this.TimelineWriteFilesButton,new RoutedEventArgs());
            return;
        }
        this.OpenDccWorkspace(Tool.Id);
    }

    private void OpenVfxWorkspace(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.OpenDccWorkspace("vfx.particles"));
    private void OpenWorldSculptWorkspace(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.OpenDccWorkspace("world.sculpt"));
    private void OpenLookdevWorkspace(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.OpenDccWorkspace("lookdev.director"));
    private void OpenUiHudWorkspace(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.OpenDccWorkspace("ui.hud"));
    private void OpenGameFeelWorkspace(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.OpenDccWorkspace("feel.director"));
    private void OpenReleaseWorkspace(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.OpenDccWorkspace("release.package"));
    private void OpenCaptureWorkspace(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.OpenDccWorkspace("capture.performance"));
    private void OpenExternalGenWorkspace(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.OpenDccWorkspace("external.generate"));
    private void OpenHistoryWorkspace(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.OpenDccWorkspace("history.multiverse"));
    private void OpenStyleWorkspace(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.OpenDccWorkspace("style.director"));
    private void OpenOptimizeWorkspace(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>this.OpenDccWorkspace("optimize.report"));

    private string CurrentGameDirectory()=>this.Game is { } Name
        ?this.Workspace.GameDirectory(Name)
        :Path.Combine(Path.GetTempPath(),"AIGameEngine","SandboxGame");

    private string CurrentDccExportDirectory()=>Path.Combine(this.CurrentGameDirectory(),"Exports");

    private void RefreshFilesIfOpen(){
        if(this.Game is { } Name){
            this.LibraryFiles=this.Workspace.Inspect(Name).Files.ToArray();
            this.RefreshContent();
        }
    }

    private void SaveDccMeshToScene(DccMeshData Mesh,string Label){
        var Saved=DccAssetBridge.SaveGeometryAsGlb(this.CurrentGameDirectory(),Label,Mesh);
        this.RefreshFilesIfOpen();
        if(this.Game!=null&&this.Current is { } Doc&&IsScenePath(Doc.Path)){
            var Scene=this.SceneForEdit();
            var (Text,Id)=SceneEditing.AddImportedMesh(Scene,Label,Saved.RelativePath,HasSkin:false,0,0,0);
            this.ShowSceneEdit(Scene,Text,Id,"asset",Label+" を配置",Saved.RelativePath);
            this.RefreshSceneViewport(Scene with{Text=Text},Reload:true);
            this.Status.Text=$"GLB 保存＋シーン配置完了 · {Saved.RelativePath}";
        }else{
            this.Status.Text=$"GLB を Assets へ保存しました · {Saved.RelativePath}";
        }
        this.RecordDccHistory("Geometry",$"3D モデル保存: {Label}","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Label"]=Label});
    }

    private string SaveDccSpriteToAssets(DccPixelCanvas Canvas){
        var Target=this.EntityTitle.Text.Length>0?this.EntityTitle.Text:"sprite";
        var Saved=DccAssetBridge.SaveSpriteAsPng(this.CurrentGameDirectory(),Target,Canvas);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Pixel2D",$"ドット絵保存: {Target}","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved.RelativePath;
    }

    private string SaveDccMaterialToAssets(DccMaterialRecipe Recipe){
        var Saved=DccAssetBridge.SaveMaterialRecipe(this.CurrentGameDirectory(),Recipe);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Material",$"材質保存: {Recipe.Name}","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["PhysicsTag"]=Recipe.PhysicsMaterialTag});
        return Saved.RelativePath;
    }

    private string SaveDccShaderGraphToAssets(DccShaderGraphRecipe Recipe){
        var Saved=DccAssetBridge.SaveShaderGraphAsset(this.CurrentGameDirectory(),Recipe);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("ShaderGraph",$"シェーダーノード保存: {Recipe.Name} ({Recipe.Preset})","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Preset"]=Recipe.Preset});
        return Saved.RelativePath;
    }

    private string SaveDccPostProcessToAssets(DccPostProcessRecipe Recipe){
        var Saved=DccAssetBridge.SavePostProcessAsset(this.CurrentGameDirectory(),Recipe);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("PostProcess",$"ポスト処理保存: {Recipe.Name} ({Recipe.Preset})","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Preset"]=Recipe.Preset});
        return Saved.RelativePath;
    }

    private string SaveDccMusicToAssets(DccMusicMap Map,float[] Pcm,int SampleRate){
        var Saved=DccAssetBridge.SaveMusicAsset(this.CurrentGameDirectory(),Map,Pcm,SampleRate);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Audio",$"音楽保存: {Map.Title}","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath,["Bpm"]=Map.Bpm.ToString()});
        return Saved.RelativePath;
    }

    private DccSavedAssetResult SaveDccVfxToAssets(DccVfxRecipe Recipe,float[] Pcm,int SampleRate){
        var Saved=DccAssetBridge.SaveVfxAsset(this.CurrentGameDirectory(),Recipe,Pcm,SampleRate);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Vfx",$"VFX 保存: {Recipe.Name} ({Recipe.Kind})","Author",new Dictionary<string,string>{
            ["LastAsset"]=Saved.RelativePath,
            ["VfxKind"]=Recipe.Kind.ToString(),
            ["AudioTag"]=Recipe.AudioMaterialTag
        });
        return Saved;
    }

    private void AddVfxCueToTimeline(DccVfxRecipe Recipe){
        var Copy=DccVfxRecipe.ReadJson(Recipe.ToJson());
        this.TimelineVfxRecipes[Copy.Name]=Copy;
        var NotifyName=$"VFX:{Copy.Name}";
        this.TimelineSequence.Notifies.RemoveAll(N=>N.Tick==this.TimelineTick&&N.Name==NotifyName);
        this.TimelineSequence.Notifies.Add(new DccMotionNotify(this.TimelineTick,NotifyName,Copy.AudioMaterialTag));
        this.TimelineSequence.Notifies.Sort(static (A,B)=>A.Tick.CompareTo(B.Tick));
        this.CloseSheets();
        this.SetCenter(Center.Timeline);
        this.RefreshTimelineView();
        this.RecordDccHistory("Timeline",$"VFX 合図追加: {NotifyName}@{this.TimelineTick}t","Author",new Dictionary<string,string>{
            ["VfxName"]=Copy.Name,
            ["AudioTag"]=Copy.AudioMaterialTag
        });
        this.TimelineSummary.Text=$"VFX 合図を追加しました · {NotifyName} @ {this.TimelineTick} tick（動画書き出し時に {Copy.AudioMaterialTag} 連動 SE を自動合成）";
        this.Status.Text=$"タイムラインへ VFX 合図を追加しました · {NotifyName}";
    }

    private DccSavedAssetResult SaveWorldSculptToScene(DccWorldSculptRecipe Recipe,DccMeshData TerrainMesh,DccWorldScatterOutput Scatter){
        var Saved=DccAssetBridge.SaveWorldTerrainAsset(this.CurrentGameDirectory(),Recipe,TerrainMesh);
        this.RefreshFilesIfOpen();
        var GlbRel=Saved.SidecarRelativePaths.FirstOrDefault();
        if(GlbRel!=null&&this.Game!=null&&this.Current is { } Doc&&IsScenePath(Doc.Path)){
            var Scene=this.SceneForEdit();
            var (Text,Id)=SceneEditing.AddImportedMesh(Scene,Recipe.Name,GlbRel,HasSkin:false,0,0,0);
            this.ShowSceneEdit(Scene,Text,Id);
            this.RefreshSceneViewport(Scene with{Text=Text},Reload:true);
        }
        this.RecordDccHistory("WorldSculpt",$"ワールド造形保存: {Recipe.Name} (散布 {Scatter.Instances.Count} 個)","Author",new Dictionary<string,string>{
            ["LastAsset"]=Saved.RelativePath,
            ["ScatterCount"]=Scatter.Instances.Count.ToString(),
            ["RiverCells"]=Scatter.RiverCellCount.ToString()
        });
        return Saved;
    }

    private void ApplyDialogueCutsceneToTimeline(DccDialogueScript Script,DccDialogueCutsceneResult Cutscene){
        DccAssetBridge.SaveDialogueCutsceneAsset(this.CurrentGameDirectory(),Script,Cutscene);
        this.RefreshFilesIfOpen();
        this.TimelineSequence=Cutscene.Sequence;
        this.TimelineCameraCuts.Clear();
        this.TimelineCameraCuts.AddRange(Cutscene.CameraCuts);
        this.TimelineDialogueTracks.Clear();
        this.TimelineDialogueTracks.AddRange(Cutscene.AudioTracks.Where(static T=>T.Kind==DccAudioTrackKind.Voice));
        this.TimelineScrubber.Maximum=Math.Max(1,this.TimelineSequence.LengthTicks);
        this.TimelineTick=0;
        this.CloseSheets();
        this.SetCenter(Center.Timeline);
        this.RefreshTimelineView();
        this.RecordDccHistory("Timeline",$"会話カットシーン自動生成: {Script.Title} ({Cutscene.Subtitles.Count} セリフ)","Author",new Dictionary<string,string>{
            ["DialogueTitle"]=Script.Title,
            ["CameraCuts"]=Cutscene.CameraCuts.Count.ToString()
        });
        this.TimelineSummary.Text=Cutscene.Summary;
        this.Status.Text=$"会話カットシーンをタイムラインへ展開しました · {Script.Title}";
    }

    private DccSavedAssetResult SaveLocomotionToAssets(DccLocomotionGraph Graph){
        var Saved=DccAssetBridge.SaveLocomotionAsset(this.CurrentGameDirectory(),Graph);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("RigMotion",$"モーション遷移保存: {Graph.Name} ({Graph.GroundMaterialTag})","Author",new Dictionary<string,string>{
            ["LastAsset"]=Saved.RelativePath,
            ["GroundMaterial"]=Graph.GroundMaterialTag
        });
        return Saved;
    }

    private void ApplyLookdevToViewport(DccLookdevSettings Settings,DccAtmosphereEvaluation Eval){
        this.NavigationPreview?.ApplyLookdevPreview(Eval.SunIntensity);
    }

    private void RegisterLookdevTimelineKeys(DccLookdevSettings Settings){
        var Eval=DccLookdevDirector.EvaluateAtmosphere(Settings);
        void UpsertKey(string PathName,double Value){
            var Track=this.TimelineSequence.ScalarTracks.FirstOrDefault(T=>T.TargetPath==PathName);
            if(Track==null){
                Track=new DccScalarTrack{TargetPath=PathName};
                this.TimelineSequence.ScalarTracks.Add(Track);
            }
            Track.Keys.RemoveAll(K=>K.Tick==this.TimelineTick);
            Track.Keys.Add(new DccScalarKey(this.TimelineTick,Math.Round(Value,3)));
            Track.Keys.Sort(static (A,B)=>A.Tick.CompareTo(B.Tick));
        }
        UpsertKey("Sun.Intensity",Eval.SunIntensity);
        UpsertKey("Sky.Hour",Settings.HourOfDay);
        UpsertKey("Fog.Density",Settings.FogDensity);
        UpsertKey("Exposure.Ev",Settings.ExposureEv);
        this.CloseSheets();
        this.SetCenter(Center.Timeline);
        this.RefreshTimelineView();
        this.RecordDccHistory("Lookdev",$"ルックデブキー登録: {Settings.Name}@{this.TimelineTick}t","Author",DccLookdevDirector.ToHistoryParameters(Settings));
        this.TimelineSummary.Text=$"ルックデブ設定をタイムラインへ登録しました · {Settings.Name} @ {this.TimelineTick}t（Sun / Sky / Fog / Exposure）";
        this.Status.Text=$"ルックデブキーを登録しました · {Settings.Name}";
    }

    private void BranchLookdevPresetsToMultiverse(IReadOnlyList<DccLookdevSettings> Presets){
        var Tree=this.EnsureDccHistory();
        var Anchor=Tree.CurrentNodeId;
        foreach(var Preset in Presets){
            Tree.SwitchTo(Anchor);
            this.RecordDccHistory("Lookdev",$"ルックデブ案: {Preset.Name}","Author",DccLookdevDirector.ToHistoryParameters(Preset));
        }
        this.Status.Text=$"ルックデブ {Presets.Count} 案をマルチバース分岐へ登録しました（履歴画面で比較可能）";
    }

    private DccSavedAssetResult SaveLookdevToAssets(DccLookdevSettings Settings){
        var Saved=DccAssetBridge.SaveLookdevAsset(this.CurrentGameDirectory(),Settings);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Lookdev",$"ルックデブ保存: {Settings.Name}","Author",DccLookdevDirector.ToHistoryParameters(Settings));
        return Saved;
    }

    private DccSavedAssetResult SaveInspirationSetToAssets(DccInspirationExtractionResult Extracted){
        var Saved=DccAssetBridge.SaveInspirationSet(this.CurrentGameDirectory(),Extracted);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Style",$"画像世界観セット保存: {Extracted.SourceName}","Author",new Dictionary<string,string>{
            ["LastAsset"]=Saved.RelativePath,
            ["BgmMood"]=Extracted.SuggestedBgmMood,
            ["Bpm"]=Extracted.SuggestedBgmBpm.ToString()
        });
        return Saved;
    }

    private DccSavedAssetResult SaveUiHudToAssets(DccUiHudRecipe Recipe,DccUiAudioResult Sounds){
        var Saved=DccAssetBridge.SaveUiHudAsset(this.CurrentGameDirectory(),Recipe,Sounds);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("UiHud",$"UI/HUD 保存: {Recipe.Name}","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    private DccSavedAssetResult SaveCharacterLookToAssets(DccCharacterLookRecipe Recipe){
        var Saved=DccAssetBridge.SaveCharacterLookAsset(this.CurrentGameDirectory(),Recipe);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("RigMotion",$"キャラ見た目保存: {Recipe.Name} ({Recipe.ActiveOutfit})","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    private DccSavedAssetResult SaveGameFeelToAssets(DccGameFeelRecipe Recipe,float[] Pcm,int SampleRate){
        var Saved=DccAssetBridge.SaveGameFeelAsset(this.CurrentGameDirectory(),Recipe,Pcm,SampleRate);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("GameFeel",$"ゲームフィール保存: {Recipe.Name}","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    private void ApplyGameFeelToTimeline(DccGameFeelRecipe Recipe){
        var NotifyName=$"GameFeel:{Recipe.Name}";
        this.TimelineSequence.Notifies.RemoveAll(N=>N.Tick==this.TimelineTick&&N.Name==NotifyName);
        this.TimelineSequence.Notifies.Add(new DccMotionNotify(this.TimelineTick,NotifyName,Recipe.AudioMaterialTag));
        this.TimelineSequence.Notifies.Sort(static (A,B)=>A.Tick.CompareTo(B.Tick));
        this.CloseSheets();
        this.SetCenter(Center.Timeline);
        this.RefreshTimelineView();
        this.RecordDccHistory("Timeline",$"ゲームフィール合図追加: {NotifyName}@{this.TimelineTick}t","Author");
        this.TimelineSummary.Text=$"ゲームフィール演出をタイムラインへ登録しました · {NotifyName} @ {this.TimelineTick}t（ヒットストップ {Recipe.HitstopFrames}f / シェイク {Recipe.ShakeAmplitudeMeters:0.00}m）";
        this.Status.Text=$"タイムラインへゲームフィールを登録しました · {NotifyName}";
    }

    private DccSavedAssetResult SaveDungeonToScene(DccDungeonRecipe Recipe,DccDungeonBuildResult Built){
        var Saved=DccAssetBridge.SaveDungeonAsset(this.CurrentGameDirectory(),Recipe,Built);
        this.RefreshFilesIfOpen();
        var GlbRel=Saved.SidecarRelativePaths.FirstOrDefault();
        if(GlbRel!=null&&this.Game!=null&&this.Current is { } Doc&&IsScenePath(Doc.Path)){
            var Scene=this.SceneForEdit();
            var (Text,Id)=SceneEditing.AddImportedMesh(Scene,Recipe.Name,GlbRel,HasSkin:false,0,0,0);
            this.ShowSceneEdit(Scene,Text,Id);
            this.RefreshSceneViewport(Scene with{Text=Text},Reload:true);
        }
        this.RecordDccHistory("Dungeon",$"建築・ダンジョン保存: {Recipe.Name} ({Built.RoomCount}部屋)","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    private DccSavedAssetResult SaveAdaptiveAudioToAssets(DccAdaptiveAudioRecipe Recipe,float[] Pcm,int SampleRate){
        var Saved=DccAssetBridge.SaveAdaptiveAudioAsset(this.CurrentGameDirectory(),Recipe,Pcm,SampleRate);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Audio",$"動的音響保存: {Recipe.Name} ({Recipe.State}/{Recipe.ReverbSpace})","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    private DccReleasePackageResult RunReleasePackage(DccReleasePackageRecipe Recipe){
        var Result=DccReleasePackager.GeneratePackage(this.CurrentGameDirectory(),Recipe);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Release",$"広報＆リリース監査出力: {Recipe.GameTitle}","Author",new Dictionary<string,string>{["OutputDir"]=Result.OutputDirectory});
        return Result;
    }

    private DccSavedAssetResult SaveLocalizationToAssets(DccLocalizationRecipe Recipe){
        var Saved=DccAssetBridge.SaveLocalizationAsset(this.CurrentGameDirectory(),Recipe);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Localization",$"多言語辞書保存: {Recipe.Name}","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    private DccSavedAssetResult SaveTextureStudioToAssets(DccTextureStudioRecipe Recipe,DccGeneratedTextureSet Set){
        var Saved=DccAssetBridge.SaveTextureStudioAsset(this.CurrentGameDirectory(),Recipe,Set);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("TextureStudio",$"シームレス・法線保存: {Recipe.Name} ({Recipe.Kind})","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    private DccSavedAssetResult SaveBalanceToAssets(DccBalanceRecipe Recipe,DccBattleSimulationReport Report){
        var Saved=DccAssetBridge.SaveBalanceAsset(this.CurrentGameDirectory(),Recipe,Report);
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Balance",$"ゲームバランス保存: {Recipe.Name} (勝率 {Report.WinRate*100f:0.#}%)","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return Saved;
    }

    private void OpenDccWorkspace(string ToolId){
        var TargetName=this.EntityTitle.Text.Length>0?this.EntityTitle.Text:"Scene";
        FrameworkElement Content;
        string Icon;
        string Title;
        if(ToolId.StartsWith("geo.",StringComparison.Ordinal)){
            this.GeometryWorkspace??=new DccGeometryPane(Msg=>this.Status.Text=Msg,this.SaveDccMeshToScene);
            this.GeometryWorkspace.SetMode(ToolId);
            Content=this.GeometryWorkspace;
            Icon=DccToolIcon(ToolId);
            Title=$"3D 造形（スカルプト・カーブ・合体） · {TargetName}";
        }else if(ToolId.StartsWith("pixel.",StringComparison.Ordinal)){
            this.PixelWorkspace??=new DccPixelPane(this.CurrentDccExportDirectory,Msg=>this.Status.Text=Msg,this.SaveDccSpriteToAssets,this.SaveTextureStudioToAssets);
            this.PixelWorkspace.SetTool(ToolId);
            Content=this.PixelWorkspace;
            Icon=DccToolIcon(ToolId);
            Title=$"2D ドット絵＆シームレス・法線・9-Slice · {TargetName}";
        }else if(ToolId.StartsWith("mat.",StringComparison.Ordinal)){
            this.MaterialWorkspace??=new DccMaterialPane(
                Msg=>this.Status.Text=Msg,
                this.SaveDccMaterialToAssets,
                this.SaveDccShaderGraphToAssets,
                this.SaveDccPostProcessToAssets);
            if(ToolId=="mat.shadergraph"||ToolId=="mat.open-graph"){this.MaterialWorkspace.SetTabIndex(1);}
            else if(ToolId=="mat.postprocess"){this.MaterialWorkspace.SetTabIndex(2);}
            else{this.MaterialWorkspace.SetTabIndex(0);}
            Content=this.MaterialWorkspace;
            Icon=DccToolIcon(ToolId);
            Title=$"材質・シェーダーノード＆ポスト処理 · {TargetName}";
        }else if(ToolId.StartsWith("rig.",StringComparison.Ordinal)){
            this.RigWorkspace??=new DccRigPane(Msg=>this.Status.Text=Msg,this.SaveLocomotionToAssets,this.SaveCharacterLookToAssets);
            if(ToolId=="rig.locomotion"){this.RigWorkspace.SetTabIndex(2);}
            else if(ToolId=="rig.look"){this.RigWorkspace.SetTabIndex(3);}
            else{this.RigWorkspace.SetMode(ToolId=="rig.preview-physics");}
            Content=this.RigWorkspace;
            Icon=DccToolIcon(ToolId);
            Title=$"自動リグ・モーション試遊・表情揺れ物 · {TargetName}";
        }else if(ToolId.StartsWith("audio.",StringComparison.Ordinal)){
            this.AudioWorkspace??=new DccAudioPane(this.CurrentDccExportDirectory,Msg=>this.Status.Text=Msg,this.SaveDccMusicToAssets,this.SaveAdaptiveAudioToAssets);
            if(ToolId=="audio.adaptive"){this.AudioWorkspace.SetAdaptiveMode(true);}
            else{this.AudioWorkspace.SetAdaptiveMode(false);this.AudioWorkspace.SetMode(ToolId=="audio.hum-to-music");}
            Content=this.AudioWorkspace;
            Icon=DccToolIcon(ToolId);
            Title=$"音楽・動的BGM・空間音響 · {TargetName}";
        }else if(ToolId.StartsWith("vfx.",StringComparison.Ordinal)){
            this.VfxWorkspace??=new DccVfxPane(Msg=>this.Status.Text=Msg,this.SaveDccVfxToAssets,this.AddVfxCueToTimeline);
            this.VfxWorkspace.SetToolMode(ToolId);
            Content=this.VfxWorkspace;
            Icon=DccToolIcon(ToolId);
            Title=$"VFX・破壊・流体（見た目＋物理＋音） · {TargetName}";
        }else if(ToolId=="world.sculpt"||ToolId=="world.dungeon"){
            this.WorldSculptWorkspace??=new DccWorldSculptPane(Msg=>this.Status.Text=Msg,this.SaveWorldSculptToScene,this.SaveDungeonToScene);
            this.WorldSculptWorkspace.SetDungeonMode(ToolId=="world.dungeon");
            Content=this.WorldSculptWorkspace;
            Icon=ToolId=="world.dungeon"?"cube":"floor";
            Title=$"ワールド・スカルプト＆建築ダンジョン · {TargetName}";
        }else if(ToolId=="lookdev.director"){
            this.LookdevWorkspace??=new DccLookdevPane(
                Msg=>this.Status.Text=Msg,
                this.ApplyLookdevToViewport,
                this.RegisterLookdevTimelineKeys,
                this.BranchLookdevPresetsToMultiverse,
                this.SaveLookdevToAssets);
            Content=this.LookdevWorkspace;
            Icon="sky";
            Title=$"ルックデブ・時間帯＆天候ディレクター · {TargetName}";
        }else if(ToolId=="ui.hud"||ToolId=="ui.localization"){
            this.UiHudWorkspace??=new DccUiHudPane(Msg=>this.Status.Text=Msg,this.SaveUiHudToAssets,this.SaveLocalizationToAssets);
            this.UiHudWorkspace.SetLocalizationMode(ToolId=="ui.localization");
            Content=this.UiHudWorkspace;
            Icon=ToolId=="ui.localization"?"chat":"panel";
            Title=$"UI / HUD・多言語ローカライズ · {TargetName}";
        }else if(ToolId=="feel.director"){
            this.GameFeelWorkspace??=new DccGameFeelPane(Msg=>this.Status.Text=Msg,this.SaveGameFeelToAssets,this.ApplyGameFeelToTimeline);
            Content=this.GameFeelWorkspace;
            Icon="target";
            Title=$"ゲームフィール演出 · {TargetName}";
        }else if(ToolId=="release.package"||ToolId=="release.balance"){
            this.ReleaseWorkspace??=new DccReleasePackagePane(Msg=>this.Status.Text=Msg,this.RunReleasePackage,this.SaveBalanceToAssets);
            this.ReleaseWorkspace.SetBalanceMode(ToolId=="release.balance");
            Content=this.ReleaseWorkspace;
            Icon=ToolId=="release.balance"?"sliders":"export";
            Title=$"広報・リリース監査＆ゲームバランス · {TargetName}";
        }else if(ToolId=="capture.performance"||ToolId=="capture.dialogue"){
            this.CaptureWorkspace??=new DccCapturePane(this.ApplyPerformanceToTimeline,Msg=>this.Status.Text=Msg,this.ApplyDialogueCutsceneToTimeline);
            this.CaptureWorkspace.SetCaptureTab(ToolId=="capture.dialogue");
            Content=this.CaptureWorkspace;
            Icon="video";
            Title="実写演技・会話カットシーン";
        }else if(ToolId=="history.multiverse"){
            this.HistoryWorkspace??=new DccHistoryPane(
                Msg=>this.Status.Text=Msg,
                this.EnsureDccHistory(),
                this.ApplyHistoryStateToStudio,
                Label=>this.RecordDccHistory("Manual",Label,"Author",new Dictionary<string,string>{["Note"]=Label}));
            this.HistoryWorkspace.RefreshFromHost();
            Content=this.HistoryWorkspace;
            Icon="flow";
            Title="マルチバース分岐履歴";
        }else if(ToolId=="style.director"){
            this.StyleWorkspace??=new DccStylePane(Msg=>this.Status.Text=Msg,this.SaveInspirationSetToAssets);
            Content=this.StyleWorkspace;
            Icon="palette";
            Title="世界観チェッカー＆画像抽出";
        }else if(ToolId=="optimize.report"||ToolId=="optimize.dependencies"){
            this.OptimizeWorkspace??=new DccOptimizePane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.EnsureDccHistory);
            this.OptimizeWorkspace.SetDependencyMode(ToolId=="optimize.dependencies");
            Content=this.OptimizeWorkspace;
            Icon=ToolId=="optimize.dependencies"?"flow":"cube";
            Title="自動最適化・依存グラフ＆アセット整理";
        }else if(ToolId.StartsWith("nextgen.",StringComparison.Ordinal)){
            this.NextGenSuiteWorkspace??=new DccNextGenSuitePane(
                Msg=>this.Status.Text=Msg,
                R=>{var S=DccAssetBridge.SaveQuestGraphAsset(this.CurrentGameDirectory(),R);this.RefreshFilesIfOpen();this.RecordDccHistory("Quest",$"クエスト保存: {R.Name}","Author");return S;},
                R=>{var S=DccAssetBridge.SaveBossPatternAsset(this.CurrentGameDirectory(),R);this.RefreshFilesIfOpen();this.RecordDccHistory("BossAI",$"ボスAI保存: {R.Name}","Author");return S;},
                (R,Rep)=>{var S=DccAssetBridge.SaveLevelFlowAsset(this.CurrentGameDirectory(),R,Rep);this.RefreshFilesIfOpen();this.RecordDccHistory("NavFlow",$"動線NavMesh保存: {R.Name}","Author");return S;},
                R=>{var S=DccAssetBridge.SaveCinematicCameraAsset(this.CurrentGameDirectory(),R);this.RefreshFilesIfOpen();this.RecordDccHistory("Camera",$"シネマカメラ保存: {R.Name}","Author");return S;},
                (R,Built)=>{var S=DccAssetBridge.SaveFoliageAsset(this.CurrentGameDirectory(),R,Built);this.RefreshFilesIfOpen();this.RecordDccHistory("Foliage",$"植生GLB保存: {R.Name}","Author");return S;},
                (R,Rep)=>{var S=DccAssetBridge.SaveAccessibilityAsset(this.CurrentGameDirectory(),R,Rep);this.RefreshFilesIfOpen();this.RecordDccHistory("A11y",$"アクセシビリティ監査保存: {R.Name}","Author");return S;});
            var Mode=ToolId switch{
                "nextgen.boss"=>1,
                "nextgen.flow"=>2,
                "nextgen.camera"=>3,
                "nextgen.foliage"=>4,
                "nextgen.a11y"=>5,
                _=>0
            };
            this.NextGenSuiteWorkspace.SetMode(Mode);
            Content=this.NextGenSuiteWorkspace;
            Icon=Mode switch{1=>"target",2=>"floor",3=>"video",4=>"spark",5=>"eye",_=>"flow"};
            Title=$"次世代ゲームプレイ＆品質 DCC スイート · {TargetName}";
        }else{
            this.ExternalGenWorkspace??=new DccExternalGenPane(Msg=>this.Status.Text=Msg);
            Content=this.ExternalGenWorkspace;
            Icon="ai";
            Title="外部生成・履歴（Provenance）";
        }
        this.DccSheetIcon.Kind=Icon;
        this.DccSheetTitle.Text=Title;
        this.DccContent.Content=Content;
        this.ShowSheet(this.DccSheet);
        this.Status.Text=$"ワークスペースを開きました · {Title}";
    }

    private void ApplyPerformanceToTimeline(DccCapturedPerformance Performance){
        var MaxTick=Math.Max(this.TimelineSequence.LengthTicks,Performance.FacialFrames.Count>0?Performance.FacialFrames[^1].Tick:0L);
        this.TimelineSequence.LengthTicks=MaxTick;
        this.TimelineScrubber.Maximum=MaxTick;

        DccScalarTrack GetOrCreateTrack(string PathName){
            var Existing=this.TimelineSequence.ScalarTracks.FirstOrDefault(T=>T.TargetPath==PathName);
            if(Existing!=null){Existing.Keys.Clear();return Existing;}
            var Created=new DccScalarTrack{TargetPath=PathName};
            this.TimelineSequence.ScalarTracks.Add(Created);
            return Created;
        }
        var MouthTrack=GetOrCreateTrack("Performance.MouthOpen");
        var FovTrack=GetOrCreateTrack("Camera.Fov");
        var Stride=Math.Max(1,Performance.FacialFrames.Count/12);
        for(var Index=0;Index<Performance.FacialFrames.Count;Index+=Stride){
            var Frame=Performance.FacialFrames[Index];
            MouthTrack.Keys.Add(new DccScalarKey(Frame.Tick,Math.Round(Frame.MouthOpen,3)));
            FovTrack.Keys.Add(new DccScalarKey(Frame.Tick,Math.Round(Frame.CameraFovDegrees,2)));
        }
        this.TimelineSequence.Notifies.RemoveAll(static N=>N.Name=="PerformanceStart");
        this.TimelineSequence.Notifies.Add(new DccMotionNotify(0,"PerformanceStart",Performance.PerformanceId));
        this.CloseSheets();
        this.SetCenter(Center.Timeline);
        this.RefreshTimelineView();
        this.RecordDccHistory("Timeline","実写／音声演技を反映","Author",new Dictionary<string,string>{["PerformanceId"]=Performance.PerformanceId});
        this.TimelineSummary.Text=$"実写／音声演技をタイムラインへ反映しました · {Performance.PoseFrames.Count} ポーズ / {Performance.FacialFrames.Count} 表情フレーム ({Performance.PerformanceId})";
        this.Status.Text="演技データをタイムラインへ反映しました";
    }

    private static string DccToolIcon(string CommandId)=>CommandId switch{
        "scene.move"=>"move",
        "scene.rotate"=>"rotate",
        "scene.scale"=>"scale",
        "geo.sculpt"=>"brush",
        "geo.curve"=>"curve",
        "geo.csg"=>"cube",
        "mat.layer-add"=>"layers",
        "mat.open-graph"=>"flow",
        "pixel.brush"=>"brush",
        "pixel.fill"=>"fill",
        "pixel.palette"=>"palette",
        "rig.autorig"=>"rig",
        "rig.preview-physics"=>"motion",
        "audio.piano-roll"=>"sound",
        "audio.hum-to-music"=>"mic",
        "vfx.particles"=>"motion",
        "vfx.destruction"=>"cube",
        "vfx.fluid"=>"layers",
        "seq.add-key"=>"key",
        "seq.export-video"=>"video",
        _=>"sliders",
    };

    // ---- 視覚タイムライン画面 ----

    private void InitializeVisualTimeline(){
        if(this.TimelineVisualHost==null){return;}
        this.TimelineVisualImage=new Image{Stretch=Stretch.Fill,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
        AutomationProperties.SetName(this.TimelineVisualImage,"視覚タイムライン");
        this.TimelineVisualHost.Child=this.TimelineVisualImage;
        this.TimelineVisualHost.SizeChanged+=(_,_)=>this.RedrawVisualTimeline();
        this.TimelineVisualHost.PointerPressed+=this.TimelinePointerPressed;
        this.TimelineVisualHost.PointerMoved+=this.TimelinePointerMoved;
        this.TimelineVisualHost.PointerReleased+=this.TimelinePointerReleased;
    }

    private void TimelinePointerPressed(object Sender,PointerRoutedEventArgs Args){
        var Pos=Args.GetCurrentPoint(this.TimelineVisualHost).Position;
        var Width=Math.Max(260.0,this.TimelineVisualHost.ActualWidth);
        if(Pos.X<TimelineLabelWidth){return;}

        // キーフレームへのヒットテスト
        var Hit=this.HitTestTimelineKey((float)Pos.X,(float)Pos.Y,(float)Width);
        if(Hit is { } Found){
            this.SelectedTimelineKey=Found;
            this.DraggingSelectedKey=true;
            var Key=this.TimelineSequence.ScalarTracks[Found.TrackIndex].Keys[Found.KeyIndex];
            this.SetTimelineTick(Key.Tick);
            this.TimelineVisualHost.CapturePointer(Args.Pointer);
            this.SyncSelectedKeyEditor();
            return;
        }
        // ルーラー・空白クリックでシーク
        this.TimelineScrubbing=true;
        this.TimelineVisualHost.CapturePointer(Args.Pointer);
        this.SetTimelineTick(this.PositionXToTick((float)Pos.X,(float)Width));
    }

    private void TimelinePointerMoved(object Sender,PointerRoutedEventArgs Args){
        if(!this.TimelineScrubbing&&!this.DraggingSelectedKey){return;}
        var Pos=Args.GetCurrentPoint(this.TimelineVisualHost).Position;
        var Width=Math.Max(260.0,this.TimelineVisualHost.ActualWidth);
        var TargetTick=this.PositionXToTick((float)Pos.X,(float)Width);
        if(this.DraggingSelectedKey&&this.SelectedTimelineKey is { } Sel&&Sel.TrackIndex<this.TimelineSequence.ScalarTracks.Count){
            var Track=this.TimelineSequence.ScalarTracks[Sel.TrackIndex];
            if(Sel.KeyIndex<Track.Keys.Count){
                var Old=Track.Keys[Sel.KeyIndex];
                Track.Keys[Sel.KeyIndex]=Old with{Tick=TargetTick};
                Track.Keys.Sort(static (A,B)=>A.Tick.CompareTo(B.Tick));
                var NewIndex=Track.Keys.FindIndex(K=>K.Tick==TargetTick&&Math.Abs(K.Value-Old.Value)<1e-9);
                this.SelectedTimelineKey=(Sel.TrackIndex,Math.Max(0,NewIndex));
            }
        }
        this.SetTimelineTick(TargetTick);
    }

    private void TimelinePointerReleased(object Sender,PointerRoutedEventArgs Args){
        this.TimelineScrubbing=false;
        this.DraggingSelectedKey=false;
        this.TimelineVisualHost.ReleasePointerCapture(Args.Pointer);
    }

    private long PositionXToTick(float X,float TotalWidth){
        var TrackWidth=Math.Max(40f,TotalWidth-TimelineLabelWidth-36f);
        var Ratio=Math.Clamp((X-TimelineLabelWidth)/TrackWidth,0f,1f);
        return (long)Math.Round(Ratio*this.TimelineSequence.LengthTicks);
    }

    private float TickToPositionX(long Tick,float TotalWidth){
        var TrackWidth=Math.Max(40f,TotalWidth-TimelineLabelWidth-36f);
        var MaxTick=Math.Max(1L,this.TimelineSequence.LengthTicks);
        return TimelineLabelWidth+(float)Math.Clamp((double)Tick/MaxTick,0.0,1.0)*TrackWidth;
    }

    private (int TrackIndex,int KeyIndex)? HitTestTimelineKey(float X,float Y,float TotalWidth){
        var BaseY=TimelineRulerHeight+TimelineCutHeight;
        for(var TIndex=0;TIndex<this.TimelineSequence.ScalarTracks.Count;TIndex++){
            var CenterY=BaseY+TIndex*TimelineRowHeight+TimelineRowHeight*0.5f;
            if(MathF.Abs(Y-CenterY)>12f){continue;}
            var Keys=this.TimelineSequence.ScalarTracks[TIndex].Keys;
            for(var KIndex=0;KIndex<Keys.Count;KIndex++){
                var Kx=this.TickToPositionX(Keys[KIndex].Tick,TotalWidth);
                if(MathF.Abs(X-Kx)<=10f){return (TIndex,KIndex);}
            }
        }
        return null;
    }

    private void RedrawVisualTimeline(){
        if(this.TimelineVisualImage==null||this.TimelineVisualHost==null){return;}
        var TrackCount=this.TimelineSequence.ScalarTracks.Count;
        var Width=Math.Clamp((int)Math.Round(this.TimelineVisualHost.ActualWidth),320,1600);
        var Height=(int)Math.Ceiling(TimelineRulerHeight+TimelineCutHeight+TrackCount*TimelineRowHeight+TimelineRowHeight+8);
        this.TimelineVisualHost.Height=Height;

        using var Bitmap=new SKBitmap(new SKImageInfo(Width,Height,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var Canvas=new SKCanvas(Bitmap);
        Canvas.Clear(new SKColor(15,14,20));

        using var LabelBg=new SKPaint{Color=new SKColor(23,21,29),Style=SKPaintStyle.Fill};
        using var GridLine=new SKPaint{Color=new SKColor(43,40,56),StrokeWidth=1};
        using var SubText=new SKPaint{Color=new SKColor(168,162,188),IsAntialias=true};
        using var MainText=new SKPaint{Color=new SKColor(236,232,248),IsAntialias=true};
        using var SmallFont=MakeUiFont(12f);
        using var LabelFont=MakeUiFont(12.5f);

        Canvas.DrawRect(0,0,TimelineLabelWidth,Height,LabelBg);
        Canvas.DrawLine(TimelineLabelWidth,0,TimelineLabelWidth,Height,GridLine);

        // 1. ルーラー目盛り（30 tick ごと）
        Canvas.DrawLine(0,TimelineRulerHeight,Width,TimelineRulerHeight,GridLine);
        var MaxTick=Math.Max(1L,this.TimelineSequence.LengthTicks);
        var Step=MaxTick<=180?30:60;
        for(long T=0;T<=MaxTick;T+=Step){
            var X=this.TickToPositionX(T,Width);
            Canvas.DrawLine(X,0,X,Height,GridLine);
            Canvas.DrawText($"{T}t",X+3,16,SKTextAlign.Left,SmallFont,SubText);
        }
        Canvas.DrawText("ルーラー",8,16,SKTextAlign.Left,LabelFont,SubText);

        // 2. カメラカット帯
        var CutTop=TimelineRulerHeight;
        Canvas.DrawLine(0,CutTop+TimelineCutHeight,Width,CutTop+TimelineCutHeight,GridLine);
        Canvas.DrawText("カメラ",8,CutTop+15,SKTextAlign.Left,LabelFont,SubText);
        SKColor[] CutColors=[new(72,54,126),new(52,86,118),new(88,62,98),new(56,92,84)];
        for(var Index=0;Index<this.TimelineCameraCuts.Count;Index++){
            var Cut=this.TimelineCameraCuts[Index];
            var X1=this.TickToPositionX(Cut.StartTick,Width);
            var X2=this.TickToPositionX(Cut.EndTick,Width);
            using var CutPaint=new SKPaint{Color=CutColors[Index%CutColors.Length],Style=SKPaintStyle.Fill};
            Canvas.DrawRect(X1+1,CutTop+3,Math.Max(4,X2-X1-2),TimelineCutHeight-6,CutPaint);
            Canvas.DrawText(Cut.CameraName,X1+5,CutTop+15,SKTextAlign.Left,SmallFont,MainText);
        }

        // 3. スカラー軌道＋キーフレームひし形
        var BaseY=CutTop+TimelineCutHeight;
        using var CurvePaint=new SKPaint{Color=new SKColor(124,104,210,160),StrokeWidth=1.5f,IsAntialias=true,Style=SKPaintStyle.Stroke};
        using var KeyPaint=new SKPaint{Color=new SKColor(186,162,255),Style=SKPaintStyle.Fill,IsAntialias=true};
        using var KeySelectedPaint=new SKPaint{Color=new SKColor(255,212,96),Style=SKPaintStyle.Fill,IsAntialias=true};
        using var KeyBorder=new SKPaint{Color=new SKColor(20,18,28),StrokeWidth=1.5f,Style=SKPaintStyle.Stroke,IsAntialias=true};

        for(var TIndex=0;TIndex<TrackCount;TIndex++){
            var Track=this.TimelineSequence.ScalarTracks[TIndex];
            var Top=BaseY+TIndex*TimelineRowHeight;
            var CenterY=Top+TimelineRowHeight*0.5f;
            Canvas.DrawLine(0,Top+TimelineRowHeight,Width,Top+TimelineRowHeight,GridLine);
            var ShortName=Track.TargetPath.Length>15?Track.TargetPath[..14]+"…":Track.TargetPath;
            Canvas.DrawText(ShortName,8,CenterY+4,SKTextAlign.Left,LabelFont,MainText);

            if(Track.Keys.Count>=2){
                for(var K=0;K<Track.Keys.Count-1;K++){
                    var X1=this.TickToPositionX(Track.Keys[K].Tick,Width);
                    var X2=this.TickToPositionX(Track.Keys[K+1].Tick,Width);
                    Canvas.DrawLine(X1,CenterY,X2,CenterY,CurvePaint);
                }
            }
            for(var KIndex=0;KIndex<Track.Keys.Count;KIndex++){
                var X=this.TickToPositionX(Track.Keys[KIndex].Tick,Width);
                var IsSel=this.SelectedTimelineKey is { } S&&S.TrackIndex==TIndex&&S.KeyIndex==KIndex;
                var R=IsSel?7f:5.5f;
                var Builder=new SKPathBuilder();
                Builder.MoveTo(X,CenterY-R);
                Builder.LineTo(X+R,CenterY);
                Builder.LineTo(X,CenterY+R);
                Builder.LineTo(X-R,CenterY);
                Builder.Close();
                using var Path=Builder.Detach();
                Canvas.DrawPath(Path,IsSel?KeySelectedPaint:KeyPaint);
                Canvas.DrawPath(Path,KeyBorder);
            }
        }

        // 4. 合図イベント帯（同一 Tick はまとめて重なりを防止）
        var NotifyTop=BaseY+TrackCount*TimelineRowHeight;
        Canvas.DrawText("合図",8,NotifyTop+18,SKTextAlign.Left,LabelFont,SubText);
        using var FlagPaint=new SKPaint{Color=new SKColor(112,214,162),Style=SKPaintStyle.Fill,IsAntialias=true};
        foreach(var Group in this.TimelineSequence.Notifies.GroupBy(static N=>N.Tick).OrderBy(static G=>G.Key)){
            var X=this.TickToPositionX(Group.Key,Width);
            var Label=string.Join(" / ",Group.Select(static N=>N.Name).Distinct());
            Canvas.DrawRect(X-2,NotifyTop+6,4,14,FlagPaint);
            Canvas.DrawText(Label,X+5,NotifyTop+17,SKTextAlign.Left,SmallFont,FlagPaint);
        }

        // 5. 再生ヘッド縦線
        var HeadX=this.TickToPositionX(this.TimelineTick,Width);
        using var HeadPaint=new SKPaint{Color=new SKColor(154,108,255),StrokeWidth=2f};
        Canvas.DrawLine(HeadX,0,HeadX,Height,HeadPaint);
        var CapBuilder=new SKPathBuilder();
        CapBuilder.MoveTo(HeadX-6,0);
        CapBuilder.LineTo(HeadX+6,0);
        CapBuilder.LineTo(HeadX,9);
        CapBuilder.Close();
        using var HeadCap=CapBuilder.Detach();
        Canvas.DrawPath(HeadCap,HeadPaint);

        this.TimelineVisualImage.Source=ToBitmap(Bitmap);
    }

    private void SyncSelectedKeyEditor(){
        if(this.TimelineKeyEditor==null){return;}
        if(this.SelectedTimelineKey is not { } Sel
            ||Sel.TrackIndex<0||Sel.TrackIndex>=this.TimelineSequence.ScalarTracks.Count
            ||Sel.KeyIndex<0||Sel.KeyIndex>=this.TimelineSequence.ScalarTracks[Sel.TrackIndex].Keys.Count){
            this.SelectedTimelineKey=null;
            this.TimelineKeyEditor.Visibility=Visibility.Collapsed;
            return;
        }
        var Track=this.TimelineSequence.ScalarTracks[Sel.TrackIndex];
        var Key=Track.Keys[Sel.KeyIndex];
        this.TimelineSelectedKeyLabel.Text=$"{Track.TargetPath} @ {Key.Tick}t";
        this.UpdatingKeyValue=true;
        try{this.TimelineSelectedKeyValue.Value=Key.Value;}finally{this.UpdatingKeyValue=false;}
        this.TimelineKeyEditor.Visibility=Visibility.Visible;
    }

    private void TimelineKeyValueChanged(NumberBox Sender,NumberBoxValueChangedEventArgs Args){
        if(this.UpdatingKeyValue||double.IsNaN(Args.NewValue)||this.SelectedTimelineKey is not { } Sel){return;}
        if(Sel.TrackIndex>=this.TimelineSequence.ScalarTracks.Count){return;}
        var Track=this.TimelineSequence.ScalarTracks[Sel.TrackIndex];
        if(Sel.KeyIndex>=Track.Keys.Count){return;}
        Track.Keys[Sel.KeyIndex]=Track.Keys[Sel.KeyIndex] with{Value=Math.Round(Args.NewValue,4)};
        this.RefreshTimelineView();
    }

    private void MoveSelectedKeyToCurrentTick(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.SelectedTimelineKey is not { } Sel||Sel.TrackIndex>=this.TimelineSequence.ScalarTracks.Count){return;}
        var Track=this.TimelineSequence.ScalarTracks[Sel.TrackIndex];
        if(Sel.KeyIndex>=Track.Keys.Count){return;}
        var Key=Track.Keys[Sel.KeyIndex];
        Track.Keys.RemoveAt(Sel.KeyIndex);
        Track.Keys.RemoveAll(K=>K.Tick==this.TimelineTick);
        var Moved=Key with{Tick=this.TimelineTick};
        Track.Keys.Add(Moved);
        Track.Keys.Sort(static (A,B)=>A.Tick.CompareTo(B.Tick));
        this.SelectedTimelineKey=(Sel.TrackIndex,Track.Keys.IndexOf(Moved));
        this.RefreshTimelineView();
        this.Status.Text=$"キーを {this.TimelineTick} tick へ移動しました";
    });

    private void DeleteSelectedTimelineKey(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.SelectedTimelineKey is not { } Sel||Sel.TrackIndex>=this.TimelineSequence.ScalarTracks.Count){return;}
        var Track=this.TimelineSequence.ScalarTracks[Sel.TrackIndex];
        if(Sel.KeyIndex>=Track.Keys.Count){return;}
        Track.Keys.RemoveAt(Sel.KeyIndex);
        this.SelectedTimelineKey=null;
        this.RefreshTimelineView();
        this.RecordDccHistory("Timeline","選択キーを削除","Author");
        this.Status.Text="選択中のキーを削除しました";
    });

    private void ClearSelectedTimelineKey(object Sender,RoutedEventArgs Args){
        this.SelectedTimelineKey=null;
        this.SyncSelectedKeyEditor();
        this.RedrawVisualTimeline();
    }

    private void ShowTimeline(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.DccShell.SwitchTab(DccMainTab.Timeline);
        this.SetCenter(Center.Timeline);
        this.RefreshTimelineView();
    });

    private void ToggleTimelinePlayback(object Sender,RoutedEventArgs Args){
        if(this.TimelinePlayToggle.IsChecked==true){
            Ui.SetLabel(this.TimelinePlayToggle,"停止");
            if(this.TimelineTimer==null){
                this.TimelineTimer=this.DispatcherQueue.CreateTimer();
                this.TimelineTimer.Interval=TimeSpan.FromMilliseconds(33);
                this.TimelineTimer.Tick+=(_,_)=>{
                    var Next=this.TimelineTick+2;
                    if(Next>this.TimelineSequence.LengthTicks){Next=0;}
                    this.SetTimelineTick(Next);
                };
            }
            this.TimelineTimer.Start();
        }else{
            Ui.SetLabel(this.TimelinePlayToggle,"再生");
            this.TimelineTimer?.Stop();
        }
    }

    private void RewindTimeline(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.TimelineTimer?.Stop();
        this.TimelinePlayToggle.IsChecked=false;
        Ui.SetLabel(this.TimelinePlayToggle,"再生");
        this.SetTimelineTick(0);
    });

    private void TimelineScrubberChanged(object Sender,RangeBaseValueChangedEventArgs Args){
        if(this.UpdatingTimelineSlider){return;}
        this.SetTimelineTick((long)Math.Round(Args.NewValue));
    }

    private void SetTimelineTick(long Tick){
        this.TimelineTick=Math.Clamp(Tick,0,this.TimelineSequence.LengthTicks);
        this.UpdatingTimelineSlider=true;
        try{this.TimelineScrubber.Value=this.TimelineTick;}finally{this.UpdatingTimelineSlider=false;}
        this.RefreshTimelineView();
    }

    private void AddTimelineKey(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var TargetName=this.EntityTitle.Text.Length>0?this.EntityTitle.Text:"Scene";
        var TrackPath=TargetName+".Weight";
        var TrackIndex=this.TimelineSequence.ScalarTracks.FindIndex(T=>T.TargetPath==TrackPath);
        DccScalarTrack Track;
        if(TrackIndex<0){
            Track=new DccScalarTrack{TargetPath=TrackPath};
            this.TimelineSequence.ScalarTracks.Add(Track);
            TrackIndex=this.TimelineSequence.ScalarTracks.Count-1;
        }else{
            Track=this.TimelineSequence.ScalarTracks[TrackIndex];
        }
        var Value=Math.Round(Math.Sin(this.TimelineTick*0.05)*0.5+0.5,3);
        Track.Keys.RemoveAll(K=>K.Tick==this.TimelineTick);
        var Added=new DccScalarKey(this.TimelineTick,Value);
        Track.Keys.Add(Added);
        Track.Keys.Sort(static (A,B)=>A.Tick.CompareTo(B.Tick));
        this.SelectedTimelineKey=(TrackIndex,Track.Keys.IndexOf(Added));
        this.RefreshTimelineView();
        this.RecordDccHistory("Timeline",$"キー登録: {TrackPath}@{this.TimelineTick}t","Author");
        this.Status.Text=$"キーを登録しました · {TrackPath} @ {this.TimelineTick} tick";
    });

    private void AddTimelineNotify(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Name=$"Cue_{this.TimelineTick}t";
        this.TimelineSequence.Notifies.RemoveAll(N=>N.Tick==this.TimelineTick);
        this.TimelineSequence.Notifies.Add(new DccMotionNotify(this.TimelineTick,Name,""));
        this.TimelineSequence.Notifies.Sort(static (A,B)=>A.Tick.CompareTo(B.Tick));
        this.RefreshTimelineView();
        this.RecordDccHistory("Timeline",$"合図追加: {Name}","Author");
        this.Status.Text=$"合図イベントを追加しました · {Name}";
    });

    private void AddTimelineCameraCut(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Start=this.TimelineTick;
        var End=Math.Min(this.TimelineSequence.LengthTicks,Start+60);
        if(End<=Start){End=Math.Min(this.TimelineSequence.LengthTicks,Start+15);}
        var CamName=$"Cam_{this.TimelineCameraCuts.Count+1}";
        this.TimelineCameraCuts.Add(new DccCameraCut(Start,Math.Max(Start+1,End),CamName,48f));
        this.RefreshTimelineView();
        this.RecordDccHistory("Timeline",$"カメラカット追加: {CamName}","Author");
        this.Status.Text=$"カメラカットを追加しました · {CamName} ({Start}..{End}t)";
    });

    private DccVideoRenderMode SelectedTimelineRenderMode=>this.TimelineQualityToggle?.IsChecked==true
        ?DccVideoRenderMode.PathTracingHighQuality
        :DccVideoRenderMode.RealtimeGame;

    private DccLiveVideoProject BuildTimelineVideoProject(){
        var TotalSeconds=Math.Max(0.5,this.TimelineSequence.LengthTicks/60.0);
        const int Rate=DccAudioSynthEngine.DefaultSampleRate;
        var BgmPatch=new DccAudioPatch(DccWaveKind.Sine,220f,0.01f,0.05f,0.5f,0.05f,4000f,Loop:true,Seed:1u);
        var BgmPcm=DccAudioSynthEngine.Render(BgmPatch,(float)TotalSeconds,Rate);
        var Tracks=new List<DccAudioTrackClip>{
            new("BGM_Main",DccAudioTrackKind.Bgm,0,BgmPcm,Rate,Gain:0.75f,Pan:0f)
        };
        Tracks.AddRange(this.TimelineDialogueTracks);
        var SfxIndex=0;
        foreach(var Notify in this.TimelineSequence.Notifies){
            if(Notify.Name.StartsWith("Sub:",StringComparison.Ordinal)||Notify.Name.StartsWith("Emo:",StringComparison.Ordinal)){
                continue;
            }
            float[] SfxPcm;
            if(Notify.Name.StartsWith("VFX:",StringComparison.Ordinal)){
                var VfxName=Notify.Name[4..];
                if(!this.TimelineVfxRecipes.TryGetValue(VfxName,out var VfxRecipe)){
                    var FallbackTag=string.IsNullOrWhiteSpace(Notify.Payload)?"Magic":Notify.Payload;
                    VfxRecipe=new DccVfxRecipe{
                        Name=VfxName,
                        AudioMaterialTag=FallbackTag,
                        ImpactSpeedMetersPerSec=8.5f,
                        Seed=(uint)(100+SfxIndex)
                    };
                }
                SfxPcm=DccVfxSimulation.SynthesizeImpactAudio(VfxRecipe,Rate).MonoPcm;
            }else{
                var Tag=(SfxIndex%2)==0?"Metal":"Stone";
                SfxPcm=DccAudioSynthEngine.RenderImpact(Tag,6.5f,Seed:(uint)(10+SfxIndex),SampleRate:Rate);
            }
            var Pan=(SfxIndex%2)==0?-0.25f:0.25f;
            Tracks.Add(new DccAudioTrackClip($"SFX_{Notify.Name}",DccAudioTrackKind.Sfx,Notify.Tick,SfxPcm,Rate,Gain:0.65f,Pan:Pan));
            SfxIndex++;
        }
        return new DccLiveVideoProject{
            ProjectId=this.Game??"StudioPreview",
            Sequence=this.TimelineSequence,
            CameraCuts=[..this.TimelineCameraCuts],
            BackgroundAudioPatch=BgmPatch,
            AudioTracks=Tracks,
        };
    }

    private IDccVideoFrameRenderer CreateTimelineFrameRenderer()=>new StudioViewportFrameRenderer(this);

    private sealed class StudioViewportFrameRenderer(StudioPage Page):IDccVideoFrameRenderer{
        private readonly DccSoftwareSceneFrameRenderer SoftwareFallback=new();
        private bool UsedGameView;

        public string RendererName=>this.UsedGameView?"GameViewWebGpu":this.SoftwareFallback.RendererName;

        public byte[] RenderFrame(DccVideoFrameRequest Request){
            Page.NavigationPreview.ApplyTimelinePreview(Request.FovDegrees,Request.SunIntensity);
            if(Page.RunningView is { } ActiveView){
                var Pic=ActiveView.Take();
                if(Pic is {Width:>0,Height:>0,Pixels.Length:>0}&&Pic.Pixels.Length>=Pic.Width*Pic.Height*4){
                    this.UsedGameView=true;
                    return ResizeRgba8Nearest(Pic.Pixels,Pic.Width,Pic.Height,Request.Width,Request.Height);
                }
            }
            return this.SoftwareFallback.RenderFrame(Request);
        }

        private static byte[] ResizeRgba8Nearest(byte[] Src,int SrcW,int SrcH,int DstW,int DstH){
            if(SrcW==DstW&&SrcH==DstH){return [..Src];}
            var Dst=new byte[DstW*DstH*4];
            for(var Y=0;Y<DstH;Y++){
                var Sy=Math.Clamp(Y*SrcH/Math.Max(1,DstH),0,SrcH-1);
                for(var X=0;X<DstW;X++){
                    var Sx=Math.Clamp(X*SrcW/Math.Max(1,DstW),0,SrcW-1);
                    var Si=(Sy*SrcW+Sx)*4;
                    var Di=(Y*DstW+X)*4;
                    Dst[Di]=Src[Si];
                    Dst[Di+1]=Src[Si+1];
                    Dst[Di+2]=Src[Si+2];
                    Dst[Di+3]=255;
                }
            }
            return Dst;
        }
    }

    private void PreviewTimelineExport(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Mode=this.SelectedTimelineRenderMode;
        var Rendered=DccVideoExporter.ExportWithRenderer(this.BuildTimelineVideoProject(),Fps:30,Width:32,Height:18,Language:"ja",Mode:Mode,Renderer:this.CreateTimelineFrameRenderer());
        var Exported=Rendered.Package;
        this.TimelineSummary.Text=$"実レンダリング確認 OK ({Rendered.RendererName} / {Mode}) · {Exported.Frames.Count} フレーム / {Rendered.AudioTrackCount} 音声トラック (AI耳:{(Rendered.AiEarReport.Passed?"合格":"注意")}) / 同期ズレ {Exported.AudioVideoSyncDriftFrames:0.000}f / ハッシュ {Exported.DeterministicHash[..12]}";
        this.Status.Text="タイムラインの実レンダリング＆マルチトラック音声を確認しました";
    });

    private void WriteTimelineVideoFiles(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Mode=this.SelectedTimelineRenderMode;
        var Rendered=DccVideoExporter.ExportWithRenderer(this.BuildTimelineVideoProject(),Fps:30,Width:96,Height:54,Language:"ja",Mode:Mode,Renderer:this.CreateTimelineFrameRenderer());
        var OutDir=Path.Combine(this.CurrentDccExportDirectory(),$"Timeline_{DateTime.Now:yyyyMMdd_HHmmss}");
        var Written=DccVideoFileWriter.WriteRenderedPackageToDirectory(Rendered,OutDir,TryMuxMp4:true);
        var Mp4Note=Written.Mp4Path is null?"（ffmpeg 未導入のため PNG 連番＋ステレオ WAV 出力）":$" / MP4: {Path.GetFileName(Written.Mp4Path)}";
        this.TimelineSummary.Text=$"書き出し完了 ({Rendered.RendererName} / {Mode}) · {Written.FramePngPaths.Count} PNG + ステレオ audio.wav ({Rendered.AudioTrackCount}トラック) + export-manifest.json{Mp4Note} · 出力先: {Written.OutputDirectory}";
        this.Status.Text="実レンダリング動画フレームとステレオ音声 WAV を書き出しました";
    });

    private void ToggleTimelineSync(object Sender,RoutedEventArgs Args){
        if(this.TimelineSyncToggle.IsChecked==true){
            this.RefreshTimelineView();
            this.Status.Text="タイムラインと 3D ビューポートの同期を有効にしました";
        }else{
            this.NavigationPreview.ResetTimelinePreview();
            this.Status.Text="タイムラインと 3D ビューポートの同期を停止しました";
        }
    }

    private void SaveTimelineAsset(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Saved=DccAssetBridge.SaveSequenceAsset(this.CurrentGameDirectory(),this.TimelineSequence,this.TimelineCameraCuts);
        this.RefreshFilesIfOpen();
        this.TimelineSummary.Text=$"シーケンスを Assets へ保存しました · {Saved.RelativePath}";
        this.Status.Text=$"保存完了 · {Saved.RelativePath}";
    });

    private void SyncTimelineToViewport(DccSequenceSample Sample){
        if(this.TimelineSyncToggle?.IsChecked!=true){
            this.NavigationPreview.ResetTimelinePreview();
            return;
        }
        float? Fov=Sample.ScalarValues.TryGetValue("Camera.Fov",out var RawFov)?(float)RawFov:null;
        var ActiveCut=this.TimelineCameraCuts.LastOrDefault(C=>this.TimelineTick>=C.StartTick&&this.TimelineTick<C.EndTick);
        if(ActiveCut!=null&&Fov==null){Fov=ActiveCut.FovDegrees;}
        float? SunScale=Sample.ScalarValues.TryGetValue("Sun.Intensity",out var RawSun)?(float)RawSun:null;
        this.NavigationPreview.ApplyTimelinePreview(Fov,SunScale);
    }

    private void RefreshTimelineView(){
        if(this.TimelineTracks==null){return;}
        var Beat=DccMusicClock.EvaluateAtTick(this.TimelineMusic,this.TimelineTick);
        var Sample=DccUnifiedSequencer.EvaluateAtTick(this.TimelineSequence,this.TimelineTick);
        this.SyncTimelineToViewport(Sample);
        this.TimelineBeatText.Text=$"{this.TimelineTick} tick · {Beat.Bar+1}小節 {Beat.Beat+1}拍 · {this.TimelineMusic.Bpm} BPM";
        this.TimelineTickLabel.Text=$"{this.TimelineTick} / {this.TimelineSequence.LengthTicks}";
        this.TimelineTracks.Children.Clear();
        for(var TrackIndex=0;TrackIndex<this.TimelineSequence.ScalarTracks.Count;TrackIndex++){
            var Track=this.TimelineSequence.ScalarTracks[TrackIndex];
            var Value=Sample.ScalarValues.TryGetValue(Track.TargetPath,out var Evaluated)?Evaluated:0.0;
            var Row=new Grid{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),ColumnSpacing=2,MinHeight=UiScale.ListRow};
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Row.Children.Add(Ui.Line("key",Track.TargetPath));
            var ValText=new TextBlock{Text=$"{Value:0.###}",Foreground=Ui.Brush("UiVioletSoft"),VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(ValText,1);
            var CapturedTrackIndex=TrackIndex;
            var SelectFirstBtn=Ui.Button("sliders",$"{Track.Keys.Count} キー",()=>{
                if(this.TimelineSequence.ScalarTracks[CapturedTrackIndex].Keys.Count>0){
                    this.SelectedTimelineKey=(CapturedTrackIndex,0);
                    this.SyncSelectedKeyEditor();
                    this.RedrawVisualTimeline();
                }
            });
            Grid.SetColumn(SelectFirstBtn,2);
            Row.Children.Add(ValText);
            Row.Children.Add(SelectFirstBtn);
            AutomationProperties.SetName(Row,$"トラック {Track.TargetPath}");
            this.TimelineTracks.Children.Add(Row);
        }
        var EventsText=this.TimelineSequence.Notifies.Count==0?"なし":string.Join(" / ",this.TimelineSequence.Notifies.Select(static E=>$"{E.Tick}t:{E.Name}"));
        var EventRow=new Grid{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),ColumnSpacing=2,MinHeight=UiScale.ListRow};
        EventRow.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        EventRow.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        EventRow.Children.Add(Ui.Line("flag","合図イベント"));
        var EventDetail=new TextBlock{Text=EventsText,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextTrimming=TextTrimming.CharacterEllipsis,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
        ToolTipService.SetToolTip(EventDetail,EventsText);
        Grid.SetColumn(EventDetail,1);
        EventRow.Children.Add(EventDetail);
        this.TimelineTracks.Children.Add(EventRow);

        this.SyncSelectedKeyEditor();
        this.RedrawVisualTimeline();
    }
}
