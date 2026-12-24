using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Entities.Tests;

public sealed class PhysicsBroadphaseSpec {
    [Fact]
    public void TreeStaysBalancedAndReturnsTheBruteForceMatchesInStableOrder(){
        var Tree=new DeterministicAabbTree();
        var BoundsById=new SortedDictionary<ulong,PhysicsAabb>();
        for(ulong Id=1;Id<=256;Id++){
            var Box=At((int)Id*4,0,0);
            Assert.True(Tree.Upsert(Id,Box));
            BoundsById.Add(Id,Box);
        }
        VerifyTree(Tree,BoundsById);

        var World=new PhysicsAabb(new(LogicalScalar.MinValue,-3,-3),new(LogicalScalar.MaxValue,3,3));
        var Edge=new PhysicsAabb(new(LogicalScalar.MaxValue-2,-1,-1),new(LogicalScalar.MaxValue,1,1));
        Assert.True(Tree.Upsert(512,Edge));
        BoundsById.Add(512,Edge);
        VerifyQuery(Tree,BoundsById,World);
        VerifyQuery(Tree,BoundsById,Edge);

        var Random=new Random(192);
        for(int Iteration=0;Iteration<512;Iteration++){
            ulong Id=(ulong)Random.Next(1,321);
            if(Iteration%3==0){
                Assert.Equal(BoundsById.Remove(Id),Tree.Remove(Id));
            }
            else {
                var Box=At(Random.Next(-40,1064),Random.Next(-4,5),Random.Next(-4,5));
                bool Changed=!BoundsById.TryGetValue(Id,out var Existing)||Existing!=Box;
                Assert.Equal(Changed,Tree.Upsert(Id,Box));
                BoundsById[Id]=Box;
            }
            VerifyQuery(Tree,BoundsById,At(Random.Next(-41,1065),Random.Next(-5,6),Random.Next(-5,6)));
            if(Iteration%16==0){ VerifyTree(Tree,BoundsById); }
        }
        VerifyTree(Tree,BoundsById);
        VerifyQuery(Tree,BoundsById,World);
        foreach(ulong Id in BoundsById.Keys){ Assert.True(Tree.Remove(Id)); }
        BoundsById.Clear();
        VerifyTree(Tree,BoundsById);
        VerifyQuery(Tree,BoundsById,World);
        Assert.True(Tree.Upsert(7,Edge));
        BoundsById.Add(7,Edge);
        VerifyTree(Tree,BoundsById);
        VerifyQuery(Tree,BoundsById,Edge);
    }

    [Fact]
    public void SmallMovesKeepTheShapeAndStayExact(){
        var Tree=new DeterministicAabbTree();
        var BoundsById=new SortedDictionary<ulong,PhysicsAabb>();
        for(ulong Id=1;Id<=64;Id++){
            BoundsById.Add(Id,At((int)Id*4,0,0));
            Tree.Upsert(Id,BoundsById[Id]);
        }
        //初めて動いた葉は入れ直すので、形を変えずには動かせない
        Assert.False(Tree.TryMove(1,At(5,0,0)));
        Assert.False(Tree.TryMove(999,At(5,0,0)));
        for(ulong Id=1;Id<=64;Id++){
            BoundsById[Id]=At((int)Id*4+1,0,0);
            Tree.Upsert(Id,BoundsById[Id]);
        }
        VerifyTree(Tree,BoundsById);
        //先回りの余裕の中なら、葉の正確な箱だけが変わる
        List<PhysicsDebugTreeNode>Before=[];
        Tree.CollectDebugNodes(Before,int.MaxValue);
        for(ulong Id=1;Id<=64;Id++){
            BoundsById[Id]=At((int)Id*4+2,0,0);
            Assert.True(Tree.TryMove(Id,BoundsById[Id]));
        }
        List<PhysicsDebugTreeNode>After=[];
        Tree.CollectDebugNodes(After,int.MaxValue);
        Assert.Equal(Before.Where(static Node=>!Node.IsLeaf),After.Where(static Node=>!Node.IsLeaf));
        VerifyTree(Tree,BoundsById);
        for(var R=0;R<=270;R+=3){ VerifyQuery(Tree,BoundsById,At(R,0,0)); }
    }

