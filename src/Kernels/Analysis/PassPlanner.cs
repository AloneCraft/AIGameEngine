namespace CSharpGameEngine.Kernels;

/// <summary>どの段を 1 回の計算にまとめるかを決める。</summary>
internal static class PassPlanner {
    /// <summary>
    /// 書いた順に、続けられるだけ続ける。格子を足す段と読む段の間では必ず切る。
    /// まとめると、ほかの粒が足し終わる前に読むか、読み終わる前に足してしまうためである。
    /// </summary>
    internal static List<List<KernelStage>>Plan(IReadOnlyList<KernelStage>Stages,bool Merge){
        var Passes=new List<List<KernelStage>>();
        foreach(var Stage in Stages){
            var Last=Passes.LastOrDefault();
            if(Last==null||!Merge||!CanFollow(Last,Stage)){
                Last=[];
                Passes.Add(Last);
            }
            Last.Add(Stage);
        }
        return Passes;
    }
    private static bool CanFollow(List<KernelStage>Pass,KernelStage Stage){
        // 描く段は、返した物の置き場を 1 つ使う。
        if(Stage.Drawn!=null||Pass.Any(static Item=>Item.Drawn!=null)){ return false; }
        return !Pass.Any(Item=>Item.AddedGrids.Overlaps(Stage.ReadGrids)||Item.ReadGrids.Overlaps(Stage.AddedGrids));
    }
}
