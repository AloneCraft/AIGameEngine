namespace CSharpGameEngine.Runtime.Physics;

/// <summary>単一書き込みの動的 AABB ツリー。同じコストになる挿入先は安定 ID で決定し、回転で木の高さを維持する。</summary>
/// <remarks>
/// 一度動いた葉は、枝へ知らせる箱（<see cref="Node.Fat"/>）に余裕を持たせて入れ直す。次に動いた先がその中なら、葉の正確な箱を書き換えるだけで、
/// 木の形は変えない。問い合わせは葉の正確な箱で判定して ID 順に返すので、余裕は結果に影響しない。
/// </remarks>
internal sealed class DeterministicAabbTree {
    internal sealed class Node {
        internal Node? Parent;
        internal Node? Left;
        internal Node? Right;
        /// <summary>葉は正確な箱。枝は子の <see cref="Fat"/> を合わせた箱。</summary>
        internal PhysicsAabb Bounds;
        /// <summary>親の枝へ知らせる箱。葉は余裕を含み、枝は <see cref="Bounds"/> と同じ。</summary>
        internal PhysicsAabb Fat;
        internal ulong StableId;
        internal ulong MinimumStableId;
        internal int Height;
        internal bool IsLeaf=>this.Left is null;
    }

    /// <summary>問い合わせの作業用の置き場。木を変えない間は、別々の置き場を使って複数のスレッドから同時に問い合わせてよい。</summary>
    internal sealed class QueryScratch {
        private readonly Stack<Node> Nodes=[];
        internal Stack<Node> Begin(){
            this.Nodes.Clear();
            return this.Nodes;
        }
        internal void Clear()=>this.Nodes.Clear();
    }

    private readonly Dictionary<ulong,Node> Leaves=[];
    private readonly QueryScratch OwnScratch=new();
    private readonly Stack<(Node Node,int Depth)>DebugStack=[];
    private readonly Stack<Node> FreeBranches=[];
    private Node? Root;

    internal int Count=>this.Leaves.Count;

    internal bool Upsert(ulong StableId,in PhysicsAabb Bounds){
        if(this.Leaves.TryGetValue(StableId,out Node? Existing)){
            if(Existing.Bounds==Bounds){ return false; }
            if(Existing.Fat.Contains(Bounds)){
                Existing.Bounds=Bounds;
                return true;
            }
            this.RemoveLeaf(Existing);
            Existing.Fat=Loosen(Existing.Bounds,Bounds);
            Existing.Bounds=Bounds;
            Existing.MinimumStableId=StableId;
            this.InsertLeaf(Existing);
            return true;
        }
        Node Leaf=new() { Bounds=Bounds,Fat=Bounds,StableId=StableId,MinimumStableId=StableId };
        this.Leaves.Add(StableId,Leaf);
        this.InsertLeaf(Leaf);
        return true;
    }

    /// <summary>
    /// 木の形を変えずに済むときだけ、葉の箱を書き換えて true を返す。false なら、呼び出し側が <see cref="Upsert"/> する。
    /// 別々の ID なら、木を変えたり問い合わせたりしていない間は、複数のスレッドから同時に呼んでよい。
    /// </summary>
    internal bool TryMove(ulong StableId,in PhysicsAabb Bounds){
        if(!this.Leaves.TryGetValue(StableId,out Node? Leaf)){ return false; }
        if(Leaf.Bounds==Bounds){ return true; }
        if(!Leaf.Fat.Contains(Bounds)){ return false; }
        Leaf.Bounds=Bounds;
        return true;
    }

    /// <summary>動いた葉の箱に、大きさの 8 分の 1 の余裕と、動いた向きに移動量の 4 倍の先回りを足す。</summary>
    /// <remarks>先回りは大きさの 4 倍までにする。瞬間移動した物に、移動した距離だけ大きい箱が残ると、問い合わせが無駄な枝まで調べる。</remarks>
    private static PhysicsAabb Loosen(in PhysicsAabb Previous,in PhysicsAabb Bounds){
        var (MinR,MaxR)=Loosen(Previous.Min.R,Bounds.Min.R,Bounds.Max.R);
        var (MinU,MaxU)=Loosen(Previous.Min.U,Bounds.Min.U,Bounds.Max.U);
        var (MinF,MaxF)=Loosen(Previous.Min.F,Bounds.Min.F,Bounds.Max.F);
        return new(new(MinR,MinU,MinF),new(MaxR,MaxU,MaxF));
    }