    [Fact]
    public void RandomMovesNearAndAtTheLimitsStayExact(){
        for(var Seed=0;Seed<200;Seed++){
            var Random=new Random(Seed);
            var Tree=new DeterministicAabbTree();
            var BoundsById=new SortedDictionary<ulong,PhysicsAabb>();
            for(var Step=0;Step<400;Step++){
                var Id=(ulong)Random.Next(1,40);
                if(Random.Next(10)==0){
                    Assert.Equal(BoundsById.Remove(Id),Tree.Remove(Id));
                    continue;
                }
                PhysicsAabb Box;
                if(BoundsById.TryGetValue(Id,out var Old)&&Random.Next(3)!=0){
                    //少しだけ動かす。端では止まる
                    Box=new(new(Nudge(Old.Min.R,Old.Max.R,Random,out var MaxR),Old.Min.U,Old.Min.F),new(MaxR,Old.Max.U,Old.Max.F));
                }else{
                    var (MinR,MaxR)=Range(Random);
                    var (MinU,MaxU)=Range(Random);
                    var (MinF,MaxF)=Range(Random);
                    Box=new(new(MinR,MinU,MinF),new(MaxR,MaxU,MaxF));
                }
                if(Tree.TryMove(Id,Box)){ Assert.True(BoundsById.ContainsKey(Id)); }else{ Tree.Upsert(Id,Box); }
                BoundsById[Id]=Box;
                var (QueryMin,QueryMax)=Range(Random);
                VerifyQuery(Tree,BoundsById,new(new(QueryMin,QueryMin,QueryMin),new(QueryMax,QueryMax,QueryMax)));
                VerifyQuery(Tree,BoundsById,Box);
                if(Step%20==0){ VerifyTree(Tree,BoundsById); }
            }
        }

        static LogicalScalar Nudge(LogicalScalar Min,LogicalScalar Max,Random Random,out LogicalScalar Moved){
            LogicalScalar Delta=Random.Next(-3,4);
            if(LogicalScalar.TryAdd(Min,Delta,out var Low)&&LogicalScalar.TryAdd(Max,Delta,out Moved)){ return Low; }
            Moved=Max;
            return Min;
        }

        static (LogicalScalar Min,LogicalScalar Max) Range(Random Random){
            switch(Random.Next(8)){
                case 0: return (LogicalScalar.MinValue,LogicalScalar.MinValue+Random.Next(1,9));
                case 1: return (LogicalScalar.MaxValue-Random.Next(1,9),LogicalScalar.MaxValue);
                case 2: return (LogicalScalar.MinValue,LogicalScalar.MaxValue);
                default:
                    LogicalScalar Center=Random.Next(-60,61);
                    return (Center-Random.Next(0,4),Center+Random.Next(0,4));
            }
        }
    }

    [Fact]
    public void TeleportedLeavesDoNotKeepHugeBoxes(){
        var Tree=new DeterministicAabbTree();
        //遠くに置いてある物を呼び出す（使い回し、復活など）
        for(ulong Id=1;Id<=256;Id++){ Tree.Upsert(Id,At((int)Id*4,-100000,0)); }
        for(ulong Id=1;Id<=256;Id++){ Tree.Upsert(Id,At((int)Id*4,0,0)); }
        List<PhysicsDebugTreeNode>Nodes=[];
        Tree.CollectDebugNodes(Nodes,int.MaxValue);
        var Root=Nodes[0].Bounds;
        Assert.True(Root.Max.U-Root.Min.U<=(LogicalScalar)32,$"根の箱の高さ {Root.Max.U-Root.Min.U}");
    }

    private static PhysicsAabb At(int R,int U,int F)=>new(new(R-1,U-1,F-1),new(R+1,U+1,F+1));

    private static void VerifyQuery(DeterministicAabbTree Tree,SortedDictionary<ulong,PhysicsAabb> BoundsById,in PhysicsAabb Query){
        List<ulong> Actual=[ulong.MaxValue];
        var Volume=Query;
        var Expected=BoundsById.Where(Pair=>Volume.Intersects(Pair.Value)).Select(Pair=>Pair.Key).ToArray();
        Assert.Equal(Expected.Length,Tree.Query(Query,Actual));
        Assert.Equal(ulong.MaxValue,Actual[0]);
        Assert.Equal(Expected,Actual.Skip(1));
    }

    private static void VerifyTree(DeterministicAabbTree Tree,SortedDictionary<ulong,PhysicsAabb> BoundsById){
        List<PhysicsDebugTreeNode> Nodes=[];
        Tree.CollectDebugNodes(Nodes,int.MaxValue);
        Assert.Equal(BoundsById.Count,Tree.Count);
        if(BoundsById.Count==0){
            Assert.Empty(Nodes);
            return;
        }
        int Index=0;
        var Seen=new HashSet<ulong>();
        Visit(0);
        Assert.Equal(Nodes.Count,Index);
        Assert.Equal(BoundsById.Count,Seen.Count);

        (int Height,PhysicsAabb Bounds) Visit(int Depth){
            var Node=Nodes[Index++];
            Assert.Equal(Depth,Node.Depth);
            if(Node.IsLeaf){
                Assert.True(Seen.Add(Node.StableId));
                Assert.Equal(BoundsById[Node.StableId],Node.Bounds);
                return (0,Node.Bounds);
            }
            var Left=Visit(Depth+1);
            var Right=Visit(Depth+1);
            Assert.InRange(Left.Height-Right.Height,-1,1);
            Assert.True(Node.Bounds.Contains(Left.Bounds));
            Assert.True(Node.Bounds.Contains(Right.Bounds));
            return (Math.Max(Left.Height,Right.Height)+1,Node.Bounds);
        }
    }
}
