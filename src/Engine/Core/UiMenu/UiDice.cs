using System.Text.Json;
namespace CSharpGameEngine.Ui;
/// <summary>画面を開いてからの時間。ゲームの時間とは別で、ゲームが止まっている間も進む。</summary>
/// <param name="Microseconds">開いてからの時間。長く開いていても粗くならないように、整数で持つ。</param>
/// <param name="Opens">この画面を開いた回数。</param>
/// <param name="IsStill">「動きを減らす」設定。秒ごとの引き直しを、最初の値のまま止める。</param>
public readonly record struct UiClock(long Microseconds=0L,int Opens=0,bool IsStill=false) {
    internal const float PerSecond=1_000_000f;
    public static long From(float Seconds)=>(long)MathF.Round(Seconds*PerSecond);
}
/// <summary>
/// 乱数の元。続きを持ち歩かず、毎回、種、画面、部品、行、何文字目か、値の名前、何回目の引き直しかから計算する。
/// 部品を 1 つ足しても、ほかの部品の形は変わらない。
/// </summary>
internal readonly struct UiDice {
    private readonly ulong Root;
    private readonly UiClock Clock;
    private UiDice(ulong Root,UiClock Clock){
        this.Root=Root;
        this.Clock=Clock;
    }
    internal UiDice(int Seed,string Screen,UiClock Clock):this(Mix(unchecked((ulong)Seed),UiReveal.Mark(Screen)),Clock){}
    /// <summary>入れ子のメニューは、親の中の行と開いた中身で種類が違うので、種類も混ぜる。</summary>
    internal UiDice Of(UiKind Kind,string Name,UiRow?Row){
        var Result=Mix(Mix(this.Root,(ulong)Kind),UiReveal.Mark(Name));
        if(Row is { }Source){ Result=Mix(Result,(ulong)(uint)Source.Number+1UL); }
        return new(Result,this.Clock);
    }
    /// <summary>何文字目か、何番目の角か。</summary>
    internal UiDice At(int Index)=>new(Mix(this.Root,(ulong)Index+1UL),this.Clock);
    internal UiDice With(UiClock Clock)=>new(this.Root,Clock);
    /// <summary>何回目の引き直しか。</summary>
    internal long TurnOf(UiEvery Every){
        if(Every.IsOpen){ return this.Clock.Opens; }
        if(Every.Seconds<=0f||this.Clock.IsStill){ return 0L; }
        return this.Clock.Microseconds/Math.Max(1L,UiClock.From(Every.Seconds));
    }
    internal ulong Roll(ulong Name,long Turn)=>Mix(Mix(this.Root,Name),unchecked((ulong)Turn));
    /// <summary>0 以上 1 未満。</summary>
    internal float Share(ulong Name,long Turn)=>(this.Roll(Name,Turn)>>40)*(1f/(1<<24));
    /// <summary><see cref="Core.DeterministicRandom"/> と同じ式で混ぜる。</summary>
    private static ulong Mix(ulong State,ulong Added){
        unchecked{
            var Value=(State^Added)+0x9E3779B97F4A7C15UL;
            Value=(Value^(Value>>30))*0xBF58476D1CE4E5B9UL;
            Value=(Value^(Value>>27))*0x94D049BB133111EBUL;
            return Value^(Value>>31);
        }
    }
}
/// <summary>いつ引き直すか。何も書いていなければ、引き直さない。</summary>
internal readonly record struct UiEvery(bool IsOpen,float Seconds) {
    internal static UiEvery Read(UiJsonNode Json){
        if(Json.Find("every") is not { }Written){ return default; }
        if(Written.Kind==JsonValueKind.String){ return new(true,0f); }
        return new(false,Written.Number);
    }
}
/// <summary>候補。1 つしか無ければ、決まった値になる。</summary>
/// <param name="Name">値の名前から作った数。</param>
internal sealed class UiPick<T>(T[]Choices,bool IsCycle,UiEvery Every,ulong Name) {
    private readonly bool CanAvoid=!IsCycle&&Choices.Distinct().Count()>=3;
    internal T At(in UiDice Dice){
        if(Choices.Length==1){ return Choices[0]; }
        var Turn=Dice.TurnOf(Every);
        if(IsCycle){ return Choices[(int)(Turn%Choices.Length)]; }
        return Choices[(int)(Dice.Roll(Name,Turn)%(ulong)Choices.Length)];
    }
    /// <summary>違う候補が 3 つ以上あれば、<paramref name="Before"/> と同じ物を避けて選ぶ。</summary>
    internal T AfterOther(in UiDice Dice,T Before){
        if(!this.CanAvoid){ return this.At(in Dice); }
        var Others=Array.FindAll(Choices,Choice=>!EqualityComparer<T>.Default.Equals(Choice,Before));
        return Others[(int)(Dice.Roll(Name,Dice.TurnOf(Every))%(ulong)Others.Length)];
    }
    internal static UiPick<T>?Read(UiJsonNode?Json,string Name,Func<UiJsonNode,T>Of){
        if(Json is null){ return null; }
        if(Json.Kind!=JsonValueKind.Object){ return new([Of(Json)],false,default,0UL); }
        var Cycle=Json.Find("cycle");
        return new([.. (Cycle??Json.Find("pick"))!.Items.Select(Of)],Cycle is not null,UiEvery.Read(Json),UiReveal.Mark(Name));
    }
}
/// <summary>数か、乱数で決まる数。行ごとの並びも持てる。</summary>
internal sealed class UiNumber {
    private readonly float Least,Most;
    private readonly UiEvery Every;
    private readonly ulong Name;
    private readonly UiPick<float>?Pick;
    private readonly UiNumber[]?Rows;
    private UiNumber(UiJsonNode Json,string Name){
        if(Json.Kind==JsonValueKind.Array){
            this.Rows=[.. Json.Items.Select((Item,Index)=>new UiNumber(Item,Name+"."+Index))];
        }else if(Json.Find("random") is { }Range){
            (this.Least,this.Most)=(Range.Items[0].Number,Range.Items[1].Number);
            this.Every=UiEvery.Read(Json);
            this.Name=UiReveal.Mark(Name);
        }else if(Json.Kind==JsonValueKind.Object){
            this.Pick=UiPick<float>.Read(Json,Name,static Item=>Item.Number);
        }else{
            this.Least=this.Most=Json.Number;
        }
    }
    internal static UiNumber?Read(UiJsonNode?Json,string Name){
        if(Json is null||Json.Kind==JsonValueKind.String){ return null; }
        return new(Json,Name);
    }
    /// <summary>ただの数を、0 を中心にした揺れの幅とみなす。</summary>
    internal static UiNumber?ReadSpread(UiJsonNode?Json,string Name){
        if(Json is not { Kind:JsonValueKind.Number }){ return Read(Json,Name); }
        return new(MathF.Abs(Json.Number),UiReveal.Mark(Name));
    }
    private UiNumber(float Spread,ulong Name){
        (this.Least,this.Most)=(-Spread,Spread);
        this.Name=Name;
    }
    internal float At(in UiDice Dice,int Row=0){
        if(this.Rows is { }Rows){ return Rows[Row%Rows.Length].At(in Dice); }
        if(this.Pick is { }Pick){ return Pick.At(in Dice); }
        if(this.Least==this.Most){ return this.Least; }
        return this.Least+(this.Most-this.Least)*Dice.Share(this.Name,Dice.TurnOf(this.Every));
    }
}
