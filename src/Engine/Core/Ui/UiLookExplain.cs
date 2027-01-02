using AIGameEngine.Core;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Ui;
/// <summary>値の出どころ 1 つ。</summary>
/// <param name="Step">重ねる段。<c>ふだんの値</c>、<c>views</c>、<c>状態の差</c>、<c>時間割</c>、<c>揺れ</c> のどれか。</param>
/// <param name="Key">書いてある鍵。時間割では、時間割の名前。</param>
/// <param name="Value">書いてある値。<c>$名前</c> は直した後。時間割は空。</param>
/// <param name="Wins">止まった絵で使われる値なら true。時間割と揺れは、この後から重なるので false。</param>
public sealed record UiExplained(string Step,string Key,SourceLocation Location,string Value,bool Wins){
    public const string Usual="ふだんの値",View="views",State="状態の差",Clip="時間割",Jitter="揺れ";
}
public sealed partial class UiLook{
    /// <summary>
    /// 値 1 つについて、当たる書き方を弱い順に全部並べる。勝つ値は <see cref="Resolve"/> と同じ物で、負けた値も出す。
    /// </summary>
    /// <param name="Path">値までの道。例：<c>color</c>、<c>label.color</c>、<c>decor.赤の三角.points</c>。</param>
    public IReadOnlyList<UiExplained>Explain(UiLookTarget Target,UiStates Active,string Path){
        var Result=this.FromRules(Target,Active,Path,null);
        if(Result.Count>0){Result[^1]=Result[^1] with{Wins=true};}
        foreach(var Clip in this.ClipsOf(Target)){
            foreach(var Track in Clip.Tracks){
                var Moved=Track.Property;
                if(Track.Target.Length>0){Moved=Track.Target+"."+Track.Property;}
                if(Moved==Path){Result.Add(new(UiExplained.Clip,Clip.Name,Clip.Location,"",false));}
            }
        }
        var Last=Path.LastIndexOf('.');
        if(Path[(Last+1)..]=="points"){
            Result.AddRange(this.FromRules(Target,Active,Path[..(Last+1)]+"jitter",UiExplained.Jitter));
        }
        return Result;
    }
    /// <summary>画面全体の飾り（<c>scene</c>）の値 1 つ。<paramref name="Menu"/> が開いていれば、<c>views</c> の差を重ねる。</summary>
    /// <param name="Decor">飾りの名前。</param>
    /// <param name="Path">飾りの中の道。例：<c>fill</c>、<c>shift</c>。</param>
    public IReadOnlyList<UiExplained>ExplainScene(string Menu,string Decor,string Path){
        var Result=new List<UiExplained>();
        var Found=this.Sheet.Scene.Decors.Keys.FirstOrDefault(Item=>UiLookValues.NameOf(Item)==Decor);
        if(Found is not null){
            var Full=Found+"."+Path;
            foreach(var Item in this.Sheet.Beaten.Where(Item=>Item.Key is null&&Item.Path==Full)){Result.Add(Explained(UiExplained.Usual,"scene",Item.Value));}
            if(this.Sheet.Scene.Values.TryGetValue(Full,out var Own)){Result.Add(Explained(UiExplained.Usual,"scene",Own));}
        }
        if(this.Sheet.Views.TryGetValue((Menu,Decor),out var View)&&View.Values.TryGetValue(Path,out var Value)){Result.Add(Explained(UiExplained.View,"views."+Menu,Value));}
        if(Result.Count>0){Result[^1]=Result[^1] with{Wins=true};}
        return Result;
    }
    private static UiExplained Explained(string Step,string Key,UiLookValue Value)=>new(Step,Key,Value.Location,Value.Json.ToJson(),false);
    private List<UiExplained>FromRules(UiLookTarget Target,UiStates Active,string Path,string?Step){
        var Found=new List<(Strength Strength,int Order,UiExplained Item)>();
        foreach(var (Key,Rule) in this.Sheet.Rules){
            if(StrengthOf(Key,Target,Active) is not {}Strength){continue;}
            var Written=Key.Selector.ToString();
            if(Key.Container is {}Outer){Written=T(Outer+" の inside の "+Written,Written+" in inside of "+Outer,Written+" en inside de "+Outer,Outer+" 的 inside 中的 "+Written,Outer+"의 inside의 "+Written);}
            var Stage=Step;
            if(Stage is null){
                Stage=UiExplained.Usual;
                if(Key.Selector.State!=UiStates.None){Stage=UiExplained.State;}
            }
            void Offer(string Own,Strength Power){
                var Order=0;
                foreach(var Old in this.Sheet.Beaten.Where(Item=>Item.Key==Key&&Item.Path==Own)){Found.Add((Power,Order++,Explained(Stage,Written,Old.Value)));}
                if(Rule.Body.Values.TryGetValue(Own,out var Value)){Found.Add((Power,Order,Explained(Stage,Written,Value)));}
            }
            Offer(Path,Strength);
            // 部品に書いた字の値は、中の字の部品にも効く。
            var Dot=Path.IndexOf('.');
            if(Dot>0&&UiLookTable.TextParts(Target.Kind).Contains(Path[..Dot])&&IsInherited(Path[(Dot+1)..])){Offer(Path[(Dot+1)..],Strength with{Written=0});}
        }
        return [.. Found.OrderBy(static Item=>Item.Strength).ThenBy(static Item=>Item.Order).Select(static Item=>Item.Item)];
    }
}
