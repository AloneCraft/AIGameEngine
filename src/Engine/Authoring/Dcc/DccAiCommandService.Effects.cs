using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring.Dcc;

/// <summary>AI と MCP からの、効果・天候・手触りの作成。画面の保存と同じ処理を使う。</summary>
public static partial class DccAiCommandService{
    /// <param name="Intensity">光の粒の明るさ（0.2〜8）。省くと見本の値。壊れる物と水には使えない。</param>
    public static DccAiVfxResult GenerateVfx(
        GameWorkspace Workspace,
        string GameName,
        string AssetName,
        string Preset="fire",
        string? ColorHex=null,
        float? Intensity=null,
        bool PlaceInScene=true,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Chosen=Preset.Trim().ToLowerInvariant() switch{
            "fire" or "explosion" or "fire_explosion" or "fireexplosion" or "炎" or "fuego" or "火焰" or "불꽃"=>DccVfxPreset.FireExplosion,
            "blue_magic" or "magic" or "blue_flame" or "blue" or "魔法" or "magia" or "마법"=>DccVfxPreset.BlueMagicFlame,
            "slash" or "sword_slash" or "sword" or "斬撃" or "tajo" or "斩击" or "베기"=>DccVfxPreset.SwordSlash,
            "stone_shatter" or "shatter" or "destruction" or "stone" or "破壊" or "destrucción" or "破坏" or "파괴"=>DccVfxPreset.StoneShatter,
            "metal_crash" or "metal" or "crash" or "金属" or "금속"=>DccVfxPreset.MetalCrash,
            "water_splash" or "water" or "fluid" or "splash" or "水" or "agua" or "물"=>DccVfxPreset.WaterSplash,
            _=>throw UnknownValue(T("効果の見本","Effect preset","Muestra de efecto","特效示例","효과 견본"),Preset,"fire, blue_magic, slash, stone_shatter, metal_crash, water_splash")
        };
        var Recipe=DccVfxRecipe.CreatePreset(Chosen,"Draft");
        if(Intensity is {} Bright){
            if(Recipe.Kind!=DccVfxKind.ParticleBurst){throw new ArgumentException(T("明るさ（intensity）は、光の粒の効果だけに使えます。壊れる物と水では省いてください。","intensity applies only to light particle effects. Omit it for destruction and water.","intensity solo sirve para efectos de partículas de luz. Omítelo en destrucción y agua.","亮度（intensity）只能用于光粒子特效。破坏物和水请省略。","밝기(intensity)는 빛 입자 효과에만 쓸 수 있습니다. 파괴물과 물에서는 생략하세요."),nameof(Intensity));}
            if(!(Bright>=0.2f&&Bright<=8f)){throw new ArgumentOutOfRangeException(nameof(Intensity),T("明るさ（intensity）は 0.2 から 8 の間にしてください。","intensity must be between 0.2 and 8.","intensity debe estar entre 0.2 y 8.","亮度（intensity）请设在 0.2 到 8 之间。","밝기(intensity)는 0.2에서 8 사이로 하세요."));}
            Recipe.EmissiveIntensity=Bright;
        }
        if(!string.IsNullOrWhiteSpace(ColorHex)){
            if(!System.Text.RegularExpressions.Regex.IsMatch(ColorHex.Trim(),"^#?[0-9A-Fa-f]{6}$")){throw UnknownValue(T("色","Color","Color","颜色","색"),ColorHex,T("#3399FF のような 6 桁","6 digits such as #3399FF","6 dígitos como #3399FF","如 #3399FF 的 6 位","#3399FF 같은 6자리"));}
            var (R,G,B)=ParseHexColor(ColorHex);
            var Scale=Recipe.Kind==DccVfxKind.ParticleBurst?Math.Max(0.4f,Recipe.EmissiveIntensity*0.85f):1f;
            (Recipe.LinearColorR,Recipe.LinearColorG,Recipe.LinearColorB)=(R/255f*Scale,G/255f*Scale,B/255f*Scale);
        }
        Recipe.Name=DccRecipeFiles.FreeName(GameDir,"Assets/Effects",".vfx.json",DccAssetBridge.SanitizeFileStem(AssetName,"dcc_vfx"));
        var Audio=DccVfxSimulation.SynthesizeImpactAudio(Recipe);
        var Saved=DccAssetBridge.SaveVfxAsset(GameDir,Recipe,Audio.MonoPcm,Audio.SampleRate);
        var Wav=Saved.SidecarRelativePaths.First(static Item=>Item.EndsWith(".wav",StringComparison.OrdinalIgnoreCase));
        var Code=Saved.SidecarRelativePaths.First(static Item=>Item.EndsWith(".cs",StringComparison.OrdinalIgnoreCase));
        string? Placed=null;
        if(PlaceInScene){Placed=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccVfxScene.Place(Doc,Recipe),OpenScene);}
        var Verdict=Audio.AiEarReport.Passed?T("合格","passed","correcto","合格","합격"):T("注意","warning","atención","注意","주의");
        var Summary=T($"効果を作りました: {Saved.RelativePath} + {Wav} + {Code}（{Recipe.Kind}/{Recipe.Preset}, 音:{Recipe.AudioMaterialTag}, AI耳:{Verdict}, {Audio.AiEarReport.EstimatedLoudnessLufs:0.0} LUFS）。ゲームのコードからは {DccVfxSource.CallLine(Recipe.Name)}",$"Created an effect: {Saved.RelativePath} + {Wav} + {Code} ({Recipe.Kind}/{Recipe.Preset}, sound: {Recipe.AudioMaterialTag}, AI ear: {Verdict}, {Audio.AiEarReport.EstimatedLoudnessLufs:0.0} LUFS). From game code: {DccVfxSource.CallLine(Recipe.Name)}",$"Efecto creado: {Saved.RelativePath} + {Wav} + {Code} ({Recipe.Kind}/{Recipe.Preset}, sonido: {Recipe.AudioMaterialTag}, oído de IA: {Verdict}, {Audio.AiEarReport.EstimatedLoudnessLufs:0.0} LUFS). Desde el código del juego: {DccVfxSource.CallLine(Recipe.Name)}",$"已生成特效: {Saved.RelativePath} + {Wav} + {Code}（{Recipe.Kind}/{Recipe.Preset}, 声音:{Recipe.AudioMaterialTag}, AI听检:{Verdict}, {Audio.AiEarReport.EstimatedLoudnessLufs:0.0} LUFS）。游戏代码中调用: {DccVfxSource.CallLine(Recipe.Name)}",$"효과를 만들었습니다: {Saved.RelativePath} + {Wav} + {Code} ({Recipe.Kind}/{Recipe.Preset}, 소리: {Recipe.AudioMaterialTag}, AI 귀: {Verdict}, {Audio.AiEarReport.EstimatedLoudnessLufs:0.0} LUFS). 게임 코드에서는 {DccVfxSource.CallLine(Recipe.Name)}")+PlacedText(PlaceInScene,Placed);
        return new DccAiVfxResult(Saved.RelativePath,Wav,Code,Recipe.Name,Recipe.Kind.ToString(),Recipe.Preset.ToString(),Recipe.AudioMaterialTag,Audio.AiEarReport.Passed,Audio.AiEarReport.EstimatedLoudnessLufs,Summary);
    }

    public static DccAiLookdevResult GenerateLookdevPreset(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="GoldenSunset",
        string Preset="sunset",
        bool PlaceInScene=true,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Chosen=Preset.Trim().ToLowerInvariant() switch{
            "morning" or "朝" or "mañana" or "早晨" or "아침"=>DccTimeOfDayPreset.Morning,
            "noon" or "day" or "昼" or "mediodía" or "中午" or "낮"=>DccTimeOfDayPreset.Noon,
            "sunset" or "evening" or "夕景" or "夕方" or "atardecer" or "黄昏" or "노을"=>DccTimeOfDayPreset.Sunset,
            "rainy" or "night" or "rainynight" or "rainy_night" or "雨夜" or "夜" or "noche" or "夜晚" or "밤"=>DccTimeOfDayPreset.RainyNight,
            _=>throw UnknownValue(T("天候の見本","Weather preset","Muestra de clima","天气示例","날씨 견본"),Preset,"morning, noon, sunset, rainy")
        };
        var SafeName=DccRecipeFiles.FreeName(GameDir,"Assets/Lookdev",".lookdev.json",DccAssetBridge.SanitizeFileStem(AssetName,"dcc_lookdev"));
        var Settings=DccLookdevSettings.CreatePreset(Chosen,SafeName);
        var Eval=DccLookdevDirector.EvaluateAtmosphere(Settings);
        var Saved=DccAssetBridge.SaveLookdevAsset(GameDir,Settings);
        string? Placed=null;
        if(PlaceInScene){Placed=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccLookdevScene.Place(Doc,Settings),OpenScene);}
        var Summary=T($"天候を作りました: {Saved.RelativePath}（{Settings.Preset} / {Settings.HourOfDay:0.0} 時 / 太陽の強さ {Eval.SunIntensity:0.00} / 霧 {Settings.FogDensity:0.00}）",$"Created weather: {Saved.RelativePath} ({Settings.Preset} / {Settings.HourOfDay:0.0} h / sun intensity {Eval.SunIntensity:0.00} / fog {Settings.FogDensity:0.00})",$"Clima creado: {Saved.RelativePath} ({Settings.Preset} / {Settings.HourOfDay:0.0} h / intensidad solar {Eval.SunIntensity:0.00} / niebla {Settings.FogDensity:0.00})",$"已生成天气: {Saved.RelativePath}（{Settings.Preset} / {Settings.HourOfDay:0.0} 时 / 太阳强度 {Eval.SunIntensity:0.00} / 雾 {Settings.FogDensity:0.00}）",$"날씨를 만들었습니다: {Saved.RelativePath} ({Settings.Preset} / {Settings.HourOfDay:0.0}시 / 태양 세기 {Eval.SunIntensity:0.00} / 안개 {Settings.FogDensity:0.00})")+PlacedText(PlaceInScene,Placed);
        return new DccAiLookdevResult(Saved.RelativePath,SafeName,Settings.Preset.ToString(),Settings.HourOfDay,Eval.SunIntensity,Summary);
    }

    public static DccAiGameFeelResult GenerateGameFeel(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="HeavySlash",
        string Preset="heavy_slash"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Chosen=Preset.Trim().ToLowerInvariant() switch{
            "heavy" or "heavy_slash" or "heavyslash" or "重斬撃" or "tajo pesado" or "重斩" or "강베기"=>DccGameFeelPreset.HeavySlash,
            "light" or "light_combo" or "lightcombo" or "連撃" or "combo ligero" or "连击" or "연타"=>DccGameFeelPreset.LightCombo,
            "boss" or "boss_impact" or "bossimpact" or "ボス" or "jefe" or "首领" or "보스"=>DccGameFeelPreset.BossImpact,
            "explosion" or "explosion_shock" or "explosionshock" or "爆発" or "explosión" or "爆炸" or "폭발"=>DccGameFeelPreset.ExplosionShock,
            _=>throw UnknownValue(T("手触りの見本","Game-feel preset","Muestra de sensación de juego","手感示例","손맛 견본"),Preset,"heavy_slash, light_combo, boss_impact, explosion")
        };
        var SafeName=DccRecipeFiles.FreeName(GameDir,"Assets/Feel",".gamefeel.json",DccAssetBridge.SanitizeFileStem(AssetName,"dcc_feel"));
        var Recipe=DccGameFeelRecipe.CreatePreset(Chosen,SafeName);
        var Audio=DccGameFeelSimulator.SynthesizeHitAudio(Recipe);
        var Saved=DccAssetBridge.SaveGameFeelAsset(GameDir,Recipe,Audio.MonoPcm,Audio.SampleRate);
        var Wav=Saved.SidecarRelativePaths.First(static Item=>Item.EndsWith(".wav",StringComparison.OrdinalIgnoreCase));
        var Verdict=Audio.AiEarReport.Passed?T("合格","passed","correcto","合格","합격"):T("注意","warning","atención","注意","주의");
        var Files=string.Join(" + ",Saved.SidecarRelativePaths);
        var Call=DccGameFeelSource.CallLine(SafeName);
        var Summary=T($"手触りを作りました: {Saved.RelativePath} + {Files}（止め {Recipe.HitstopFrames} コマ / 揺れ {Recipe.ShakeAmplitudeMeters:0.00} m / AI耳:{Verdict}）。ゲームでは、System の引数に「in EventWriter<FeelHit> Feel」を足して {Call}",$"Created game feel: {Saved.RelativePath} + {Files} (hitstop {Recipe.HitstopFrames} frames / shake {Recipe.ShakeAmplitudeMeters:0.00} m / AI ear: {Verdict}). In the game, add “in EventWriter<FeelHit> Feel” to the System parameters and call {Call}",$"Sensación de juego creada: {Saved.RelativePath} + {Files} (pausa de impacto {Recipe.HitstopFrames} fotogramas / temblor {Recipe.ShakeAmplitudeMeters:0.00} m / oído de IA: {Verdict}). En el juego, añade «in EventWriter<FeelHit> Feel» a los parámetros del System y llama a {Call}",$"已生成手感: {Saved.RelativePath} + {Files}（顿帧 {Recipe.HitstopFrames} 帧 / 震动 {Recipe.ShakeAmplitudeMeters:0.00} m / AI听检:{Verdict}）。游戏中请在 System 参数里添加“in EventWriter<FeelHit> Feel”，然后调用 {Call}",$"손맛을 만들었습니다: {Saved.RelativePath} + {Files} (정지 {Recipe.HitstopFrames}프레임 / 흔들림 {Recipe.ShakeAmplitudeMeters:0.00} m / AI 귀: {Verdict}). 게임에서는 System 매개변수에 ‘in EventWriter<FeelHit> Feel’을 추가하고 {Call}");
        return new DccAiGameFeelResult(Saved.RelativePath,Wav,SafeName,Recipe.HitstopFrames,Audio.AiEarReport.Passed,Summary);
    }

    private static ArgumentException UnknownValue(string Label,string Value,string Known)=>new(T($"{Label}「{Value}」はありません。使える値: {Known}",$"{Label} “{Value}” does not exist. Available values: {Known}",$"{Label} «{Value}» no existe. Valores disponibles: {Known}",$"没有{Label}“{Value}”。可用的值: {Known}",$"{Label} ‘{Value}’은(는) 없습니다. 사용할 수 있는 값: {Known}"));
}
