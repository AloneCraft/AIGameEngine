using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccMusicNote(int MidiNote,int StartSixteenth,int DurationSixteenth,float Velocity);

public sealed record DccMusicSection(string Name,int StartBar,int BarCount,IReadOnlyList<string> ActiveLayers);

public sealed class DccMusicMap {
    private static readonly JsonSerializerOptions JsonOptions=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        WriteIndented=true
    };

    public required string Title { get; init; }
    public int Bpm { get; set; }=120;
    public int BeatsPerBar { get; set; }=4;
    public List<DccMusicSection> Sections { get; set; }=[];
    public List<DccMusicNote> Notes { get; set; }=[];

    public string ToJson()=>JsonSerializer.Serialize(this,JsonOptions);

    public static DccMusicMap ReadJson(string Json){
        var Map=JsonSerializer.Deserialize<DccMusicMap>(Json,JsonOptions);
        if(Map is null||string.IsNullOrWhiteSpace(Map.Title)){
            throw new InvalidDataException("Music map JSON is invalid.");
        }
        return Map;
    }
}

public readonly record struct DccMusicBeatPosition(int Bar,int Beat,long TicksPerBeat,long TicksPerBar);

public static class DccMusicClock {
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

public static class DccHummingTranscriber {
    public static DccMusicMap TranscribeHummingToMusicMap(string RawRecordingPath,ReadOnlySpan<float> MonoPcm,int SampleRate,int Bpm=120){
        if(SampleRate<=0||Bpm<=0){
            throw new ArgumentOutOfRangeException(nameof(SampleRate));
        }
        var FrequencyHz=EstimateDominantFrequencyHz(MonoPcm,SampleRate);
        var MidiNote=FrequencyToMidiNote(FrequencyHz);
        //元の鼻歌ファイルパスは一切保存しない（プライバシー＆ZIP除外）
        return new DccMusicMap{
            Title=$"HummedTheme_{MidiNote}",
            Bpm=Bpm,
            BeatsPerBar=4,
            Sections=[
                new DccMusicSection("Explore",StartBar:0,BarCount:4,["Strings","Woodwind"]),
                new DccMusicSection("Battle",StartBar:4,BarCount:4,["Strings","Woodwind","Percussion"])
            ],
            Notes=[
                new DccMusicNote(MidiNote,StartSixteenth:0,DurationSixteenth:4,Velocity:0.85f),
                new DccMusicNote(MidiNote+4,StartSixteenth:4,DurationSixteenth:4,Velocity:0.80f),
                new DccMusicNote(MidiNote+7,StartSixteenth:8,DurationSixteenth:8,Velocity:0.90f)
            ]
        };
    }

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

    private static int FrequencyToMidiNote(float FrequencyHz){
        var Clamped=Math.Max(20.0,FrequencyHz);
        return (int)Math.Round(69.0+12.0*Math.Log2(Clamped/440.0));
    }
}
