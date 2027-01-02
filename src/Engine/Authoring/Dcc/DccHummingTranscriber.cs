using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>鼻歌の録音から、音の高さと長さを聞き取って楽譜にする。録音とその場所は、楽譜に残さない。</summary>
public static partial class DccHummingTranscriber{
    private const double HopSeconds=0.01;
    private const float LowestHz=70f,HighestHz=1100f;

    private readonly record struct Frame(float Midi,float Loudness);
    private readonly record struct Sung(int Midi,int FirstFrame,int EndFrame,float Loudness);

    public static DccMusicMap TranscribeHummingToMusicMap(string RawRecordingPath,ReadOnlySpan<float> MonoPcm,int SampleRate,int Bpm=120){
        if(SampleRate<=0||Bpm<=0){
            throw new ArgumentOutOfRangeException(nameof(SampleRate));
        }
        var Notes=ToNotes(SplitNotes(TrackPitch(Downsample(MonoPcm,SampleRate,out var Rate),Rate)),Bpm);
        if(Notes.Count==0){throw new InvalidOperationException(T("音の高さを聞き取れませんでした。静かな場所で、はっきり歌った録音を使ってください。","Could not detect any pitches. Use a recording sung clearly in a quiet place.","No se detectaron tonos. Usa una grabación cantada con claridad en un lugar silencioso.","无法识别音高。请使用在安静处清晰演唱的录音。","음높이를 알아듣지 못했습니다. 조용한 곳에서 또렷이 부른 녹음을 사용하세요."));}
        var Map=new DccMusicMap{
            Title=$"HummedTheme_{Notes[0].MidiNote}",
            Bpm=Bpm,
            BeatsPerBar=4,
            Notes=Notes
        };
        Map.BarCount=DccMusicRenderer.BarCount(Map);
        Map.Sections=[
            new DccMusicSection("Explore",StartBar:0,BarCount:Map.BarCount,["Strings","Woodwind"]),
            new DccMusicSection("Battle",StartBar:Map.BarCount,BarCount:Map.BarCount,["Strings","Woodwind","Percussion"])
        ];
        return Map;
    }

    /// <summary>声の高さに要らない細かさを落として、計算を軽くする。</summary>
    private static float[] Downsample(ReadOnlySpan<float> Pcm,int SampleRate,out double Rate){
        var Step=Math.Max(1,SampleRate/11000);
        Rate=(double)SampleRate/Step;
        var Result=new float[Pcm.Length/Step];
        for(var Index=0;Index<Result.Length;Index++){
            var Sum=0f;
            for(var Part=0;Part<Step;Part++){Sum+=Pcm[Index*Step+Part];}
            Result[Index]=Sum/Step;
        }
        return Result;
    }

    /// <summary>自分自身とずらして比べ、いちばん似るずれから音の高さを求める。似た所がなければ、声のない所とする。</summary>
    private static List<Frame> TrackPitch(float[] Pcm,double Rate){
        var Longest=(int)Math.Ceiling(Rate/LowestHz);
        var Shortest=Math.Max(2,(int)Math.Floor(Rate/HighestHz));
        var Window=Longest;
        var Hop=Math.Max(1,(int)Math.Round(Rate*HopSeconds));
        var Difference=new double[Longest+1];
        var Frames=new List<Frame>();
        for(var Start=0;Start+Window+Longest<Pcm.Length;Start+=Hop){
            var Energy=0.0;
            for(var Index=0;Index<Window;Index++){Energy+=Pcm[Start+Index]*Pcm[Start+Index];}
            var Loudness=(float)Math.Sqrt(Energy/Window);
            if(Loudness<0.004f){
                Frames.Add(new(0f,Loudness));
                continue;
            }
            var Total=0.0;
            Difference[0]=1;
            for(var Lag=1;Lag<=Longest;Lag++){
                var Sum=0.0;
                for(var Index=0;Index<Window;Index++){
                    var Gap=Pcm[Start+Index]-Pcm[Start+Index+Lag];
                    Sum+=Gap*Gap;
                }
                Total+=Sum;
                Difference[Lag]=Total>0?Sum*Lag/Total:1;
            }
            Frames.Add(new(MidiFrom(Difference,Shortest,Longest,Rate),Loudness));
        }
        return Frames;
    }

