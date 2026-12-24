using System.Numerics;
namespace CSharpGameEngine.Runtime.Physics;
/// <summary>
/// 点の集まりを包む凸の形を作る。点は 1/16384 m の升目に丸め、面の表裏は整数で厳密に判定するので、薄い形や同じ平面に並ぶ点でも、閉じた形になる。
/// 点が多いときは、多くの向きで一番外にある点だけを使う（当たりの計算を軽くするため）。
/// </summary>
internal static class ConvexHull {
    /// <summary>1 m あたりの升目の数。</summary>
    internal const long Grid=16384;
    private const int Directions=64;
    private const float Reach=1_000_000f;
    internal readonly record struct Cell(long R,long U,long F) {
        internal Logical.Vector3 ToPoint()=>new(LogicalScalar.FromRatio(this.R,Grid),LogicalScalar.FromRatio(this.U,Grid),LogicalScalar.FromRatio(this.F,Grid));
        public static Cell operator-(Cell Left,Cell Right)=>new(Left.R-Right.R,Left.U-Right.U,Left.F-Right.F);
    }
    private readonly record struct Face(int A,int B,int C);
    internal static Cell ToCell(Vector3 Point)=>new((long)MathF.Round(Point.X*Grid),(long)MathF.Round(Point.Y*Grid),(long)MathF.Round(Point.Z*Grid));
    /// <summary>体積のある形にならないとき（点が足りない、全部が 1 つの平面にある）と、範囲を超えた点があるときは false。三角形は外から見て、エンジンの表の回り方で並ぶ。</summary>
    internal static bool TryBuild(IReadOnlyList<Vector3>Points,out Cell[]Vertices,out int[]Indices){
        Vertices=[];
        Indices=[];
        if(Points.Any(static Point=>!(MathF.Abs(Point.X)<Reach&&MathF.Abs(Point.Y)<Reach&&MathF.Abs(Point.Z)<Reach))){ return false; }
        var Cells=Choose(Points);
        if(!TryStart(Cells,out var Start)){ return false; }
        List<Face>Faces=[];
        var (A,B,C,D)=Start;
        // 4 点目が表側に来ないように、最初の面の向きをそろえる。
        if(Side(Cells,new(A,B,C),D)>0){ (B,C)=(C,B); }
        Faces.AddRange([new(A,B,C),new(A,D,B),new(B,D,C),new(C,D,A)]);
        HashSet<(int,int)>Edges=[];
        for(var Point=0;Point<Cells.Length;Point++){
            if(Point==A||Point==B||Point==C||Point==D||!Faces.Any(Face=>Side(Cells,Face,Point)>0)){ continue; }
            // 同じ平面にある面も取り除いて張り直す。こうすると、つぶれた三角形ができない。
            Edges.Clear();
            foreach(var Face in Faces){
                if(Side(Cells,Face,Point)<0){ continue; }
                foreach(var Edge in (ReadOnlySpan<(int,int)>)[(Face.A,Face.B),(Face.B,Face.C),(Face.C,Face.A)]){ Edges.Add(Edge); }
            }
            Faces.RemoveAll(Face=>Side(Cells,Face,Point)>=0);
            foreach(var (First,Second) in Edges.Where(Edge=>!Edges.Contains((Edge.Item2,Edge.Item1))).Order()){ Faces.Add(new(First,Second,Point)); }
        }
        var Numbers=new Dictionary<int,int>();
        List<Cell>Used=[];
        List<int>Order=[];
        foreach(var Face in Faces){
            foreach(var Corner in (ReadOnlySpan<int>)[Face.A,Face.B,Face.C]){
                if(!Numbers.TryGetValue(Corner,out var Number)){
                    Numbers.Add(Corner,Number=Used.Count);
                    Used.Add(Cells[Corner]);
                }
                Order.Add(Number);
            }
        }
        Vertices=[.. Used];
        Indices=[.. Order];
        return true;
    }
    private static Cell[]Choose(IReadOnlyList<Vector3>Points){
        var All=Points.Select(ToCell).Distinct().ToArray();
        if(All.Length<=Directions){ return All; }
        SortedSet<int>Chosen=[];
        for(var Index=0;Index<Directions;Index++){
            // 球の上にほぼ均等に並ぶ向き。
            var Height=1f-(2f*Index+1f)/Directions;
            var (Sine,Cosine)=MathF.SinCos(Index*2.3999632f);
            var Ring=MathF.Sqrt(1f-Height*Height);
            Chosen.Add(Furthest(All,new(Ring*Cosine,Height,Ring*Sine)));
        }
        // 箱の形の角と、軸に沿った端は、必ず入れる。
        for(var Index=0;Index<27;Index++){
            Vector3 Axis=new(Index%3-1,Index/3%3-1,Index/9-1);
            if(Axis!=Vector3.Zero){ Chosen.Add(Furthest(All,Axis)); }
        }
        return [.. Chosen.Select(Index=>All[Index])];
    }
    private static int Furthest(Cell[]Cells,Vector3 Direction){
        var Best=0;
        var Distance=float.NegativeInfinity;
        for(var Index=0;Index<Cells.Length;Index++){
            var Along=Cells[Index].R*Direction.X+Cells[Index].U*Direction.Y+Cells[Index].F*Direction.Z;
            if(Along>Distance){
                Distance=Along;
                Best=Index;
            }
        }
        return Best;
    }
    private static bool TryStart(Cell[]Cells,out (int A,int B,int C,int D)Start){
        Start=default;
        if(Cells.Length<4){ return false; }
        var B=MaximumOf(Cells,Point=>Square(Point-Cells[0]));
        var C=MaximumOf(Cells,Point=>Square(Cross(Cells[B]-Cells[0],Point-Cells[0])));
        if(Square(Cross(Cells[B]-Cells[0],Cells[C]-Cells[0]))==0){ return false; }
        var D=MaximumOf(Cells,Point=>Int128.Abs(Dot(Cross(Cells[B]-Cells[0],Cells[C]-Cells[0]),Point-Cells[0])));
        Start=(0,B,C,D);
        return Side(Cells,new(0,B,C),D)!=0;
    }
    private static int MaximumOf(Cell[]Cells,Func<Cell,Int128>Value){
        var Best=0;
        var Largest=Value(Cells[0]);
        for(var Index=1;Index<Cells.Length;Index++){
            var Current=Value(Cells[Index]);
            if(Current>Largest){
                Largest=Current;
                Best=Index;
            }
        }
        return Best;
    }
    /// <summary>点が面の表側にあれば正、面の平面の上なら 0。</summary>
    private static int Side(Cell[]Cells,Face Face,int Point)=>
        Int128.Sign(Dot(Cross(Cells[Face.B]-Cells[Face.A],Cells[Face.C]-Cells[Face.A]),Cells[Point]-Cells[Face.A]));
    private static (Int128 R,Int128 U,Int128 F)Cross(Cell Left,Cell Right)=>(
        (Int128)Left.U*Right.F-(Int128)Left.F*Right.U,(Int128)Left.F*Right.R-(Int128)Left.R*Right.F,(Int128)Left.R*Right.U-(Int128)Left.U*Right.R);
    private static Int128 Dot((Int128 R,Int128 U,Int128 F)Left,Cell Right)=>Left.R*Right.R+Left.U*Right.U+Left.F*Right.F;
    private static Int128 Square(Cell Value)=>(Int128)Value.R*Value.R+(Int128)Value.U*Value.U+(Int128)Value.F*Value.F;
    private static Int128 Square((Int128 R,Int128 U,Int128 F)Value)=>Value.R*Value.R+Value.U*Value.U+Value.F*Value.F;
}
