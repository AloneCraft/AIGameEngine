using System.Text.Json;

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
}

public sealed class DccDialogueScript{
    public required string Title{get;set;}
    public string BgmMood{get;set;}="epic";
    public int BgmBpm{get;set;}=112;
    public List<DccDialogueLine> Lines{get;set;}=[];

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccDialogueScript);

    public static DccDialogueScript ReadJson(string Json){
        var Script=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccDialogueScript);
        if(Script is null||string.IsNullOrWhiteSpace(Script.Title)){
            throw new InvalidDataException("Dialogue script JSON is invalid.");
        }
        return Script;
    }

    public static DccDialogueScript CreateSample(string Preset="hero_sage")=>Preset switch{
        "boss_confront"=>new DccDialogueScript{
            Title="BossConfrontation",
            BgmMood="dark",
            BgmBpm=140,
            Lines=[
                new DccDialogueLine{Speaker="魔王",TextJa="ここまで辿り着くとは見事だ。",TextEn="Impressive that you made it this far.",Emotion=DccDialogueEmotion.Anger,DurationSeconds=1.8f,VoicePitchHz=145f},
                new DccDialogueLine{Speaker="勇者",TextJa="ここで終わらせる！全員、構えろ！",TextEn="It ends here! Everyone, ready!",Emotion=DccDialogueEmotion.Surprise,DurationSeconds=1.6f,VoicePitchHz=255f},
                new DccDialogueLine{Speaker="魔王",TextJa="ならばその覚悟、試してくれよう。",TextEn="Then let me test your resolve.",Emotion=DccDialogueEmotion.Neutral,DurationSeconds=1.7f,VoicePitchHz=150f}
            ]
        },
        _=>new DccDialogueScript{
            Title="HeroAndSage",
            BgmMood="bright",
            BgmBpm=114,
            Lines=[
                new DccDialogueLine{Speaker="賢者",TextJa="古代の門が開く刻が近づいている。",TextEn="The hour of the ancient gate draws near.",Emotion=DccDialogueEmotion.Neutral,DurationSeconds=1.7f,VoicePitchHz=185f},
                new DccDialogueLine{Speaker="勇者",TextJa="大丈夫、この剣があれば必ず守り抜くよ！",TextEn="Don't worry, with this blade I will protect everyone!",Emotion=DccDialogueEmotion.Joy,DurationSeconds=1.8f,VoicePitchHz=265f},
                new DccDialogueLine{Speaker="賢者",TextJa="頼もしいな。では、旅立ちの準備をしよう。",TextEn="Reassuring. Then let us prepare to depart.",Emotion=DccDialogueEmotion.Joy,DurationSeconds=1.6f,VoicePitchHz=190f}
            ]
        }
    };
}

public sealed record DccDialogueSubtitleEntry(
    long StartTick,
    long EndTick,
    string Speaker,
    string TextJa,
    string TextEn,
    DccDialogueEmotion Emotion);

public sealed record DccDialogueCutsceneResult(
    DccSequenceAsset Sequence,
    IReadOnlyList<DccCameraCut> CameraCuts,
    IReadOnlyList<DccAudioTrackClip> AudioTracks,
    IReadOnlyList<DccDialogueSubtitleEntry> Subtitles,
    string Summary);

/// <summary>
/// 台本（話者・セリフ・感情・多言語字幕）から 60Hz リップシンク、ショット／リバースショットのカメラ切り返し、
/// 多言語字幕イベント、ボイス合成＆BGM ダッキング用マルチトラック音声を自動生成するビルダー。
/// </summary>
public static class DccDialogueCutsceneBuilder{
    public const int TickRate=60;

