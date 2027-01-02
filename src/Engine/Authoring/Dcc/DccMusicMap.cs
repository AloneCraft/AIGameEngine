using System.Text.Json;
using System.Text.Json.Serialization;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccMusicNote(int MidiNote,int StartSixteenth,int DurationSixteenth,float Velocity);

public sealed record DccMusicSection(string Name,int StartBar,int BarCount,IReadOnlyList<string> ActiveLayers);

public sealed class DccMusicMap{
    public required string Title{get;set;}
    public int Bpm{get;set;}=120;
    public int BeatsPerBar{get;set;}=4;
    /// <summary>曲の長さ（小節）。音符がこれより後ろにあれば、そこまで延びる。</summary>
    public int BarCount{get;set;}=1;
    [JsonConverter(typeof(JsonStringEnumConverter<DccWaveKind>))]
    public DccWaveKind Wave{get;set;}=DccWaveKind.Triangle;
    /// <summary>音の明るさ。この高さ（Hz）より上の音を弱める。</summary>
    public float BrightnessHz{get;set;}=3200f;
    public List<DccMusicSection> Sections{get;set;}=[];
    public List<DccMusicNote> Notes{get;set;}=[];

    public string ToJson()=>JsonSerializer.Serialize(this,DccTimelineJsonContext.Default.DccMusicMap);

    public static DccMusicMap ReadJson(string Json){
        var Map=JsonSerializer.Deserialize(Json,DccTimelineJsonContext.Default.DccMusicMap);
        if(Map is null||string.IsNullOrWhiteSpace(Map.Title)){
            throw new InvalidDataException("Music map JSON is invalid.");
        }
        if(Map.Bpm<=0||Map.BeatsPerBar<=0||Map.Notes is null||Map.Sections is null
            ||Map.Notes.Exists(static Note=>Note.MidiNote is <0 or >127||Note.StartSixteenth<0||Note.DurationSixteenth<1||!float.IsFinite(Note.Velocity))){
            throw new InvalidDataException(T("曲の速さか音符の値が正しくありません。","The tempo or a note value is invalid.","El tempo o algún valor de nota no es válido.","曲子速度或音符值不正确。","곡의 빠르기나 음표 값이 올바르지 않습니다."));
        }
        return Map;
    }
}

public readonly record struct DccMusicBeatPosition(int Bar,int Beat,long TicksPerBeat,long TicksPerBar);

public static class DccMusicClock{
    public const int FixedTicksPerSecond=60;

    public static DccMusicBeatPosition EvaluateAtTick(DccMusicMap Map,long Tick){
        ArgumentNullException.ThrowIfNull(Map);
        var Bpm=Math.Max(20,Map.Bpm);
        var BeatsPerBar=Math.Max(1,Map.BeatsPerBar);
        var TicksPerBeat=Math.Max(1L,(FixedTicksPerSecond*60L)/Bpm);
        var TicksPerBar=TicksPerBeat*BeatsPerBar;
        var SafeTick=Math.Max(0L,Tick);
        var TotalBeats=SafeTick/TicksPerBeat;
        var Bar=(int)(TotalBeats/BeatsPerBar);
        var Beat=(int)(TotalBeats%BeatsPerBar);
        return new DccMusicBeatPosition(Bar,Beat,TicksPerBeat,TicksPerBar);
    }

    public static long ComputeNextBarBoundaryTick(DccMusicMap Map,long RequestTick){
        var Pos=EvaluateAtTick(Map,RequestTick);
        var SafeTick=Math.Max(0L,RequestTick);
        var Remainder=SafeTick%Pos.TicksPerBar;
        if(Remainder==0L){
            return SafeTick;
        }
        return SafeTick+(Pos.TicksPerBar-Remainder);
    }
}

public static partial class DccHummingTranscriber{
    public static DccAudioPatch ExtractImpactPatchFromEverydaySound(string RawRecordingPath,ReadOnlySpan<float> MonoPcm,int SampleRate){
        if(SampleRate<=0){
            throw new ArgumentOutOfRangeException(nameof(SampleRate));
        }
        var FrequencyHz=EstimateDominantFrequencyHz(MonoPcm,SampleRate);
        var Peak=0f;
        foreach(var Sample in MonoPcm){
            var Abs=MathF.Abs(Sample);
            if(Abs>Peak){
                Peak=Abs;
            }
        }
        var HalfIndex=MonoPcm.Length/2;
        for(var Index=0;Index<MonoPcm.Length;Index++){
            if(MathF.Abs(MonoPcm[Index])<Peak*0.25f&&Index>SampleRate/100){
                HalfIndex=Index;
                break;
            }
        }
        var DecaySec=Math.Clamp((float)HalfIndex/SampleRate,0.03f,0.5f);
        return new DccAudioPatch(
            Wave:DccWaveKind.Triangle,
            FrequencyHz:Math.Clamp(FrequencyHz,60f,4000f),
            AttackSeconds:0.003f,
            DecaySeconds:DecaySec,
            SustainLevel:0.15f,
            ReleaseSeconds:DecaySec*0.6f,
            LowPassHz:Math.Clamp(FrequencyHz*6f,800f,8000f),
            Loop:false,
            Seed:11u);
    }

    private static float EstimateDominantFrequencyHz(ReadOnlySpan<float> Pcm,int SampleRate){
        if(Pcm.Length<4){
            return 220f;
        }
        var Crossings=0;
        for(var Index=1;Index<Pcm.Length;Index++){
            if(Pcm[Index-1]<=0f&&Pcm[Index]>0f){
                Crossings++;
            }
        }
        if(Crossings==0){
            return 220f;
        }
        var DurationSeconds=(float)Pcm.Length/SampleRate;
        return Math.Clamp(Crossings/DurationSeconds,40f,4000f);
    }
}
