using System.Numerics;
namespace CSharpGameEngine.Runtime.Deformable;
/// <summary>
/// 面の点を減らして、計算用の粗い面を作る。短い辺から順に、片方の点をもう片方へまとめる。
/// 残る点は元の点のままなので、骨の付き方をそのまま使える。
/// </summary>
internal sealed class CoarseMesh {
    /// <summary>面の縁の点は、縁の曲がりがこれより小さい場合だけ、まとめる（約 45 度の余弦）。角を残すためである。</summary>
    private const float Straight=0.7f;
    /// <summary>まとめた後の三角形の向きが、前とこれより違うなら、まとめない。</summary>
    private const float Turned=0.3f;
    /// <summary>細長すぎる三角形は作らない（正三角形が 1）。</summary>
    private const float Thinnest=0.15f;
    /// <summary>残した点の、元の番号。</summary>
    internal readonly int[]Kept;
    /// <summary>残した点の番号で表した三角形。</summary>
    internal readonly int[]Triangles;
    /// <summary>元の点ごとの、まとめられた先の点（残した点の番号）。</summary>
    internal readonly int[]Representative;
    private readonly Vector3[]Rest;
    private readonly bool[]Pinned;
    private readonly int[]Corners;
    private readonly bool[]Dead;
    private readonly List<int>[]Around;
    private readonly int[]Into;
    private readonly PriorityQueue<(int From,int To),(float Length,int From,int To)>Queue=new();
    /// <param name="Pinned">骨に付けたままの点。付け根の範囲が変わらないように、付けていない点へはまとめない。</param>
    /// <param name="Target">残す点の数の目安。形を壊さずに減らせない場合は、これより多く残る。</param>
    internal CoarseMesh(Vector3[]Rest,int[]Triangles,bool[]Pinned,int Target){
        this.Rest=Rest;
        this.Pinned=Pinned;
        this.Corners=[.. Triangles];
        this.Dead=new bool[Triangles.Length/3];
        this.Around=new List<int>[Rest.Length];
        this.Into=new int[Rest.Length];
        for(var Point=0;Point<Rest.Length;Point++){ this.Around[Point]=[];this.Into[Point]=Point; }
        for(var Triangle=0;Triangle<this.Dead.Length;Triangle++){
            for(var Corner=0;Corner<3;Corner++){ this.Around[this.Corners[Triangle*3+Corner]].Add(Triangle); }
        }
        for(var Point=0;Point<Rest.Length;Point++){ this.Offer(Point); }
        var Alive=Rest.Length;
        while(Alive>Target&&this.Queue.TryDequeue(out var Edge,out _)){
            if(!this.Allowed(Edge.From,Edge.To)){ continue; }
            this.Collapse(Edge.From,Edge.To);
            Alive--;
        }
        var Index=new int[Rest.Length];
        List<int>Kept=[];
        for(var Point=0;Point<Rest.Length;Point++){
            if(this.Into[Point]!=Point){ continue; }
            Index[Point]=Kept.Count;
            Kept.Add(Point);
        }
        this.Kept=[.. Kept];
        this.Representative=new int[Rest.Length];
        for(var Point=0;Point<Rest.Length;Point++){
            var Root=Point;
            while(this.Into[Root]!=Root){ Root=this.Into[Root]; }
            this.Representative[Point]=Index[Root];
        }
        List<int>Result=[];
        for(var Triangle=0;Triangle<this.Dead.Length;Triangle++){
            if(this.Dead[Triangle]){ continue; }
            for(var Corner=0;Corner<3;Corner++){ Result.Add(Index[this.Corners[Triangle*3+Corner]]); }
        }
        this.Triangles=[.. Result];
    }
    private bool Has(int Triangle,int Point)=>this.Corners[Triangle*3]==Point||this.Corners[Triangle*3+1]==Point||this.Corners[Triangle*3+2]==Point;
    private IEnumerable<int>Neighbours(int Point){
        HashSet<int>Seen=[];
        foreach(var Triangle in this.Around[Point]){
            for(var Corner=0;Corner<3;Corner++){
                var Other=this.Corners[Triangle*3+Corner];
                if(Other!=Point&&Seen.Add(Other)){ yield return Other; }
            }
        }
    }
    private int Shared(int A,int B){
        var Count=0;
        foreach(var Triangle in this.Around[A]){
            if(this.Has(Triangle,B)){ Count++; }
        }
        return Count;
    }
    private void Offer(int Point){
        foreach(var Other in this.Neighbours(Point)){
            var Length=Vector3.Distance(this.Rest[Point],this.Rest[Other]);
            // 同じ長さは番号で順を決めて、いつも同じ粗い面にする。
            this.Queue.Enqueue((Point,Other),(Length,Point,Other));
        }
    }
    private bool Allowed(int From,int To){
        if(this.Into[From]!=From||this.Into[To]!=To){ return false; }
        if(this.Pinned[From]&&!this.Pinned[To]){ return false; }
        var Shared=this.Shared(From,To);
        if(Shared is 0 or >2){ return false; }
        // 両方の点の隣で共通なものは、辺を挟む三角形の頂点だけ。ほかにあると、面がつぶれる。
        var Mine=this.Neighbours(From).ToHashSet();
        var Common=this.Neighbours(To).Count(Mine.Contains);
        if(Common!=Shared){ return false; }
        List<int>Border=[.. Mine.Where(Other=>this.Shared(From,Other)==1)];
        if(Border.Count>0){
            if(Border.Count!=2||Shared!=1){ return false; }
            var In=this.Rest[From]-this.Rest[Border[0]];
            var Out=this.Rest[Border[1]]-this.Rest[From];
            var Scale=In.Length()*Out.Length();
            if(Scale<1e-12f||Vector3.Dot(In,Out)/Scale<Straight){ return false; }
        }
        var Remaining=0;
        foreach(var Triangle in this.Around[From]){
            if(this.Has(Triangle,To)){ continue; }
            Remaining++;
            var A=this.Corners[Triangle*3];var B=this.Corners[Triangle*3+1];var C=this.Corners[Triangle*3+2];
            var Before=Vector3.Cross(this.Rest[B]-this.Rest[A],this.Rest[C]-this.Rest[A]);
            var Pa=this.Rest[A==From?To:A];var Pb=this.Rest[B==From?To:B];var Pc=this.Rest[C==From?To:C];
            var After=Vector3.Cross(Pb-Pa,Pc-Pa);
            var Sizes=Before.Length()*After.Length();
            if(Sizes<1e-14f||Vector3.Dot(Before,After)/Sizes<Turned){ return false; }
            var Lengths=Vector3.DistanceSquared(Pa,Pb)+Vector3.DistanceSquared(Pb,Pc)+Vector3.DistanceSquared(Pc,Pa);
            if(After.Length()*2f*MathF.Sqrt(3f)<Thinnest*Lengths){ return false; }
        }
        // 面が 1 枚も残らない小さな部品は、そのままにする。
        return Remaining>0||this.Around[To].Count>Shared;
    }
    private void Collapse(int From,int To){
        foreach(var Triangle in this.Around[From].ToArray()){
            if(this.Has(Triangle,To)){
                this.Dead[Triangle]=true;
                for(var Corner=0;Corner<3;Corner++){
                    var Point=this.Corners[Triangle*3+Corner];
                    if(Point!=From){ this.Around[Point].Remove(Triangle); }
                }
                continue;
            }
            for(var Corner=0;Corner<3;Corner++){
                if(this.Corners[Triangle*3+Corner]==From){ this.Corners[Triangle*3+Corner]=To; }
            }
            this.Around[To].Add(Triangle);
        }
        this.Around[From].Clear();
        this.Into[From]=To;
        this.Offer(To);
        foreach(var Other in this.Neighbours(To)){ this.Offer(Other); }
    }
}