    private static float MidiFrom(double[] Difference,int Shortest,int Longest,double Rate){
        for(var Lag=Shortest;Lag<Longest;Lag++){
            if(Difference[Lag]>0.18){continue;}
            while(Lag+1<Longest&&Difference[Lag+1]<Difference[Lag]){Lag++;}
            var (Before,At,After)=(Difference[Lag-1],Difference[Lag],Difference[Lag+1]);
            var Bend=Before-2*At+After;
            var Exact=Bend>0?Lag+0.5*(Before-After)/Bend:Lag;
            return (float)(69+12*Math.Log2(Rate/Exact/440.0));
        }
        return 0f;
    }

    /// <summary>声が切れた所、高さが変わった所、歌い直した所で音を分ける。</summary>
    private static List<Sung> SplitNotes(List<Frame> Frames){
        var Loudest=0f;
        foreach(var One in Frames){Loudest=Math.Max(Loudest,One.Loudness);}
        var Quiet=Math.Max(0.006f,Loudest*0.12f);
        var Result=new List<Sung>();
        var Held=new List<float>();
        var First=0;
        var Peak=0f;
        var Away=0;
        for(var Index=0;Index<Frames.Count;Index++){
            var One=Frames[Index];
            var Begin=Index;
            if(One.Midi<=0f||One.Loudness<Quiet){
                Close(Index);
                continue;
            }
            if(Held.Count>0){
                // 弱まってからまた強くなったら、同じ高さで歌い直している。
                var Again=Index>=2&&Frames[Index-2].Loudness<Peak*0.45f&&One.Loudness>Frames[Index-2].Loudness*1.6f;
                Away=MathF.Abs(One.Midi-Middle(Held))>0.6f?Away+1:0;
                if(Again||Away>=4){
                    // 高さが変わり始めた所までさかのぼって分ける。
                    var Extra=Math.Clamp(Away-1,0,Held.Count);
                    Held.RemoveRange(Held.Count-Extra,Extra);
                    Begin=Index-Extra;
                    Close(Begin);
                }
            }
            if(Held.Count==0){
                First=Begin;
                Peak=0f;
            }
            Held.Add(One.Midi);
            Peak=Math.Max(Peak,One.Loudness);
        }
        Close(Frames.Count);
        return Result;

        void Close(int End){
            // 0.06 秒より短い物は、声の揺れか息の音とみなす。
            if(Held.Count>=6){Result.Add(new((int)MathF.Round(Middle(Held)),First,End,Peak));}
            Held.Clear();
            Away=0;
        }
    }

    private static float Middle(List<float> Values){
        var Sorted=Values.ToArray();
        Array.Sort(Sorted);
        return Sorted[Sorted.Length/2];
    }

    private static List<DccMusicNote> ToNotes(List<Sung> Heard,int Bpm){
        var Notes=new List<DccMusicNote>();
        if(Heard.Count==0){return Notes;}
        var PerStep=DccMusicRenderer.SecondsPerSixteenth(Bpm)/HopSeconds;
        var Origin=Heard[0].FirstFrame;
        var Loudest=Heard.Max(static One=>One.Loudness);
        foreach(var One in Heard){
            var Start=(int)Math.Round((One.FirstFrame-Origin)/PerStep);
            var End=Math.Max(Start+1,(int)Math.Round((One.EndFrame-Origin)/PerStep));
            if(Notes.Count>0){
                var Last=Notes[^1];
                if(Last.StartSixteenth>=Start){Start=Last.StartSixteenth+Last.DurationSixteenth;End=Math.Max(End,Start+1);}
                else if(Last.StartSixteenth+Last.DurationSixteenth>Start){Notes[^1]=Last with{DurationSixteenth=Start-Last.StartSixteenth};}
            }
            Notes.Add(new(Math.Clamp(One.Midi,0,127),Start,End-Start,0.55f+0.4f*One.Loudness/Loudest));
        }
        return Notes;
    }
}
