using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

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
    /// <summary>響く場所の一辺の長さ。</summary>
    public float ReverbSizeMeters{get;set;}=30f;
    /// <summary>元にする曲（<c>Assets/Audio/曲.music.json</c>）。空なら、速さに合わせた伴奏を自動で作る。</summary>
    public string SourceMusic{get;set;}="";
    /// <summary>true なら、聞き手がどこにいても同じ大きさで鳴らす。false なら、置いた場所から離れるほど小さくなる。</summary>
    public bool HeardEverywhere{get;set;}=true;
    /// <summary>試しに聞くときの、音の出る所からの距離。ゲームでは実際の距離で決まる。</summary>
    public float ListenerDistanceMeters{get;set;}=4.0f;
    public float MaxAudibleDistanceMeters{get;set;}=32.0f;
    public uint Seed{get;set;}=61u;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccAdaptiveAudioRecipe);

    public static DccAdaptiveAudioRecipe ReadJson(string Json){
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccAdaptiveAudioRecipe);
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.Name)){
            throw new InvalidDataException("Adaptive audio recipe JSON is invalid.");
        }
        Recipe.SourceMusic??="";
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

/// <summary>同じ長さの 3 つの波形。同時に鳴らし、場面に合わせて大きさだけを変える。</summary>
public sealed record DccAdaptiveLayers(float[] Base,float[] Battle,float[] Pinch,int SampleRate,int BarCount);

/// <summary>場面で変わる曲を作る。基本の曲はいつも鳴り、戦闘で低音と打楽器、ピンチで高い速い音が重なる。</summary>
public static class DccAdaptiveAudioEngine{
    /// <summary>元の曲の小節ごとの音から、合う低音と高音を作る。</summary>
    public static DccAdaptiveLayers RenderLayers(DccAdaptiveAudioRecipe Recipe,DccMusicMap? Song=null,int SampleRate=DccAudioSynthEngine.DefaultSampleRate){
        ArgumentNullException.ThrowIfNull(Recipe);
        if(Recipe.Bpm is <20 or >400){throw new InvalidOperationException(T("曲の速さは 20～400 にしてください。","Tempo must be 20–400.","El tempo debe estar entre 20 y 400.","曲速请设为 20～400。","곡 빠르기는 20～400으로 하세요."));}
        var Map=Song??Accompaniment(Recipe);
        if(Map.Notes.Count==0){throw new InvalidOperationException(T($"元の曲「{Map.Title}」に音符がありません。",$"The source song “{Map.Title}” has no notes.",$"La canción de origen «{Map.Title}» no tiene notas.",$"原曲“{Map.Title}”中没有音符。",$"원곡 ‘{Map.Title}’에 음표가 없습니다."));}
        var Bars=DccMusicRenderer.BarCount(Map);
        var PerBar=DccMusicRenderer.SixteenthsPerBar(Map);
        var Base=DccMusicRenderer.NewLoop(Recipe.Bpm,Bars*PerBar,SampleRate);
        var Battle=new float[Base.Length];
        var Pinch=new float[Base.Length];
        DccMusicRenderer.AddNotes(Base,Map.Notes,Recipe.Bpm,new(Map.Wave,0.006f,0.14f,0.5f,0.16f,Map.BrightnessHz),0.5f,SampleRate);

        var Bass=new List<DccMusicNote>();
        var Kick=new List<DccMusicNote>();
        var Snare=new List<DccMusicNote>();
        var High=new List<DccMusicNote>();
        int[] Chord=[Map.Notes.Min(static Note=>Note.MidiNote)];
        for(var Bar=0;Bar<Bars;Bar++){
            var First=Bar*PerBar;
            var Heard=Map.Notes.Where(Note=>Note.StartSixteenth<First+PerBar&&Note.StartSixteenth+Note.DurationSixteenth>First)
                .Select(static Note=>Note.MidiNote).Distinct().Order().ToArray();
            if(Heard.Length>0){Chord=Heard;}
            for(var Step=0;Step<PerBar;Step++){
                High.Add(new(84+Chord[Step%Chord.Length]%12,First+Step,1,Step%4==0?0.9f:0.6f));
                if(Step%2==0){Bass.Add(new(36+Chord[0]%12,First+Step,2,Step%4==0?0.95f:0.7f));}
                if(Step%4==0){
                    if(Step/4%2==0){Kick.Add(new(33,First+Step,2,1f));}else{Snare.Add(new(60,First+Step,1,0.8f));}
                }
            }
        }
        DccMusicRenderer.AddNotes(Battle,Bass,Recipe.Bpm,new(DccWaveKind.Saw,0.004f,0.08f,0.55f,0.06f,900f),0.45f,SampleRate);
        DccMusicRenderer.AddNotes(Battle,Kick,Recipe.Bpm,new(DccWaveKind.Sine,0.002f,0.12f,0.05f,0.05f,400f),0.7f,SampleRate);
        DccMusicRenderer.AddNotes(Battle,Snare,Recipe.Bpm,new(DccWaveKind.Noise,0.001f,0.07f,0.05f,0.05f,6000f),0.35f,SampleRate);
        DccMusicRenderer.AddNotes(Pinch,High,Recipe.Bpm,new(DccWaveKind.Square,0.002f,0.05f,0.2f,0.05f,4200f),0.3f,SampleRate);
        // 全部が重なっても割れない大きさにする。
        DccMusicRenderer.LimitPeak(Base,0.46f);
        DccMusicRenderer.LimitPeak(Battle,0.30f);
        DccMusicRenderer.LimitPeak(Pinch,0.16f);
        return new(Base,Battle,Pinch,SampleRate,Bars);
    }

