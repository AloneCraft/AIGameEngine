using System.Numerics;
namespace CSharpGameEngine.Runtime.Deformable;
/// <summary>
/// 布の面が自分や他の面を通り抜けないようにする。刻みの始めは交わっていないことを前提に、刻みの終わりも交わらないように直す。
/// まず、厚みより近づいた点と三角形、辺と辺を、始めにいた側へ押し戻す。次に、刻みの間の動きを連続して調べ、
/// それでも通り抜ける組の点は、組でそろえた動き（互いにはぶつからない）にし、だめなら重なり方が変わらない場所へ戻す。
/// </summary>
internal sealed class SurfaceContacts {
    private const int Passes=2;
    /// <summary>組でそろえた動きを試す回数。その後は、戻す先へ戻す。</summary>
    private const int Shared=3;
    /// <summary>これより多くのマスにまたがる物は、マスに入れず、全部と比べる。</summary>
    private const int LargestSpan=64;
    private const int Buckets=1<<14;
    /// <summary>同じ面とみなす距離（m）。</summary>
    private const float Touching=1e-5f;
    private readonly record struct Pair(int A,int B,int C,int D,float Thickness,bool Edges);
    /// <summary>候補を探す処理を分ける数。端末のコアの数によらず同じにして、組の並びを変えない。</summary>
    private const int Chunks=16;
    /// <summary>分けて探す処理が使う作業場所。</summary>
    private sealed class Finder(int Items){
        internal readonly List<int>Near=[];
        internal readonly int[]Seen=new int[Items];
        internal int Stamp;
        internal readonly List<Pair>Pairs=[];
    }
    private readonly Finder[]Finders;
    /// <summary>三角形の面の向き（長さ 1）と、辺の中点と半分の長さ。候補を早く捨てるのに使う。</summary>
    private readonly Vector3[]Faces;
    private readonly (Vector3 Middle,float Half)[]Balls;
    private readonly Vector3[]Rest;
    private readonly int[]Triangles;
    private readonly int[]Edges;
    private readonly bool[]Movable;
    private readonly float[]Thickness;
    private readonly int[]Group;
    private readonly bool[]SelfContact;
    /// <summary>組を作り直さずに済む、点の動ける幅（m）。</summary>
    private readonly float Slack;
    private readonly float Cell;
    private readonly float Thickest;
    /// <summary>組を作った時の点の場所と、そこから動いてよい距離。</summary>
    private readonly Vector3[]Anchor;
    private readonly float[]Range;
    private readonly Vector3[]Low;
    private readonly Vector3[]High;
    private readonly List<Pair>Pairs=[];
    /// <summary>マスごとの、最初の物の番号。違うマスが同じ所になっても、囲みの比較で捨てる。</summary>
    private readonly int[]Head=new int[Buckets];
    private readonly List<(int Item,int Next)>Chain=[];
    private readonly List<int>Large=[];
    private readonly (Vector3 Low,Vector3 High)[]Boxes;
    private bool Built;
    private readonly bool[]Changed;
    private readonly bool[]Changing;
    /// <param name="Rest">点の元の場所。元から厚みより近い組は、その近さを保つ。</param>
    /// <param name="Movable">動かしてよい点。</param>
    /// <param name="Group">点が属する部品。</param>
    /// <param name="SelfContact">部品ごとの、同じ部品の中で当てるか。違う部品の間は、いつも当てる。</param>
    internal SurfaceContacts(Vector3[]Rest,int[]Triangles,int[]Edges,bool[]Movable,float[]Thickness,int[]Group,bool[]SelfContact){
        this.Rest=Rest;
        this.Triangles=Triangles;
        this.Edges=Edges;
        this.Movable=Movable;
        this.Thickness=Thickness;
        this.Group=Group;
        this.SelfContact=SelfContact;
        var Sum=0f;
        for(var Edge=0;Edge<Edges.Length;Edge+=2){ Sum+=Vector3.Distance(Rest[Edges[Edge]],Rest[Edges[Edge+1]]); }
        var Mean=Edges.Length>0?Sum/(Edges.Length/2):0.02f;
        this.Thickest=Thickness.Length>0?Thickness.Max():0f;
        this.Slack=MathF.Max(MathF.Max(this.Thickest,Mean*0.3f),0.002f);
        this.Cell=MathF.Max(Mean*1.5f,this.Thickest+this.Slack);
        this.Anchor=new Vector3[Rest.Length];
        this.Range=new float[Rest.Length];
        this.Low=new Vector3[Rest.Length];
        this.High=new Vector3[Rest.Length];
        this.Changed=new bool[Rest.Length];
        this.Changing=new bool[Rest.Length];
        this.Boxes=new (Vector3,Vector3)[Math.Max(Triangles.Length/3,Edges.Length/2)];
        Array.Fill(this.Boxes,(new Vector3(float.MaxValue),new Vector3(float.MinValue)));
        this.Faces=new Vector3[Triangles.Length/3];
        this.Balls=new (Vector3,float)[Edges.Length/2];
        this.Finders=[.. Enumerable.Range(0,Chunks).Select(_=>new Finder(this.Boxes.Length))];
    }
    /// <summary>直した回数。通り抜けを止めるために、点の動きを捨てた刻みの数。</summary>
    internal int Stops { get;private set; }
    /// <param name="Start">刻みの始めの場所。交わっていないとみなす。</param>
    /// <param name="Position">刻みの終わりの場所。通り抜けが起きないように直す。</param>
    /// <param name="Fallback">そろえた動きでも通り抜ける点を戻す先。重なり方が始めと変わらない場所にする。省くと始めの場所。</param>
    internal void Resolve(ReadOnlySpan<Vector3>Start,Span<Vector3>Position,ReadOnlySpan<Vector3>Fallback=default){
        if(!this.Built||this.Left(Start,Position)){ this.Build(Start,Position); }
        for(var Pass=0;Pass<Passes;Pass++){
            foreach(var Pair in this.Pairs){
                if(Pair.Edges){ this.PushEdges(in Pair,Start,Position); } else { this.PushPoint(in Pair,Start,Position); }
            }
        }
        this.Stop(Start,Position,Fallback.IsEmpty?Start:Fallback);
    }
    /// <summary>組を作った時から、組の外の物が近づけるほど動いた点があるか。全体がそろって動く分は、距離を変えないので除く。</summary>
    private bool Left(ReadOnlySpan<Vector3>Start,ReadOnlySpan<Vector3>Position){
        var Common=Vector3.Zero;
        for(var Point=0;Point<Position.Length;Point++){ Common+=Start[Point]-this.Anchor[Point]; }
        Common/=Math.Max(Position.Length,1);
        var Drift=Vector3.Zero;
        for(var Point=0;Point<Position.Length;Point++){ Drift+=Position[Point]-this.Anchor[Point]; }
        Drift/=Math.Max(Position.Length,1);
        for(var Point=0;Point<Position.Length;Point++){
            var Range=this.Range[Point];
            var Squared=Range*Range;
            if(Vector3.DistanceSquared(Start[Point]-Common,this.Anchor[Point])>Squared||Vector3.DistanceSquared(Position[Point]-Drift,this.Anchor[Point])>Squared){ return true; }
        }
        return false;
    }
    private void Build(ReadOnlySpan<Vector3>Start,ReadOnlySpan<Vector3>Position){
        this.Built=true;
        // 点は Anchor から Range の中にいる限り、組を作り直さない。組は、この動きで厚みまで近づける物だけでよい。
        var Step=Vector3.Zero;
        for(var Point=0;Point<Position.Length;Point++){ Step+=Position[Point]-Start[Point]; }
        Step/=Math.Max(Position.Length,1);
        for(var Point=0;Point<Position.Length;Point++){
            var Range=Vector3.Distance(Start[Point],Position[Point]-Step)+this.Slack*0.5f;
            this.Anchor[Point]=Start[Point];
            this.Range[Point]=Range;
            this.Low[Point]=Start[Point]-new Vector3(Range);
            this.High[Point]=Start[Point]+new Vector3(Range);
        }
        this.Pairs.Clear();
        var Reach=new Vector3(this.Thickest);
        // 点と三角形。
        this.Clear();
        for(var Triangle=0;Triangle<this.Triangles.Length/3;Triangle++){
            var A=this.Triangles[Triangle*3];var B=this.Triangles[Triangle*3+1];var C=this.Triangles[Triangle*3+2];
            this.Insert(Triangle,Vector3.Min(this.Low[A],Vector3.Min(this.Low[B],this.Low[C]))-Reach,Vector3.Max(this.High[A],Vector3.Max(this.High[B],this.High[C]))+Reach);
            var Face=Vector3.Cross(Start[B]-Start[A],Start[C]-Start[A]);
            var Area=Face.Length();
            this.Faces[Triangle]=Area>1e-12f?Face/Area:Vector3.Zero;
        }
        this.Spread(Start,false);
        // 辺と辺。
        this.Clear();
        for(var Edge=0;Edge<this.Edges.Length/2;Edge++){
            var A=this.Edges[Edge*2];var B=this.Edges[Edge*2+1];
            this.Insert(Edge,Vector3.Min(this.Low[A],this.Low[B])-Reach,Vector3.Max(this.High[A],this.High[B])+Reach);
            this.Balls[Edge]=((Start[A]+Start[B])*0.5f,Vector3.Distance(Start[A],Start[B])*0.5f);
        }
        this.Spread(Start,true);
    }
    /// <summary>候補を探す処理を分けて動かし、分けた順につなぐ。</summary>
    private void Spread(ReadOnlySpan<Vector3>Start,bool Edges){
        var Count=Edges?this.Edges.Length/2:this.Rest.Length;
        if(Count<256){
            var Only=this.Finders[0];
            Only.Pairs.Clear();
            this.Search(Only,Start,Edges,0,Count);
            this.Pairs.AddRange(Only.Pairs);
            return;
        }
        var Shared=System.Buffers.ArrayPool<Vector3>.Shared.Rent(Start.Length);
        Start.CopyTo(Shared);
        var Length=Start.Length;
        Parallel.For(0,Chunks,Chunk=>{
            var Finder=this.Finders[Chunk];
            Finder.Pairs.Clear();
            this.Search(Finder,Shared.AsSpan(0,Length),Edges,(int)((long)Count*Chunk/Chunks),(int)((long)Count*(Chunk+1)/Chunks));
        });
        System.Buffers.ArrayPool<Vector3>.Shared.Return(Shared);
        foreach(var Finder in this.Finders){ this.Pairs.AddRange(Finder.Pairs); }
    }
    private void Search(Finder Finder,ReadOnlySpan<Vector3>Start,bool Edges,int From,int To){
        for(var Item=From;Item<To;Item++){
            if(Edges){ this.SearchEdge(Finder,Start,Item); } else { this.SearchPoint(Finder,Start,Item); }
        }
    }
    private void SearchPoint(Finder Finder,ReadOnlySpan<Vector3>Start,int Point){
        this.Query(Finder,this.Low[Point],this.High[Point]);
        foreach(var Triangle in Finder.Near){
            var A=this.Triangles[Triangle*3];var B=this.Triangles[Triangle*3+1];var C=this.Triangles[Triangle*3+2];
            if(Point==A||Point==B||Point==C){ continue; }
            var Limit=this.Thickest+this.Range[Point]+MathF.Max(this.Range[A],MathF.Max(this.Range[B],this.Range[C]));
            // 面までの距離は、三角形までの距離より長くならない。
            if(MathF.Abs(Vector3.Dot(Start[Point]-Start[A],this.Faces[Triangle]))>Limit||!this.Wants(Point,A,B,C)){ continue; }
            var Close=Nearest.OnTriangle(Start[Point],Start[A],Start[B],Start[C]);
            if(Vector3.DistanceSquared(Start[Point],Start[A]*Close.X+Start[B]*Close.Y+Start[C]*Close.Z)>Limit*Limit){ continue; }
            var Weight=Nearest.OnTriangle(this.Rest[Point],this.Rest[A],this.Rest[B],this.Rest[C]);
            var Apart=Vector3.Distance(this.Rest[Point],this.Rest[A]*Weight.X+this.Rest[B]*Weight.Y+this.Rest[C]*Weight.Z);
            var Gap=this.Gap(Point,A,Apart);
            if(Gap>0f){ Finder.Pairs.Add(new(Point,A,B,C,Gap,false)); }
        }
    }
    private void SearchEdge(Finder Finder,ReadOnlySpan<Vector3>Start,int Edge){
        var A=this.Edges[Edge*2];var B=this.Edges[Edge*2+1];
        this.Query(Finder,Vector3.Min(this.Low[A],this.Low[B]),Vector3.Max(this.High[A],this.High[B]));
        var (Middle,Half)=this.Balls[Edge];
        var Own=this.Thickest+MathF.Max(this.Range[A],this.Range[B]);
        foreach(var Other in Finder.Near){
            if(Other<=Edge){ continue; }
            var C=this.Edges[Other*2];var D=this.Edges[Other*2+1];
            var Limit=Own+MathF.Max(this.Range[C],this.Range[D]);
            var (OtherMiddle,OtherHalf)=this.Balls[Other];
            var Around=Limit+Half+OtherHalf;
            if(Vector3.DistanceSquared(Middle,OtherMiddle)>Around*Around||A==C||A==D||B==C||B==D||!this.Wants(A,C,D,B)){ continue; }
            var (U,V)=Nearest.OnSegments(Start[A],Start[B],Start[C],Start[D]);
            if(Vector3.DistanceSquared(Vector3.Lerp(Start[A],Start[B],U),Vector3.Lerp(Start[C],Start[D],V))>Limit*Limit){ continue; }
            var (S,T)=Nearest.OnSegments(this.Rest[A],this.Rest[B],this.Rest[C],this.Rest[D]);
            var Apart=Vector3.Distance(Vector3.Lerp(this.Rest[A],this.Rest[B],S),Vector3.Lerp(this.Rest[C],this.Rest[D],T));
            var Gap=this.Gap(A,C,Apart);
            if(Gap>0f){ Finder.Pairs.Add(new(A,B,C,D,Gap,true)); }
        }
    }
    private bool Wants(int A,int B,int C,int D){
        if(!this.Movable[A]&&!this.Movable[B]&&!this.Movable[C]&&!this.Movable[D]){ return false; }
        return this.Group[A]!=this.Group[B]||this.SelfContact[this.Group[A]];
    }
    /// <summary>組の保つ距離。0 なら当てない。元から重なっている組は当てない。</summary>
    private float Gap(int A,int B,float Apart){
        var Wanted=MathF.Max(this.Thickness[A],this.Thickness[B]);
        return Apart<Touching*10f?0f:MathF.Min(Wanted,Apart*0.8f);
    }
    private void Clear(){
        Array.Fill(this.Boxes,(new Vector3(float.MaxValue),new Vector3(float.MinValue)));
        Array.Fill(this.Head,-1);
        this.Chain.Clear();
        this.Large.Clear();
    }
    private (int X0,int Y0,int Z0,int X1,int Y1,int Z1) Cells(Vector3 Low,Vector3 High){
        var Scale=1f/this.Cell;
        return ((int)MathF.Floor(Low.X*Scale),(int)MathF.Floor(Low.Y*Scale),(int)MathF.Floor(Low.Z*Scale),
            (int)MathF.Floor(High.X*Scale),(int)MathF.Floor(High.Y*Scale),(int)MathF.Floor(High.Z*Scale));
    }
    private static int Bucket(int X,int Y,int Z)=>unchecked(X*73856093^Y*19349663^Z*83492791)&(Buckets-1);
    private void Insert(int Item,Vector3 Low,Vector3 High){
        this.Boxes[Item]=(Low,High);
        var (X0,Y0,Z0,X1,Y1,Z1)=this.Cells(Low,High);
        if((long)(X1-X0+1)*(Y1-Y0+1)*(Z1-Z0+1)>LargestSpan){
            this.Large.Add(Item);
            return;
        }
        for(var X=X0;X<=X1;X++){
            for(var Y=Y0;Y<=Y1;Y++){
                for(var Z=Z0;Z<=Z1;Z++){
                    var Bucket=SurfaceContacts.Bucket(X,Y,Z);
                    this.Chain.Add((Item,this.Head[Bucket]));
                    this.Head[Bucket]=this.Chain.Count-1;
                }
            }
        }
    }
    /// <summary>囲みが重なる物を <see cref="Finder.Near"/> に集める。</summary>
    private void Query(Finder Finder,Vector3 Low,Vector3 High){
        Finder.Near.Clear();
        Finder.Stamp++;
        var (X0,Y0,Z0,X1,Y1,Z1)=this.Cells(Low,High);
        if((long)(X1-X0+1)*(Y1-Y0+1)*(Z1-Z0+1)>LargestSpan*8){
            for(var Item=0;Item<this.Boxes.Length;Item++){ this.Take(Finder,Item,Low,High); }
            return;
        }
        for(var X=X0;X<=X1;X++){
            for(var Y=Y0;Y<=Y1;Y++){
                for(var Z=Z0;Z<=Z1;Z++){
                    for(var Link=this.Head[Bucket(X,Y,Z)];Link>=0;Link=this.Chain[Link].Next){
                        var Item=this.Chain[Link].Item;
                        if(Finder.Seen[Item]==Finder.Stamp){ continue; }
                        Finder.Seen[Item]=Finder.Stamp;
                        this.Take(Finder,Item,Low,High);
                    }
                }
            }
        }
        foreach(var Item in this.Large){ this.Take(Finder,Item,Low,High); }
    }
    private void Take(Finder Finder,int Item,Vector3 Low,Vector3 High){
        var (OtherLow,OtherHigh)=this.Boxes[Item];
        // まとめて比べて、3 軸とも重なる物だけを残す。
        if(Vector3.Min(High,OtherHigh)==Vector3.Max(Vector3.Min(High,OtherHigh),Vector3.Max(Low,OtherLow))){ Finder.Near.Add(Item); }
    }
    private void PushPoint(in Pair Pair,ReadOnlySpan<Vector3>Start,Span<Vector3>Position){
        var (P,A,B,C)=(Pair.A,Pair.B,Pair.C,Pair.D);
        var Gap=Pair.Thickness;
        var Weight=Nearest.OnTriangle(Position[P],Position[A],Position[B],Position[C]);
        var Away=Position[P]-(Position[A]*Weight.X+Position[B]*Weight.Y+Position[C]*Weight.Z);
        // 始めの距離より大きく動いていなければ、厚みより離れた組は通り抜けていない。
        if(Away.LengthSquared()>Gap*Gap){
            if(Beyond(Away.LengthSquared(),Gap,PointReach(Position[P]-Start[P],Position[A]-Start[A],Position[B]-Start[B],Position[C]-Start[C]))){ return; }
        }
        var First=Nearest.OnTriangle(Start[P],Start[A],Start[B],Start[C]);
        var Normal=Start[P]-(Start[A]*First.X+Start[B]*First.Y+Start[C]*First.Z);
        var Length=Normal.Length();
        if(Length<Touching){ return; }
        Normal/=Length;
        var Side=Vector3.Dot(Away,Normal);
        // 三角形の横へ回った点は、通り抜けではない。
        if(Side>=Gap||(Away-Normal*Side).LengthSquared()>Gap*Gap){ return; }
        var Own=this.Movable[P]?1f:0f;
        var Wa=this.Movable[A]?Weight.X:0f;
        var Wb=this.Movable[B]?Weight.Y:0f;
        var Wc=this.Movable[C]?Weight.Z:0f;
        var Total=Own+Wa*Wa+Wb*Wb+Wc*Wc;
        if(Total<1e-8f){ return; }
        var Push=Normal*((Gap-Side)/Total);
        Position[P]+=Push*Own;
        Position[A]-=Push*Wa;
        Position[B]-=Push*Wb;
        Position[C]-=Push*Wc;
    }
    private void PushEdges(in Pair Pair,ReadOnlySpan<Vector3>Start,Span<Vector3>Position){
        var (A,B,C,D)=(Pair.A,Pair.B,Pair.C,Pair.D);
        var Gap=Pair.Thickness;
        var (S,T)=Nearest.OnSegments(Position[A],Position[B],Position[C],Position[D]);
        var Away=Vector3.Lerp(Position[A],Position[B],S)-Vector3.Lerp(Position[C],Position[D],T);
        if(Away.LengthSquared()>Gap*Gap){
            if(Beyond(Away.LengthSquared(),Gap,EdgeReach(Position[A]-Start[A],Position[B]-Start[B],Position[C]-Start[C],Position[D]-Start[D]))){ return; }
        }
        var (FirstS,FirstT)=Nearest.OnSegments(Start[A],Start[B],Start[C],Start[D]);
        var Normal=Vector3.Lerp(Start[A],Start[B],FirstS)-Vector3.Lerp(Start[C],Start[D],FirstT);
        var Length=Normal.Length();
        if(Length<Touching){ return; }
        Normal/=Length;
        var Side=Vector3.Dot(Away,Normal);
        if(Side>=Gap||(Away-Normal*Side).LengthSquared()>Gap*Gap){ return; }
        var Wa=this.Movable[A]?1f-S:0f;
        var Wb=this.Movable[B]?S:0f;
        var Wc=this.Movable[C]?1f-T:0f;
        var Wd=this.Movable[D]?T:0f;
        var Total=Wa*Wa+Wb*Wb+Wc*Wc+Wd*Wd;
        if(Total<1e-8f){ return; }
        var Push=Normal*((Gap-Side)/Total);
        Position[A]+=Push*Wa;
        Position[B]+=Push*Wb;
        Position[C]-=Push*Wc;
        Position[D]-=Push*Wd;
    }
    /// <summary>刻みの間の動きで通り抜ける組を見つけ、その点の動きを直す。通り抜ける組がなくなるまで繰り返す。</summary>
    private void Stop(ReadOnlySpan<Vector3>Start,Span<Vector3>Position,ReadOnlySpan<Vector3>Fallback){
        Array.Fill(this.Changed,true);
        var Stopped=false;
        for(var Round=0;;Round++){
            var Any=false;
            Array.Clear(this.Changing);
            foreach(var Pair in this.Pairs){
                var (A,B,C,D)=(Pair.A,Pair.B,Pair.C,Pair.D);
                if(!this.Changed[A]&&!this.Changed[B]&&!this.Changed[C]&&!this.Changed[D]){ continue; }
                if(!Hits(in Pair,Start,Position)){ continue; }
                Stopped=true;
                var Mean=(Position[A]-Start[A]+(Position[B]-Start[B])+(Position[C]-Start[C])+(Position[D]-Start[D]))*0.25f;
                foreach(var Point in (ReadOnlySpan<int>)[A,B,C,D]){
                    if(!this.Movable[Point]){ continue; }
                    var Next=Round<Shared?Start[Point]+Mean:Fallback[Point];
                    if(Next==Position[Point]){ continue; }
                    Position[Point]=Next;
                    this.Changing[Point]=true;
                    Any=true;
                }
            }
            if(!Any){ break; }
            this.Changing.CopyTo(this.Changed,0);
        }
        if(Stopped){ this.Stops++; }
    }
    private static bool Hits(in Pair Pair,ReadOnlySpan<Vector3>Start,ReadOnlySpan<Vector3>Position){
        var (A,B,C,D)=(Pair.A,Pair.B,Pair.C,Pair.D);
        var MoveA=Position[A]-Start[A];var MoveB=Position[B]-Start[B];var MoveC=Position[C]-Start[C];var MoveD=Position[D]-Start[D];
        var Reach=Pair.Edges?EdgeReach(MoveA,MoveB,MoveC,MoveD):PointReach(MoveA,MoveB,MoveC,MoveD);
        if(Reach<=0f){ return false; }
        var Before=Distance(in Pair,Start[A],Start[B],Start[C],Start[D]);
        // 始めの距離より、組の中の動きの差が小さければ、触れることはない。
        if(Before>Reach+Touching){ return false; }
        var After=Distance(in Pair,Position[A],Position[B],Position[C],Position[D]);
        if(After<MathF.Min(Pair.Thickness*0.1f,Before*0.5f)){ return true; }
        // 4 点が同じ面に乗る時刻を求め、その時に触れているかを調べる。辺どうしは、辺の向きと、間のずれで作る面。
        var (U0,U1)=Pair.Edges?(Start[B]-Start[A],MoveB-MoveA):(Start[C]-Start[B],MoveC-MoveB);
        var (V0,V1)=Pair.Edges?(Start[D]-Start[C],MoveD-MoveC):(Start[D]-Start[B],MoveD-MoveB);
        var (W0,W1)=Pair.Edges?(Start[C]-Start[A],MoveC-MoveA):(Start[A]-Start[B],MoveA-MoveB);
        Span<float>Times=stackalloc float[3];
        var Count=Coplanar.Times(U0,U1,V0,V1,W0,W1,Times);
        for(var Index=0;Index<Count;Index++){
            var T=Times[Index];
            if(Distance(in Pair,Start[A]+MoveA*T,Start[B]+MoveB*T,Start[C]+MoveC*T,Start[D]+MoveD*T)<Touching){ return true; }
        }
        return false;
    }
    /// <summary>刻みの間に、点と三角形の距離が変わる最大の値の 2 乗の平方根。全体がそろって動く分は、距離を変えない。</summary>
    private static float PointReach(Vector3 P,Vector3 A,Vector3 B,Vector3 C)=>
        MathF.Sqrt(MathF.Max(Vector3.DistanceSquared(P,A),MathF.Max(Vector3.DistanceSquared(P,B),Vector3.DistanceSquared(P,C))));
    private static float EdgeReach(Vector3 A,Vector3 B,Vector3 C,Vector3 D)=>
        MathF.Sqrt(MathF.Max(MathF.Max(Vector3.DistanceSquared(A,C),Vector3.DistanceSquared(A,D)),MathF.Max(Vector3.DistanceSquared(B,C),Vector3.DistanceSquared(B,D))));
    private static bool Beyond(float Squared,float Gap,float Reach)=>Squared>(Gap+Reach)*(Gap+Reach);
    private static float Distance(in Pair Pair,Vector3 A,Vector3 B,Vector3 C,Vector3 D){
        if(Pair.Edges){
            var (S,T)=Nearest.OnSegments(A,B,C,D);
            return Vector3.Distance(Vector3.Lerp(A,B,S),Vector3.Lerp(C,D,T));
        }
        var Weight=Nearest.OnTriangle(A,B,C,D);
        return Vector3.Distance(A,B*Weight.X+C*Weight.Y+D*Weight.Z);
    }
}
