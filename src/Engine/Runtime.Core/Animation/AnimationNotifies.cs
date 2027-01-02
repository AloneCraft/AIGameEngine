using System.Collections.Immutable;
using System.Globalization;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Runtime.Animation;
/// <summary>動きの途中の合図。<see cref="Seconds"/> は動きの初めからの秒。</summary>
public readonly record struct AnimationNotify(float Seconds,string Name,string Payload);
/// <summary>合図の読み取りと、進んだ時間の中にある合図の取り出し。</summary>
public static class AnimationNotifies{
    /// <summary>1 回の呼び出しで回る繰り返しの上限。極端な速さで止まらなくならないようにする。</summary>
    private const int MaximumLoops=16;
    /// <summary><c>名前@秒|付け足し</c> を <c>;</c> で区切った並びを読み、時刻の順にする。</summary>
    public static ImmutableArray<AnimationNotify>Parse(string?Text){
        if(string.IsNullOrWhiteSpace(Text)){return [];}
        var Result=new List<AnimationNotify>();
        foreach(var Item in Text.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
            var Bar=Item.IndexOf('|');
            var Head=Bar<0?Item:Item[..Bar];
            var Payload=Bar<0?"":Item[(Bar+1)..].Trim();
            var At=Head.LastIndexOf('@');
            if(At<=0||!float.TryParse(Head[(At+1)..],NumberStyles.Float,CultureInfo.InvariantCulture,out var Seconds)||!float.IsFinite(Seconds)||Seconds<0f){
                throw new InvalidDataException(T($"合図 '{Item}' は「名前@秒」の形で書く。",$"Write notify '{Item}' in the form \"name@seconds\".",$"Escriba el aviso '{Item}' con la forma «nombre@segundos».",$"通知 '{Item}' 须按“名称@秒”的形式书写。",$"노티파이 '{Item}'은(는) \"이름@초\" 형식으로 쓰세요."));
            }
            var Name=Head[..At].Trim();
            if(Name.Length==0){throw new InvalidDataException(T($"合図 '{Item}' に名前が無い。",$"Notify '{Item}' has no name.",$"El aviso '{Item}' no tiene nombre.",$"通知 '{Item}' 没有名称。",$"노티파이 '{Item}'에 이름이 없습니다."));}
            Result.Add(new(Seconds,Name,Payload));
        }
        return Sorted(Result);
    }
    /// <summary>時刻の順に並べる。同じ時刻は、渡した順を保つ。</summary>
    public static ImmutableArray<AnimationNotify>Sorted(IEnumerable<AnimationNotify>Notifies)=>[..Notifies.OrderBy(static Notify=>Notify.Seconds)];
    /// <summary>
    /// <paramref name="From"/> から <paramref name="Delta"/> 秒進む間に通る合図を、通る順に <paramref name="Output"/> へ足す。
    /// 進み始める時刻は含み、着く時刻は含まない。そのため、続けて呼んでも同じ合図は 2 度出ない。繰り返さない動きは、端に着いたときに端の合図も出す。
    /// </summary>
    public static void Collect(ReadOnlySpan<AnimationNotify>Notifies,float Duration,float From,float Delta,bool Loop,List<AnimationNotify>Output){
        if(Notifies.IsEmpty||!(Duration>0f)||!float.IsFinite(From)||!float.IsFinite(Delta)||Delta==0f){return;}
        From=Math.Clamp(From,0f,Duration);
        if(Loop&&From>=Duration){From=0f;}
        if(Delta>0f){
            if(!Loop&&From>=Duration){return;}
            var Stop=From+Delta;
            for(var Round=0;Round<MaximumLoops;Round++){
                foreach(var Notify in Notifies){
                    // 長さちょうどの合図は、端に着いたときに出す。
                    if(Notify.Seconds>=From&&(Notify.Seconds<Stop&&Notify.Seconds<Duration||Stop>=Duration&&Notify.Seconds==Duration)){Output.Add(Notify);}
                }
                if(!Loop||Stop<=Duration){return;}
                Stop-=Duration;
                From=0f;
            }
            return;
        }
        var Target=From+Delta;
        if(!Loop&&From<=0f){return;}
        for(var Round=0;Round<MaximumLoops;Round++){
            for(var Index=Notifies.Length-1;Index>=0;Index--){
                var Seconds=Notifies[Index].Seconds;
                // 繰り返す動きの長さちょうどの合図は、時刻 0 と同じ。
                if(Loop&&Seconds==Duration){Seconds=0f;}
                if(Seconds<=From&&Seconds<=Duration&&(Seconds>Target||!Loop&&Target<=0f&&Seconds==0f)){Output.Add(Notifies[Index]);}
            }
            if(!Loop||Target>=0f){return;}
            Target+=Duration;
            // 0 はもう出したので、次の回は長さの手前から。
            From=MathF.BitDecrement(Duration);
        }
    }
}
