using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Runtime.Behaviour;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>動画の 1 コマに要る物。</summary>
/// <param name="SceneText">その時刻の値を書き込んだシーン。</param>
/// <param name="Camera">その時刻のカットのカメラ。カットがなければ null。</param>
/// <param name="Feel">絵をずらし、光らせる量。字幕は動かさない。</param>
public sealed record DccTimelineFrame(int Index,long Tick,int Width,int Height,string SceneText,string? CameraName,(Vector3 Position,Quaternion Rotation,float FovDegrees)? Camera,string Subtitle,DccGameFeelMoment Feel);

/// <summary>演出を、コマの絵、混ぜた音、MP4 に書き出す。絵はためずに 1 枚ずつ書く。</summary>
public static class DccTimelineVideo{
    public static int FrameCount(DccTimelineDocument Document,int Fps){
        ArgumentNullException.ThrowIfNull(Document);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Fps);
        return Math.Max(1,(int)Math.Round(Document.LengthSeconds*Fps));
    }

    /// <summary>動画で使う部品をそろえたシーン。ゲームを用意するときも、これを渡す。</summary>
    public static string Prepare(DccTimelineDocument Document,string SceneText){
        ArgumentNullException.ThrowIfNull(Document);
        return DccTimelineMoment.WithWeather(SceneText,DccUnifiedSequencer.EvaluateAtTick(Document.Sequence,0).ScalarValues);
    }

    /// <param name="Render">そのコマの絵（RGBA、上の行から）を描く。描けなければ例外にする。</param>
    /// <param name="Progress">書き終えた枚数。</param>
    /// <param name="PlayerId">役の相手を読む、置いた演出。</param>
    public static DccWrittenVideoResult Write(DccTimelineDocument Document,string SceneText,string GameDirectory,string OutputDirectory,int Fps,
        Func<DccTimelineFrame,byte[]> Render,Action<int>? Progress=null,CancellationToken Stop=default,string Language="ja",string Ffmpeg="ffmpeg",string? PlayerId=null){
        ArgumentNullException.ThrowIfNull(Document);
        ArgumentNullException.ThrowIfNull(Render);
        ArgumentException.ThrowIfNullOrWhiteSpace(OutputDirectory);
        var (Width,Height)=(Document.VideoWidth,Document.VideoHeight);
        if(Width<2||Height<2){throw new InvalidOperationException("動画の大きさが正しくありません。");}
        var Runtime=DccTimelineRuntime.Export(Document);
        var Sequence=SequenceAsset.Parse(Runtime.Json);
        var Subtitles=DccTimelineSubtitles.Read(Document.Sequence);
        var Audio=DccTimelineAudio.Collect(Document,GameDirectory);
        var FeelProblems=new List<string>();
        var Cues=DccTimelineMoment.FeelCues(Document.Sequence,GameDirectory,FeelProblems);
        // 天候の部品は先に足しておく。コマごとに足すと、毎回別の物になり、絵が落ち着かない。
        SceneText=Prepare(Document,SceneText);
        var Frames=Path.Combine(OutputDirectory,"frames");
        Directory.CreateDirectory(Frames);
        // 前に長い動画を書いていると、残った絵が後ろにつながる。
        ClearOld(OutputDirectory,Frames);
        var Count=FrameCount(Document,Fps);
        var Paths=new List<string>(Count);
        var Listed=new JsonArray();
        using var Hash=System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        try{
            for(var Index=0;Index<Count;Index++){
                Stop.ThrowIfCancellationRequested();
                var Tick=(long)Math.Round(Index*(double)DccTimelineDocument.TickRate/Fps);
                var Moment=DccTimelineMoment.At(SceneText,Document.Sequence,Sequence,Cues,Tick,PlayerId);
                var (Name,Camera)=(Moment.CameraName,Moment.Camera);
                if(Name!=null&&Camera==null){throw new InvalidOperationException($"カットのカメラ「{Name}」がシーンにありません。先に「保存して置く」を押すか、シーンにカメラを置いてください。");}
                var Text=DccTimelineMoment.WithWeather(Moment.SceneText,Moment.Values);
                var Subtitle=DccTimelineSubtitles.At(Subtitles,Tick,Language);
                var Pixels=Render(new(Index,Tick,Width,Height,Text,Name,Camera,Subtitle,Moment.Feel));
                if(Pixels.Length!=Width*Height*4){throw new InvalidOperationException("描いた絵の大きさが、頼んだ大きさと違います。");}
                var Target=Path.Combine(Frames,$"frame_{Index:0000}.png");
                DccVideoFileWriter.WritePngRgba8(Target,Width,Height,Pixels);
                Hash.AppendData(Pixels);
                Paths.Add(Target);
                Listed.Add((JsonNode)new JsonObject{["index"]=Index,["tick"]=Tick,["camera"]=Name??"",["subtitle"]=Subtitle,["file"]=$"frames/frame_{Index:0000}.png"});
                Progress?.Invoke(Index+1);
            }
        }catch{
            ClearOld(OutputDirectory,Frames);
            throw;
        }
        var Mixed=DccMultiTrackAudioMixer.Mix(Audio.Clips,Count/(double)Fps);
        var Wav=Path.Combine(OutputDirectory,"audio.wav");
        DccVideoFileWriter.WriteWavStereo16(Wav,Mixed.StereoInterleaved,Mixed.SampleRate);
        var (Mp4,Problem)=DccVideoFileWriter.EncodeMp4(Frames,Wav,Path.Combine(OutputDirectory,"output.mp4"),Fps,Count,Stop,Ffmpeg);
        var Digest=Convert.ToHexStringLower(Hash.GetHashAndReset());
        var Manifest=new JsonObject{
            ["fps"]=Fps,["width"]=Width,["height"]=Height,["frameCount"]=Count,["renderSource"]="開いているシーン",
            ["sampleRate"]=Mixed.SampleRate,["audioChannels"]=2,["audioTrackCount"]=Audio.SoundCount,["duckingApplied"]=Mixed.DuckingApplied,
            ["audioWav"]="audio.wav",["mp4"]=Mp4==null?null:"output.mp4",["mp4Problem"]=Problem,["deterministicHash"]=Digest,["frames"]=Listed
        };
        var ManifestPath=Path.Combine(OutputDirectory,"export-manifest.json");
        File.WriteAllText(ManifestPath,Manifest.ToJsonString(new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})+"\n",new UTF8Encoding(false));
        return new(OutputDirectory,ManifestPath,Wav,Paths,Mp4,Digest,Problem,[..Runtime.Skipped,..Audio.Problems,..FeelProblems]);
    }

    private static void ClearOld(string OutputDirectory,string Frames){
        foreach(var Old in Directory.EnumerateFiles(Frames,"frame_*.png")){File.Delete(Old);}
        foreach(var Name in new[]{"audio.wav","output.mp4","export-manifest.json"}){File.Delete(Path.Combine(OutputDirectory,Name));}
    }
}