    public static DccDialogueCutsceneResult Build(DccDialogueScript Script,int SampleRate=DccAudioSynthEngine.DefaultSampleRate){
        ArgumentNullException.ThrowIfNull(Script);
        var Lines=Script.Lines.Count>0?Script.Lines:DccDialogueScript.CreateSample().Lines;
        var MouthTrack=new DccScalarTrack{TargetPath="Performance.MouthOpen"};
        var FovTrack=new DccScalarTrack{TargetPath="Camera.Fov"};
        var EmotionTrack=new DccScalarTrack{TargetPath="Emotion.Intensity"};
        var Notifies=new List<DccMotionNotify>();
        var Cuts=new List<DccCameraCut>();
        var Subtitles=new List<DccDialogueSubtitleEntry>();
        var VoiceTracks=new List<DccAudioTrackClip>();
        var SpeakerSides=new Dictionary<string,bool>(StringComparer.Ordinal);

        long CursorTick=0;
        var LineIndex=0;
        foreach(var Line in Lines){
            var Duration=Math.Clamp(Line.DurationSeconds,0.4f,8.0f);
            var SpanTicks=Math.Max(18L,(long)Math.Round(Duration*TickRate));
            var StartTick=CursorTick;
            var EndTick=StartTick+SpanTicks;

            // ショット／リバースショットのカメラ自動割り当て（話者交代ごとに左右切り返し）
            if(!SpeakerSides.TryGetValue(Line.Speaker,out var RightSide)){
                RightSide=(SpeakerSides.Count%2)==1;
                SpeakerSides[Line.Speaker]=RightSide;
            }
            var Fov=Line.Emotion switch{
                DccDialogueEmotion.Anger=>38f,
                DccDialogueEmotion.Surprise=>36f,
                DccDialogueEmotion.Sad=>42f,
                DccDialogueEmotion.Joy=>46f,
                _=>50f
            };
            var CamName=$"Shot_{(RightSide?"R":"L")}_{Line.Speaker}";
            Cuts.Add(new DccCameraCut(StartTick,EndTick,CamName,Fov));

            FovTrack.Keys.Add(new DccScalarKey(StartTick,Fov));
            FovTrack.Keys.Add(new DccScalarKey(Math.Max(StartTick+1,EndTick-1),Fov));

            var EmotionLevel=Line.Emotion==DccDialogueEmotion.Neutral?0.25:0.85;
            EmotionTrack.Keys.Add(new DccScalarKey(StartTick,EmotionLevel));
            EmotionTrack.Keys.Add(new DccScalarKey(Math.Max(StartTick+1,EndTick-1),EmotionLevel*0.8));

            // 音節・文字数に応じたリップシンク曲線（口開き 0..1）
            var Syllables=Math.Clamp(Math.Max(3,Line.TextJa.Length/2),3,16);
            var StepTicks=Math.Max(2L,SpanTicks/(Syllables*2));
            MouthTrack.Keys.Add(new DccScalarKey(StartTick,0.05));
            for(var S=0;S<Syllables;S++){
                var PeakTick=Math.Min(EndTick-2,StartTick+StepTicks*(S*2+1));
                var ValleyTick=Math.Min(EndTick-1,StartTick+StepTicks*(S*2+2));
                var PeakOpen=Math.Round(0.45+((S+LineIndex)%3)*0.18,3);
                MouthTrack.Keys.Add(new DccScalarKey(PeakTick,Math.Min(1.0,PeakOpen)));
                MouthTrack.Keys.Add(new DccScalarKey(ValleyTick,0.12));
            }
            MouthTrack.Keys.Add(new DccScalarKey(EndTick,0.0));

            // 多言語字幕＆感情合図イベント
            var EnText=string.IsNullOrWhiteSpace(Line.TextEn)?Line.TextJa:Line.TextEn;
            Subtitles.Add(new DccDialogueSubtitleEntry(StartTick,EndTick,Line.Speaker,Line.TextJa,EnText,Line.Emotion));
            Notifies.Add(new DccMotionNotify(StartTick,$"Sub:{Line.Speaker}",$"{Line.TextJa} | {EnText}"));
            Notifies.Add(new DccMotionNotify(StartTick,$"Emo:{Line.Emotion}",Line.Speaker));

            // 話者ピッチに応じた決定論ボイス波形（Voice トラック → DccAudioMixer で BGM 自動ダッキング対象）
            var Pitch=Math.Clamp(Line.VoicePitchHz,95f,440f);
            var Wave=Line.Emotion==DccDialogueEmotion.Anger?DccWaveKind.Saw:DccWaveKind.Triangle;
            var VoicePatch=new DccAudioPatch(Wave,Pitch,0.015f,0.06f,0.68f,0.08f,2600f,Loop:false,Seed:(uint)(300+LineIndex*17));
            var VoicePcm=DccAudioSynthEngine.Render(VoicePatch,Duration*0.85f,SampleRate);
            var Pan=RightSide?0.22f:-0.22f;
            VoiceTracks.Add(new DccAudioTrackClip($"Voice_{LineIndex+1}_{Line.Speaker}",DccAudioTrackKind.Voice,StartTick,VoicePcm,SampleRate,Gain:0.88f,Pan:Pan));

            CursorTick=EndTick+6; // セリフ間の自然な間（0.1秒）
            LineIndex++;
        }

        var TotalTicks=Math.Max(60L,CursorTick);
        var TotalSeconds=(float)(TotalTicks/(double)TickRate);
        var BgmFreq=string.Equals(Script.BgmMood,"dark",StringComparison.OrdinalIgnoreCase)?165f:220f;
        var BgmPatch=new DccAudioPatch(DccWaveKind.Sine,BgmFreq,0.02f,0.08f,0.55f,0.1f,3600f,Loop:true,Seed:55u);
        var BgmPcm=DccAudioSynthEngine.Render(BgmPatch,TotalSeconds,SampleRate);

        var AllTracks=new List<DccAudioTrackClip>{
            new("BGM_Dialogue",DccAudioTrackKind.Bgm,0,BgmPcm,SampleRate,Gain:0.72f,Pan:0f)
        };
        AllTracks.AddRange(VoiceTracks);

        var Sequence=new DccSequenceAsset{
            SequenceId=DccAssetBridge.SanitizeFileStem(Script.Title,"dialogue_cutscene"),
            LengthTicks=TotalTicks,
            ScalarTracks=[FovTrack,MouthTrack,EmotionTrack],
            Notifies=Notifies
        };
        var Summary=$"会話カットシーン生成完了: {Lines.Count} セリフ / {Cuts.Count} カメラ切り返し / {Subtitles.Count} 多言語字幕 / {AllTracks.Count} 音声トラック（BGM自動ダッキング対応）";
        return new DccDialogueCutsceneResult(Sequence,Cuts,AllTracks,Subtitles,Summary);
    }

