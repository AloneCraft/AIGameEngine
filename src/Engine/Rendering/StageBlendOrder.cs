namespace AIGameEngine.Rendering;
/// <summary>下の絵に混ぜる物 1 つの、描く順番を決める値。粒子と煙は、番号が負で順番が 0。</summary>
internal readonly record struct StageBlendEntry(int Object,bool Decal,int SortOrder,float Distance){
    /// <summary>先に描くほど前。デカール、順番の小さい物、遠い物の順に描くので、後ろの物ほど上に重なる。</summary>
    internal static int Compare(StageBlendEntry Left,StageBlendEntry Right){
        var Order=Right.Decal.CompareTo(Left.Decal);
        if(Order==0){Order=Left.SortOrder.CompareTo(Right.SortOrder);}
        if(Order==0){Order=Right.Distance.CompareTo(Left.Distance);}
        if(Order==0){Order=Left.Object.CompareTo(Right.Object);}
        return Order;
    }
}
