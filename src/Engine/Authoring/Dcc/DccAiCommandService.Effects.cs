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
            "fire" or "explosion" or "fire_explosion" or "fireexplosion" or "炎"=>DccVfxPreset.FireExplosion,
            "blue_magic" or "magic" or "blue_flame" or "blue" or "魔法"=>DccVfxPreset.BlueMagicFlame,
            "slash" or "sword_slash" or "sword" or "斬撃"=>DccVfxPreset.SwordSlash,
            "stone_shatter" or "shatter" or "destruction" or "stone" or "破壊"=>DccVfxPreset.StoneShatter,
            "metal_crash" or "metal" or "crash" or "金属"=>DccVfxPreset.MetalCrash,
            "water_splash" or "water" or "fluid" or "splash" or "水"=>DccVfxPreset.WaterSplash,
            _=>throw UnknownValue("効果の見本",Preset,"fire, blue_magic, slash, stone_shatter, metal_crash, water_splash")
        };
        var Recipe=DccVfxRecipe.CreatePreset(Chosen,"Draft");
        if(Intensity is {} Bright){
            if(Recipe.Kind!=DccVfxKind.ParticleBurst){throw new ArgumentException("明るさ（intensity）は、光の粒の効果だけに使えます。壊れる物と水では省いてください。",nameof(Intensity));}
            if(!(Bright>=0.2f&&Bright<=8f)){throw new ArgumentOutOfRangeException(nameof(Intensity),"明るさ（intensity）は 0.2 から 8 の間にしてください。");}
            Recipe.EmissiveIntensity=Bright;
        }
        if(!string.IsNullOrWhiteSpace(ColorHex)){
            if(!System.Text.RegularExpressions.Regex.IsMatch(ColorHex.Trim(),"^#?[0-9A-Fa-f]{6}$")){throw UnknownValue("色",ColorHex,"#3399FF のような 6 桁");}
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
        var Summary=$"効果を作りました: {Saved.RelativePath} + {Wav} + {Code}（{Recipe.Kind}/{Recipe.Preset}, 音:{Recipe.AudioMaterialTag}, AI耳:{(Audio.AiEarReport.Passed?"合格":"注意")}, {Audio.AiEarReport.EstimatedLoudnessLufs:0.0} LUFS）。ゲームのコードからは {DccVfxSource.CallLine(Recipe.Name)}"+PlacedText(PlaceInScene,Placed);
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
            "morning" or "朝"=>DccTimeOfDayPreset.Morning,
            "noon" or "day" or "昼"=>DccTimeOfDayPreset.Noon,
            "sunset" or "evening" or "夕景" or "夕方"=>DccTimeOfDayPreset.Sunset,
            "rainy" or "night" or "rainynight" or "rainy_night" or "雨夜" or "夜"=>DccTimeOfDayPreset.RainyNight,
            _=>throw UnknownValue("天候の見本",Preset,"morning, noon, sunset, rainy")
        };
        var SafeName=DccRecipeFiles.FreeName(GameDir,"Assets/Lookdev",".lookdev.json",DccAssetBridge.SanitizeFileStem(AssetName,"dcc_lookdev"));
        var Settings=DccLookdevSettings.CreatePreset(Chosen,SafeName);
        var Eval=DccLookdevDirector.EvaluateAtmosphere(Settings);
        var Saved=DccAssetBridge.SaveLookdevAsset(GameDir,Settings);
        string? Placed=null;
        if(PlaceInScene){Placed=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccLookdevScene.Place(Doc,Settings),OpenScene);}
        var Summary=$"天候を作りました: {Saved.RelativePath}（{Settings.Preset} / {Settings.HourOfDay:0.0} 時 / 太陽の強さ {Eval.SunIntensity:0.00} / 霧 {Settings.FogDensity:0.00}）"+PlacedText(PlaceInScene,Placed);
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
            "heavy" or "heavy_slash" or "heavyslash" or "重斬撃"=>DccGameFeelPreset.HeavySlash,
            "light" or "light_combo" or "lightcombo" or "連撃"=>DccGameFeelPreset.LightCombo,
            "boss" or "boss_impact" or "bossimpact" or "ボス"=>DccGameFeelPreset.BossImpact,
            "explosion" or "explosion_shock" or "explosionshock" or "爆発"=>DccGameFeelPreset.ExplosionShock,
            _=>throw UnknownValue("手触りの見本",Preset,"heavy_slash, light_combo, boss_impact, explosion")
        };
        var SafeName=DccRecipeFiles.FreeName(GameDir,"Assets/Feel",".gamefeel.json",DccAssetBridge.SanitizeFileStem(AssetName,"dcc_feel"));
        var Recipe=DccGameFeelRecipe.CreatePreset(Chosen,SafeName);
        var Audio=DccGameFeelSimulator.SynthesizeHitAudio(Recipe);
        var Saved=DccAssetBridge.SaveGameFeelAsset(GameDir,Recipe,Audio.MonoPcm,Audio.SampleRate);
        var Wav=Saved.SidecarRelativePaths.First(static Item=>Item.EndsWith(".wav",StringComparison.OrdinalIgnoreCase));
        var Summary=$"手触りを作りました: {Saved.RelativePath} + {string.Join(" + ",Saved.SidecarRelativePaths)}（止め {Recipe.HitstopFrames} コマ / 揺れ {Recipe.ShakeAmplitudeMeters:0.00} m / AI耳:{(Audio.AiEarReport.Passed?"合格":"注意")}）。ゲームでは、System の引数に「in EventWriter<FeelHit> Feel」を足して {DccGameFeelSource.CallLine(SafeName)}";
        return new DccAiGameFeelResult(Saved.RelativePath,Wav,SafeName,Recipe.HitstopFrames,Audio.AiEarReport.Passed,Summary);
    }

    private static ArgumentException UnknownValue(string Label,string Value,string Known)=>new($"{Label}「{Value}」はありません。使える値: {Known}");
}
