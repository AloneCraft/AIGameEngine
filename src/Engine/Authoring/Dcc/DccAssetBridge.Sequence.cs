using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Runtime.Behaviour;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <param name="SoundPath">曲、声、効果音を混ぜた WAV。音も字幕もなければ空。</param>
/// <param name="TextPath">字幕の文の表。字幕がなければ空。</param>
/// <param name="Cues">字幕を出す区間。字幕がなければ空。</param>
/// <param name="Notes">書き出せなかった物と理由。</param>
public sealed record DccSavedTimeline(DccSavedAssetResult Saved,DccRuntimeSequence Runtime,string RuntimePath,string SoundPath,string TextPath,string Cues,IReadOnlyList<string> Notes);

public static partial class DccAssetBridge{
    /// <summary>
    /// 演出を保存する。編集データ（<c>.timeline.json</c>）と、ゲームが再生する時間割（<c>.sequence.json</c>）、混ぜた音、字幕の表を書く。
    /// </summary>
    public static DccSavedTimeline SaveTimelineAsset(string GameDirectory,DccTimelineDocument Document){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Document);
        var Stem=SanitizeFileStem(Document.Sequence.SequenceId,"dcc_sequence");
        var Base=$"{DccTimelineDocument.Folder}/{Stem}";
        var EditPath=Base+DccTimelineDocument.Suffix;
        var RuntimePath=Base+DccTimelineDocument.RuntimeSuffix;
        var SoundPath=Base+".wav";
        var TextPath=Base+".text.json";
        string Full(string Relative)=>Path.Combine(GameDirectory,Relative);
        if(!File.Exists(Full(EditPath))&&File.Exists(Full(RuntimePath))){
            throw new InvalidOperationException(T($"「{RuntimePath}」が既にあり、この道具の編集データがありません。手で書いた時間割を消さないよう、別の名前にしてください。",$"“{RuntimePath}” already exists and has no edit data for this tool. Use a different name so the handwritten timeline is not erased.",$"“{RuntimePath}” ya existe y no tiene datos de edición de esta herramienta. Usa otro nombre para no borrar la secuencia escrita a mano.",$"“{RuntimePath}”已存在，且没有此工具的编辑数据。为避免删除手写的时间表，请换一个名称。",$"'{RuntimePath}'이(가) 이미 있고 이 도구의 편집 데이터가 없습니다. 손으로 작성한 시간표를 지우지 않도록 다른 이름을 사용하세요."));
        }
        var Runtime=DccTimelineRuntime.Export(Document);
        // 書く前に、ゲームと同じ読み手で読めることを確かめる。
        SequenceAsset.Parse(Runtime.Json);
        var Notes=new List<string>(Runtime.Skipped);
        var Audio=DccTimelineAudio.Collect(Document,GameDirectory);
        Notes.AddRange(Audio.Problems);
        var Subtitles=DccTimelineSubtitles.Read(Document.Sequence);
        Directory.CreateDirectory(Full(DccTimelineDocument.Folder));
        var Utf8=new UTF8Encoding(false);
        File.WriteAllText(Full(EditPath),Document.ToJson()+"\n",Utf8);
        File.WriteAllText(Full(RuntimePath),Runtime.Json,Utf8);
        List<string> Sidecars=[RuntimePath];
        // 字幕は音の再生の位置に合わせて出るので、音がなくても同じ長さの WAV を作る。
        if(Audio.Clips.Count==0&&Subtitles.Count==0){
            SoundPath="";
        }else{
            var Mixed=DccMultiTrackAudioMixer.Mix(Audio.Clips,Document.LengthSeconds);
            DccVideoFileWriter.WriteWavStereo16(Full(SoundPath),Mixed.StereoInterleaved,Mixed.SampleRate);
            Sidecars.Add(SoundPath);
        }
        var Cues="";
        if(Subtitles.Count==0){
            TextPath="";
        }else{
            Cues=WriteSubtitles(Full(TextPath),Subtitles,Utf8);
            Sidecars.Add(TextPath);
        }
        return new(new(EditPath,Full(EditPath),Sidecars),Runtime,RuntimePath,SoundPath,TextPath,Cues,Notes);
    }

    /// <returns>ゲームが再生する時間割の場所。編集データは、いっしょに書いたファイルの先頭に入る。</returns>
    public static DccSavedAssetResult SaveSequenceAsset(string GameDirectory,DccSequenceAsset Sequence,IReadOnlyList<DccCameraCut> CameraCuts){
        ArgumentNullException.ThrowIfNull(Sequence);
        ArgumentNullException.ThrowIfNull(CameraCuts);
        var Document=new DccTimelineDocument{Sequence=Sequence};
        foreach(var Cut in CameraCuts){DccTimelineEdits.InsertCut(Document.CameraCuts,Cut);}
        var Written=SaveTimelineAsset(GameDirectory,Document);
        return new(Written.RuntimePath,Path.Combine(GameDirectory,Written.RuntimePath),[Written.Saved.RelativePath,..Written.Saved.SidecarRelativePaths.Skip(1)]);
    }

    /// <summary>会話の台本を保存する。演出は、タイムラインに入れてから別に保存する。</summary>
    public static DccSavedAssetResult SaveDialogueScriptAsset(string GameDirectory,DccDialogueScript Script){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Script);
        var Rel=$"{DccTimelineDocument.Folder}/{SanitizeFileStem(Script.Title,"dcc_dialogue")}{DccDialogueScript.Suffix}";
        var Full=Path.Combine(GameDirectory,Rel);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Script.ToJson()+"\n",new UTF8Encoding(false));
        return new(Rel,Full,[]);
    }

    /// <summary>台本と、そこから作った演出をいっしょに保存する。</summary>
    public static DccSavedAssetResult SaveDialogueCutsceneAsset(string GameDirectory,DccDialogueScript Script,DccDialogueCutsceneResult Cutscene){
        ArgumentNullException.ThrowIfNull(Cutscene);
        var Written=SaveTimelineAsset(GameDirectory,Cutscene.Document);
        var Saved=SaveDialogueScriptAsset(GameDirectory,Script);
        return Saved with{SidecarRelativePaths=[Written.RuntimePath,Written.Saved.RelativePath,..Written.Saved.SidecarRelativePaths.Skip(1)]};
    }

    private static string WriteSubtitles(string FullPath,IReadOnlyList<DccDialogueSubtitleEntry> Entries,UTF8Encoding Utf8){
        var Ja=new JsonObject();
        var En=new JsonObject();
        var Cues=new StringBuilder();
        foreach(var Group in Entries.GroupBy(static Entry=>Entry.StartTick)){
            var Key=$"s{Ja.Count+1}";
            var Together=Group.ToList();
            Ja[Key]=DccTimelineSubtitles.At(Together,Group.Key,"ja");
            En[Key]=DccTimelineSubtitles.At(Together,Group.Key,"en");
            if(Cues.Length>0){Cues.Append(';');}
            Cues.Append(CultureInfo.InvariantCulture,$"{Group.Key/60.0:0.###}-{Together.Max(static Entry=>Entry.EndTick)/60.0:0.###}={Key}");
        }
        var Table=new JsonObject{["ja"]=Ja,["en"]=En};
        File.WriteAllText(FullPath,Table.ToJsonString(new JsonSerializerOptions{WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping})+"\n",Utf8);
        return Cues.ToString();
    }
}
