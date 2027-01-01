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
/// および各ツールの窓への接続をまとめる。
/// </summary>
public sealed partial class StudioPage{
    private readonly DccUiShellState DccShell=new();
    private bool DccCompactMode;

    /// <summary>道具の画面とタイムラインの編集中の内容。ゲームごとに分け、切り替えても混ざらず、戻れば続きから使える。</summary>
    private sealed class DccWorkspaces{
        internal DccGeometryPane? GeometryWorkspace;
        internal readonly DccViewportEditSession ViewportEdit=new();
        internal DccViewportEditBars? ViewportEditBars;
        internal DccPixelPane? PixelWorkspace;
        internal DccMaterialPane? MaterialWorkspace;
        internal DccRigPane? RigWorkspace;
        internal DccAudioPane? AudioWorkspace;
        internal DccCapturePane? CaptureWorkspace;
        internal DccExternalGenPane? ExternalGenWorkspace;
        internal DccHistoryPane? HistoryWorkspace;
        internal DccStylePane? StyleWorkspace;
        internal DccOptimizePane? OptimizeWorkspace;
        internal DccVfxPane? VfxWorkspace;
        internal DccWorldSculptPane? WorldSculptWorkspace;
        internal DccLookdevPane? LookdevWorkspace;
        internal DccUiHudPane? UiHudWorkspace;
        internal DccGameFeelPane? GameFeelWorkspace;
        internal DccReleasePackagePane? ReleaseWorkspace;
        internal DccNextGenSuitePane? NextGenSuiteWorkspace;
        internal DccTimelineDocument Timeline=new();
        internal DccRecipeBar? TimelineBar;
        /// <summary>最後に開いたか保存したときの、タイムラインの中身。違えば、まだ保存していない。</summary>
        internal string TimelineKept=new DccTimelineDocument().ToJson();
    }
    private readonly Dictionary<string,DccWorkspaces> DccWorkspacesByGame=new(StringComparer.OrdinalIgnoreCase);
    private DccWorkspaces Dcc=new();
    private ref DccGeometryPane? GeometryWorkspace=>ref this.Dcc.GeometryWorkspace;
    private ref DccPixelPane? PixelWorkspace=>ref this.Dcc.PixelWorkspace;
    private ref DccMaterialPane? MaterialWorkspace=>ref this.Dcc.MaterialWorkspace;
    private ref DccRigPane? RigWorkspace=>ref this.Dcc.RigWorkspace;
    private ref DccAudioPane? AudioWorkspace=>ref this.Dcc.AudioWorkspace;
    private ref DccCapturePane? CaptureWorkspace=>ref this.Dcc.CaptureWorkspace;
    private ref DccExternalGenPane? ExternalGenWorkspace=>ref this.Dcc.ExternalGenWorkspace;
    private ref DccHistoryPane? HistoryWorkspace=>ref this.Dcc.HistoryWorkspace;
    private ref DccStylePane? StyleWorkspace=>ref this.Dcc.StyleWorkspace;
    private ref DccOptimizePane? OptimizeWorkspace=>ref this.Dcc.OptimizeWorkspace;
    private ref DccVfxPane? VfxWorkspace=>ref this.Dcc.VfxWorkspace;
    private ref DccWorldSculptPane? WorldSculptWorkspace=>ref this.Dcc.WorldSculptWorkspace;
    private ref DccLookdevPane? LookdevWorkspace=>ref this.Dcc.LookdevWorkspace;
    private ref DccUiHudPane? UiHudWorkspace=>ref this.Dcc.UiHudWorkspace;
    private ref DccGameFeelPane? GameFeelWorkspace=>ref this.Dcc.GameFeelWorkspace;
    private ref DccReleasePackagePane? ReleaseWorkspace=>ref this.Dcc.ReleaseWorkspace;
    private ref DccNextGenSuitePane? NextGenSuiteWorkspace=>ref this.Dcc.NextGenSuiteWorkspace;
    private DccTimelineDocument Timeline=>this.Dcc.Timeline;
    private DccSequenceAsset TimelineSequence=>this.Dcc.Timeline.Sequence;
    private Dictionary<string,DccVfxRecipe> TimelineVfxRecipes=>this.Dcc.Timeline.VfxRecipes;