    /// <summary>その場面で重なる数。</summary>
    public static int LayerCount(DccMusicCombatState State)=>(int)State+1;

    /// <summary>今の場面、距離、響きで聞こえる音。試しに聞くために使う。</summary>
    /// <param name="Seconds">この長さで切る。0 なら曲の終わりまで。</param>
    public static DccAdaptiveAudioRenderResult RenderAdaptiveMix(
        DccAdaptiveAudioRecipe Recipe,
        float Seconds=0f,
        int SampleRate=DccAudioSynthEngine.DefaultSampleRate,
        DccMusicMap? Song=null)=>Mix(Recipe,RenderLayers(Recipe,Song,SampleRate),Seconds);

    public static DccAdaptiveAudioRenderResult Mix(DccAdaptiveAudioRecipe Recipe,DccAdaptiveLayers Layers,float Seconds=0f){
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Layers);
        var Gain=DistanceGain(Recipe);
        var BattleGain=0f;
        var PinchGain=0f;
        if(Recipe.State>=DccMusicCombatState.Combat){BattleGain=Math.Clamp(Recipe.CombatIntensity,0f,1f);}
        if(Recipe.State==DccMusicCombatState.BossPinch){PinchGain=1f;}
        var Dry=new float[Layers.Base.Length];
        for(var Index=0;Index<Dry.Length;Index++){Dry[Index]=(Layers.Base[Index]+Layers.Battle[Index]*BattleGain+Layers.Pinch[Index]*PinchGain)*Gain;}
        var Out=Echo(Dry,Layers.SampleRate,Recipe);
        DccMusicRenderer.LimitPeak(Out,0.97f);
        var Whole=!(Seconds>0f)||Seconds*Layers.SampleRate>=Out.Length;
        var Ear=DccMusicRenderer.Inspect(Out,Layers.SampleRate);
        if(!Whole){Out=Out[..Math.Max(1,(int)(Seconds*Layers.SampleRate))];}
        var Count=LayerCount(Recipe.State);
        var Verdict=Ear.Passed?T("合格","passed","correcto","合格","합격"):T("要調整","needs adjustment","requiere ajuste","需调整","조정 필요");
        var Summary=T($"{Layers.BarCount} 小節 / {Recipe.Bpm} BPM / 重なり {Count} / 聞こえる大きさ {Gain*100:0}% / 音の検査:{Verdict} ({Ear.EstimatedLoudnessLufs:0.0} LUFS)",$"{Layers.BarCount} bars / {Recipe.Bpm} BPM / {Count} layers / loudness {Gain*100:0}% / audio check: {Verdict} ({Ear.EstimatedLoudnessLufs:0.0} LUFS)",$"{Layers.BarCount} compases / {Recipe.Bpm} BPM / {Count} capas / volumen {Gain*100:0}% / prueba de audio: {Verdict} ({Ear.EstimatedLoudnessLufs:0.0} LUFS)",$"{Layers.BarCount} 小节 / {Recipe.Bpm} BPM / 叠加 {Count} / 响度 {Gain*100:0}% / 声音检查:{Verdict} ({Ear.EstimatedLoudnessLufs:0.0} LUFS)",$"{Layers.BarCount}마디 / {Recipe.Bpm} BPM / 겹침 {Count} / 들리는 크기 {Gain*100:0}% / 소리 검사: {Verdict} ({Ear.EstimatedLoudnessLufs:0.0} LUFS)");
        return new DccAdaptiveAudioRenderResult(Out,Layers.SampleRate,Count,Gain,Ear,Summary);
    }

    /// <summary>ゲームの <c>AudioSource</c> と同じ計算。1m までは下がらず、聞こえなくなる距離まで同じ割合で下がる。</summary>
    private static float DistanceGain(DccAdaptiveAudioRecipe Recipe){
        if(Recipe.HeardEverywhere){return 1f;}
        var Farthest=Math.Max(1.5f,Recipe.MaxAudibleDistanceMeters);
        return Math.Clamp(1f-(Recipe.ListenerDistanceMeters-1f)/(Farthest-1f),0f,1f);
    }

    /// <summary>ゲームに置く響きの部品の値。</summary>
    internal static (float Seconds,float Amount,float Damping) ReverbOf(DccAdaptiveAudioRecipe Recipe){
        var Wet=Math.Clamp(Recipe.ReverbWet,0f,1f);
        return Recipe.ReverbSpace switch{
            DccReverbSpaceKind.Cathedral=>(5.5f,Wet,0.25f),
            DccReverbSpaceKind.Cave=>(3.2f,Wet,0.35f),
            DccReverbSpaceKind.Forest=>(1.1f,Wet*0.6f,0.75f),
            _=>(0.5f,Wet*0.3f,0.8f)
        };
    }

    private static float[] Echo(float[] Dry,int SampleRate,DccAdaptiveAudioRecipe Recipe){
        var (Seconds,Amount,_)=ReverbOf(Recipe);
        if(Amount<=0f){return Dry;}
        var Out=new float[Dry.Length];
        foreach(var Milliseconds in new[]{29.7,37.1,41.1,43.7}){
            var Delay=Math.Clamp((int)(SampleRate*Milliseconds/1000.0),1,Dry.Length);
            var Keep=(float)Math.Pow(0.001,Milliseconds/1000.0/Seconds);
            var Line=new float[Delay];
            // 2 周目だけを使うと、終わりの響きが先頭に続く。
            for(var Index=0;Index<Dry.Length*2;Index++){
                var At=Index%Dry.Length;
                var Past=Line[Index%Delay];
                Line[Index%Delay]=Dry[At]+Past*Keep;
                if(Index>=Dry.Length){Out[At]+=Past*Amount*0.12f;}
            }
        }
        for(var Index=0;Index<Out.Length;Index++){Out[Index]+=Dry[Index];}
        return Out;
    }

    /// <summary>元の曲を選んでいないときの、4 小節の伴奏。</summary>
    private static DccMusicMap Accompaniment(DccAdaptiveAudioRecipe Recipe){
        int[][] Roots=[[57,53,60,55],[60,57,53,55],[62,58,65,60],[57,60,55,62]];
        var Chosen=Roots[Recipe.Seed%(uint)Roots.Length];
        var Map=new DccMusicMap{Title=Recipe.Name,Bpm=Recipe.Bpm,BarCount=Chosen.Length,Wave=DccWaveKind.Triangle,BrightnessHz=2400f};
        for(var Bar=0;Bar<Chosen.Length;Bar++){
            var Root=Chosen[Bar];
            var Third=Root%12 is 5 or 0 or 7 or 10?4:3;
            Map.Notes.Add(new(Root,Bar*16,16,0.7f));
            Map.Notes.Add(new(Root+Third,Bar*16,16,0.5f));
            Map.Notes.Add(new(Root+7,Bar*16,16,0.5f));
            Map.Notes.Add(new(Root+12,Bar*16+4,4,0.55f));
            Map.Notes.Add(new(Root+12+Third,Bar*16+8,4,0.55f));
            Map.Notes.Add(new(Root+19,Bar*16+12,4,0.5f));
        }
        return Map;
    }
}
