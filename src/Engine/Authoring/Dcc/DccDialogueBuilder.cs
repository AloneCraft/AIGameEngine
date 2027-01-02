using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AIGameEngine.Contracts;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>台本（話者、せりふ、感情、字幕）から、口の動き、カメラの切り返し、字幕、声の入った演出を作る。</summary>
public static partial class DccDialogueCutsceneBuilder{
    public const int TickRate=DccTimelineDocument.TickRate;
    private const long PauseTicks=6;

    /// <param name="GameDirectory">録音した声と曲を読むゲームのフォルダー。録音を使わなければ省ける。</param>
    public static DccDialogueCutsceneResult Build(DccDialogueScript Script,int SampleRate=DccAudioSynthEngine.DefaultSampleRate,string GameDirectory=""){
        ArgumentNullException.ThrowIfNull(Script);
        if(Script.Lines.Count==0){throw new InvalidOperationException(T("台本が空です。「話者: せりふ」の形で 1 行以上書いてください。","The script is empty. Write at least one line as “speaker: line”.","El guion está vacío. Escribe al menos una línea como “hablante: frase”.","台本为空。请按“说话者: 台词”的格式至少写 1 行。","대본이 비어 있습니다. '화자: 대사' 형식으로 1줄 이상 적으세요."));}
        var Document=new DccTimelineDocument{Sequence=new(){SequenceId=Script.Title.Trim()}};
        var Sides=new Dictionary<string,bool>(StringComparer.Ordinal);
        long Cursor=0;
        for(var Index=0;Index<Script.Lines.Count;Index++){
            var Line=Script.Lines[Index];
            if(string.IsNullOrWhiteSpace(Line.TextJa)){throw new InvalidOperationException(T($"{Index+1} 行目のせりふが空です。",$"The line of dialogue {Index+1} is empty.",$"La frase de la línea {Index+1} está vacía.",$"第 {Index+1} 行的台词为空。",$"{Index+1}번째 줄의 대사가 비어 있습니다."));}
            var Speaker=Line.Speaker.Trim();
            if(Speaker.Length==0){throw new InvalidOperationException(T($"{Index+1} 行目の話者が空です。",$"The speaker of line {Index+1} is empty.",$"El hablante de la línea {Index+1} está vacío.",$"第 {Index+1} 行的说话者为空。",$"{Index+1}번째 줄의 화자가 비어 있습니다."));}
            var Duration=Math.Clamp(Line.DurationSeconds,0.4f,30f);
            DccCapturedPerformance? Voice=null;
            if(Line.VoiceWavPath.Length>0){
                var (Channels,Rate)=DccTimelineAudio.ReadWav(Path.Combine(GameDirectory,Line.VoiceWavPath));
                Duration=Math.Max(0.4f,Channels[0].Length/(float)Rate);
                Voice=DccPerformanceCapture.DirectFromVoice(Channels[0],Rate);
            }
            var Start=Cursor;
            var End=Start+Math.Max(18L,(long)Math.Ceiling(Duration*TickRate));
            // 話す人が替わるたびに、左右のカメラを切り返す。
            if(!Sides.TryGetValue(Speaker,out var RightSide)){
                RightSide=Sides.Count%2==1;
                Sides.Add(Speaker,RightSide);
            }
            var Camera="Shot_L_"+Speaker;
            var Pan=-0.22f;
            if(RightSide){
                Camera="Shot_R_"+Speaker;
                Pan=0.22f;
            }
            DccTimelineEdits.InsertCut(Document.CameraCuts,new(Start,End,Camera,ShotFov(Line.Emotion)));
            var Mouth=Document.Sequence.ScalarTracks.FirstOrDefault(Track=>Track.TargetPath==Speaker+".MouthOpen");
            if(Mouth==null){
                Mouth=new(){TargetPath=Speaker+".MouthOpen"};
                Document.Sequence.ScalarTracks.Add(Mouth);
            }
            if(Voice==null){
                MoveMouthByLength(Mouth.Keys,Line.TextJa,Start,End,Index);
            }else{
                Mouth.Keys.AddRange(Voice.FacialFrames.Where(Frame=>Start+Frame.Tick<End).Select(Frame=>new DccScalarKey(Start+Frame.Tick,Math.Round(Frame.MouthOpen,3))));
                Mouth.Keys.Add(new(End,0));
            }
            DccTimelineEdits.AddNotify(Document.Sequence,DccTimelineSubtitles.Create(Start,Speaker,Line.TextJa,Line.TextEn,(End-Start)/(double)TickRate));
            DccTimelineEdits.AddNotify(Document.Sequence,new(Start,$"Emo:{Line.Emotion}",Speaker));
            var Sound=new DccTimelineSound{Name=$"Voice_{Index+1}_{Speaker}",StartTick=Start,WavPath=Line.VoiceWavPath,Gain=0.88f,Pan=Pan};
            if(Voice==null){
                var Wave=DccWaveKind.Triangle;
                if(Line.Emotion==DccDialogueEmotion.Anger){Wave=DccWaveKind.Saw;}
                Sound.Patch=new(Wave,Math.Clamp(Line.VoicePitchHz,95f,440f),0.015f,0.06f,0.68f,0.08f,2600f,Loop:false,Seed:(uint)(300+Index*17));
                Sound.Seconds=Duration*0.85f;
            }
            Document.Sounds.Add(Sound);
            Cursor=End+PauseTicks;
        }
        Document.Sequence.LengthTicks=Math.Max(TickRate,Cursor);
        if(Script.BgmWavPath.Length>0){
            Document.Sounds.Insert(0,new(){Name="BGM",Kind=DccAudioTrackKind.Bgm,WavPath=Script.BgmWavPath,Gain=0.72f});
        }
        var Audio=DccTimelineAudio.Collect(Document,GameDirectory,SampleRate);
        if(Audio.Problems.Count>0){throw new InvalidOperationException(Audio.Problems[0]);}
        var Subtitles=DccTimelineSubtitles.Read(Document.Sequence);
        var Recorded=Script.Lines.Count(static Line=>Line.VoiceWavPath.Length>0);
        var VoiceText=T($"録音した声 {Recorded} 本、仮の声 {Script.Lines.Count-Recorded} 本",$"recorded voices {Recorded}, temporary voices {Script.Lines.Count-Recorded}",$"voces grabadas {Recorded}, voces provisionales {Script.Lines.Count-Recorded}",$"录音 {Recorded} 条，临时语音 {Script.Lines.Count-Recorded} 条",$"녹음 음성 {Recorded}개, 임시 음성 {Script.Lines.Count-Recorded}개");
        return new(Document,Audio.Clips,Subtitles,T($"{Script.Lines.Count} つのせりふ / カメラ切り返し {Document.CameraCuts.Count} 回 / 字幕 {Subtitles.Count} 本 / {VoiceText}",$"{Script.Lines.Count} lines / {Document.CameraCuts.Count} camera cuts / {Subtitles.Count} subtitles / {VoiceText}",$"{Script.Lines.Count} frases / {Document.CameraCuts.Count} cambios de cámara / {Subtitles.Count} subtítulos / {VoiceText}",$"台词 {Script.Lines.Count} 句 / 镜头切换 {Document.CameraCuts.Count} 次 / 字幕 {Subtitles.Count} 条 / {VoiceText}",$"대사 {Script.Lines.Count}개 / 카메라 전환 {Document.CameraCuts.Count}회 / 자막 {Subtitles.Count}개 / {VoiceText}"));
    }