    public static DccDialogueScript ParseSimpleScript(string Title,string RawLines){
        var Lines=new List<DccDialogueLine>();
        if(!string.IsNullOrWhiteSpace(RawLines)){
            foreach(var Raw in RawLines.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries)){
                var Trimmed=Raw.Trim();
                if(Trimmed.Length==0){continue;}
                // 形式: 話者: セリフ | 英語字幕 [感情]
                var Colon=Trimmed.IndexOfAny([':','：']);
                var Speaker=Colon>0?Trimmed[..Colon].Trim():"話者";
                var Rest=Colon>0?Trimmed[(Colon+1)..].Trim():Trimmed;
                var Emotion=DccDialogueEmotion.Neutral;
                if(Rest.Contains("[怒]")||Rest.Contains("[Anger]",StringComparison.OrdinalIgnoreCase)){Emotion=DccDialogueEmotion.Anger;}
                else if(Rest.Contains("[喜]")||Rest.Contains("[Joy]",StringComparison.OrdinalIgnoreCase)){Emotion=DccDialogueEmotion.Joy;}
                else if(Rest.Contains("[悲]")||Rest.Contains("[Sad]",StringComparison.OrdinalIgnoreCase)){Emotion=DccDialogueEmotion.Sad;}
                else if(Rest.Contains("[驚]")||Rest.Contains("[Surprise]",StringComparison.OrdinalIgnoreCase)){Emotion=DccDialogueEmotion.Surprise;}
                var Clean=Rest.Replace("[怒]","").Replace("[喜]","").Replace("[悲]","").Replace("[驚]","").Trim();
                var Parts=Clean.Split('|',2,StringSplitOptions.TrimEntries);
                var Ja=Parts[0];
                var En=Parts.Length>1?Parts[1]:Ja;
                var Pitch=(Math.Abs(Speaker.GetHashCode(StringComparison.Ordinal))%2)==0?250f:175f;
                Lines.Add(new DccDialogueLine{
                    Speaker=Speaker,
                    TextJa=Ja,
                    TextEn=En,
                    Emotion=Emotion,
                    DurationSeconds=Math.Clamp(0.8f+Ja.Length*0.08f,1.0f,4.5f),
                    VoicePitchHz=Pitch
                });
            }
        }
        return Lines.Count>0
            ?new DccDialogueScript{Title=string.IsNullOrWhiteSpace(Title)?"CustomDialogue":Title.Trim(),Lines=Lines}
            :DccDialogueScript.CreateSample();
    }
}
