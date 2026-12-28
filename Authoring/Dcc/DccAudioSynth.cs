namespace AIGameEngine.Authoring.Dcc;

public enum DccWaveKind {
    Sine,
    Triangle,
    Square,
    Saw,
    Noise
}

public sealed record DccAudioPatch(
    DccWaveKind Wave,
    float FrequencyHz,
    float AttackSeconds,
    float DecaySeconds,
    float SustainLevel,
    float ReleaseSeconds,
    float LowPassHz,
    bool Loop,
    uint Seed=1u);

public sealed record DccAiEarReport(
    float PeakAmplitude,
    bool HasClipping,
    double EstimatedLoudnessLufs,
    float LoopSeamDelta,
    double LeadingSilenceMs,
    bool Passed);

public static class DccAudioSynthEngine {
    public const int DefaultSampleRate=48000;

    public static float[] Render(DccAudioPatch Patch,float Seconds,int SampleRate=DefaultSampleRate){
        ArgumentNullException.ThrowIfNull(Patch);
        if(Seconds<=0f||SampleRate<=0){
            throw new ArgumentOutOfRangeException(nameof(Seconds));
        }
        var TotalSamples=Math.Max(1,(int)Math.Round(Seconds*SampleRate));
        var Buffer=new float[TotalSamples];
        var Random=new DccRandom(Patch.Seed,17u);
        var AttackSamples=Math.Max(1,(int)Math.Round(Patch.AttackSeconds*SampleRate));
        var DecaySamples=Math.Max(1,(int)Math.Round(Patch.DecaySeconds*SampleRate));
        var ReleaseSamples=Math.Max(1,(int)Math.Round(Patch.ReleaseSeconds*SampleRate));
        var Sustain=Math.Clamp(Patch.SustainLevel,0f,1f);
        var Freq=Math.Clamp(Patch.FrequencyHz,20f,SampleRate*0.45f);
        //ループ時は整数周期に丸めて先頭と末尾の位相を揃える
        if(Patch.Loop){
            var Cycles=Math.Max(1f,MathF.Round(Freq*Seconds));
            Freq=Cycles/Seconds;
        }
        for(var Index=0;Index<TotalSamples;Index++){
            var Time=(float)Index/SampleRate;
            var Phase=(Time*Freq)%1f;
            var Raw=SampleWave(Patch.Wave,Phase,ref Random);
            float Env;
            if(Patch.Loop){
                Env=Sustain;
            }else{
                if(Index<AttackSamples){
                    Env=(float)(Index+1)/AttackSamples;
                }else{
                    if(Index<AttackSamples+DecaySamples){
                        var T=(float)(Index-AttackSamples)/DecaySamples;
                        Env=1f+(Sustain-1f)*T;
                    }else{
                        var ReleaseStart=Math.Max(AttackSamples+DecaySamples,TotalSamples-ReleaseSamples);
                        if(Index<ReleaseStart){
                            Env=Sustain;
                        }else{
                            var T=(float)(Index-ReleaseStart)/Math.Max(1,TotalSamples-ReleaseStart);
                            Env=Sustain*(1f-Math.Clamp(T,0f,1f));
                        }
                    }
                }
            }
            Buffer[Index]=Raw*Env;
        }
        if(Patch.LowPassHz>0f&&Patch.LowPassHz<SampleRate*0.49f){
            ApplyLowPass(Buffer,Patch.LowPassHz,SampleRate,Patch.Loop);
        }
        if(Patch.Loop&&TotalSamples>=64){
            var FadeCount=Math.Min(64,TotalSamples/8);
            var HeadValue=Buffer[0];
            for(var Index=0;Index<FadeCount;Index++){
                var T=(float)(Index+1)/FadeCount;
                var TailIdx=TotalSamples-FadeCount+Index;
                Buffer[TailIdx]=Buffer[TailIdx]*(1f-T)+HeadValue*T;
            }
        }
        NormalizeWithinCeiling(Buffer,0.92f);
        return Buffer;
    }

