using System.Text.Json.Serialization;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// AOT / BrowserWasm Trimming 完全対応の DCC レシピ用ソース生成 JSON コンテキスト。
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,
    WriteIndented=true,
    DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter=true)]
[JsonSerializable(typeof(DccRecipeDocument))]
[JsonSerializable(typeof(DccVfxRecipe))]
[JsonSerializable(typeof(DccWorldSculptRecipe))]
[JsonSerializable(typeof(DccDialogueScript))]
[JsonSerializable(typeof(DccLocomotionGraph))]
[JsonSerializable(typeof(DccLookdevSettings))]
[JsonSerializable(typeof(DccUiHudRecipe))]
[JsonSerializable(typeof(DccCharacterLookRecipe))]
[JsonSerializable(typeof(DccGameFeelRecipe))]
[JsonSerializable(typeof(DccDungeonRecipe))]
[JsonSerializable(typeof(DccAdaptiveAudioRecipe))]
[JsonSerializable(typeof(DccReleasePackageRecipe))]
[JsonSerializable(typeof(DccShaderGraphRecipe))]
[JsonSerializable(typeof(DccPostProcessRecipe))]
[JsonSerializable(typeof(DccLocalizationRecipe))]
[JsonSerializable(typeof(DccTextureStudioRecipe))]
[JsonSerializable(typeof(DccBalanceRecipe))]
[JsonSerializable(typeof(DccQuestGraphRecipe))]
[JsonSerializable(typeof(DccBossPatternRecipe))]
[JsonSerializable(typeof(DccLevelFlowRecipe))]
[JsonSerializable(typeof(DccCinematicCameraRecipe))]
[JsonSerializable(typeof(DccFoliageRecipe))]
[JsonSerializable(typeof(DccAccessibilityRecipe))]
internal sealed partial class DccRecipeJsonContext:JsonSerializerContext;

/// <summary>
/// AOT / BrowserWasm Trimming 完全対応のシーケンス・音楽マップ用ソース生成 JSON コンテキスト。
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,
    WriteIndented=true)]
[JsonSerializable(typeof(DccSequenceAsset))]
[JsonSerializable(typeof(DccMusicMap))]
internal sealed partial class DccTimelineJsonContext:JsonSerializerContext;
