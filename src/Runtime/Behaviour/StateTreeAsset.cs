using System.Globalization;
using System.Text.Json;
using CSharpGameEngine.Numerics;
namespace CSharpGameEngine.Runtime.Behaviour;
/// <summary>読み込んだ状態木。</summary>
public sealed class StateTreeAsset {
    private readonly record struct Condition(string Key,string Operator,LogicalScalar Value) {
        internal bool Holds(IReadOnlyDictionary<string,LogicalScalar>Values){
            Values.TryGetValue(this.Key,out var Now);
            return this.Operator switch {
                "<"=>Now<this.Value,
                "<="=>Now<=this.Value,
                ">"=>Now>this.Value,
                ">="=>Now>=this.Value,
                "=="=>Now==this.Value,
                _=>Now!=this.Value,
            };
        }
    }
    private sealed class Change {
        internal required int Target;
        internal required Condition[]When;
        internal required LogicalScalar After;
        internal required bool Done;
    }
    private sealed class Node {
        internal required string Name;
        internal required int Parent;
        internal required Condition[]Enter;
        internal readonly List<int>Children=[];
        internal Change[]To=[];
    }
    private static readonly string[]Operators=["<=",">=","==","!=","<",">"];
    private readonly List<Node>Nodes=[];
    private readonly List<int>Roots=[];
    /// <summary>選べる状態が無いとき。</summary>
    public const int None=-1;
    public int Count=>this.Nodes.Count;
    public string NameOf(int State)=>(uint)State<(uint)this.Nodes.Count?this.Nodes[State].Name:string.Empty;
    public bool IsIn(int State,string Name){
        for(var Index=State;(uint)Index<(uint)this.Nodes.Count;Index=this.Nodes[Index].Parent){
            if(string.Equals(this.Nodes[Index].Name,Name,StringComparison.Ordinal)){ return true; }
        }
        return false;
    }
    /// <summary>根から <paramref name="State"/> までの名前。</summary>
    internal List<string>PathOf(int State){
        List<string>Names=[];
        for(var Index=State;(uint)Index<(uint)this.Nodes.Count;Index=this.Nodes[Index].Parent){ Names.Insert(0,this.Nodes[Index].Name); }
        return Names;
    }
    /// <summary>名前が <paramref name="Name"/> の末端の状態。無いか、子を持っていれば <see cref="None"/>。</summary>
    internal int LeafOf(string Name)=>this.Nodes.FindIndex(Node=>Node.Children.Count==0&&string.Equals(Node.Name,Name,StringComparison.Ordinal));
    public static StateTreeAsset Parse(string Json){
        var Result=new StateTreeAsset();
        try{
            using var Document=JsonDocument.Parse(Json);
            List<(int Node,JsonElement Source)>Pending=[];
            foreach(var State in Document.RootElement.GetProperty("states").EnumerateArray()){ Result.Roots.Add(Result.Add(State,None,Pending)); }
            foreach(var (Index,Source) in Pending){
                if(!Source.TryGetProperty("to",out var Changes)){ continue; }
                Result.Nodes[Index].To=[.. Changes.EnumerateArray().Select(Result.ReadChange)];
            }
        }
        catch(Exception Failure) when(Failure is JsonException or KeyNotFoundException or InvalidOperationException or FormatException){ throw new InvalidDataException("The state tree is not valid: "+Failure.Message); }
        if(Result.Nodes.Count==0){ throw new InvalidDataException("The state tree has no state."); }
        return Result;
    }
    private int Add(JsonElement Source,int Parent,List<(int,JsonElement)>Pending){
        var Name=Source.GetProperty("name").GetString();
        if(string.IsNullOrWhiteSpace(Name)||this.Nodes.Any(Other=>Other.Name==Name)){ throw new InvalidDataException($"A state needs a unique name, but '{Name}' is empty or used twice."); }
        var Index=this.Nodes.Count;
        this.Nodes.Add(new(){ Name=Name,Parent=Parent,Enter=ReadConditions(Source,"enter") });
        Pending.Add((Index,Source));
        if(Source.TryGetProperty("children",out var Children)){
            foreach(var Child in Children.EnumerateArray()){ this.Nodes[Index].Children.Add(this.Add(Child,Index,Pending)); }
        }
        return Index;
    }
    private Change ReadChange(JsonElement Source){
        var Name=Source.GetProperty("state").GetString();
        var Target=this.Nodes.FindIndex(Node=>Node.Name==Name);
        if(Target<0){ throw new InvalidDataException($"A transition names the unknown state '{Name}'."); }
        return new(){ Target=Target,When=ReadConditions(Source,"when"),After=Source.TryGetProperty("after",out var After)?Number(After.GetRawText()):LogicalScalar.Zero,
            Done=Source.TryGetProperty("done",out var Done)&&Done.GetBoolean() };
    }
    private static Condition[]ReadConditions(JsonElement Source,string Property)=>
        Source.TryGetProperty(Property,out var List)?[.. List.EnumerateArray().Select(static Item=>ReadCondition(Item.GetString()??string.Empty))]:[];
    private static Condition ReadCondition(string Text){
        foreach(var Operator in Operators){
            var At=Text.IndexOf(Operator,StringComparison.Ordinal);
            if(At<=0){ continue; }
            return new(Text[..At].Trim(),Operator,Number(Text[(At+Operator.Length)..].Trim()));
        }
        // 演算子が無ければ「0 でない」、前に ! があれば「0 である」。
        var Negated=Text.StartsWith('!');
        var Key=Text.TrimStart('!').Trim();
        return Key.Length==0?throw new InvalidDataException("A state tree condition is empty."):new(Key,Negated?"==":"!=",LogicalScalar.Zero);
    }
    private static LogicalScalar Number(string Text)=>LogicalScalar.FromSingle(float.Parse(Text,NumberStyles.Float,CultureInfo.InvariantCulture));
    /// <summary>木の上から選べる、最初の末端の状態。</summary>
    public int Start(IReadOnlyDictionary<string,LogicalScalar>Values){
        foreach(var Root in this.Roots){
            if(this.Select(Root,Values,true) is >=0 and var Found){ return Found; }
        }
        return None;
    }
    private int Select(int Index,IReadOnlyDictionary<string,LogicalScalar>Values,bool Check){
        var Node=this.Nodes[Index];
        if(Check&&!Node.Enter.All(Condition=>Condition.Holds(Values))){ return None; }
        if(Node.Children.Count==0){ return Index; }
        foreach(var Child in Node.Children){
            if(this.Select(Child,Values,true) is >=0 and var Found){ return Found; }
        }
        return None;
    }
    /// <summary>移る先の末端の状態。移らないなら <paramref name="State"/>。</summary>
    public int Next(int State,LogicalScalar Seconds,bool Done,IReadOnlyDictionary<string,LogicalScalar>Values,out bool Changed){
        Changed=false;
        for(var Index=State;(uint)Index<(uint)this.Nodes.Count;Index=this.Nodes[Index].Parent){
            foreach(var Change in this.Nodes[Index].To){
                if(Change.Done&&!Done||Seconds<Change.After||!Change.When.All(Condition=>Condition.Holds(Values))){ continue; }
                if(this.Select(Change.Target,Values,true) is not (>=0 and var Found)){ continue; }
                Changed=true;
                return Found;
            }
        }
        return State;
    }
}
