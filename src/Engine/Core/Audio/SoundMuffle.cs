namespace CSharpGameEngine.Audio;

/// <summary>高い音を弱めて、壁の向こうから聞こえる音にする。元の音は変えない。</summary>
public static class SoundMuffle{
    /// <param name="CutoffHertz">これより高い音を弱める。数でない値と 0 以下は、弱めない。</param>
    /// <param name="Loop">繰り返す音は、終わりの続きから始めて、継ぎ目で飛ばないようにする。</param>
    public static PcmClip Render(PcmClip Clip,float CutoffHertz,bool Loop){
        ArgumentNullException.ThrowIfNull(Clip);
        var Source=Clip.Samples;
        var Result=new short[Source.Length];
        if(!(CutoffHertz>0f)||!float.IsFinite(CutoffHertz)){
            Source.CopyTo(Result);
            return new(Result,Clip.SampleRate,Clip.Channels);
        }
        // 1 次の低域通過を 2 回重ねる。
        var Blend=1f-MathF.Exp(-2f*MathF.PI*CutoffHertz/Clip.SampleRate);
        var Channels=Clip.Channels;
        for(var Channel=0;Channel<Channels;Channel++){
            float First=0f,Second=0f;
            if(Loop){
                for(var Frame=0;Frame<Clip.FrameCount;Frame++){
                    First+=(Source[Frame*Channels+Channel]-First)*Blend;
                    Second+=(First-Second)*Blend;
                }
            }
            for(var Frame=0;Frame<Clip.FrameCount;Frame++){
                First+=(Source[Frame*Channels+Channel]-First)*Blend;
                Second+=(First-Second)*Blend;
                Result[Frame*Channels+Channel]=(short)Math.Clamp(MathF.Round(Second),short.MinValue,short.MaxValue);
            }
        }
        return new(Result,Clip.SampleRate,Channels);
    }
}
