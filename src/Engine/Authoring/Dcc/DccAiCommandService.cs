using System.Globalization;
using System.Numerics;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccAiGeometryResult(
    string RelativePath,
    string AssetName,
    string ShapeKind,
    int VertexCount,
    int TriangleCount,
    int ClusterCount,
    int ColliderCount,
    string? ScenePath,
    string? PlacedNodeId,
    string? SceneRevision,
    string Summary);

public sealed record DccAiMaterialResult(
    string RelativePath,
    IReadOnlyList<string> ShaderRelativePaths,
    string MaterialName,
    string StructureHash,
    string PhysicsMaterialTag,
    string AudioMaterialTag,
    string Summary);

public sealed record DccAiSpriteResult(
    string RelativePath,
    string AssetName,
    string Motif,
    int Width,
    int Height,
    string Summary);

public sealed record DccAiMusicResult(
    string RelativePath,
    string WavRelativePath,
    string Title,
    int Bpm,
    int NoteCount,
    bool AiEarPassed,
    double LoudnessLufs,
    string Summary);

public sealed record DccAiVfxResult(
    string RelativePath,
    string AudioWavRelativePath,
    string EffectCSharpRelativePath,
    string AssetName,
    string Kind,
    string Preset,
    string AudioMaterialTag,
    bool AiEarPassed,
    double LoudnessLufs,
    string Summary);

public sealed record DccAiWorldResult(
    string RelativePath,
    string GlbRelativePath,
    string AssetName,
    int ScatterCount,
    int RiverCellCount,
    int RoadCellCount,
    bool StylePassed,
    string Summary);

public sealed record DccAiLocomotionResult(
    string RelativePath,
    string AssetName,
    string GroundMaterialTag,
    int TransitionCount,
    bool FootstepAiEarPassed,
    string Summary);

public sealed record DccAiLookdevResult(
    string RelativePath,
    string AssetName,
    string Preset,
    float HourOfDay,
    float SunIntensity,
    string Summary);

public sealed record DccAiUiHudResult(
    string UiRelativePath,
    string ThemeRelativePath,
    string AssetName,
    string Preset,
    bool SafeAreaPassed,
    bool AudioAiEarPassed,
    string Summary);

public sealed record DccAiCharacterLookResult(
    string RelativePath,
    string AssetName,
    string ActiveOutfit,
    int SpringChainCount,
    string Summary);

public sealed record DccAiGameFeelResult(
    string RelativePath,
    string AudioWavRelativePath,
    string AssetName,
    int HitstopFrames,
    bool AudioAiEarPassed,
    string Summary);

public sealed record DccAiDungeonResult(
    string RelativePath,
    string GlbRelativePath,
    string AssetName,
    int RoomCount,
    int DoorCount,
    bool PathReachable,
    int ColliderCount,
    string Summary);

public sealed record DccAiAdaptiveAudioResult(
    string RelativePath,
    string AudioWavRelativePath,
    string AssetName,
    int ActiveLayerCount,
    bool AiEarPassed,
    string Summary);

public sealed record DccAiShaderGraphResult(
    string RelativePath,
    IReadOnlyList<string> ShaderRelativePaths,
    string AssetName,
    string Preset,
    int NodeCount,
    string StructureHash,
    string Summary);

public sealed record DccAiPostProcessResult(
    string RelativePath,
    IReadOnlyList<string> ShaderRelativePaths,
    string AssetName,
    string Preset,
    string TonemapMode,
    string StructureHash,
    string Summary);

public sealed record DccAiLocalizationResult(
    string RelativePath,
    string CsvRelativePath,
    int EntryCount,
    int OverflowCount,
    bool Passed,
    string Summary);

public sealed record DccAiTextureStudioResult(
    string RelativePath,
    IReadOnlyList<string> OutputRelativePaths,
    string AssetName,
    string Kind,
    float SeamError,
    bool IsSeamless,
    string Summary);

public enum DccAiCommandKind{
    Geometry,
    Material,
    ShaderGraph,
    PostProcess,
    Localization,
    SeamlessTexture,
    AssetDependencies,
    GameBalance,
    QuestGraph,
    BossPattern,
    LevelFlow,
    CinematicCamera,
    FoliageStudio,
    AccessibilityAudit,
    Sprite,
    Music,
    Vfx,
    WorldTerrain,
    DialogueCutscene,
    LocomotionGraph,
    LookdevPreset,
    InspirationStyle,
    UiHud,
    CharacterLook,
    GameFeel,
    DungeonLayout,
    AdaptiveAudio,
    ReleasePackage,
    TimelineExport,
    StyleAudit,
    OptimizeReport,
    Undo,
    Redo,
    UndoAi,
    CharacterRig,
    Help
}

