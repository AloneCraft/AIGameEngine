using System.Numerics;
using AIGameEngine.Runtime.Behaviour;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>演出の、ある時刻の見た目。下見と動画が同じ物を使う。</summary>
/// <param name="SceneText">その時刻の値を書き込んだシーン。</param>
/// <param name="Camera">その時刻のカットのカメラ。カットがないか、カメラがシーンになければ null。</param>
/// <param name="Values">その時刻の、キーの値。</param>
/// <param name="Feel">手触りの合図による遅れ、揺れ、光り。</param>
public sealed record DccTimelineMoment(string SceneText,string? CameraName,(Vector3 Position,Quaternion Rotation,float FovDegrees)? Camera,IReadOnlyDictionary<string,double> Values,DccGameFeelMoment Feel){
    /// <summary>止めとゆっくりの合図があれば、その分だけ遅れた時刻の絵になる。</summary>
    /// <param name="PlayerId">役の相手を読む、置いた演出。</param>
    public static DccTimelineMoment At(string SceneText,DccSequenceAsset Edited,SequenceAsset Sequence,IReadOnlyList<DccGameFeelCue> Cues,long Tick,string? PlayerId=null){
        ArgumentNullException.ThrowIfNull(Edited);
        var Feel=DccGameFeelTimeline.Evaluate(Cues,Tick);
        var (Text,Name)=SceneEditing.ApplySequence(SceneText,Sequence,Feel.Tick/(double)DccTimelineDocument.TickRate,PlayerId);
        (Vector3,Quaternion,float)? Camera=null;
        if(Name!=null){Camera=SceneEditing.CameraInWorld(Text,Name,PlayerId);}
        return new(Text,Name,Camera,DccUnifiedSequencer.EvaluateAtTick(Edited,Feel.Tick).ScalarValues,Feel);
    }

    /// <summary>空・霧・露出のキーを、シーンの部品に入れる。キーがなければ、そのまま返す。</summary>
    public static string WithWeather(string SceneText,IReadOnlyDictionary<string,double> Values){
        if(DccLookdevScene.Timeline(Values) is not {} Look){return SceneText;}
        return SceneEditing.SetEnvironment(new("",SceneText,""),Look).Text;
    }

    /// <summary>手触りの合図の設定を、保存したファイルから読む。</summary>
    /// <param name="Problems">設定がなく、動きが出ない合図。</param>
    public static IReadOnlyList<DccGameFeelCue> FeelCues(DccSequenceAsset Sequence,string GameDirectory,List<string>? Problems=null){
        ArgumentNullException.ThrowIfNull(Sequence);
        var Known=new Dictionary<string,DccGameFeelRecipe?>(StringComparer.Ordinal);
        var Cues=new List<DccGameFeelCue>();
        foreach(var Notify in Sequence.Notifies){
            if(!Notify.Name.StartsWith("GameFeel:",StringComparison.Ordinal)){continue;}
            var Name=Notify.Name[9..];
            if(!Known.TryGetValue(Name,out var Recipe)){
                var Target=DccRecipeFiles.Target(GameDirectory,"Assets/Feel",".gamefeel.json",Name);
                if(File.Exists(Target)){Recipe=DccGameFeelRecipe.ReadJson(File.ReadAllText(Target));}
                else{Problems?.Add(T($"手触り「{Name}」の設定（Assets/Feel/{Path.GetFileName(Target)}）がないため、止めや揺れが出ません",$"Feel “{Name}” has no settings (Assets/Feel/{Path.GetFileName(Target)}), so there is no freeze or shake",$"La sensación «{Name}» no tiene ajustes (Assets/Feel/{Path.GetFileName(Target)}), así que no hay pausa ni sacudida",$"手感“{Name}”没有设置（Assets/Feel/{Path.GetFileName(Target)}），因此不会出现顿帧或震动",$"타격감 ‘{Name}’의 설정(Assets/Feel/{Path.GetFileName(Target)})이 없어 정지나 흔들림이 나타나지 않습니다"));}
                Known[Name]=Recipe;
            }
            if(Recipe!=null){Cues.Add(new(Notify.Tick,Recipe));}
        }
        return Cues;
    }
}