    private static (LogicalScalar Min,LogicalScalar Max) Loosen(LogicalScalar PreviousMin,LogicalScalar Minimum,LogicalScalar Maximum){
        // 桁あふれする大きさの箱には、余裕を足さない。
        if(!LogicalScalar.TrySubtract(Maximum,Minimum,out var Extent)){ return (Minimum,Maximum); }
        var Margin=Extent/8;
        var Low=LogicalScalar.TrySubtract(Minimum,Margin,out var Lower)?Lower:LogicalScalar.MinValue;
        var High=LogicalScalar.TryAdd(Maximum,Margin,out var Upper)?Upper:LogicalScalar.MaxValue;
        if(LogicalScalar.TrySubtract(Minimum,PreviousMin,out var Moved)&&LogicalScalar.TryMultiply(Moved,4,out var Ahead)){
            if(LogicalScalar.TryMultiply(Extent,4,out var Limit)){
                if(Ahead>Limit){ Ahead=Limit; }else if(Ahead<-Limit){ Ahead=-Limit; }
            }
            if(Ahead>LogicalScalar.Zero){
                High=LogicalScalar.TryAdd(High,Ahead,out var Far)?Far:LogicalScalar.MaxValue;
            }else{
                Low=LogicalScalar.TryAdd(Low,Ahead,out var Near)?Near:LogicalScalar.MinValue;
            }
        }
        return (Low,High);
    }

    internal bool Remove(ulong StableId){
        if(!this.Leaves.Remove(StableId,out Node? Leaf)){ return false; }
        this.RemoveLeaf(Leaf);
        return true;
    }

    internal void Clear(){
        this.Root=null;
        this.Leaves.Clear();
        this.OwnScratch.Clear();
        this.DebugStack.Clear();
        this.FreeBranches.Clear();
    }

    internal int CollectDebugNodes(List<PhysicsDebugTreeNode>Results,int MaximumCount){
        ArgumentNullException.ThrowIfNull(Results);
        if(MaximumCount<0){ throw new ArgumentOutOfRangeException(nameof(MaximumCount)); }
        int Start=Results.Count;
        if(this.Root is null||MaximumCount==0){ return 0; }
        this.DebugStack.Clear();
        this.DebugStack.Push((this.Root,0));
        while(this.DebugStack.Count>0&&Results.Count-Start<MaximumCount){
            (Node Node,int Depth)=this.DebugStack.Pop();
            Results.Add(new PhysicsDebugTreeNode(Node.Bounds,Depth,Node.IsLeaf,Node.StableId));
            if(Node.IsLeaf){ continue; }
            Node Left=Node.Left!;
            Node Right=Node.Right!;
            if(Left.MinimumStableId<=Right.MinimumStableId){
                this.DebugStack.Push((Right,checked(Depth+1)));
                this.DebugStack.Push((Left,checked(Depth+1)));
            }
            else {
                this.DebugStack.Push((Left,checked(Depth+1)));
                this.DebugStack.Push((Right,checked(Depth+1)));
            }
        }
        this.DebugStack.Clear();
        return Results.Count-Start;
    }

    internal int Query(in PhysicsAabb Bounds,List<ulong> Results)=>this.Query(Bounds,Results,this.OwnScratch);

    internal int Query(in PhysicsAabb Bounds,List<ulong> Results,QueryScratch Scratch){
        int Start=Results.Count;
        if(this.Root is null){ return 0; }
        var Pending=Scratch.Begin();
        Pending.Push(this.Root);
        while(Pending.Count>0){
            Node Node=Pending.Pop();
            if(!Node.Bounds.Intersects(Bounds)){ continue; }
            if(Node.IsLeaf){
                Results.Add(Node.StableId);
                continue;
            }
            Node Left=Node.Left!;
            Node Right=Node.Right!;
            if(Left.MinimumStableId<Right.MinimumStableId){
                Pending.Push(Right);
                Pending.Push(Left);
            }
            else {
                Pending.Push(Left);
                Pending.Push(Right);
            }
        }
        int Count=Results.Count-Start;
        if(Count>1){ SortResults(Results,Start,Count); }
        return Count;
    }

