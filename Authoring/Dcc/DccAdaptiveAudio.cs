using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public enum DccMusicCombatState{
    Explore,
    Combat,
    BossPinch
}

public enum DccReverbSpaceKind{
    OpenField,
    Forest,
    Cave,
    Cathedral
}

/// <summary>
/// #5 インタラクティブ音楽（動的 BGM 縦レイヤー遷移）＆空間音響（距離減衰・立体リバーブ）の非破壊レシピ。
/// </summary>
public sealed class DccAdaptiveAudioRecipe{
    public required string Name{get;set;}
    public int Bpm{get;set;}=120;
    public DccMusicCombatState State{get;set;}=DccMusicCombatState.Explore;
    public float CombatIntensity{get;set;}=0.4f;
    public DccReverbSpaceKind ReverbSpace{get;set;}=DccReverbSpaceKind.Forest;
    public float ReverbWet{get;set;}=0.25f;
    public float ListenerDistanceMeters{get;set;}=4.0f;
    public float MaxAudibleDistanceMeters{get;set;}=32.0f;
    public uint Seed{get;set;}=61u;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccAdaptiveAudioRecipe);

    public static DccAdaptiveAudioRecipe ReadJson(string Json){
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccAdaptiveAudioRecipe);
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.Name)){
            throw new InvalidDataException("Adaptive audio recipe JSON is invalid.");
        }
        return Recipe;
    }

    public static DccAdaptiveAudioRecipe CreateDefault(string Name="DynamicAdventureTheme")=>new(){
        Name=Name,
        Bpm=124,
        State=DccMusicCombatState.Combat,
        CombatIntensity=0.65f,
        ReverbSpace=DccReverbSpaceKind.Cave,
        ReverbWet=0.35f,
        ListenerDistanceMeters=3.5f,
        MaxAudibleDistanceMeters=30.0f
    };
}

public sealed record DccAdaptiveAudioRenderResult(
    float[] MonoPcm,
    int SampleRate,
    int ActiveLayerCount,
    float AttenuationGain,
    DccAiEarReport AiEarReport,
    string Summary);

public static class DccAdaptiveAudioEngine{
    public static DccAdaptiveAudioRenderResult RenderAdaptiveMix(
        DccAdaptiveAudioRecipe Recipe,
        float Seconds=1.8f,
        int SampleRate=DccAudioSynthEngine.DefaultSampleRate){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Dur=Math.Clamp(Seconds,0.4f,10.0f);
        var Intensity=Math.Clamp(Recipe.CombatIntensity,0f,1f);
        var LayerCount=1;

        // ベースレイヤー（探索 Pad）
        var Pad=DccAudioSynthEngine.Render(new DccAudioPatch(DccWaveKind.Sine,220f,0.02f,0.08f,0.55f,0.10f,2400f,Loop:true,Seed:Recipe.Seed),Dur,SampleRate);
        var Mix=new float[Pad.Length];
        for(var I=0;I<Mix.Length;I++){Mix[I]=Pad[I]*0.50f;}

        // 戦闘レイヤー（Saw Bass + 強度クロスフェード）
        if(Recipe.State is DccMusicCombatState.Combat or DccMusicCombatState.BossPinch){
            var BassGain=0.25f+Intensity*0.30f;
            var Bass=DccAudioSynthEngine.Render(new DccAudioPatch(DccWaveKind.Triangle,110f,0.01f,0.05f,0.65f,0.08f,1600f,Loop:true,Seed:Recipe.Seed+7u),Dur,SampleRate);
            for(var I=0;I<Mix.Length&&I<Bass.Length;I++){Mix[I]+=Bass[I]*BassGain;}
            LayerCount++;
        }

        // ピンチレイヤー（高音アルペジオ強調）
        if(Recipe.State==DccMusicCombatState.BossPinch){
            var Lead=DccAudioSynthEngine.Render(new DccAudioPatch(DccWaveKind.Square,440f,0.005f,0.04f,0.45f,0.06f,3200f,Loop:true,Seed:Recipe.Seed+19u),Dur,SampleRate);
            for(var I=0;I<Mix.Length&&I<Lead.Length;I++){Mix[I]+=Lead[I]*(0.18f+Intensity*0.18f);}
            LayerCount++;
        }

        // 空間距離減衰
        var MaxDist=Math.Max(1f,Recipe.MaxAudibleDistanceMeters);
        var NormDist=Math.Clamp(Recipe.ListenerDistanceMeters/MaxDist,0f,1f);
        var Atten=Math.Clamp(1f-NormDist*0.75f,0.20f,1.0f);

        // 簡易フィードバックコムフィルタ空間リバーブ
        var DelayMs=Recipe.ReverbSpace switch{
            DccReverbSpaceKind.Cathedral=>72,
            DccReverbSpaceKind.Cave=>48,
            DccReverbSpaceKind.Forest=>28,
            _=>12
        };
        var DelaySamples=Math.Clamp(SampleRate*DelayMs/1000,16,Math.Max(16,Mix.Length/3));
        var Wet=Math.Clamp(Recipe.ReverbWet,0f,0.65f);
        var Out=new float[Mix.Length];
        for(var I=0;I<Mix.Length;I++){
            var Dry=Mix[I]*Atten;
            var Echo=I>=DelaySamples?Out[I-DelaySamples]*Wet*0.55f:0f;
            Out[I]=MathF.Tanh((Dry+Echo)*0.95f);
        }

        var Ear=DccAiEarInspector.Inspect(Out,SampleRate,ExpectLoop:true);
        var Summary=$"動的音響 ({Recipe.State} / {Recipe.ReverbSpace}): {LayerCount} レイヤー / 距離減衰 {Atten:0.00} / リバーブ {Wet:0.00} / AI耳:{(Ear.Passed?"合格":"注意")} ({Ear.EstimatedLoudnessLufs:0.0} LUFS)";
        return new DccAdaptiveAudioRenderResult(Out,SampleRate,LayerCount,Atten,Ear,Summary);
    }
}