    /// <summary>
    /// 1 行に「話者: せりふ | 英語 [感情]」と書いた台本を読む。<c>[声:道]</c> で録音した声、<c>[1.8秒]</c> で長さを決められる。
    /// </summary>
    public static DccDialogueScript ParseSimpleScript(string Title,string RawLines){
        var Script=new DccDialogueScript{Title=Title.Trim()};
        if(Script.Title.Length==0){throw new InvalidOperationException(T("会話の名前を入力してください。","Enter a name for the conversation.","Escribe el nombre de la conversación.","请输入对话名称。","대화 이름을 입력하세요."));}
        foreach(var Raw in (RawLines??"").Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
            var Line=new DccDialogueLine{Speaker=T("話者","Speaker","Hablante","说话人","화자"),TextJa="",DurationSeconds=0f};
            var Rest=Tag().Replace(Raw,Match=>{
                if(ReadTag(Line,Match.Groups[1].Value.Trim())){return "";}
                return Match.Value;
            });
            var Colon=Rest.IndexOfAny([':','：']);
            if(Colon>0){
                Line.Speaker=Rest[..Colon].Trim();
                Rest=Rest[(Colon+1)..];
            }
            var Parts=Rest.Split('|',2,StringSplitOptions.TrimEntries);
            Line.TextJa=Parts[0];
            if(Parts.Length>1){Line.TextEn=Parts[1];}
            if(Line.TextJa.Length==0){throw new InvalidOperationException(T($"「{Raw}」にせりふがありません。「話者: せりふ」の形で書いてください。",$"“{Raw}” has no dialogue. Write it as “speaker: line”.",$"“{Raw}” no tiene frase. Escríbelo como “hablante: frase”.",$"“{Raw}”没有台词。请按“说话者: 台词”的格式填写。",$"'{Raw}'에 대사가 없습니다. '화자: 대사' 형식으로 적으세요."));}
            if(Line.DurationSeconds<=0f){Line.DurationSeconds=DefaultSeconds(Line.TextJa);}
            Line.VoicePitchHz=PitchOf(Line.Speaker);
            Script.Lines.Add(Line);
        }
        if(Script.Lines.Count==0){throw new InvalidOperationException(T("台本が空です。「話者: せりふ」の形で 1 行以上書いてください。","The script is empty. Write at least one line as “speaker: line”.","El guion está vacío. Escribe al menos una línea como “hablante: frase”.","台本为空。请按“说话者: 台词”的格式至少写 1 行。","대본이 비어 있습니다. '화자: 대사' 형식으로 1줄 이상 적으세요."));}
        return Script;
    }