    private static void SortResults(List<ulong>Results,int Start,int Count){
        Span<ulong>Values=System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Results).Slice(Start,Count);
        for(int Root=Count/2-1;Root>=0;Root--){ SiftDown(Values,Root,Count); }
        for(int End=Count-1;End>0;End--){
            (Values[0],Values[End])=(Values[End],Values[0]);
            SiftDown(Values,0,End);
        }
    }

    private static void SiftDown(Span<ulong>Values,int Root,int Count){
        while(true){
            int Child=checked(Root*2+1);
            if(Child>=Count){ return; }
            if(Child+1<Count&&Values[Child]<Values[Child+1]){ Child++; }
            if(Values[Root]>=Values[Child]){ return; }
            (Values[Root],Values[Child])=(Values[Child],Values[Root]);
            Root=Child;
        }
    }

    private void InsertLeaf(Node Leaf){
        if(this.Root is null){
            this.Root=Leaf;
            Leaf.Parent=null;
            return;
        }
        Node Sibling=this.Root;
        while(!Sibling.IsLeaf){
            Node Left=Sibling.Left!;
            Node Right=Sibling.Right!;
            PhysicsAabb LeftCombined=Combine(Left.Fat,Leaf.Fat);
            PhysicsAabb RightCombined=Combine(Right.Fat,Leaf.Fat);
            LogicalScalar LeftCost=SurfaceArea(LeftCombined)-SurfaceArea(Left.Fat);
            LogicalScalar RightCost=SurfaceArea(RightCombined)-SurfaceArea(Right.Fat);
            if(LeftCost<RightCost){
                Sibling=Left;
            }
            else if(RightCost<LeftCost){
                Sibling=Right;
            }
            else {
                Sibling=Left.MinimumStableId<=Right.MinimumStableId?Left:Right;
            }
        }
        Node Parent=this.FreeBranches.TryPop(out Node? Reused)?Reused:new Node();
        this.ReplaceSubtree(Sibling,Parent);
        Parent.Left=Sibling;
        Parent.Right=Leaf;
        Parent.StableId=0;
        Sibling.Parent=Parent;
        Leaf.Parent=Parent;
        this.RefitAndBalance(Parent);
    }

    private void RemoveLeaf(Node Leaf){
        if(ReferenceEquals(Leaf,this.Root)){
            this.Root=null;
            Leaf.Parent=null;
            return;
        }
        Node Parent=Leaf.Parent!;
        Node Sibling=ReferenceEquals(Parent.Left,Leaf)?Parent.Right!:Parent.Left!;
        Node? GrandParent=Parent.Parent;
        this.ReplaceSubtree(Parent,Sibling);
        this.RefitAndBalance(GrandParent);
        Leaf.Parent=null;
        Parent.Parent=null;
        Parent.Left=null;
        Parent.Right=null;
        Parent.StableId=0;
        Parent.MinimumStableId=0;
        this.FreeBranches.Push(Parent);
    }

    private void ReplaceSubtree(Node Original,Node Replacement){
        Node? Parent=Original.Parent;
        Replacement.Parent=Parent;
        if(Parent is null){ this.Root=Replacement; }
        else if(ReferenceEquals(Parent.Left,Original)){ Parent.Left=Replacement; }
        else { Parent.Right=Replacement; }
    }

    private void RefitAndBalance(Node? Current){
        while(Current is not null){
            Node Left=Current.Left!;
            Node Right=Current.Right!;
            // 内側の枝が高い場合は二重回転する。同じ高さなら一重回転で決定する。
            if(Left.Height>Right.Height+1){
                if(Left.Right!.Height>Left.Left!.Height){ this.Rotate(Left,PromoteRight:true); }
                Current=this.Rotate(Current,PromoteRight:false);
            }
            else if(Right.Height>Left.Height+1){
                if(Right.Left!.Height>Right.Right!.Height){ this.Rotate(Right,PromoteRight:false); }
                Current=this.Rotate(Current,PromoteRight:true);
            }
            else { RefitBranch(Current); }
            Current=Current.Parent;
        }
    }

    private Node Rotate(Node Branch,bool PromoteRight){
        Node Promoted=(PromoteRight?Branch.Right:Branch.Left)!;
        Node Inner=(PromoteRight?Promoted.Left:Promoted.Right)!;
        this.ReplaceSubtree(Branch,Promoted);
        if(PromoteRight){
            Branch.Right=Inner;
            Promoted.Left=Branch;
        }
        else {
            Branch.Left=Inner;
            Promoted.Right=Branch;
        }
        Branch.Parent=Promoted;
        Inner.Parent=Branch;
        RefitBranch(Branch);
        RefitBranch(Promoted);
        return Promoted;
    }

    private static void RefitBranch(Node Branch){
        Node Left=Branch.Left!;
        Node Right=Branch.Right!;
        Branch.Bounds=Combine(Left.Fat,Right.Fat);
        Branch.Fat=Branch.Bounds;
        Branch.MinimumStableId=Math.Min(Left.MinimumStableId,Right.MinimumStableId);
        Branch.Height=1+Math.Max(Left.Height,Right.Height);
    }

    private static PhysicsAabb Combine(in PhysicsAabb Left,in PhysicsAabb Right)=>new(
        new Logical.Vector3(Min(Left.Min.R,Right.Min.R),Min(Left.Min.U,Right.Min.U),Min(Left.Min.F,Right.Min.F)),
        new Logical.Vector3(Max(Left.Max.R,Right.Max.R),Max(Left.Max.U,Right.Max.U),Max(Left.Max.F,Right.Max.F)));

    private static LogicalScalar SurfaceArea(in PhysicsAabb Bounds){
        if(LogicalScalar.TrySubtract(Bounds.Max.R,Bounds.Min.R,out var R)
            &&LogicalScalar.TrySubtract(Bounds.Max.U,Bounds.Min.U,out var U)
            &&LogicalScalar.TrySubtract(Bounds.Max.F,Bounds.Min.F,out var F)
            &&LogicalScalar.TryMultiply(R,U,out var RU)
            &&LogicalScalar.TryMultiply(R,F,out var RF)
            &&LogicalScalar.TryMultiply(U,F,out var UF)
            &&LogicalScalar.TryAdd(RU,RF,out var Sum)
            &&LogicalScalar.TryAdd(Sum,UF,out Sum)
            &&LogicalScalar.TryMultiply(2,Sum,out var Area)){ return Area; }
        // 面積は挿入先を選ぶための指標。検索に使う境界は Combine が座標ごとに保持する。
        return LogicalScalar.MaxValue;
    }
    private static LogicalScalar Min(LogicalScalar Left,LogicalScalar Right)=>Left<Right?Left:Right;
    private static LogicalScalar Max(LogicalScalar Left,LogicalScalar Right)=>Left>Right?Left:Right;
}
