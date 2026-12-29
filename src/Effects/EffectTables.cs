namespace CSharpGameEngine.Effects;

/// <summary>1 回の計算で使う曲線と、場面から集めた語の表。同じ表は 1 度だけ置く。</summary>
public sealed class EffectTables {
    private readonly Dictionary<object,uint>Places=[];
    private readonly List<uint>Words=[];
    internal int Count=>this.Words.Count;

    /// <summary>表を置いた場所。0 は「値がない」なので、1 を足した番号になる。</summary>
    internal uint Place(float[]Table){
        if(Table.Length==0){ return 0u; }
        if(!this.Places.TryGetValue(Table,out var Place)){
            Place=(uint)this.Words.Count+1u;
            foreach(var Value in Table){ this.Words.Add(BitConverter.SingleToUInt32Bits(Value)); }
            this.Places.Add(Table,Place);
        }
        return Place;
    }
    /// <summary>場面から集めた語を置く。</summary>
    internal uint Place(uint[]Table){
        if(Table.Length==0){ return 0u; }
        if(!this.Places.TryGetValue(Table,out var Place)){
            Place=(uint)this.Words.Count+1u;
            this.Words.AddRange(Table);
            this.Places.Add(Table,Place);
        }
        return Place;
    }
    internal void CopyTo(uint[]Target,int At)=>this.Words.CopyTo(Target,At);
    internal void Clear(){
        this.Places.Clear();
        this.Words.Clear();
    }
}
