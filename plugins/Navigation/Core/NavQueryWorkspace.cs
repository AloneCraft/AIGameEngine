namespace AIGameEngine.Navigation;

/// <summary>
/// <see cref="NavMesh.TryFindRoute(Logical.Vector3,Logical.Vector3,NavQueryWorkspace,out NavRoute)"/> で再利用する A* 探索ワークスペース。
/// 世代スタンプ方式により、毎探索時の配列再確保および全ノード <c>Array.Fill</c> を不要にする。
/// </summary>
public sealed class NavQueryWorkspace {
    internal long[]Cost=[];
    internal int[]Parent=[];
    internal int[]ParentPortal=[];
    internal long[]PositionX=[];
    internal long[]PositionZ=[];
    internal uint[]SeenStamp=[];
    internal uint[]ClosedStamp=[];
    internal readonly List<int>Corridor=[];
    internal readonly List<int>Gates=[];
    internal readonly NavMinHeap Open=new();
    private uint Generation;

    internal uint Begin(int PolygonCount){
        if(this.Cost.Length<PolygonCount){
            var Size=Math.Max(PolygonCount,Math.Max(64,this.Cost.Length*2));
            this.Cost=new long[Size];
            this.Parent=new int[Size];
            this.ParentPortal=new int[Size];
            this.PositionX=new long[Size];
            this.PositionZ=new long[Size];
            this.SeenStamp=new uint[Size];
            this.ClosedStamp=new uint[Size];
            this.Generation=0;
        }
        this.Generation++;
        if(this.Generation==0){
            Array.Clear(this.SeenStamp);
            Array.Clear(this.ClosedStamp);
            this.Generation=1;
        }
        this.Open.Clear();
        this.Corridor.Clear();
        this.Gates.Clear();
        return this.Generation;
    }

    /// <summary>(費用, 多角形の番号)の小さい順に取り出す二分ヒープ。費用が同じなら番号の小さい方が先で、順序は決定的。</summary>
    internal sealed class NavMinHeap {
        private long[]Keys=new long[64];
        private int[]Values=new int[64];
        private int Count;

        public void Clear()=>this.Count=0;

        public void Push(long Key,int Value){
            if(this.Count==this.Keys.Length){
                Array.Resize(ref this.Keys,this.Count*2);
                Array.Resize(ref this.Values,this.Count*2);
            }
            var Index=this.Count++;
            while(Index>0){
                var Parent=(Index-1)/2;
                if(!Less(Key,Value,this.Keys[Parent],this.Values[Parent])){ break; }
                this.Keys[Index]=this.Keys[Parent];
                this.Values[Index]=this.Values[Parent];
                Index=Parent;
            }
            this.Keys[Index]=Key;
            this.Values[Index]=Value;
        }

        public bool TryPop(out int Value){
            Value=-1;
            if(this.Count==0){ return false; }
            Value=this.Values[0];
            var Key=this.Keys[--this.Count];
            var Last=this.Values[this.Count];
            var Index=0;
            while(true){
                var Child=Index*2+1;
                if(Child>=this.Count){ break; }
                if(Child+1<this.Count&&Less(this.Keys[Child+1],this.Values[Child+1],this.Keys[Child],this.Values[Child])){ Child++; }
                if(!Less(this.Keys[Child],this.Values[Child],Key,Last)){ break; }
                this.Keys[Index]=this.Keys[Child];
                this.Values[Index]=this.Values[Child];
                Index=Child;
            }
            if(this.Count>0){
                this.Keys[Index]=Key;
                this.Values[Index]=Last;
            }
            return true;
        }

        private static bool Less(long KeyA,int ValueA,long KeyB,int ValueB)=>KeyA<KeyB||(KeyA==KeyB&&ValueA<ValueB);
    }
}
