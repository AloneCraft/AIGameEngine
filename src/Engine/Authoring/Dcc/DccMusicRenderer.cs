using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccRenderedMusic(float[] MonoPcm,int SampleRate,int BarCount,DccAiEarReport Report){
    public double Seconds=>(double)this.MonoPcm.Length/this.SampleRate;
}

/// <summary>音符 1 つの鳴らし方。</summary>
internal sealed record DccInstrument(DccWaveKind Wave,float Attack,float Decay,float Sustain,float Release,float LowPassHz);

/// <summary>楽譜の音符を全部、速さどおりの時刻に鳴らして、切れ目なく繰り返せる波形にする。</summary>
public static class DccMusicRenderer{
    public static int SixteenthsPerBar(DccMusicMap Map)=>Math.Max(1,Map.BeatsPerBar)*4;

    public static double SecondsPerSixteenth(int Bpm)=>15.0/Math.Max(1,Bpm);

    /// <summary>曲の長さ。<see cref="DccMusicMap.BarCount"/> と、最後の音符が終わる小節の、長いほう。</summary>
    public static int BarCount(DccMusicMap Map){
        ArgumentNullException.ThrowIfNull(Map);
        var PerBar=SixteenthsPerBar(Map);
        var End=0;
        foreach(var Note in Map.Notes){End=Math.Max(End,Note.StartSixteenth+Note.DurationSixteenth);}
        return Math.Max(Math.Max(1,Map.BarCount),(End+PerBar-1)/PerBar);
    }

    public static DccRenderedMusic Render(DccMusicMap Map,int SampleRate=DccAudioSynthEngine.DefaultSampleRate){
        ArgumentNullException.ThrowIfNull(Map);
        if(Map.Notes.Count==0){throw new InvalidOperationException(T("音符がありません。ピアノロールに音符を置いてください。","There are no notes. Place notes in the piano roll.","No hay notas. Coloca notas en el piano roll.","没有音符。请在钢琴卷帘中放置音符。","음표가 없습니다. 피아노 롤에 음표를 놓으세요."));}
        var Bars=BarCount(Map);
        var Instrument=new DccInstrument(Map.Wave,0.006f,0.14f,0.5f,0.16f,Map.BrightnessHz);
        var Mix=NewLoop(Map.Bpm,Bars*SixteenthsPerBar(Map),SampleRate);
        AddNotes(Mix,Map.Notes,Map.Bpm,Instrument,0.5f,SampleRate);
        LimitPeak(Mix,0.89f);
        return new(Mix,SampleRate,Bars,Inspect(Mix,SampleRate));
    }

    /// <summary>曲として調べる。休符で始まる曲もあるので、始まりの無音は合否に入れない。</summary>
    internal static DccAiEarReport Inspect(ReadOnlySpan<float> Pcm,int SampleRate){
        var Report=DccAiEarInspector.Inspect(Pcm,SampleRate,ExpectLoop:true);
        return Report with{Passed=!Report.HasClipping&&Report.PeakAmplitude>0.01f&&Report.LoopSeamDelta<=0.05f};
    }

    internal static float[] NewLoop(int Bpm,int Sixteenths,int SampleRate)=>new float[Math.Max(1,(int)Math.Round(Sixteenths*SecondsPerSixteenth(Bpm)*SampleRate))];

    /// <summary>終わりからはみ出す余韻は先頭へ重ねる。繰り返したときに音が途切れない。</summary>
    internal static void AddNotes(float[] Mix,IEnumerable<DccMusicNote> Notes,int Bpm,DccInstrument Instrument,float Gain,int SampleRate){
        var Step=SecondsPerSixteenth(Bpm);
        var Voices=new Dictionary<(int Midi,int Duration),float[]>();
        foreach(var Note in Notes){
            if(!Voices.TryGetValue((Note.MidiNote,Note.DurationSixteenth),out var Voice)){
                Voice=DccAudioSynthEngine.Render(new DccAudioPatch(Instrument.Wave,FrequencyOf(Note.MidiNote),
                    Instrument.Attack,Instrument.Decay,Instrument.Sustain,Instrument.Release,Instrument.LowPassHz,Loop:false,Seed:(uint)Note.MidiNote+1u),
                    (float)(Note.DurationSixteenth*Step)+Instrument.Release,SampleRate);
                Voices.Add((Note.MidiNote,Note.DurationSixteenth),Voice);
            }
            var Start=(int)Math.Round(Note.StartSixteenth*Step*SampleRate);
            var Loud=Math.Clamp(Note.Velocity,0f,1f)*Gain;
            for(var Index=0;Index<Voice.Length;Index++){Mix[(Start+Index)%Mix.Length]+=Voice[Index]*Loud;}
        }
    }

    internal static float FrequencyOf(int MidiNote)=>(float)(440.0*Math.Pow(2.0,(MidiNote-69)/12.0));

    /// <summary>割れる大きさなら、全体を同じ割合で下げる。</summary>
    internal static void LimitPeak(float[] Mix,float Ceiling){
        var Peak=0f;
        foreach(var Sample in Mix){Peak=Math.Max(Peak,MathF.Abs(Sample));}
        if(Peak<=Ceiling){return;}
        for(var Index=0;Index<Mix.Length;Index++){Mix[Index]*=Ceiling/Peak;}
    }
}
