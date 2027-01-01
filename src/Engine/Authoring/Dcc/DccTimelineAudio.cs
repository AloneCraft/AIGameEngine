using AIGameEngine.Audio;

namespace AIGameEngine.Authoring.Dcc;

/// <param name="Problems">鳴らせなかった音と理由。</param>
public sealed record DccTimelineAudioTracks(IReadOnlyList<DccAudioTrackClip> Clips,int SoundCount,IReadOnlyList<string> Problems);

/// <summary>演出の中の曲、声、効果音を、混ぜる前の形にそろえる。音を持たない合図は鳴らさない。</summary>
public static class DccTimelineAudio{
    /// <summary>真ん中から聞こえる音を左右に分けて入れるときの音量。</summary>
    private const float HalfGain=0.70710677f;

    public static DccTimelineAudioTracks Collect(DccTimelineDocument Document,string GameDirectory,int SampleRate=DccAudioSynthEngine.DefaultSampleRate){
        ArgumentNullException.ThrowIfNull(Document);
        var Clips=new List<DccAudioTrackClip>();
        var Problems=new List<string>();
        var Count=0;
        foreach(var Sound in Document.Sounds){
            if(Sound.WavPath.Length>0){
                if(AddWav(Clips,Problems,GameDirectory,Sound,Document)){Count++;}
            }else if(Sound.Patch!=null&&Sound.Seconds>0f){
                Clips.Add(new(Sound.Name,Sound.Kind,Sound.StartTick,DccAudioSynthEngine.Render(Sound.Patch,Sound.Seconds,SampleRate),SampleRate,Sound.Gain,Sound.Pan));
                Count++;
            }else{
                Problems.Add(Sound.Name+"：WAV も合成の設定もありません");
            }
        }
        foreach(var Notify in Document.Sequence.Notifies){
            if(Notify.Name.StartsWith("VFX:",StringComparison.Ordinal)){
                var Name=Notify.Name[4..];
                if(Document.VfxRecipes.TryGetValue(Name,out var Recipe)){
                    Clips.Add(new(Notify.Name,DccAudioTrackKind.Sfx,Notify.Tick,DccVfxSimulation.SynthesizeImpactAudio(Recipe,SampleRate).MonoPcm,SampleRate,0.65f));
                    Count++;
                }else if(AddSaved(Clips,Problems,GameDirectory,Notify,$"Assets/Effects/{DccAssetBridge.SanitizeFileStem(Name,"dcc_vfx")}.wav",Document)){
                    Count++;
                }
            }else if(Notify.Name.StartsWith("GameFeel:",StringComparison.Ordinal)
                &&AddSaved(Clips,Problems,GameDirectory,Notify,$"Assets/Feel/{DccAssetBridge.SanitizeFileStem(Notify.Name[9..],"dcc_feel")}.wav",Document)){
                Count++;
            }
        }
        return new(Clips,Count,Problems);
    }

    /// <summary>WAV を読む。左右に分かれた音は、分かれたまま返す。</summary>
    public static (float[][] Channels,int SampleRate) ReadWav(string FullPath){
        if(!File.Exists(FullPath)){throw new InvalidOperationException($"「{Path.GetFileName(FullPath)}」が見つかりません。");}
        if(!WavReader.TryRead(File.ReadAllBytes(FullPath),out var Clip,out var Error)||Clip==null){
            throw new InvalidOperationException($"「{Path.GetFileName(FullPath)}」を WAV として読めません。{Error}");
        }
        var Channels=new float[Clip.Channels][];
        for(var Channel=0;Channel<Channels.Length;Channel++){
            Channels[Channel]=new float[Clip.FrameCount];
            for(var Frame=0;Frame<Clip.FrameCount;Frame++){Channels[Channel][Frame]=Clip.Samples[Frame*Clip.Channels+Channel]/32768f;}
        }
        return (Channels,Clip.SampleRate);
    }

    private static bool AddSaved(List<DccAudioTrackClip> Clips,List<string> Problems,string GameDirectory,DccMotionNotify Notify,string WavPath,DccTimelineDocument Document){
        if(!File.Exists(Path.Combine(GameDirectory,WavPath))){
            Problems.Add($"{Notify.Name}：「{WavPath}」がないため無音です。元の道具で保存すると鳴ります");
            return false;
        }
        return AddWav(Clips,Problems,GameDirectory,new(){Name=Notify.Name,Kind=DccAudioTrackKind.Sfx,StartTick=Notify.Tick,WavPath=WavPath,Gain=0.65f},Document);
    }

    private static bool AddWav(List<DccAudioTrackClip> Clips,List<string> Problems,string GameDirectory,DccTimelineSound Sound,DccTimelineDocument Document){
        float[][] Channels;
        int SampleRate;
        try{
            (Channels,SampleRate)=ReadWav(Path.Combine(GameDirectory,Sound.WavPath));
        }catch(Exception Error)when(Error is InvalidOperationException or IOException or UnauthorizedAccessException){
            Problems.Add(Sound.Name+"："+Error.Message);
            return false;
        }
        if(Sound.Kind==DccAudioTrackKind.Bgm){
            // 曲は、演出の終わりまで繰り返す。
            var Wanted=(int)Math.Ceiling((Document.Sequence.LengthTicks-Sound.StartTick)/(double)DccTimelineDocument.TickRate*SampleRate);
            for(var Channel=0;Channel<Channels.Length;Channel++){Channels[Channel]=Repeat(Channels[Channel],Wanted);}
        }
        if(Channels.Length==1){
            Clips.Add(new(Sound.Name,Sound.Kind,Sound.StartTick,Channels[0],SampleRate,Sound.Gain,Sound.Pan));
        }else{
            Clips.Add(new(Sound.Name+"（左）",Sound.Kind,Sound.StartTick,Channels[0],SampleRate,Sound.Gain*HalfGain,-1f));
            Clips.Add(new(Sound.Name+"（右）",Sound.Kind,Sound.StartTick,Channels[1],SampleRate,Sound.Gain*HalfGain,1f));
        }
        return true;
    }

    private static float[] Repeat(float[] Samples,int Wanted){
        if(Samples.Length==0||Wanted<=0){return [];}
        var Result=new float[Wanted];
        for(var Index=0;Index<Wanted;Index++){Result[Index]=Samples[Index%Samples.Length];}
        return Result;
    }
}
