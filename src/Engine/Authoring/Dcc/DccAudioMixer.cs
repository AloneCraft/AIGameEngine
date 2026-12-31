namespace AIGameEngine.Authoring.Dcc;

public enum DccAudioTrackKind{
    Bgm,
    Sfx,
    Voice
}

public sealed record DccAudioTrackClip(
    string Name,
    DccAudioTrackKind Kind,
    long StartTick,
    float[] SamplesMono,
    int SourceSampleRate=DccAudioSynthEngine.DefaultSampleRate,
    float Gain=1.0f,
    float Pan=0.0f,
    bool Mute=false,
    bool Solo=false,
    float FadeInSeconds=0.005f,
    float FadeOutSeconds=0.01f);

public sealed record DccAudioMixResult(
    float[] StereoInterleaved,
    float[] MonoDownmix,
    int SampleRate,
    int ActiveTrackCount,
    bool DuckingApplied,
    DccAiEarReport AiEarReport);

/// <summary>
/// BGM・効果音（SE）・ボイスを Tick 同期で合成するマルチトラック音声ミキサー。
/// ソロ／ミュート、フェードイン／アウト、ボイス優先の BGM 自動ダッキング、等パワーパン、ソフトリミッター、AI 耳品質検査を一貫処理する。
/// </summary>
public static class DccMultiTrackAudioMixer{
    public static DccAudioMixResult Mix(
        IReadOnlyList<DccAudioTrackClip> Clips,
        double TotalSeconds,
        int SampleRate=DccAudioSynthEngine.DefaultSampleRate,
        bool EnableVoiceDucking=true){
        ArgumentNullException.ThrowIfNull(Clips);
        if(TotalSeconds<=0.0||SampleRate<=0){
            throw new ArgumentOutOfRangeException(nameof(TotalSeconds));
        }

        var TotalFrames=Math.Max(1,(int)Math.Round(TotalSeconds*SampleRate));
        var Stereo=new float[TotalFrames*2];
        var Mono=new float[TotalFrames];
        var VoiceEnvelope=new float[TotalFrames];

        var AnySolo=Clips.Any(static C=>C.Solo&&!C.Mute);
        var ActiveClips=Clips.Where(C=>!C.Mute&&(!AnySolo||C.Solo)&&C.SamplesMono.Length>0).ToList();
        if(ActiveClips.Count==0){
            var EmptyReport=DccAiEarInspector.Inspect(Mono,SampleRate,ExpectLoop:false);
            return new DccAudioMixResult(Stereo,Mono,SampleRate,0,false,EmptyReport);
        }

        // 1. ボイストラックの包絡線を先に計算（BGM ダッキング用）
        var HasVoice=false;
        if(EnableVoiceDucking){
            foreach(var Clip in ActiveClips){
                if(Clip.Kind!=DccAudioTrackKind.Voice){continue;}
                var StartSample=(int)Math.Round((Clip.StartTick/60.0)*SampleRate);
                var Resampled=ResampleLinear(Clip.SamplesMono,Clip.SourceSampleRate,SampleRate);
                for(var I=0;I<Resampled.Length;I++){
                    var Dst=StartSample+I;
                    if(Dst<0||Dst>=TotalFrames){continue;}
                    var Abs=MathF.Abs(Resampled[I]*Clip.Gain);
                    if(Abs>VoiceEnvelope[Dst]){VoiceEnvelope[Dst]=Abs;}
                    if(Abs>0.03f){HasVoice=true;}
                }
            }
        }

        // 2. 全アクティブトラックをステレオミックス
        var DuckingApplied=false;
        foreach(var Clip in ActiveClips){
            var StartSample=(int)Math.Round((Clip.StartTick/60.0)*SampleRate);
            var Resampled=ResampleLinear(Clip.SamplesMono,Clip.SourceSampleRate,SampleRate);
            var FadeInSamples=Math.Max(0,(int)Math.Round(Clip.FadeInSeconds*SampleRate));
            var FadeOutSamples=Math.Max(0,(int)Math.Round(Clip.FadeOutSeconds*SampleRate));
            var PanAngle=(Math.Clamp(Clip.Pan,-1f,1f)+1f)*MathF.PI*0.25f;
            var GainL=MathF.Cos(PanAngle)*Math.Clamp(Clip.Gain,0f,4f);
            var GainR=MathF.Sin(PanAngle)*Math.Clamp(Clip.Gain,0f,4f);

            for(var I=0;I<Resampled.Length;I++){
                var Dst=StartSample+I;
                if(Dst<0||Dst>=TotalFrames){continue;}
                var Env=1f;
                if(FadeInSamples>0&&I<FadeInSamples){
                    Env*=Math.Clamp((float)(I+1)/FadeInSamples,0f,1f);
                }
                var Remaining=Resampled.Length-1-I;
                if(FadeOutSamples>0&&Remaining<FadeOutSamples){
                    Env*=Math.Clamp((float)(Remaining+1)/FadeOutSamples,0f,1f);
                }
                var Duck=1f;
                if(HasVoice&&Clip.Kind==DccAudioTrackKind.Bgm&&VoiceEnvelope[Dst]>0.03f){
                    var Strength=Math.Clamp(VoiceEnvelope[Dst]*2.5f,0f,1f);
                    Duck=1f-Strength*0.55f;
                    DuckingApplied=true;
                }
                var Sample=Resampled[I]*Env*Duck;
                Stereo[Dst*2]+=Sample*GainL;
                Stereo[Dst*2+1]+=Sample*GainR;
            }
        }

        // 3. ソフトリミッター（クリッピング防止）とモノラルダウンミックス
        for(var I=0;I<TotalFrames;I++){
            var L=SoftLimit(Stereo[I*2]);
            var R=SoftLimit(Stereo[I*2+1]);
            Stereo[I*2]=L;
            Stereo[I*2+1]=R;
            Mono[I]=(L+R)*0.5f;
        }

        var Report=DccAiEarInspector.Inspect(Mono,SampleRate,ExpectLoop:false);
        return new DccAudioMixResult(Stereo,Mono,SampleRate,ActiveClips.Count,DuckingApplied,Report);
    }

    private static float SoftLimit(float Value){
        var Abs=MathF.Abs(Value);
        if(Abs<=0.88f){return Value;}
        return MathF.Sign(Value)*(0.88f+0.10f*MathF.Tanh((Abs-0.88f)*5f));
    }

    private static float[] ResampleLinear(float[] Input,int SourceRate,int TargetRate){
        if(SourceRate<=0||SourceRate==TargetRate||Input.Length<=1){
            return Input;
        }
        var Ratio=(double)SourceRate/TargetRate;
        var OutLen=Math.Max(1,(int)Math.Round(Input.Length/Ratio));
        var Output=new float[OutLen];
        for(var I=0;I<OutLen;I++){
            var SrcPos=I*Ratio;
            var Idx=(int)Math.Floor(SrcPos);
            var Frac=(float)(SrcPos-Idx);
            var A=Input[Math.Clamp(Idx,0,Input.Length-1)];
            var B=Input[Math.Clamp(Idx+1,0,Input.Length-1)];
            Output[I]=A+(B-A)*Frac;
        }
        return Output;
    }
}
