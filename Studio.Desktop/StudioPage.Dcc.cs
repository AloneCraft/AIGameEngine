using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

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
            ToolTipService.SetToolTip(Button,T($"{Tool.Label}（選択連動ツール）",$"{Tool.Label} (selection tool)",$"{Tool.Label} (herramienta de selección)",$"{Tool.Label}（随选择联动的工具）",$"{Tool.Label}(선택 연동 도구)"));
            this.DccContextTools.Children.Add(Button);
        }
    }

    private static string DccToolShortLabel(string CommandId,string FullLabel)=>CommandId switch{
        "geo.sculpt"=>T("粘土","Clay","Arcilla","黏土","점토"),
        "geo.curve"=>T("カーブ","Curve","Curva","曲线","커브"),
        "geo.csg"=>T("合体","Combine","Unir","合并","합치기"),
        "mat.layer-add"=>T("材質層","Mat layer","Capa mat.","材质层","재질 층"),
        "mat.open-graph"=>T("材質図","Mat graph","Grafo mat.","材质图","재질 그래프"),
        "pixel.brush"=>T("ドット筆","Pixel pen","Pincel px","像素笔","도트 붓"),
        "pixel.fill"=>T("塗る","Fill","Rellenar","填充","칠하기"),
        "pixel.palette"=>T("パレット","Palette","Paleta","调色板","팔레트"),
        "rig.autorig"=>T("自動リグ","Auto rig","Auto rig","自动绑定","자동 리그"),
        "rig.preview-physics"=>T("物理確認","Physics test","Probar física","物理检查","물리 확인"),
        "audio.piano-roll"=>T("ピアノ","Piano","Piano","钢琴","피아노"),
        "audio.hum-to-music"=>T("鼻歌作曲","Hum tune","Tararear","哼唱作曲","콧노래 작곡"),
        "vfx.particles"=>T("粒子","Particles","Partículas","粒子","입자"),
        "vfx.destruction"=>T("破壊","Destruction","Destrucción","破坏","파괴"),
        "vfx.fluid"=>T("流体","Fluid","Fluido","流体","유체"),
        "seq.add-key"=>T("キー登録","Add key","Añadir clave","记录关键帧","키 등록"),
        "seq.export-video"=>T("動画出力","Video out","Vídeo","导出视频","영상 출력"),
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

    private string CurrentGameDirectory()=>this.Workspace.GameDirectory(this.Game??throw new InvalidOperationException(T("ゲームを開いてください。","Open a game first.","Abre un juego primero.","请先打开游戏。","게임을 여세요.")));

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
        this.ShowSceneEdit(Scene,Text,Id,"asset",Title+T(" を配置"," (placed)"," (colocado)"," 的放置"," 배치"),AssetPath);
        this.RefreshSceneViewport(Scene with{Text=Text},Reload:true);
        return true;
    }

    private (DccSavedAssetResult Saved,bool Placed) SaveWorldSculptToScene(DccWorldSculptRecipe Recipe,DccWorldScatterOutput Scatter){
        var Saved=DccAssetBridge.SaveWorldTerrainAsset(this.CurrentGameDirectory(),Recipe,Scatter);
        var TerrainPath=Saved.SidecarRelativePaths[0];
        var Placed=this.PlaceInOpenScene(Recipe.Name,TerrainPath,Scene=>DccWorldScene.Place(Scene,Recipe,Scatter,TerrainPath));
        this.RecordDccHistory("WorldSculpt",T($"ワールド造形保存: {Recipe.Name} (散布 {Scatter.Instances.Count} 個)",$"Save world sculpt: {Recipe.Name} ({Scatter.Instances.Count} scattered)",$"Guardar terreno: {Recipe.Name} ({Scatter.Instances.Count} dispersos)",$"保存世界造型：{Recipe.Name}（散布 {Scatter.Instances.Count} 个）",$"월드 조형 저장: {Recipe.Name} (산포 {Scatter.Instances.Count}개)"),"Author",new Dictionary<string,string>{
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
        this.RecordDccHistory("Dungeon",T($"建築・ダンジョン保存: {Recipe.Name} ({Built.RoomCount}部屋)",$"Save building/dungeon: {Recipe.Name} ({Built.RoomCount} rooms)",$"Guardar edificio/mazmorra: {Recipe.Name} ({Built.RoomCount} salas)",$"保存建筑·地牢：{Recipe.Name}（{Built.RoomCount} 个房间）",$"건축·던전 저장: {Recipe.Name} (방 {Built.RoomCount}개)"),"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return (Saved,Placed);
    }

    private void OpenDccWorkspace(string ToolId){
        if(this.Game==null){
            this.Status.Text=T("ゲームを開いてください。","Open a game first.","Abre un juego primero.","请先打开游戏。","게임을 여세요.");
            return;
        }
        var Pane=ToolPaneOf(ToolId);
        var Title=this.PutTool(Pane,ToolId);
        this.OpenPane(Pane);
        this.Status.Text=T($"開きました · {Title}",$"Opened · {Title}",$"Abierto · {Title}",$"已打开 · {Title}",$"열었습니다 · {Title}");
    }

    private (FrameworkElement Content,string Title) MakeDccWorkspace(string ToolId){
        var TargetName=this.EntityTitle.Text.Length>0?this.EntityTitle.Text:"Scene";
        FrameworkElement Content;
        string Title;
        if(ToolId.StartsWith("geo.",StringComparison.Ordinal)){
            this.GeometryWorkspace??=new DccGeometryPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.SaveShapeToScene);
            this.GeometryWorkspace.SetMode(ToolId);
            Content=this.GeometryWorkspace;
            Title=T($"3D 造形（スカルプト・カーブ・合体） · {TargetName}",$"3D modeling (sculpt, curves, combine) · {TargetName}",$"Modelado 3D (esculpir, curvas, unir) · {TargetName}",$"3D 造型（雕刻、曲线、合并） · {TargetName}",$"3D 조형(스컬프트·커브·합치기) · {TargetName}");
        }else if(ToolId.StartsWith("pixel.",StringComparison.Ordinal)){
            this.PixelWorkspace??=new DccPixelPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.SavePixelToScene,this.SaveTextureStudio,this.ApplyMaterialToSelection);
            this.PixelWorkspace.SetTool(ToolId);
            Content=this.PixelWorkspace;
            Title=T($"2D ドット絵＆シームレス・法線・9-Slice · {TargetName}",$"2D pixel art & seamless, normals, 9-slice · {TargetName}",$"Pixel art 2D, sin costuras, normales, 9-slice · {TargetName}",$"2D 像素画与无缝、法线、九宫格 · {TargetName}",$"2D 도트 & 심리스·노멀·9-Slice · {TargetName}");
        }else if(ToolId.StartsWith("mat.",StringComparison.Ordinal)){
            this.MaterialWorkspace??=new DccMaterialPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.SaveLayerMaterial,this.SaveShaderGraph,this.SavePostProcessToScene,this.ApplyMaterialToSelection);
            if(ToolId=="mat.shadergraph"||ToolId=="mat.open-graph"){this.MaterialWorkspace.SetTabIndex(1);}
            else if(ToolId=="mat.postprocess"){this.MaterialWorkspace.SetTabIndex(2);}
            else{this.MaterialWorkspace.SetTabIndex(0);}
            Content=this.MaterialWorkspace;
            Title=T($"材質・シェーダーノード＆ポスト処理 · {TargetName}",$"Materials, shader nodes & post-processing · {TargetName}",$"Materiales, nodos de shader y posprocesado · {TargetName}",$"材质、着色器节点与后期处理 · {TargetName}",$"재질·셰이더 노드 & 포스트 처리 · {TargetName}");
        }else if(ToolId.StartsWith("rig.",StringComparison.Ordinal)){
            this.RigWorkspace??=new DccRigPane(this.CurrentGameDirectory,Msg=>this.Status.Text=Msg,this.SaveDccRig,this.SaveDccLocomotion,this.SaveDccCharacterLook,this.PickDccFile);
            // 「物理確認」は、髪と布が本当に揺れる見た目の画面を開く。
            this.RigWorkspace.SetTabIndex(ToolId switch{"rig.locomotion"=>1,"rig.look" or "rig.preview-physics"=>2,_=>0});
            Content=this.RigWorkspace;
            Title=T($"自動リグ・モーション試遊・表情揺れ物 · {TargetName}",$"Auto rig, motion test, face & sway · {TargetName}",$"Auto rig, prueba de movimiento, rostro y oscilación · {TargetName}",$"自动绑定、动作试玩、表情与摆动物 · {TargetName}",$"자동 리그·모션 시연·표정·흔들림 · {TargetName}");
        }else if(ToolId.StartsWith("audio.",StringComparison.Ordinal)){
            this.AudioWorkspace??=new DccAudioPane(this.CurrentGameDirectory,this.CurrentDccExportDirectory,Msg=>this.Status.Text=Msg,this.SaveDccMusic,this.SaveDccAdaptiveAudio,this.PickDccFile);
            if(ToolId=="audio.adaptive"){this.AudioWorkspace.SetAdaptiveMode(true);}
            else{this.AudioWorkspace.SetAdaptiveMode(false);this.AudioWorkspace.SetMode(ToolId=="audio.hum-to-music");}
            Content=this.AudioWorkspace;
            Title=T($"音楽・動的BGM・空間音響 · {TargetName}",$"Music, dynamic BGM & spatial audio · {TargetName}",$"Música, BGM dinámico y audio espacial · {TargetName}",$"音乐、动态 BGM 与空间音效 · {TargetName}",$"음악·동적 BGM·공간 음향 · {TargetName}");
        }else if(ToolId.StartsWith("vfx.",StringComparison.Ordinal)){
            this.VfxWorkspace??=new DccVfxPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.SaveDccVfxToAssets,this.AddVfxCueToTimeline);
            this.VfxWorkspace.SetToolMode(ToolId);
            Content=this.VfxWorkspace;
            Title=T($"VFX・破壊・流体（見た目＋物理＋音） · {TargetName}",$"VFX, destruction, fluid (looks + physics + sound) · {TargetName}",$"VFX, destrucción, fluidos (imagen + física + sonido) · {TargetName}",$"特效、破坏、流体（外观＋物理＋声音） · {TargetName}",$"VFX·파괴·유체(외형+물리+소리) · {TargetName}");
        }else if(ToolId=="world.sculpt"||ToolId=="world.dungeon"){
            this.WorldSculptWorkspace??=new DccWorldSculptPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.SaveWorldSculptToScene,this.SaveDungeonToScene);
            this.WorldSculptWorkspace.SetDungeonMode(ToolId=="world.dungeon");
            Content=this.WorldSculptWorkspace;
            Title=T($"ワールド・スカルプト＆建築ダンジョン · {TargetName}",$"World sculpt & building dungeons · {TargetName}",$"Escultura de mundo y mazmorras · {TargetName}",$"世界雕刻与建筑地牢 · {TargetName}",$"월드 스컬프트 & 건축 던전 · {TargetName}");
        }else if(ToolId=="lookdev.director"){
            Content=this.OpenLookdevPane();
            Title=T($"ルックデブ・時間帯＆天候ディレクター · {TargetName}",$"Look dev, time of day & weather director · {TargetName}",$"Look dev, hora del día y clima · {TargetName}",$"外观开发、时段与天气导演 · {TargetName}",$"룩뎁·시간대 & 날씨 디렉터 · {TargetName}");
        }else if(ToolId=="ui.hud"||ToolId=="ui.localization"){
            this.UiHudWorkspace??=this.MakeUiHudPane();
            this.UiHudWorkspace.SetLocalizationMode(ToolId=="ui.localization");
            Content=this.UiHudWorkspace;
            Title=T($"画面（UI/HUD）と言葉 · {TargetName}",$"Screens (UI/HUD) and text · {TargetName}",$"Pantallas (UI/HUD) y textos · {TargetName}",$"界面（UI/HUD）与文字 · {TargetName}",$"화면(UI/HUD)과 문구 · {TargetName}");
        }else if(ToolId=="feel.director"){
            this.GameFeelWorkspace??=new DccGameFeelPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.SaveGameFeelToAssets,this.ApplyGameFeelToTimeline);
            Content=this.GameFeelWorkspace;
            Title=T($"ゲームフィール演出 · {TargetName}",$"Game feel effects · {TargetName}",$"Efectos de sensación de juego · {TargetName}",$"游戏手感演出 · {TargetName}",$"게임 필 연출 · {TargetName}");
        }else if(ToolId=="release.package"||ToolId=="release.balance"){
            this.ReleaseWorkspace??=this.CreateReleasePane();
            this.ReleaseWorkspace.SetBalanceMode(ToolId=="release.balance");
            Content=this.ReleaseWorkspace;
            Title=T("公開の前の検査・広報・バランス","Pre-release audit, publicity & balance","Auditoría, difusión y equilibrio","发布前检查、宣传、平衡","공개 전 검사·홍보·밸런스");
        }else if(ToolId=="capture.performance"||ToolId=="capture.dialogue"){
            this.CaptureWorkspace??=this.CreateCapturePane();
            this.CaptureWorkspace.SetCaptureTab(ToolId=="capture.dialogue");
            this.CaptureWorkspace.RefreshTargets();
            Content=this.CaptureWorkspace;
            Title=T("実写演技・会話カットシーン","Live acting & dialogue cutscenes","Actuación real y cinemáticas de diálogo","真人表演与对话过场","실사 연기·대화 컷신");
        }else if(ToolId=="history.multiverse"){
            this.HistoryWorkspace??=this.MakeHistoryPane();
            this.HistoryWorkspace.RefreshFromHost();
            Content=this.HistoryWorkspace;
            Title=T("マルチバース分岐履歴","Multiverse branch history","Historial de ramas del multiverso","多元宇宙分支历史","멀티버스 분기 기록");
        }else if(ToolId=="style.director"){
            this.StyleWorkspace??=this.CreateStylePane();
            Content=this.StyleWorkspace;
            Title=T("世界観チェッカー","World checker","Verificador de mundo","世界观检查器","세계관 체커");
        }else if(ToolId=="optimize.report"||ToolId=="optimize.dependencies"){
            this.OptimizeWorkspace??=this.CreateOptimizePane();
            this.OptimizeWorkspace.SetDependencyMode(ToolId=="optimize.dependencies");
            Content=this.OptimizeWorkspace;
            Title=T("モデルを軽くする・素材の整理","Lighten models & tidy assets","Aligerar modelos y ordenar recursos","模型轻量化与素材整理","모델 경량화·소재 정리");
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
            Title=T($"遊びの設計と見やすさ · {TargetName}",$"Game design & readability · {TargetName}",$"Diseño de juego y legibilidad · {TargetName}",$"玩法设计与易看性 · {TargetName}",$"놀이 설계와 가독성 · {TargetName}");
        }else{
            this.ExternalGenWorkspace??=new DccExternalGenPane(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,()=>this.DccFilesWritten(T("外のサービスで作った素材","assets made with an external service","recursos creados con un servicio externo","用外部服务制作的素材","외부 서비스로 만든 소재")));
            Content=this.ExternalGenWorkspace;
            Title=T("外のサービスで素材を作る","Make assets with external services","Crear recursos con servicios externos","用外部服务制作素材","외부 서비스로 소재 만들기");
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