    /// <summary>開いているゲームの編集中の内容に切り替える。ゲームを替えた直後に呼ぶ。</summary>
    private void SwitchDccGame(string Name){
        this.SaveDccHistoryToDisk();
        this.SharedDccHistory=null;
        this.ClearToolPanes();
        var IsFirst=!this.DccWorkspacesByGame.TryGetValue(Name,out var Found);
        if(Found==null){
            Found=new();
            this.DccWorkspacesByGame.Add(Name,Found);
        }
        this.Dcc=Found;
        this.CloseSheets();
        this.ShowTimelineDocument();
        // 道具を使う前に履歴を開き、最初の保存から前の中身を控える。
        this.OpenDccHistory();
        if(IsFirst){this.BringBackTimeline();}
    }

    private static readonly SKTypeface? JapaneseTypeface=SKFontManager.Default.MatchCharacter('あ');

    internal static SKFont MakeUiFont(float Size)=>JapaneseTypeface is { } Face?new SKFont(Face,Size):new SKFont{Size=Size};

    internal static WriteableBitmap ToBitmap(SKBitmap Source){
        var Result=new WriteableBitmap(Source.Width,Source.Height);
        using(var Stream=Result.PixelBuffer.AsStream()){Stream.Write(Source.GetPixelSpan());}
        Result.Invalidate();
        return Result;
    }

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
        this.ShowTimelineDocument();
    }

    private void StopDcc(){
        this.SaveDccHistoryToDisk();
        this.StopTimeline();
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

    private string CurrentGameDirectory()=>this.Workspace.GameDirectory(this.Game??throw new InvalidOperationException("ゲームを開いてください。"));

    private string CurrentDccExportDirectory()=>Path.Combine(this.CurrentGameDirectory(),"Exports");

    private void RefreshFilesIfOpen(){
        if(this.Game is { } Name){
            this.LibraryFiles=this.Workspace.Inspect(Name).Files.ToArray();
            this.RefreshContent();
        }
    }

    /// <summary>道具で作った物を、開いているシーンに置く。シーンがなければ置かずに false を返す。</summary>
    private bool PlaceInOpenScene(string Title,string AssetPath,Func<Document,(string Text,string Id)> Place){
        this.RefreshFilesIfOpen();
        if(this.Game==null||this.OpenScenePath==null&&!(this.Current is {} Doc&&IsScenePath(Doc.Path))){return false;}
        var Scene=this.SceneForEdit();
        var (Text,Id)=Place(Scene);
        this.OpenDccHistory().TextEdited(Scene.Path,Scene.Text,Text);
        this.ShowSceneEdit(Scene,Text,Id,"asset",Title+" を配置",AssetPath);
        this.RefreshSceneViewport(Scene with{Text=Text},Reload:true);
        return true;
    }

    private (DccSavedAssetResult Saved,bool Placed) SaveWorldSculptToScene(DccWorldSculptRecipe Recipe,DccWorldScatterOutput Scatter){
        var Saved=DccAssetBridge.SaveWorldTerrainAsset(this.CurrentGameDirectory(),Recipe,Scatter);
        var TerrainPath=Saved.SidecarRelativePaths[0];
        var Placed=this.PlaceInOpenScene(Recipe.Name,TerrainPath,Scene=>DccWorldScene.Place(Scene,Recipe,Scatter,TerrainPath));
        this.RecordDccHistory("WorldSculpt",$"ワールド造形保存: {Recipe.Name} (散布 {Scatter.Instances.Count} 個)","Author",new Dictionary<string,string>{
            ["LastAsset"]=Saved.RelativePath,
            ["ScatterCount"]=Scatter.Instances.Count.ToString(),
            ["RiverCells"]=Scatter.RiverCellCount.ToString()
        });
        return (Saved,Placed);
    }

    private (DccSavedAssetResult Saved,bool Placed) SaveDungeonToScene(DccDungeonRecipe Recipe,DccDungeonBuildResult Built){
        var Saved=DccAssetBridge.SaveDungeonAsset(this.CurrentGameDirectory(),Recipe,Built);
        var ModelPath=Saved.SidecarRelativePaths[0];
        var Placed=this.PlaceInOpenScene(Recipe.Name,ModelPath,Scene=>DccDungeonScene.Place(Scene,Recipe,Built,ModelPath));
        this.RecordDccHistory("Dungeon",$"建築・ダンジョン保存: {Recipe.Name} ({Built.RoomCount}部屋)","Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return (Saved,Placed);
    }

    private void OpenDccWorkspace(string ToolId){
        if(this.Game==null){
            this.Status.Text="ゲームを開いてください。";
            return;
        }
        var Pane=ToolPaneOf(ToolId);
        var Title=this.PutTool(Pane,ToolId);
        this.OpenPane(Pane);
        this.Status.Text=$"開きました · {Title}";
    }

    private (FrameworkElement Content,string Title) MakeDccWorkspace(string ToolId){
        var TargetName=this.EntityTitle.Text.Length>0?this.EntityTitle.Text:"Scene";
        FrameworkElement Content;
        string Title;
        if(ToolId.StartsWith("geo.",StringComparison.Ordinal)){
            this.GeometryWorkspace??=new DccGeometryPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.SaveShapeToScene);
            this.GeometryWorkspace.SetMode(ToolId);
            Content=this.GeometryWorkspace;
            Title=$"3D 造形（スカルプト・カーブ・合体） · {TargetName}";
        }else if(ToolId.StartsWith("pixel.",StringComparison.Ordinal)){
            this.PixelWorkspace??=new DccPixelPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.SavePixelToScene,this.SaveTextureStudio,this.ApplyMaterialToSelection);
            this.PixelWorkspace.SetTool(ToolId);
            Content=this.PixelWorkspace;
            Title=$"2D ドット絵＆シームレス・法線・9-Slice · {TargetName}";
        }else if(ToolId.StartsWith("mat.",StringComparison.Ordinal)){
            this.MaterialWorkspace??=new DccMaterialPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.SaveLayerMaterial,this.SaveShaderGraph,this.SavePostProcessToScene,this.ApplyMaterialToSelection);
            if(ToolId=="mat.shadergraph"||ToolId=="mat.open-graph"){this.MaterialWorkspace.SetTabIndex(1);}
            else if(ToolId=="mat.postprocess"){this.MaterialWorkspace.SetTabIndex(2);}
            else{this.MaterialWorkspace.SetTabIndex(0);}
            Content=this.MaterialWorkspace;
            Title=$"材質・シェーダーノード＆ポスト処理 · {TargetName}";
        }else if(ToolId.StartsWith("rig.",StringComparison.Ordinal)){
            this.RigWorkspace??=new DccRigPane(this.CurrentGameDirectory,Msg=>this.Status.Text=Msg,this.SaveDccRig,this.SaveDccLocomotion,this.SaveDccCharacterLook,this.PickDccFile);
            // 「物理確認」は、髪と布が本当に揺れる見た目の画面を開く。
            this.RigWorkspace.SetTabIndex(ToolId switch{"rig.locomotion"=>1,"rig.look" or "rig.preview-physics"=>2,_=>0});
            Content=this.RigWorkspace;
            Title=$"自動リグ・モーション試遊・表情揺れ物 · {TargetName}";
        }else if(ToolId.StartsWith("audio.",StringComparison.Ordinal)){
            this.AudioWorkspace??=new DccAudioPane(this.CurrentGameDirectory,this.CurrentDccExportDirectory,Msg=>this.Status.Text=Msg,this.SaveDccMusic,this.SaveDccAdaptiveAudio,this.PickDccFile);
            if(ToolId=="audio.adaptive"){this.AudioWorkspace.SetAdaptiveMode(true);}
            else{this.AudioWorkspace.SetAdaptiveMode(false);this.AudioWorkspace.SetMode(ToolId=="audio.hum-to-music");}
            Content=this.AudioWorkspace;
            Title=$"音楽・動的BGM・空間音響 · {TargetName}";
        }else if(ToolId.StartsWith("vfx.",StringComparison.Ordinal)){
            this.VfxWorkspace??=new DccVfxPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.SaveDccVfxToAssets,this.AddVfxCueToTimeline);
            this.VfxWorkspace.SetToolMode(ToolId);
            Content=this.VfxWorkspace;
            Title=$"VFX・破壊・流体（見た目＋物理＋音） · {TargetName}";
        }else if(ToolId=="world.sculpt"||ToolId=="world.dungeon"){
            this.WorldSculptWorkspace??=new DccWorldSculptPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.SaveWorldSculptToScene,this.SaveDungeonToScene);
            this.WorldSculptWorkspace.SetDungeonMode(ToolId=="world.dungeon");
            Content=this.WorldSculptWorkspace;
            Title=$"ワールド・スカルプト＆建築ダンジョン · {TargetName}";
        }else if(ToolId=="lookdev.director"){
            Content=this.OpenLookdevPane();
            Title=$"ルックデブ・時間帯＆天候ディレクター · {TargetName}";
        }else if(ToolId=="ui.hud"||ToolId=="ui.localization"){
            this.UiHudWorkspace??=this.MakeUiHudPane();
            this.UiHudWorkspace.SetLocalizationMode(ToolId=="ui.localization");
            Content=this.UiHudWorkspace;
            Title=$"画面（UI/HUD）と言葉 · {TargetName}";
        }else if(ToolId=="feel.director"){
            this.GameFeelWorkspace??=new DccGameFeelPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.SaveGameFeelToAssets,this.ApplyGameFeelToTimeline);
            Content=this.GameFeelWorkspace;
            Title=$"ゲームフィール演出 · {TargetName}";
        }else if(ToolId=="release.package"||ToolId=="release.balance"){
            this.ReleaseWorkspace??=this.CreateReleasePane();
            this.ReleaseWorkspace.SetBalanceMode(ToolId=="release.balance");
            Content=this.ReleaseWorkspace;
            Title="公開の前の検査・広報・バランス";
        }else if(ToolId=="capture.performance"||ToolId=="capture.dialogue"){
            this.CaptureWorkspace??=this.CreateCapturePane();
            this.CaptureWorkspace.SetCaptureTab(ToolId=="capture.dialogue");
            this.CaptureWorkspace.RefreshTargets();
            Content=this.CaptureWorkspace;
            Title="実写演技・会話カットシーン";
        }else if(ToolId=="history.multiverse"){
            this.HistoryWorkspace??=this.MakeHistoryPane();
            this.HistoryWorkspace.RefreshFromHost();
            Content=this.HistoryWorkspace;
            Title="マルチバース分岐履歴";
        }else if(ToolId=="style.director"){
            this.StyleWorkspace??=this.CreateStylePane();
            Content=this.StyleWorkspace;
            Title="世界観チェッカー";
        }else if(ToolId=="optimize.report"||ToolId=="optimize.dependencies"){
            this.OptimizeWorkspace??=this.CreateOptimizePane();
            this.OptimizeWorkspace.SetDependencyMode(ToolId=="optimize.dependencies");
            Content=this.OptimizeWorkspace;
            Title="モデルを軽くする・素材の整理";
        }else if(ToolId.StartsWith("nextgen.",StringComparison.Ordinal)){
            this.NextGenSuiteWorkspace??=new DccNextGenSuitePane(
                Msg=>this.Status.Text=Msg,
                this.SaveQuestToScene,
                this.SaveBossToScene,
                this.SaveLevelFlow,
                this.SaveCameraToScene,
                this.SaveFoliageToScene,
                this.MakeAccessibilityPane());
            var Mode=ToolId switch{
                "nextgen.boss"=>1,
                "nextgen.flow"=>2,
                "nextgen.camera"=>3,
                "nextgen.foliage"=>4,
                "nextgen.a11y"=>5,
                _=>0
            };
            this.NextGenSuiteWorkspace.ConnectCamera(this.CurrentGameDirectory,this.ReadOpenScene);
            this.NextGenSuiteWorkspace.ConnectDialogue(this.SaveQuestDialogue,this.QuestDialogueToTimeline);
            this.NextGenSuiteWorkspace.ConnectFlow(this.PlaceLevelFlow);
            this.NextGenSuiteWorkspace.ConnectPlay(this.CurrentGameDirectory,this.ReadOpenScene);
            this.NextGenSuiteWorkspace.SetMode(Mode);
            Content=this.NextGenSuiteWorkspace;
            Title=$"遊びの設計と見やすさ · {TargetName}";
        }else{
            this.ExternalGenWorkspace??=new DccExternalGenPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,()=>this.DccFilesWritten("外のサービスで作った素材"));
            Content=this.ExternalGenWorkspace;
            Title="外のサービスで素材を作る";
        }
        return (Content,Title);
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
}
