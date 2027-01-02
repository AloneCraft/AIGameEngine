namespace AIGameEngine.Audio;
/// <summary>元になる波の形。</summary>
public enum SynthWave:byte{
    /// <name ja="サイン波" en="Sine" es="Senoidal" zh="正弦波" ko="사인파"/>
    Sine,
    /// <name ja="三角波" en="Triangle" es="Triangular" zh="三角波" ko="삼각파"/>
    Triangle,
    /// <name ja="矩形波" en="Square" es="Cuadrada" zh="方波" ko="사각파"/>
    Square,
    /// <name ja="のこぎり波" en="Sawtooth" es="Diente de sierra" zh="锯齿波" ko="톱니파"/>
    Saw,
    /// <name ja="ノイズ" en="Noise" es="Ruido" zh="噪声" ko="노이즈"/>
    Noise,
}
/// <summary>音の作り方。同じ値からは、同じ音ができる。</summary>
public readonly record struct SynthSettings(SynthWave Wave,string Notes,float NoteSeconds,float Modulation,float ModulationRatio,float Attack,float Decay,float Sustain,float Release,float Cutoff,float Detune,bool Loop);
/// <summary>数値と音符の並びから、音の列を作る。</summary>
public static class SoundSynthesis{
    public const int SampleRate=48000;
    /// <summary>作る音の長さの上限（秒）。</summary>
    public const float MaximumSeconds=60f;
    /// <summary>音の名前（<c>A4</c> が 440 Hz）を高さ（Hz）にする。読めなければ false。</summary>
    public static bool TryNote(ReadOnlySpan<char>Name,out float Hertz){
        Hertz=0f;
        if(Name.Length<2){return false;}
        var Step=char.ToUpperInvariant(Name[0]) switch{'C'=>0,'D'=>2,'E'=>4,'F'=>5,'G'=>7,'A'=>9,'B'=>11,_=>-1};
        if(Step<0){return false;}
        var Rest=Name[1..];
        if(Rest[0]=='#'){Step++;Rest=Rest[1..];}else if(Rest[0]=='b'){Step--;Rest=Rest[1..];}
        if(!int.TryParse(Rest,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var Octave)||Octave>9){return false;}
        Hertz=440f*MathF.Pow(2f,((Octave-4)*12+Step-9)/12f);
        return true;
    }
    public static PcmClip Render(in SynthSettings Settings){
        var NoteSeconds=float.IsFinite(Settings.NoteSeconds)?Math.Clamp(Settings.NoteSeconds,0.01f,MaximumSeconds):0.5f;
        var Words=(Settings.Notes??"").Split([' ','\n','\t','\r'],StringSplitOptions.RemoveEmptyEntries);
        var Most=Math.Max((int)(MaximumSeconds/NoteSeconds),1);
        if(Words.Length>Most){Words=Words[..Most];}
        var NoteFrames=(int)(NoteSeconds*SampleRate);
        var Release=Finite(Settings.Release,0f,5f);
        var Body=Math.Max(Words.Length,1)*NoteFrames;
        // 繰り返す音では、消える途中の分を頭へ重ねる。つなぎ目で音が切れない。
        var Total=Settings.Loop?Body:Body+(int)(Release*SampleRate);
        var Mix=new float[Total];
        for(var Index=0;Index<Words.Length;Index++){
            if(Words[Index] is "-" or "_"){continue;}
            var Held=1;
            while(Index+Held<Words.Length&&Words[Index+Held]=="_"){Held++;}
            var Chord=Words[Index].Split('+');
            foreach(var Name in Chord){
                if(TryNote(Name,out var Hertz)){Add(Mix,Index*NoteFrames,Held*NoteFrames,Hertz,1f/MathF.Sqrt(Chord.Length),in Settings,Release,(uint)Index);}
            }
        }
        if(Settings.Cutoff>0f&&float.IsFinite(Settings.Cutoff)){LowPass(Mix,Settings.Cutoff,Settings.Loop);}
        var Peak=0f;
        foreach(var Value in Mix){Peak=MathF.Max(Peak,MathF.Abs(Value));}
        var Gain=Peak>0f?0.6f/MathF.Max(Peak,0.6f):0f;
        var Samples=new short[Total];
        for(var Index=0;Index<Total;Index++){Samples[Index]=(short)MathF.Round(Math.Clamp(Mix[Index]*Gain,-1f,1f)*short.MaxValue);}
        return new(Samples,SampleRate,1);
    }
    private static void Add(float[]Mix,int From,int Frames,float Hertz,float Level,in SynthSettings Settings,float Release,uint Seed){
        var Attack=Finite(Settings.Attack,0f,5f);
        var Decay=Finite(Settings.Decay,0f,5f);
        var Sustain=Finite(Settings.Sustain,0f,1f);
        var Depth=Finite(Settings.Modulation,0f,20f);
        var Ratio=Finite(Settings.ModulationRatio,0f,32f);
        var Spread=Finite(Settings.Detune,0f,1f)*0.012f;
        var Voices=Spread>0f?3:1;
        var Tail=(int)(Release*SampleRate);
        var Random=Seed*2654435761u+1u;
        Span<float>Phase=stackalloc float[3];
        var Turn=0f;
        var Last=Envelope((float)Frames/SampleRate,Attack,Decay,Sustain);
        for(var Frame=0;Frame<Frames+Tail;Frame++){
            var At=From+Frame;
            if(At>=Mix.Length){
                if(!Settings.Loop){break;}
                At%=Mix.Length;
            }
            var Loud=Frame<Frames?Envelope((float)Frame/SampleRate,Attack,Decay,Sustain):Last*(1f-(float)(Frame-Frames)/Tail);
            Turn+=Hertz*Ratio/SampleRate;
            Turn-=MathF.Floor(Turn);
            var Push=Depth*MathF.Sin(MathF.Tau*Turn);
            var Value=0f;
            for(var Voice=0;Voice<Voices;Voice++){
                var Step=Hertz*(1f+(Voice-(Voices-1)*0.5f)*Spread)/SampleRate;
                Phase[Voice]+=Step*(1f+Push*(Settings.Wave==SynthWave.Sine?0f:0.1f));
                Phase[Voice]-=MathF.Floor(Phase[Voice]);
                switch(Settings.Wave){
                    case SynthWave.Sine:Value+=MathF.Sin(MathF.Tau*Phase[Voice]+Push);break;
                    case SynthWave.Triangle:Value+=MathF.Abs(Phase[Voice]*4f-2f)-1f;break;
                    case SynthWave.Square:Value+=((Phase[Voice]<0.5f?1f:-1f)+Smooth(Phase[Voice],Step)-Smooth((Phase[Voice]+0.5f)%1f,Step))*0.6f;break;
                    case SynthWave.Saw:Value+=(Phase[Voice]*2f-1f-Smooth(Phase[Voice],Step))*0.6f;break;
                    default:
                        Random^=Random<<13;
                        Random^=Random>>17;
                        Random^=Random<<5;
                        Value+=Random*(2f/uint.MaxValue)-1f;
                        break;
                }
            }
            Mix[At]+=Value/Voices*Loud*Level;
        }
    }
    /// <summary>角のある波の、段の所をなめらかにする。高い音で出る濁り（折り返し）を減らす。</summary>
    private static float Smooth(float Phase,float Step){
        if(Phase<Step){
            var T=Phase/Step;
            return T+T-T*T-1f;
        }
        if(Phase>1f-Step){
            var T=(Phase-1f)/Step;
            return T*T+T+T+1f;
        }
        return 0f;
    }
    private static float Envelope(float Seconds,float Attack,float Decay,float Sustain){
        if(Seconds<Attack){return Seconds/Attack;}
        Seconds-=Attack;
        return Seconds<Decay?1f+(Sustain-1f)*Seconds/Decay:Sustain;
    }
    private static float Finite(float Value,float Low,float High)=>float.IsFinite(Value)?Math.Clamp(Value,Low,High):Low;
    /// <summary>2 段の簡単な低域通過。繰り返す音は 1 周多く通し、つなぎ目の値をそろえる。</summary>
    private static void LowPass(float[]Mix,float Cutoff,bool Loop){
        var Keep=MathF.Exp(-MathF.Tau*MathF.Min(Cutoff,SampleRate*0.45f)/SampleRate);
        var First=0f;
        var Second=0f;
        for(var Pass=Loop?0:1;Pass<2;Pass++){
            for(var Index=0;Index<Mix.Length;Index++){
                First=Mix[Index]+(First-Mix[Index])*Keep;
                Second=First+(Second-First)*Keep;
                if(Pass==1){Mix[Index]=Second;}
            }
        }
    }
}
/// <summary>音から、残響だけの音を作る。元の音は含まないので、元の音と一緒に鳴らして混ぜる。</summary>
public static class SoundReverb{
    // 互いに割り切れない長さの繰り返しを重ねると、音の粒が目立たない（Schroeder の構成）。
    private static ReadOnlySpan<int>Loops=>[1557,1617,1491,1422,1277,1356,1188,1116];
    private static ReadOnlySpan<int>Spreads=>[556,441,341,225];
    private const int Side=23;
    public static PcmClip Render(PcmClip Source,float Seconds,float Damping,bool Loop){
        ArgumentNullException.ThrowIfNull(Source);
        Seconds=float.IsFinite(Seconds)?Math.Clamp(Seconds,0.1f,8f):1f;
        Damping=float.IsFinite(Damping)?Math.Clamp(Damping,0f,1f)*0.6f:0f;
        var Rate=Source.SampleRate;
        var Frames=Source.FrameCount;
        var Tail=(int)(Seconds*Rate);
        var Length=Loop?Frames:Frames+Tail;
        var Input=new float[Frames];
        for(var Frame=0;Frame<Frames;Frame++){
            var Sum=0;
            for(var Channel=0;Channel<Source.Channels;Channel++){Sum+=Source.Samples[Frame*Source.Channels+Channel];}
            Input[Frame]=Sum/(32768f*Source.Channels);
        }
        var Result=new short[Length*2];
        // 繰り返す音は、響きがたまりきるまで先に回してから、1 周分を取り出す。
        var Warm=Loop&&Frames>0?(Tail+Frames-1)/Frames*Frames:0;
        for(var Ear=0;Ear<2;Ear++){
            var Wet=new float[Warm+Length];
            foreach(var Base in Loops){
                var Delay=Math.Max((int)((Base+Ear*Side)*(Rate/44100f)),1);
                var Keep=MathF.Pow(0.001f,Delay/(Seconds*Rate));
                var Line=new float[Delay];
                var Soft=0f;
                for(var Frame=0;Frame<Wet.Length;Frame++){
                    var Slot=Frame%Delay;
                    var Out=Line[Slot];
                    Soft=Out+(Soft-Out)*Damping;
                    Line[Slot]=At(Input,Frame,Loop)+Soft*Keep;
                    Wet[Frame]+=Out;
                }
            }
            foreach(var Base in Spreads){
                var Delay=Math.Max((int)((Base+Ear*Side)*(Rate/44100f)),1);
                var Line=new float[Delay];
                for(var Frame=0;Frame<Wet.Length;Frame++){
                    var Slot=Frame%Delay;
                    var Out=Line[Slot];
                    var In=Wet[Frame];
                    Line[Slot]=In+Out*0.5f;
                    Wet[Frame]=Out-In;
                }
            }
            for(var Frame=0;Frame<Length;Frame++){Result[Frame*2+Ear]=(short)MathF.Round(Math.Clamp(Wet[Warm+Frame]*0.12f,-1f,1f)*short.MaxValue);}
        }
        return new(Result,Rate,2);
    }
    private static float At(float[]Input,int Frame,bool Loop){
        if(Loop){return Input.Length==0?0f:Input[Frame%Input.Length];}
        return Frame<Input.Length?Input[Frame]:0f;
    }
}
