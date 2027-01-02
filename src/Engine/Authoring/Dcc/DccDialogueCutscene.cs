using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccDialogueEmotion{
    Neutral,
    Joy,
    Anger,
    Sad,
    Surprise
}

public sealed class DccDialogueLine{
    public required string Speaker{get;set;}
    public required string TextJa{get;set;}
    public string TextEn{get;set;}="";
    public DccDialogueEmotion Emotion{get;set;}=DccDialogueEmotion.Neutral;
    public float DurationSeconds{get;set;}=1.6f;
    public float VoicePitchHz{get;set;}=240f;
    /// <summary>録音した声。ゲームのフォルダーから見た WAV の場所。空なら、高さだけの仮の声にする。</summary>
    public string VoiceWavPath{get;set;}="";
}

public sealed class DccDialogueScript{
    public const string Suffix=".dialogue.json";
    public required string Title{get;set;}
    /// <summary>後ろで流す曲。ゲームのフォルダーから見た WAV の場所。空なら流さない。</summary>
    public string BgmWavPath{get;set;}="";
    public List<DccDialogueLine> Lines{get;set;}=[];

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccDialogueScript);

    public static DccDialogueScript ReadJson(string Json){
        var Script=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccDialogueScript);
        if(Script is null||string.IsNullOrWhiteSpace(Script.Title)){
            throw new InvalidDataException(T("会話の台本の編集データではありません。","This is not conversation script edit data.","No son datos de edición de un guion de conversación.","不是对话台本的编辑数据。","대화 대본 편집 데이터가 아닙니다."));
        }
        return Script;
    }

    public static DccDialogueScript CreateSample(string Preset="hero_sage")=>Preset switch{
        "boss_confront"=>new DccDialogueScript{
            Title="BossConfrontation",
            Lines=[
                new DccDialogueLine{Speaker=T("魔王","Demon King","Rey Demonio","魔王","마왕"),TextJa="ここまで辿り着くとは見事だ。",TextEn="Impressive that you made it this far.",Emotion=DccDialogueEmotion.Anger,DurationSeconds=1.8f,VoicePitchHz=145f},
                new DccDialogueLine{Speaker=T("勇者","Hero","Héroe","勇者","용사"),TextJa="ここで終わらせる！全員、構えろ！",TextEn="It ends here! Everyone, ready!",Emotion=DccDialogueEmotion.Surprise,DurationSeconds=1.6f,VoicePitchHz=255f},
                new DccDialogueLine{Speaker=T("魔王","Demon King","Rey Demonio","魔王","마왕"),TextJa="ならばその覚悟、試してくれよう。",TextEn="Then let me test your resolve.",Emotion=DccDialogueEmotion.Neutral,DurationSeconds=1.7f,VoicePitchHz=150f}
            ]
        },
        "hero_sage"=>new DccDialogueScript{
            Title="HeroAndSage",
            Lines=[
                new DccDialogueLine{Speaker=T("賢者","Sage","Sabio","贤者","현자"),TextJa="古代の門が開く刻が近づいている。",TextEn="The hour of the ancient gate draws near.",Emotion=DccDialogueEmotion.Neutral,DurationSeconds=1.7f,VoicePitchHz=185f},
                new DccDialogueLine{Speaker=T("勇者","Hero","Héroe","勇者","용사"),TextJa="大丈夫、この剣があれば必ず守り抜くよ！",TextEn="Don't worry, with this blade I will protect everyone!",Emotion=DccDialogueEmotion.Joy,DurationSeconds=1.8f,VoicePitchHz=265f},
                new DccDialogueLine{Speaker=T("賢者","Sage","Sabio","贤者","현자"),TextJa="頼もしいな。では、旅立ちの準備をしよう。",TextEn="Reassuring. Then let us prepare to depart.",Emotion=DccDialogueEmotion.Joy,DurationSeconds=1.6f,VoicePitchHz=190f}
            ]
        },
        _=>throw new ArgumentException(T($"会話の見本「{Preset}」はありません。hero_sage か boss_confront を指定してください。",$"There is no conversation sample “{Preset}”. Specify hero_sage or boss_confront.",$"No existe la muestra de conversación “{Preset}”. Indica hero_sage o boss_confront.",$"没有对话示例“{Preset}”。请指定 hero_sage 或 boss_confront。",$"대화 견본 '{Preset}'은(는) 없습니다. hero_sage 또는 boss_confront를 지정하세요."),nameof(Preset))
    };
}

public sealed record DccDialogueSubtitleEntry(
    long StartTick,
    long EndTick,
    string Speaker,
    string TextJa,
    string TextEn,
    DccDialogueEmotion Emotion);

/// <param name="Document">タイムラインに入れて保存できる演出。</param>
/// <param name="AudioTracks">聞いて確かめるための、混ぜる前の音。</param>
public sealed record DccDialogueCutsceneResult(
    DccTimelineDocument Document,
    IReadOnlyList<DccAudioTrackClip> AudioTracks,
    IReadOnlyList<DccDialogueSubtitleEntry> Subtitles,
    string Summary){
    public DccSequenceAsset Sequence=>this.Document.Sequence;
    public IReadOnlyList<DccCameraCut> CameraCuts=>this.Document.CameraCuts;
}
