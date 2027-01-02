using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>同じ所が両方で変わっていたときの決め方。</summary>
internal enum DccMergeRule{
    /// <summary>今の値を残す。</summary>
    KeepCurrent,
    /// <summary>戻す側の値にする。</summary>
    TakeWanted,
    /// <summary>食い違う所だけを元の値に直し、ほかは今のままにする。戻す側の変更は入れない。</summary>
    RevertCurrent,
}

/// <param name="Text">合わせた文。</param>
/// <param name="Conflicts">両方で変わっていた所。人に見せる名前。</param>
internal sealed record DccMergeResult(string Text,IReadOnlyList<string> Conflicts);

/// <summary>
/// シーンの 3 つの版を、物の ID ごとに合わせる。道具が置いた物だけを取り除き、その後に人が変えたほかの所は残すために使う。
/// </summary>
internal static class DccSceneMerge{
    private readonly record struct Slot(bool Has,JsonNode? Value){
        internal static readonly Slot None=new(false,null);
        internal bool Same(Slot Other)=>this.Has==Other.Has&&(!this.Has||JsonNode.DeepEquals(this.Value,Other.Value));
    }

    private sealed class Pass(DccMergeRule Rule){
        internal readonly List<string> Conflicts=[];

        internal Slot Merge(Slot Base,Slot Current,Slot Wanted,string Name){
            if(Current.Same(Wanted)||Base.Same(Wanted)){return Current;}
            if(Base.Same(Current)){return Rule==DccMergeRule.RevertCurrent?Current:Wanted;}
            if(Current.Value is JsonObject CurrentObject&&Wanted.Value is JsonObject WantedObject){
                return new(true,this.MergeObject(Base.Value as JsonObject??[],CurrentObject,WantedObject,NameOf(CurrentObject)??Name));
            }
            if(Current.Value is JsonArray CurrentList&&Wanted.Value is JsonArray WantedList&&Base.Value is JsonArray BaseList
                &&Keyed(CurrentList) is {} CurrentItems&&Keyed(WantedList) is {} WantedItems&&Keyed(BaseList) is {} BaseItems){
                return new(true,this.MergeList(BaseItems,CurrentItems,WantedItems,Name));
            }
            this.Conflicts.Add(NameOf(Current.Value as JsonObject??Wanted.Value as JsonObject??Base.Value as JsonObject)??Name);
            return Rule switch{
                DccMergeRule.TakeWanted=>Wanted,
                DccMergeRule.RevertCurrent=>Base,
                _=>Current,
            };
        }

        private JsonObject MergeObject(JsonObject Base,JsonObject Current,JsonObject Wanted,string Name){
            var Result=new JsonObject();
            foreach(var Key in Current.Select(static Item=>Item.Key).Concat(Wanted.Select(static Item=>Item.Key)).Concat(Base.Select(static Item=>Item.Key)).Distinct(StringComparer.Ordinal)){
                var Merged=this.Merge(Of(Base,Key),Of(Current,Key),Of(Wanted,Key),Key is "components" or "children" or "root"?Name:Name+T(" の "," の "," de "," 的 ","의 ")+Key);
                if(Merged.Has){Result[Key]=Merged.Value?.DeepClone();}
            }
            return Result;
        }

        private JsonArray MergeList(List<(string Key,JsonNode Item)> Base,List<(string Key,JsonNode Item)> Current,List<(string Key,JsonNode Item)> Wanted,string Name){
            static Slot At(List<(string Key,JsonNode Item)> Items,string Key){
                var Index=Items.FindIndex(Entry=>Entry.Key==Key);
                return Index<0?Slot.None:new(true,Items[Index].Item);
            }
            // 並びは今の版に合わせ、戻す側にだけある物は、その前にあった物の後ろへ入れる。
            var Order=Current.Select(static Entry=>Entry.Key).ToList();
            foreach(var Other in new[]{Wanted,Base}){
                for(var Index=0;Index<Other.Count;Index++){
                    if(Order.Contains(Other[Index].Key)){continue;}
                    var Previous=Index==0?-1:Order.IndexOf(Other[Index-1].Key);
                    Order.Insert(Previous+1,Other[Index].Key);
                }
            }
            var Result=new JsonArray();
            foreach(var Key in Order){
                var Merged=this.Merge(At(Base,Key),At(Current,Key),At(Wanted,Key),Name);
                if(Merged.Has){Result.Add(Merged.Value?.DeepClone());}
            }
            return Result;
        }
    }

    private static Slot Of(JsonObject Owner,string Key)=>Owner.TryGetPropertyValue(Key,out var Value)?new(true,Value):Slot.None;

    /// <summary>画面の一覧に出ている名前。</summary>
    private static string? NameOf(JsonObject? Node){
        if(Node?["id"]==null||Node["name"] is not JsonValue Name||Name.GetValueKind()!=JsonValueKind.String){return null;}
        return (string?)Name;
    }

    /// <summary>物は ID、部品は種類で見分ける。見分けられない並びは、全体で 1 つの値として扱う。</summary>
    private static List<(string Key,JsonNode Item)>? Keyed(JsonArray List){
        var Result=new List<(string,JsonNode)>();
        var Seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var Item in List){
            if(Item is not JsonObject Entry||(Entry["id"]??Entry["type"]) is not JsonValue Key||Key.GetValueKind()!=JsonValueKind.String||!Seen.Add((string)Key!)){return null;}
            Result.Add(((string)Key!,Entry));
        }
        return Result;
    }

    /// <summary>
    /// <paramref name="Base"/> から <paramref name="Wanted"/> への変更を、<paramref name="Current"/> に入れる。
    /// どれかがシーンとして読めなければ null。
    /// </summary>
    internal static DccMergeResult? Merge(string Base,string Current,string Wanted,DccMergeRule Rule){
        if(SameText(Base,Current)){return new(Rule==DccMergeRule.RevertCurrent?Current:Wanted,[]);}
        if(SameText(Current,Wanted)||SameText(Base,Wanted)){return new(Current,[]);}
        try{
            if(JsonNode.Parse(Base) is not JsonObject BaseScene||JsonNode.Parse(Current) is not JsonObject CurrentScene||JsonNode.Parse(Wanted) is not JsonObject WantedScene){return null;}
            var Pass_=new Pass(Rule);
            var Merged=Pass_.Merge(new(true,BaseScene),new(true,CurrentScene),new(true,WantedScene),T("シーン","Scene","Escena","场景","씬"));
            var Conflicts=Pass_.Conflicts.Distinct(StringComparer.Ordinal).ToArray();
            if(JsonNode.DeepEquals(Merged.Value,CurrentScene)){return new(Current,Conflicts);}
            return new(SceneEditing.Format((JsonObject)Merged.Value!.DeepClone()),Conflicts);
        }catch(Exception Error)when(Error is JsonException or ArgumentException or InvalidOperationException){
            // ArgumentException は、同じ鍵が 2 つある JSON を開いたとき。
            return null;
        }
    }

    /// <summary>改行の書き方だけの違いは、同じ文とみなす。</summary>
    internal static bool SameText(string Left,string Right)=>Left==Right||Left.ReplaceLineEndings("\n")==Right.ReplaceLineEndings("\n");
}
