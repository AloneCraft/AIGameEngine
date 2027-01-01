namespace AIGameEngine.Authoring.Dcc;

/// <summary>ピアノロールの寸法。絵と、押した場所の判定に、同じ物を使う。行は半音ずつ。</summary>
public sealed record DccPianoRollLayout(double Width,double Height,int LowestMidi,int HighestMidi,int FirstStep,int VisibleSteps){
    public const double KeyWidth=52;
    private static readonly string[] Names=["C","C#","D","D#","E","F","F#","G","G#","A","A#","B"];

    public int RowCount=>this.HighestMidi-this.LowestMidi+1;
    public double RowHeight=>this.Height/this.RowCount;
    public double StepWidth=>Math.Max(1,this.Width-KeyWidth)/this.VisibleSteps;

    /// <summary>C3 から C6 までを見せる。外に出る音符があれば、そのオクターブまで広げる。</summary>
    public static DccPianoRollLayout For(DccMusicMap Map,double Width,double Height,int FirstStep,int VisibleSteps){
        ArgumentNullException.ThrowIfNull(Map);
        var (Low,High)=(48,84);
        foreach(var Note in Map.Notes){
            Low=Math.Min(Low,Note.MidiNote/12*12);
            High=Math.Max(High,Math.Min(127,(Note.MidiNote/12+1)*12));
        }
        return new(Math.Max(KeyWidth+1,Width),Math.Max(1,Height),Low,High,Math.Max(0,FirstStep),Math.Max(1,VisibleSteps));
    }

    public static string NameOf(int MidiNote)=>Names[MidiNote%12]+(MidiNote/12-1);
    public static bool IsBlackKey(int MidiNote)=>Names[MidiNote%12].Length==2;

    public double TopOf(int MidiNote)=>(this.HighestMidi-MidiNote)*this.RowHeight;
    public double LeftOf(int Sixteenth)=>KeyWidth+(Sixteenth-this.FirstStep)*this.StepWidth;

    /// <summary>押した場所の音と時刻。鍵盤の上や、枠の外なら false。</summary>
    public bool TryCellAt(double X,double Y,out int MidiNote,out int Sixteenth){
        MidiNote=this.HighestMidi-(int)Math.Floor(Y/this.RowHeight);
        Sixteenth=this.FirstStep+(int)Math.Floor((X-KeyWidth)/this.StepWidth);
        return X>=KeyWidth&&X<this.Width&&Y>=0&&Y<this.Height&&MidiNote>=this.LowestMidi&&Sixteenth<this.FirstStep+this.VisibleSteps;
    }
}

/// <summary>ピアノロールを押したときの、音符の増減。</summary>
public static class DccPianoRollEditing{
    /// <summary>
    /// 鳴っている音符の上なら、それを消す。空いていれば置く。同じ高さの次の音符と曲の終わりを越えない長さに縮める。
    /// </summary>
    /// <returns>置いたら true、消したら false。</returns>
    public static bool Toggle(DccMusicMap Map,int MidiNote,int Sixteenth,int Duration){
        ArgumentNullException.ThrowIfNull(Map);
        if(Map.Notes.RemoveAll(Note=>Note.MidiNote==MidiNote&&Sixteenth>=Note.StartSixteenth&&Sixteenth<Note.StartSixteenth+Note.DurationSixteenth)>0){return false;}
        var End=Math.Min(Sixteenth+Math.Max(1,Duration),Math.Max(Sixteenth+1,DccMusicRenderer.BarCount(Map)*DccMusicRenderer.SixteenthsPerBar(Map)));
        foreach(var Note in Map.Notes){
            if(Note.MidiNote==MidiNote&&Note.StartSixteenth>Sixteenth){End=Math.Min(End,Note.StartSixteenth);}
        }
        Map.Notes.Add(new(MidiNote,Sixteenth,End-Sixteenth,0.85f));
        return true;
    }
}
