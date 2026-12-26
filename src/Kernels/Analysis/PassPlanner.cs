namespace CSharpGameEngine.Kernels;

/// <summary>どの段を 1 回の計算にまとめるかを決める。</summary>
internal static class PassPlanner {
    internal static IEnumerable<(KernelPassKind Kind,List<KernelStage>Stages)>Plan(StageReader Reader,bool Merge){
        if(!Reader.IsManaged){
            foreach(var Stages in Plan(Reader.Stages,Merge)){ yield return (KernelPassKind.Plain,Stages); }
            yield break;
        }
        if(Reader.IsStill){
            // 粒は保存しないので、描くたびに作る。
            var Loops=Reader.Stages.Where(static Stage=>Stage.Loop!=null).ToArray();
            foreach(var Stage in Reader.Stages.Where(static Stage=>Stage.Drawn!=null)){
                if(Stage.IsSorted){ yield return (KernelPassKind.Key,[..Loops,Stage]); }
                yield return (KernelPassKind.Draw,[..Loops,Stage]);
            }
            yield break;
        }
        // 生まれる段は、最初の計算の中で、生まれる粒だけに使う。描く段は、刻みとは別に、画面ごとに使う。
        var Updates=Plan([..Reader.Stages.Where(static Stage=>Stage.Birth==null&&Stage.Drawn==null)],Merge);
        var Leading=Updates.Where(static Stages=>!Stages[0].IsOnCells).FirstOrDefault();
        // 格子の段が先に書いてあれば、粒の段はその後で動かす。
        if(Updates.Count>0&&Updates[0]!=Leading){ Leading=null; }
        yield return (KernelPassKind.Update,[..Reader.Stages.Where(static Stage=>Stage.Birth!=null),..Leading??[]]);
        foreach(var Stages in Updates.Where(Stages=>Stages!=Leading)){
            var Kind=KernelPassKind.Continue;
            if(Stages[0].IsOnCells){ Kind=KernelPassKind.Cells; }
            yield return (Kind,Stages);
        }
        foreach(var Stage in Reader.Stages.Where(static Stage=>Stage.Drawn!=null)){
            if(Stage.IsOnCells){
                yield return (KernelPassKind.Fog,[Stage]);
                continue;
            }
            if(Stage.IsSorted){ yield return (KernelPassKind.Key,[Stage]); }
            yield return (KernelPassKind.Draw,[Stage]);
        }
    }

    /// <summary>
    /// 書いた順に、続けられるだけ続ける。格子を足す段と読む段の間では必ず切る。
    /// まとめると、ほかの粒が足し終わる前に読むか、読み終わる前に足してしまうためである。
    /// </summary>
    private static List<List<KernelStage>>Plan(IReadOnlyList<KernelStage>Stages,bool Merge){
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
        // 格子の段は、隣の目も読み書きするので、いつも 1 つずつ動かす。
        if(Stage.IsOnCells||Pass.Any(static Item=>Item.IsOnCells)){ return false; }
        if(Pass.Any(Item=>Item.AddsVolume&&Stage.ReadsVolume||Item.ReadsVolume&&Stage.AddsVolume)){ return false; }
        return !Pass.Any(Item=>Item.AddedGrids.Overlaps(Stage.ReadGrids)||Item.ReadGrids.Overlaps(Stage.AddedGrids));
    }
}