/// <param name="Options">速さや大きさなど、「名前=値」の指定。</param>
/// <param name="Problem">読み取れなかった理由。空でなければ、実行しないでそのまま出す。</param>
public sealed record DccAiParsedCommand(
    DccAiCommandKind Kind,
    string AssetName,
    string Variant,
    bool PlaceInScene=true,
    string? ColorHex=null,
    IReadOnlyDictionary<string,string>? Options=null,
    string Problem="");

/// <summary>
/// MCP サーバーと Studio 右パネル AI チャットの双方から共通に呼び出す、AI ファースト DCC コマンドサービス。
/// すべての生成結果は決定論的に構築し、ゲームの <c>Assets/</c> または <c>Exports/</c> へ標準形式で保存する。
/// </summary>
public static partial class DccAiCommandService{
    public static DccAiWorldResult GenerateWorldTerrain(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="EmeraldValley",
        int GridSize=20,
        bool PlaceInScene=true,
        string? ScenePath=null,DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        if(GridSize is <8 or >64){throw new ArgumentOutOfRangeException(nameof(GridSize),T($"地形の大きさは 8 から 64 マスまでです。指定された値: {GridSize}",$"Terrain size must be 8 to 64 cells. Given: {GridSize}",$"El tamaño del terreno va de 8 a 64 casillas. Valor indicado: {GridSize}",$"地形大小范围为 8 到 64 格。指定的值: {GridSize}",$"지형 크기는 8에서 64칸까지입니다. 지정한 값: {GridSize}"));}
        var SafeName=DccRecipeFiles.FreeName(GameDir,"Assets/Worlds",".terrain.json",DccAssetBridge.SanitizeFileStem(AssetName,"dcc_world"));
        var Recipe=DccWorldSculptRecipe.CreateDefault(SafeName,GridSize);
        var Scatter=DccWorldSculptEngine.EvaluateAndScatter(Recipe);
        var Saved=DccAssetBridge.SaveWorldTerrainAsset(GameDir,Recipe,Scatter);
        var GlbRel=Saved.SidecarRelativePaths[0];
        string? PlacedScene=null;
        if(PlaceInScene){PlacedScene=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccWorldScene.Place(Doc,Recipe,Scatter,GlbRel),OpenScene);}
        var Verdict=Scatter.StyleAudit.Passed?T("合格","passed","correcto","合格","합격"):T("注意","warning","atención","注意","주의");
        var Summary=T($"ワールド・スカルプト生成完了: {Saved.RelativePath} + {GlbRel}（道 {Scatter.RoadCellCount} / 川 {Scatter.RiverCellCount} セル / 散布 {Scatter.Instances.Count} 個 / 世界観:{Verdict}）",$"World sculpt generated: {Saved.RelativePath} + {GlbRel} (road {Scatter.RoadCellCount} / river {Scatter.RiverCellCount} cells / {Scatter.Instances.Count} scattered / style: {Verdict})",$"Esculpido de mundo generado: {Saved.RelativePath} + {GlbRel} (camino {Scatter.RoadCellCount} / río {Scatter.RiverCellCount} celdas / {Scatter.Instances.Count} dispersos / estilo: {Verdict})",$"世界雕刻生成完成: {Saved.RelativePath} + {GlbRel}（道路 {Scatter.RoadCellCount} / 河流 {Scatter.RiverCellCount} 格 / 散布 {Scatter.Instances.Count} 个 / 世界观:{Verdict}）",$"월드 스컬프트 생성 완료: {Saved.RelativePath} + {GlbRel} (길 {Scatter.RoadCellCount} / 강 {Scatter.RiverCellCount}셀 / 배치 {Scatter.Instances.Count}개 / 세계관: {Verdict})")+PlacedText(PlaceInScene,PlacedScene);
        return new DccAiWorldResult(Saved.RelativePath,GlbRel,SafeName,Scatter.Instances.Count,Scatter.RiverCellCount,Scatter.RoadCellCount,Scatter.StyleAudit.Passed,Summary);
    }

    public static DccAiDungeonResult GenerateDungeonLayout(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="StoneDungeon",
        string Theme="stone_dungeon",
        int RoomCount=4,
        bool PlaceInScene=true,
        string? ScenePath=null,DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccRecipeFiles.FreeName(GameDir,"Assets/Worlds",".dungeon.json",DccAssetBridge.SanitizeFileStem(AssetName,"dcc_dungeon"));
        var ParsedTheme=Theme.Trim().ToLowerInvariant() switch{
            "castle" or "castle_hall" or "castlehall" or "城" or "castillo" or "城堡" or "성"=>DccArchitectureTheme.CastleHall,
            "village" or "village_house" or "villagehouse" or "民家" or "村" or "aldea" or "村庄" or "마을"=>DccArchitectureTheme.VillageHouse,
            "temple" or "ruined_temple" or "ruinedtemple" or "神殿" or "templo" or "神庙" or "신전"=>DccArchitectureTheme.RuinedTemple,
            "stone_dungeon" or "stonedungeon" or "dungeon" or "stone" or "石造り" or "piedra" or "石造" or "석조"=>DccArchitectureTheme.StoneDungeon,
            _=>throw UnknownValue(T("建築の見本","Building preset","Muestra de arquitectura","建筑示例","건축 견본"),Theme,"stone_dungeon, castle, village, temple")
        };
        var Recipe=DccDungeonRecipe.CreatePreset(ParsedTheme,SafeName);
        if(RoomCount is <2 or >8){throw new ArgumentOutOfRangeException(nameof(RoomCount),T($"部屋の数は 2 から 8 までです。指定された値: {RoomCount}",$"The number of rooms must be 2 to 8. Given: {RoomCount}",$"El número de salas va de 2 a 8. Valor indicado: {RoomCount}",$"房间数范围为 2 到 8。指定的值: {RoomCount}",$"방 수는 2에서 8까지입니다. 지정한 값: {RoomCount}"));}
        Recipe.RoomCount=RoomCount;
        var Built=DccDungeonGenerator.Build(Recipe);
        var Saved=DccAssetBridge.SaveDungeonAsset(GameDir,Recipe,Built);
        var GlbRel=Saved.SidecarRelativePaths.FirstOrDefault()??$"Assets/Models/{SafeName}_dungeon.glb";
        string? PlacedScene=null;
        if(PlaceInScene){PlacedScene=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccDungeonScene.Place(Doc,Recipe,Built,Saved.SidecarRelativePaths[0]),OpenScene);}
        var Path_=Built.IsPathReachable?T("通れる","passable","transitable","可通行","통과 가능"):T("通れない","blocked","bloqueado","不可通行","통과 불가");
        var Summary=T($"建築・ダンジョン生成完了: {Saved.RelativePath} + {GlbRel}（{Built.RoomCount} 部屋 / 扉ヒンジ {Built.DoorCount} / コライダー {Built.Colliders.Count} / 入口からゴール:{Path_}）",$"Building/dungeon generated: {Saved.RelativePath} + {GlbRel} ({Built.RoomCount} rooms / {Built.DoorCount} door hinges / {Built.Colliders.Count} colliders / entrance to goal: {Path_})",$"Edificio/mazmorra generado: {Saved.RelativePath} + {GlbRel} ({Built.RoomCount} salas / {Built.DoorCount} bisagras / {Built.Colliders.Count} colisionadores / de la entrada a la meta: {Path_})",$"建筑・地牢生成完成: {Saved.RelativePath} + {GlbRel}（{Built.RoomCount} 个房间 / 门铰链 {Built.DoorCount} / 碰撞体 {Built.Colliders.Count} / 从入口到终点:{Path_}）",$"건축·던전 생성 완료: {Saved.RelativePath} + {GlbRel} (방 {Built.RoomCount}개 / 문 경첩 {Built.DoorCount} / 콜라이더 {Built.Colliders.Count} / 입구에서 목표까지: {Path_})")+PlacedText(PlaceInScene,PlacedScene);
        return new DccAiDungeonResult(Saved.RelativePath,GlbRel,SafeName,Built.RoomCount,Built.DoorCount,Built.IsPathReachable,Built.Colliders.Count,Summary);
    }

    public static (byte R,byte G,byte B) ParseHexColor(string? Hex){
        if(string.IsNullOrWhiteSpace(Hex)){return (154,108,255);}
        var Clean=Hex.Trim().TrimStart('#');
        if(Clean.Length==6&&byte.TryParse(Clean[..2],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var R)
            &&byte.TryParse(Clean[2..4],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var G)
            &&byte.TryParse(Clean[4..6],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var B)){
            return (R,G,B);
        }
        return (154,108,255);
    }
}
