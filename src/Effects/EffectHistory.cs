namespace CSharpGameEngine.Effects;

/// <summary>
/// 時刻を外から決める効果の、進めた刻みの記録。GPU の置き場は、間を空けて写しを取っておく。
/// 時刻を戻すときは、手前の写しから、GPU へ渡した値をそのままもう一度進める。同じ GPU なら、続けて進めたときと同じ粒になる。
/// </summary>
internal sealed class EffectHistory {
    /// <summary>写しを取る間隔（刻み）。写しの置き場が足りなくなるたびに 2 倍にする。</summary>
    private const ulong FirstSpacing=16ul;
    /// <summary>写しの合計の上限。1 つでこれを超える効果でも、写しを 1 つは取る。</summary>
    private const long KeptBytes=256L<<20;
    private const int MostKept=32;
    /// <summary>記録する値の合計（語）の上限。超えたら記録を捨てる。その後で時刻を戻すと、始めから今の値で進め直す。</summary>
    private const long LongestWords=64L<<20;
    private readonly List<(EffectTick Tick,EffectGroup.Past After)>Records=[];
    private readonly List<(ulong Tick,int Slot)>Kept=[];
    private readonly Stack<int>FreeSlots=[];
    private ulong Spacing=FirstSpacing;
    private long Words;
    /// <summary>次に進める刻みの前に戻る写し。続きから進めるなら null。</summary>
    private int?ReturnTo;

    internal EffectHistory(EffectProgram Program){
        var Bytes=new EffectSizes(Program,0).DataWords*(long)sizeof(uint);
        for(var Slot=(int)Math.Clamp(KeptBytes/Bytes,1L,MostKept)-1;Slot>=0;Slot--){ this.FreeSlots.Push(Slot); }
    }

    /// <summary>記録のある、最後の刻み。なければ 0。</summary>
    internal ulong Last=>(ulong)this.Records.Count;
    /// <summary>新しく進めた刻みを記録する。戻り値は、GPU へ渡す刻み。</summary>
    internal EffectTick Add(EffectTick Tick,EffectGroup.Past After){
        var KeepAs=EffectTick.NoSlot;
        // 番号が続いていなければ、記録を捨てた後である。
        if(this.Last+1ul==Tick.Number){
            if(Tick.Number%this.Spacing==0ul){
                if(this.FreeSlots.Count==0){ this.Thin(); }
                if(Tick.Number%this.Spacing==0ul&&this.FreeSlots.TryPop(out var Slot)){
                    KeepAs=Slot;
                    this.Kept.Add((Tick.Number,Slot));
                }
            }
            this.Records.Add((Tick,After));
            this.Words+=Tick.Given.Length;
            if(this.Words>LongestWords){ this.Clear(); }
        }
        var Result=Tick.With(this.ReturnTo,KeepAs);
        this.ReturnTo=null;
        return Result;
    }
    /// <summary>記録を全部捨てる。</summary>
    internal void Clear(){
        this.Records.Clear();
        this.Words=0;
        this.Spacing=FirstSpacing;
        this.Drop(static _=>true);
    }
    private void Drop(Predicate<(ulong Tick,int Slot)>IsUseless){
        foreach(var Item in this.Kept){
            if(IsUseless(Item)){ this.FreeSlots.Push(Item.Slot); }
        }
        this.Kept.RemoveAll(IsUseless);
    }
    private void Thin(){
        this.Spacing*=2ul;
        this.Drop(Item=>Item.Tick%this.Spacing!=0ul);
    }

    /// <summary>目当ての刻みの終わりへ動くために、もう一度進める記録を並べる。</summary>
    /// <param name="Now">今、進め終わっている刻み。</param>
    /// <param name="Reached">たどり着く刻み。記録が足りなければ、最後の記録までになる。</param>
    /// <param name="After">たどり着く刻みの終わりの、CPU の側の値。始めなら null。</param>
    internal EffectTick[]Seek(ulong Now,ulong Target,out ulong Reached,out EffectGroup.Past?After){
        Reached=Math.Min(Target,this.Last);
        After=null;
        if(Reached==0ul){
            this.ReturnTo=EffectTick.Start;
            return [];
        }
        After=this.Records[(int)Reached-1].After;
        var From=0ul;
        var Slot=EffectTick.Start;
        foreach(var Item in this.Kept){
            // 描くには最後の 2 刻みが要るので、少なくとも 1 刻みは進める。
            if(Item.Tick<Reached&&Item.Tick>=From){ (From,Slot)=Item; }
        }
        int?Return=Slot;
        if(this.ReturnTo is null&&Now<Reached&&Now>=From){
            From=Now;
            Return=null;
        }
        this.ReturnTo=null;
        var Result=new EffectTick[Reached-From];
        for(var Index=0;Index<Result.Length;Index++){
            Result[Index]=this.Records[(int)From+Index].Tick.With(Return,EffectTick.NoSlot);
            Return=null;
        }
        return Result;
    }
}