    /// <summary><see cref="ParseSimpleScript"/> で読み直せる形にする。</summary>
    public static string ToSimpleText(DccDialogueScript Script){
        ArgumentNullException.ThrowIfNull(Script);
        var Text=new StringBuilder();
        foreach(var Line in Script.Lines){
            if(Text.Length>0){Text.Append('\n');}
            Text.Append(Line.Speaker).Append(": ").Append(Line.TextJa);
            if(Line.TextEn.Length>0){Text.Append(" | ").Append(Line.TextEn);}
            if(Line.Emotion!=DccDialogueEmotion.Neutral){Text.Append(" [").Append(EmotionName(Line.Emotion)).Append(']');}
            if(MathF.Abs(Line.DurationSeconds-DefaultSeconds(Line.TextJa))>0.001f){Text.Append(" ["+Line.DurationSeconds.ToString("0.###",CultureInfo.InvariantCulture)+T("秒","s","s","秒","초")+"]");}
            if(Line.VoiceWavPath.Length>0){Text.Append(T(" [声:"," [voice:"," [voz:"," [语音:"," [음성:")).Append(Line.VoiceWavPath).Append(']');}
        }
        return Text.ToString();
    }

    /// <summary>話者の名前から決まる仮の声の高さ。起動し直しても変わらない。</summary>
    private static float PitchOf(string Speaker)=>140f+Fnv1aHash64.ComputeString(Speaker)%13*12f;
    private static float DefaultSeconds(string Text)=>Math.Clamp(0.8f+Text.Length*0.08f,1.0f,4.5f);

    private static readonly string[] VoicePrefixes=["声:","声：","voice:","voz:","语音:","语音：","음성:"];
    private static readonly char[] SecondUnits=['秒','s','초'];
    /// <summary>感情のタグとして読む語。並びは <see cref="DccDialogueEmotion"/> の順。</summary>
    private static readonly string[][] EmotionWords=[
        ["普","neutral","平","보통"],
        ["喜","joy","alegría","기쁨"],
        ["怒","anger","enfado","분노"],
        ["悲","sad","tristeza","슬픔"],
        ["驚","surprise","sorpresa","惊","놀람"]
    ];

    private static bool ReadTag(DccDialogueLine Line,string Value){
        // 書いたときの表示言語と、今の表示言語が違っても読めるようにする。
        foreach(var Prefix in VoicePrefixes){
            if(Value.StartsWith(Prefix,StringComparison.OrdinalIgnoreCase)){
                Line.VoiceWavPath=Value[Prefix.Length..].Trim();
                return true;
            }
        }
        foreach(var Unit in SecondUnits){
            if(Value.EndsWith(Unit)&&float.TryParse(Value[..^1],NumberStyles.Float,CultureInfo.InvariantCulture,out var Seconds)&&Seconds>0f){
                Line.DurationSeconds=Seconds;
                return true;
            }
        }
        foreach(var Emotion in Enum.GetValues<DccDialogueEmotion>()){
            if(EmotionWords[(int)Emotion].Contains(Value,StringComparer.OrdinalIgnoreCase)||Value.Equals(Emotion.ToString(),StringComparison.OrdinalIgnoreCase)){
                Line.Emotion=Emotion;
                return true;
            }
        }
        return false;
    }

    private static string EmotionName(DccDialogueEmotion Emotion){
        switch(Emotion){
            case DccDialogueEmotion.Joy:return T("喜","joy","alegría","喜","기쁨");
            case DccDialogueEmotion.Anger:return T("怒","anger","enfado","怒","분노");
            case DccDialogueEmotion.Sad:return T("悲","sad","tristeza","悲","슬픔");
            case DccDialogueEmotion.Surprise:return T("驚","surprise","sorpresa","惊","놀람");
            default:return T("普","neutral","neutral","平","보통");
        }
    }

    private static float ShotFov(DccDialogueEmotion Emotion){
        switch(Emotion){
            case DccDialogueEmotion.Anger:return 38f;
            case DccDialogueEmotion.Surprise:return 36f;
            case DccDialogueEmotion.Sad:return 42f;
            case DccDialogueEmotion.Joy:return 46f;
            default:return 50f;
        }
    }

    /// <summary>録音がないときは、文字数に合わせて口を開け閉めする。</summary>
    private static void MoveMouthByLength(List<DccScalarKey> Keys,string Text,long Start,long End,int LineIndex){
        var Syllables=Math.Clamp(Text.Length/2,3,(int)Math.Max(3L,(End-Start)/5));
        var Step=Math.Max(2L,(End-Start)/(Syllables*2));
        Keys.Add(new(Start,0.05));
        for(var Syllable=0;Syllable<Syllables;Syllable++){
            var Open=Start+Step*(Syllable*2+1);
            if(Open+1>=End){break;}
            Keys.Add(new(Open,Math.Min(1.0,Math.Round(0.45+(Syllable+LineIndex)%3*0.18,3))));
            if(Open+Step<End){Keys.Add(new(Open+Step,0.12));}
        }
        Keys.Add(new(End,0));
    }

    [GeneratedRegex(@"\[([^\[\]]+)\]")]
    private static partial Regex Tag();
}
