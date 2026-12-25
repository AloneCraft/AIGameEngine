using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>コンポーネントの項目を、画面に出す値へ直す。生成されたコードが渡す。</summary>
internal delegate UiValue UiReader<T>(in T Component,string Member) where T:struct;
/// <summary>画面が読む型 1 つの、今ある Entity。</summary>
internal abstract class UiComponentRows {
    private readonly List<Entity>Entities=[];
    private readonly Dictionary<Entity,int>Places=[];
    private UiRow[]?Sorted;
    /// <summary>この型を持つ Entity の数。控えていない物も数える。</summary>
    internal int Count { get;private set; }
    /// <summary>開いている画面が使うか。使わなければ、何も控えない。</summary>
    internal bool IsNeeded { get;set; }
    /// <summary>繰り返しの行にするので、全部を控える。そうでなければ、画面を持つ Entity と、最初の 1 つだけでよい。</summary>
    internal bool IsRepeated { get;set; }
    internal void Clear(){
        this.Entities.Clear();
        this.Places.Clear();
        this.Forget();
        this.Sorted=null;
        this.Count=0;
        this.IsNeeded=false;
        this.IsRepeated=false;
    }
    /// <summary>控えた値を捨てる。</summary>
    protected abstract void Forget();
    /// <returns>値も控えるか。</returns>
    protected bool Keep(Entity Entity,bool IsScreen){
        this.Count++;
        if(!this.IsRepeated&&!IsScreen&&this.Entities.Count>0){ return false; }
        this.Places.Add(Entity,this.Entities.Count);
        this.Entities.Add(Entity);
        return true;
    }
    /// <summary>番号の順の、全部の行。</summary>
    internal IReadOnlyList<UiRow>All{
        get{
            if(this.Sorted is null){
                this.Sorted=[.. this.Entities.Select(UiScreenValues.RowOf)];
                Array.Sort(this.Sorted,static (Left,Right)=>Left.Number.CompareTo(Right.Number));
            }
            return this.Sorted;
        }
    }
    /// <summary>画面を持つ Entity、ただ 1 つの Entity の順に探して読む。</summary>
    internal UiValue Read(Entity Screen,string Member){
        if(this.Places.TryGetValue(Screen,out var Own)){ return this.ReadAt(Own,Member); }
        return this.Count switch {
            0=>UiValue.None,
            1=>this.ReadAt(0,Member),
            _=>UiValue.Many,
        };
    }
    internal UiValue ReadRow(Entity Row,string Member){
        if(!this.Places.TryGetValue(Row,out var Place)){ return UiValue.None; }
        return this.ReadAt(Place,Member);
    }
    protected abstract UiValue ReadAt(int Place,string Member);
}
internal sealed class UiComponentRows<T>(UiReader<T>Reader):UiComponentRows where T:struct {
    private readonly List<T>Components=[];
    protected override void Forget()=>this.Components.Clear();
    internal void Add(Entity Entity,in T Component,bool IsScreen){
        if(this.Keep(Entity,IsScreen)){ this.Components.Add(Component); }
    }
    protected override UiValue ReadAt(int Place,string Member)=>Reader(this.Components[Place],Member);
}
/// <summary>画面 1 枚から見える ECS の値。</summary>
internal sealed class UiScreenValues(IReadOnlyDictionary<string,UiComponentRows>Tables,Entity Screen):IUiValues {
    public IReadOnlyList<UiRow>?RowsOf(string Type)=>Tables.GetValueOrDefault(Type)?.All;
    public UiValue Read(string Type,string Member,UiRow?Row){
        if(!Tables.TryGetValue(Type,out var Table)){ return UiValue.Unbuilt; }
        if(Row is { }Source){ return Table.ReadRow(EntityOf(Source),Member); }
        return Table.Read(Screen,Member);
    }
    internal static UiRow RowOf(Entity Entity)=>new(Entity.Index,Entity.Generation);
    internal static Entity EntityOf(UiRow Row)=>new(Row.Number,Row.Generation);
    internal static UiRow?RowOf(Entity?Entity){
        if(Entity is not { }Found){ return null; }
        return RowOf(Found);
    }
    internal static Entity?EntityOf(UiRow?Row){
        if(Row is not { }Found){ return null; }
        return EntityOf(Found);
    }
}
/// <summary>論理数と、画面の値の間の変換。論理数の精度はビルドで選ぶので、桁の数を決めずに書く。</summary>
internal static class UiNumbers {
    private const int Half=32;
    internal static UiValue Of(LogicalScalar Value){
        // 整数の部分、点より下の前半 32 ビット、後半 32 ビットに分ける。どれも long に入る。
        if(!LogicalNumeric.TryScaledFloorQuotient(Value,LogicalScalar.One,1,out var Whole)
            ||!LogicalScalar.TryFromScaledInt64(Whole,0,out var Floor)||!LogicalScalar.TrySubtract(Value,Floor,out var Rest)
            ||!LogicalNumeric.TryScaledFloorQuotient(Rest,LogicalScalar.One,1L<<Half,out var First)
            ||!LogicalScalar.TryFromScaledInt64(First,Half,out var Front)||!LogicalScalar.TrySubtract(Rest,Front,out var Tail)
            ||!LogicalScalar.TryMultiplyInteger(Tail,1L<<Half,out var Scaled)
            ||!LogicalNumeric.TryScaledFloorQuotient(Scaled,LogicalScalar.One,1L<<Half,out var Second)){ return UiValue.OutOfRange; }
        return UiValue.Fixed(((Int128)Whole<<UiValue.FractionBits)+((Int128)First<<Half)+Second);
    }
    internal static bool TryLogical(UiEvent Event,string Item,out LogicalScalar Value){
        Value=default;
        if(!Event.TryScaled(Item,out var Raw)){ return false; }
        var Whole=(long)(Raw>>UiValue.FractionBits);
        var Rest=(ulong)Raw;
        return LogicalScalar.TryFromScaledInt64(Whole,0,out var Floor)
            &&LogicalScalar.TryFromScaledInt64((long)(Rest>>Half),Half,out var First)
            &&LogicalScalar.TryFromScaledInt64((long)(uint)Rest,Half,out var Last)&&LogicalScalar.TryDivide(Last,LogicalScalar.FromInt64(1L<<(Half-2)),out var Quarter)
            &&LogicalScalar.TryDivide(Quarter,LogicalScalar.FromInt64(4),out var Second)
            &&LogicalScalar.TryAdd(Floor,First,out var Front)&&LogicalScalar.TryAdd(Front,Second,out Value);
    }
}
