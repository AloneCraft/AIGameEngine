using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Runtime.Behaviour;
using static AIGameEngine.Contracts.UiText;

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
        if(Width<2||Height<2){throw new InvalidOperationException(T("動画の大きさが正しくありません。","The video size is invalid.","El tamaño del vídeo no es válido.","视频大小不正确。","동영상 크기가 올바르지 않습니다."));}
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
                if(Name!=null&&Camera==null){throw new InvalidOperationException(T($"カットのカメラ「{Name}」がシーンにありません。先に「保存して置く」を押すか、シーンにカメラを置いてください。",$"The cut camera “{Name}” is not in the scene. First press “Save and place”, or place a camera in the scene.",$"La cámara de corte «{Name}» no está en la escena. Pulse primero «Guardar y colocar» o coloque una cámara.",$"场景中没有镜头相机“{Name}”。请先按“保存并放置”，或在场景中放置相机。",$"컷 카메라 ‘{Name}’이(가) 씬에 없습니다. 먼저 ‘저장하고 배치’를 누르거나 씬에 카메라를 놓으세요."));}
                var Text=DccTimelineMoment.WithWeather(Moment.SceneText,Moment.Values);
                var Subtitle=DccTimelineSubtitles.At(Subtitles,Tick,Language);
                var Pixels=Render(new(Index,Tick,Width,Height,Text,Name,Camera,Subtitle,Moment.Feel));
                if(Pixels.Length!=Width*Height*4){throw new InvalidOperationException(T("描いた絵の大きさが、頼んだ大きさと違います。","The rendered picture size differs from the requested size.","El tamaño de la imagen dibujada difiere del solicitado.","绘制出的图像大小与请求的不同。","그려진 그림의 크기가 요청한 크기와 다릅니다."));}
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
