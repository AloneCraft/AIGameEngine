using System.Numerics;
namespace CSharpGameEngine.Rendering;
/// <summary>多角形の計算。座標は画素で、下が正。</summary>
internal static class UiPolygon {
    private const float Tolerance=1e-3f;
    /// <summary>重なった角を除き、時計回りにそろえる。面にならなければ空。</summary>
    internal static Vector2[]Clean(ReadOnlySpan<Vector2>Points){
        var Result=new List<Vector2>(Points.Length);
        foreach(var Point in Points){
            if(Result.Count==0||Vector2.DistanceSquared(Result[^1],Point)>Tolerance*Tolerance){ Result.Add(Point); }
        }
        while(Result.Count>1&&Vector2.DistanceSquared(Result[^1],Result[0])<=Tolerance*Tolerance){ Result.RemoveAt(Result.Count-1); }
        if(Result.Count<3){ return []; }
        if(AreaOf(Result)<0f){ Result.Reverse(); }
        return [.. Result];
    }
    /// <summary>下が正の座標で、時計回りなら正になる、面積の 2 倍。</summary>
    private static float AreaOf(IReadOnlyList<Vector2>Points){
        var Result=0f;
        for(var Index=0;Index<Points.Count;Index++){ Result+=Cross(Points[Index],Points[(Index+1)%Points.Count]); }
        return Result;
    }
    internal static float Cross(Vector2 Left,Vector2 Right)=>Left.X*Right.Y-Left.Y*Right.X;
    /// <summary>角ごとの、辺から外へ 1 離れるための向き。とがった角では、伸びすぎないように切る。</summary>
    internal static Vector2[]OutwardsOf(Vector2[]Points){
        const float Longest=3f;
        var Result=new Vector2[Points.Length];
        for(var Index=0;Index<Points.Length;Index++){
            var Before=Outward(Points[Index]-Points[(Index+Points.Length-1)%Points.Length]);
            var After=Outward(Points[(Index+1)%Points.Length]-Points[Index]);
            var Both=(Before+After)/Math.Max(1f+Vector2.Dot(Before,After),Tolerance);
            var Length=Both.Length();
            if(Length>Longest){ Both*=Longest/Length; }
            Result[Index]=Both;
        }
        return Result;
        static Vector2 Outward(Vector2 Edge)=>Vector2.Normalize(new Vector2(Edge.Y,-Edge.X));
    }
    /// <summary>角を <paramref name="Length"/> だけ外へ動かす。負なら内へ動かす。</summary>
    internal static Vector2[]Grow(Vector2[]Points,Vector2[]Outwards,float Length){
        var Result=new Vector2[Points.Length];
        for(var Index=0;Index<Points.Length;Index++){ Result[Index]=Points[Index]+Outwards[Index]*Length; }
        return Result;
    }
    /// <summary>三角形に分ける。返すのは角の番号で、3 つで 1 つの三角形になる。辺が交わっていて分けられない時は、最初の角から扇の形に分ける。</summary>
    internal static List<int>Split(Vector2[]Points){
        var Result=new List<int>((Points.Length-2)*3);
        var Left=Enumerable.Range(0,Points.Length).ToList();
        while(Left.Count>3){
            var Ear=Left.FindIndex(Item=>IsEar(Points,Left,Left.IndexOf(Item)));
            if(Ear<0){
                for(var Index=1;Index+1<Left.Count;Index++){ Result.AddRange([Left[0],Left[Index],Left[Index+1]]); }
                return Result;
            }
            Result.AddRange([Left[(Ear+Left.Count-1)%Left.Count],Left[Ear],Left[(Ear+1)%Left.Count]]);
            Left.RemoveAt(Ear);
        }
        Result.AddRange(Left);
        return Result;
    }
    private static bool IsEar(Vector2[]Points,List<int>Left,int At){
        var A=Points[Left[(At+Left.Count-1)%Left.Count]];
        var B=Points[Left[At]];
        var C=Points[Left[(At+1)%Left.Count]];
        if(Cross(B-A,C-B)<=0f){ return false; }
        foreach(var Index in Left){
            var Point=Points[Index];
            if(Point==A||Point==B||Point==C){ continue; }
            if(Cross(B-A,Point-A)>=0f&&Cross(C-B,Point-B)>=0f&&Cross(A-C,Point-C)>=0f){ return false; }
        }
        return true;
    }
}
