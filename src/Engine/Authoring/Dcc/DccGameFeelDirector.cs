using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public enum DccGameFeelPreset{
    HeavySlash,
    LightCombo,
    BossImpact,
    ExplosionShock
}

/// <summary>
/// #3 「手触り（ゲームフィール）」ディレクター（ヒットストップ・カメラシェイク・スロー・被弾フラッシュ・追従カメラ遅延）の非破壊レシピ。
/// </summary>
public sealed class DccGameFeelRecipe{
    public required string Name{get;set;}
    public DccGameFeelPreset Preset{get;set;}=DccGameFeelPreset.HeavySlash;
    public int HitstopFrames{get;set;}=6;
    public float ShakeAmplitudeMeters{get;set;}=0.18f;
    public float ShakeFrequencyHz{get;set;}=28f;
    public float ShakeDurationSeconds{get;set;}=0.28f;
    public float SlowMotionScale{get;set;}=0.35f;
    public float SlowMotionSeconds{get;set;}=0.18f;
    public float HitFlashIntensity{get;set;}=0.65f;
    public float CameraFollowLagSeconds{get;set;}=0.14f;
    public float WallAvoidanceMarginMeters{get;set;}=0.35f;
    public string AudioMaterialTag{get;set;}="Metal";
    public uint Seed{get;set;}=19u;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccGameFeelRecipe);

    public static DccGameFeelRecipe ReadJson(string Json){
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccGameFeelRecipe);
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.Name)){
            throw new InvalidDataException("GameFeel recipe JSON is invalid.");
        }
        return Recipe;
    }

    public static DccGameFeelRecipe CreatePreset(DccGameFeelPreset Preset,string? CustomName=null)=>Preset switch{
        DccGameFeelPreset.LightCombo=>new DccGameFeelRecipe{
            Name=CustomName??"LightCombo",
            Preset=Preset,
            HitstopFrames=2,
            ShakeAmplitudeMeters=0.07f,
            ShakeFrequencyHz=34f,
            ShakeDurationSeconds=0.14f,
            SlowMotionScale=0.85f,
            SlowMotionSeconds=0.06f,
            HitFlashIntensity=0.35f,
            CameraFollowLagSeconds=0.10f,
            AudioMaterialTag="Metal",
            Seed=11u
        },
        DccGameFeelPreset.BossImpact=>new DccGameFeelRecipe{
            Name=CustomName??"BossImpact",
            Preset=Preset,
            HitstopFrames=10,
            ShakeAmplitudeMeters=0.32f,
            ShakeFrequencyHz=22f,
            ShakeDurationSeconds=0.45f,
            SlowMotionScale=0.22f,
            SlowMotionSeconds=0.28f,
            HitFlashIntensity=0.85f,
            CameraFollowLagSeconds=0.18f,
            AudioMaterialTag="Stone",
            Seed=29u
        },
        DccGameFeelPreset.ExplosionShock=>new DccGameFeelRecipe{
            Name=CustomName??"ExplosionShock",
            Preset=Preset,
            HitstopFrames=8,
            ShakeAmplitudeMeters=0.42f,
            ShakeFrequencyHz=18f,
            ShakeDurationSeconds=0.55f,
            SlowMotionScale=0.30f,
            SlowMotionSeconds=0.22f,
            HitFlashIntensity=0.95f,
            CameraFollowLagSeconds=0.22f,
            AudioMaterialTag="Stone",
            Seed=41u
        },
        _=>new DccGameFeelRecipe{
            Name=CustomName??"HeavySlash",
            Preset=DccGameFeelPreset.HeavySlash,
            HitstopFrames=6,
            ShakeAmplitudeMeters=0.18f,
            ShakeFrequencyHz=28f,
            ShakeDurationSeconds=0.28f,
            SlowMotionScale=0.35f,
            SlowMotionSeconds=0.18f,
            HitFlashIntensity=0.65f,
            CameraFollowLagSeconds=0.14f,
            AudioMaterialTag="Metal",
            Seed=19u
        }
    };
}

public sealed record DccGameFeelFrame(
    int Tick,
    float TimeScale,
    float CameraOffsetX,
    float CameraOffsetY,
    float FlashAlpha,
    bool InHitstop);

public static class DccGameFeelSimulator{
    public const int TickRate=60;

    public static IReadOnlyList<DccGameFeelFrame> Simulate(DccGameFeelRecipe Recipe,int FrameCount=60){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Frames=new List<DccGameFeelFrame>(Math.Max(1,FrameCount));
        var Hitstop=Math.Clamp(Recipe.HitstopFrames,0,24);
        var ShakeTicks=Math.Max(1,(int)Math.Round(Math.Clamp(Recipe.ShakeDurationSeconds,0.04f,2.0f)*TickRate));
        var SlowTicks=Math.Max(0,(int)Math.Round(Math.Clamp(Recipe.SlowMotionSeconds,0f,2.0f)*TickRate));

        for(var Tick=0;Tick<Math.Max(1,FrameCount);Tick++){
            var InHitstop=Tick<Hitstop;
            var TimeScale=InHitstop
                ?0.0f
                :(Tick<Hitstop+SlowTicks?Math.Clamp(Recipe.SlowMotionScale,0.05f,1.0f):1.0f);

            var ShakeX=0f;
            var ShakeY=0f;
            if(Tick<ShakeTicks){
                var Decay=1f-(float)Tick/ShakeTicks;
                var Env=Decay*Decay*Recipe.ShakeAmplitudeMeters;
                var Phase=Tick/(float)TickRate*Recipe.ShakeFrequencyHz*MathF.PI*2f;
                ShakeX=MathF.Sin(Phase+Recipe.Seed)*Env;
                ShakeY=MathF.Cos(Phase*1.37f+Recipe.Seed)*Env*0.75f;
            }
            var Flash=Tick<10?Math.Clamp(Recipe.HitFlashIntensity*(1f-Tick/10f),0f,1f):0f;
            Frames.Add(new DccGameFeelFrame(Tick,TimeScale,ShakeX,ShakeY,Flash,InHitstop));
        }
        return Frames;
    }

    public static DccVfxAudioSynthesisResult SynthesizeHitAudio(DccGameFeelRecipe Recipe,int SampleRate=DccAudioSynthEngine.DefaultSampleRate){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Speed=Math.Clamp(6f+Recipe.ShakeAmplitudeMeters*25f,4f,18f);
        var Pcm=DccAudioSynthEngine.RenderImpact(Recipe.AudioMaterialTag,Speed,Seed:Recipe.Seed+501u,SampleRate:SampleRate);
        var Ear=DccAiEarInspector.Inspect(Pcm,SampleRate,ExpectLoop:false);
        return new DccVfxAudioSynthesisResult(Pcm,SampleRate,Ear);
    }
}