    public static float[] RenderImpact(string PhysicsMaterialTag,float ImpactSpeedMetersPerSec,uint Seed=1u,int SampleRate=DefaultSampleRate){
        var Speed=Math.Clamp(ImpactSpeedMetersPerSec,0.1f,20f);
        var Gain=Math.Clamp(Speed/10f,0.15f,0.95f);
        DccAudioPatch Patch;
        if(string.Equals(PhysicsMaterialTag,"Metal",StringComparison.OrdinalIgnoreCase)){
            Patch=new DccAudioPatch(DccWaveKind.Saw,980f,0.002f,0.18f,0.25f,0.15f,6500f,Loop:false,Seed:Seed);
        }else{
            if(string.Equals(PhysicsMaterialTag,"Stone",StringComparison.OrdinalIgnoreCase)){
                Patch=new DccAudioPatch(DccWaveKind.Noise,360f,0.002f,0.09f,0.15f,0.08f,1800f,Loop:false,Seed:Seed);
            }else{
                Patch=new DccAudioPatch(DccWaveKind.Triangle,210f,0.003f,0.08f,0.10f,0.07f,1600f,Loop:false,Seed:Seed);
            }
        }
        var Raw=Render(Patch,0.3f,SampleRate);
        for(var Index=0;Index<Raw.Length;Index++){
            Raw[Index]*=Gain;
        }
        return Raw;
    }

    private static float SampleWave(DccWaveKind Wave,float Phase,ref DccRandom Random){
        return Wave switch{
            DccWaveKind.Sine=>MathF.Sin(2f*MathF.PI*Phase),
            DccWaveKind.Triangle=>1f-4f*MathF.Abs(Phase-0.5f),
            DccWaveKind.Square=>SampleSquare(Phase),
            DccWaveKind.Saw=>2f*Phase-1f,
            DccWaveKind.Noise=>(float)(Random.NextUnit()*2.0-1.0),
            _=>0f
        };
    }

    private static float SampleSquare(float Phase){
        if(Phase<0.5f){
            return 1f;
        }
        return -1f;
    }

    private static void ApplyLowPass(float[] Buffer,float CutoffHz,int SampleRate,bool Loop){
        var Rc=1f/(2f*MathF.PI*CutoffHz);
        var Dt=1f/SampleRate;
        var Alpha=Dt/(Rc+Dt);
        var Prev=0f;
        if(Loop){
            var WarmStart=Math.Max(0,Buffer.Length-256);
            Prev=Buffer[WarmStart];
            for(var Index=WarmStart;Index<Buffer.Length;Index++){
                Prev+=Alpha*(Buffer[Index]-Prev);
            }
        }
        for(var Index=0;Index<Buffer.Length;Index++){
            Prev+=Alpha*(Buffer[Index]-Prev);
            Buffer[Index]=Prev;
        }
    }

    private static void NormalizeWithinCeiling(float[] Buffer,float Ceiling){
        var Peak=0f;
        foreach(var Sample in Buffer){
            var Abs=MathF.Abs(Sample);
            if(Abs>Peak){
                Peak=Abs;
            }
        }
        if(Peak>Ceiling&&Peak>1e-6f){
            var Scale=Ceiling/Peak;
            for(var Index=0;Index<Buffer.Length;Index++){
                Buffer[Index]*=Scale;
            }
        }
    }
}

public static class DccAiEarInspector {
    public static DccAiEarReport Inspect(ReadOnlySpan<float> Pcm,int SampleRate,bool ExpectLoop){
        if(SampleRate<=0){
            throw new ArgumentOutOfRangeException(nameof(SampleRate));
        }
        if(Pcm.Length==0){
            return new DccAiEarReport(0f,false,-120.0,0f,0.0,false);
        }
        var Peak=0f;
        var SumSq=0.0;
        var FirstAudible=-1;
        for(var Index=0;Index<Pcm.Length;Index++){
            var Abs=MathF.Abs(Pcm[Index]);
            if(Abs>Peak){
                Peak=Abs;
            }
            SumSq+=(double)Pcm[Index]*Pcm[Index];
            if(FirstAudible<0&&Abs>=0.01f){
                FirstAudible=Index;
            }
        }
        var HasClipping=Peak>1.0f;
        var Rms=Math.Sqrt(SumSq/Pcm.Length);
        var Loudness=-120.0;
        if(Rms>1e-9){
            Loudness=20.0*Math.Log10(Rms);
        }
        var LoopSeam=MathF.Abs(Pcm[^1]-Pcm[0]);
        var LeadingSilenceMs=0.0;
        if(FirstAudible<0){
            LeadingSilenceMs=(double)Pcm.Length*1000.0/SampleRate;
        }else{
            LeadingSilenceMs=(double)FirstAudible*1000.0/SampleRate;
        }
        var LoopOk=!ExpectLoop||LoopSeam<=0.05f;
        var Passed=!HasClipping&&Peak>0.01f&&LeadingSilenceMs<=50.0&&LoopOk;
        return new DccAiEarReport(Peak,HasClipping,Loudness,LoopSeam,LeadingSilenceMs,Passed);
    }
}
