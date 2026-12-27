using System.Numerics;
namespace CSharpGameEngine.Rendering.Pipeline;
/// <summary>
/// 発光する三角形を、物ごとに最大 16 個の長方形の明かりに変える。同じ平面でつながる三角形は 1 つの面にまとめ、明かりの面積の合計を元の面積に合わせる。
/// 並べ替えや乱数を使わず、元の番号の順にたどるので、同じメッシュからは常に同じ結果になる。
/// </summary>
public static class EmissivePatchBuilder {
    private const float MinimumAreaSquareMeters=1e-8f;
    /// <summary>同じ面とみなす、向きの差の余弦（約 2.6 度）。</summary>
    private const float SameFaceCosine=0.999f;
    /// <summary>囲む長方形のうち、面がこの割合を満たさなければ分ける。細い枠の明かりが、穴の真ん中に置かれるのを防ぐ。</summary>
    private const float MinimumFill=0.5f;
    /// <summary>向きの平均がこれより短い集まり（閉じた形など）は、一番大きい三角形の向きを使う。</summary>
    private const float MinimumMeanForward=0.05f;
    public static IReadOnlyList<EmissivePatch> Build(EmissivePatchBuildInput Input){
        ArgumentNullException.ThrowIfNull(Input);
        Validate(Input);
        Vector3 EmissiveNits=Input.EmissiveNits*Input.EmissiveTextureLuminanceScale;
        if(EmissiveNits.X<=0f&&EmissiveNits.Y<=0f&&EmissiveNits.Z<=0f){
            return [];
        }
        List<EmissiveTriangle>Triangles=[];
        for(var Index=0;Index<Input.Indices.Count;Index+=3){
            Vector3 A=Vector3.Transform(Input.Positions[(int)Input.Indices[Index]],Input.ObjectWorld);
            Vector3 B=Vector3.Transform(Input.Positions[(int)Input.Indices[Index+1]],Input.ObjectWorld);
            Vector3 C=Vector3.Transform(Input.Positions[(int)Input.Indices[Index+2]],Input.ObjectWorld);
            Vector3 Cross=Vector3.Cross(B-A,C-A);
            float DoubleArea=Cross.Length();
            if(DoubleArea<=MinimumAreaSquareMeters*2f){
                continue;
            }
            Triangles.Add(new EmissiveTriangle(Index,A,B,C,Cross/DoubleArea,DoubleArea*0.5f));
        }
        if(Triangles.Count==0){
            return [];
        }
        Shape Shape=new([..Triangles],FindFaces(Input,Triangles));
        List<Cluster>Clusters=[new(Shape,[..Enumerable.Range(0,Triangles.Count)])];
        // まず違う面どうしを分け、次に長方形から大きく外れた面を分ける。どちらも、ずれの大きい順。
        while(Clusters.Count<Input.MaxPatches){
            var Worst=-1;
            for(var Index=0;Index<Clusters.Count;Index++){
                var Candidate=Clusters[Index];
                if(Candidate.Error<=0f){ continue; }
                if(Worst<0||Candidate.IsMixed&&!Clusters[Worst].IsMixed
                    ||Candidate.IsMixed==Clusters[Worst].IsMixed&&Candidate.Error>Clusters[Worst].Error){ Worst=Index; }
            }
            if(Worst<0){ break; }
            if(Clusters[Worst].TrySplit(out var First,out var Second)){
                Clusters[Worst]=First;
                Clusters.Insert(Worst+1,Second);
            }else{
                Clusters[Worst].Error=0f;
            }
        }
        float PeakNits=MathF.Max(EmissiveNits.X,MathF.Max(EmissiveNits.Y,EmissiveNits.Z));
        Vector3 LinearRgb=EmissiveNits/PeakNits;
        return Clusters.ConvertAll(Cluster=>Cluster.ToPatch(LinearRgb,PeakNits));
    }
    /// <summary>
    /// 三角形ごとに、属する面の番号を返す。頂点の番号ではなく位置で辺を比べるので、面や UV の境目で頂点が分かれていてもつながる。
    /// 向きは、たどり始めた三角形と比べる。隣どうしで比べると、細かく分けた曲面が全部つながってしまう。
    /// </summary>
    private static int[]FindFaces(EmissivePatchBuildInput Input,List<EmissiveTriangle>Triangles){
        var Corners=new int[Triangles.Count*3];
        Dictionary<Vector3,int>Places=new(Input.Positions.Count);
        for(var Index=0;Index<Corners.Length;Index++){
            var Position=Input.Positions[(int)Input.Indices[Triangles[Index/3].FirstIndex+Index%3]];
            if(!Places.TryGetValue(Position,out Corners[Index])){ Places.Add(Position,Corners[Index]=Places.Count); }
        }
        // 辺ごとの、三角形の辺の並び。Next が次の辺を指す。
        Dictionary<ulong,int>Edges=new(Corners.Length);
        var Next=new int[Corners.Length];
        for(var Index=0;Index<Corners.Length;Index++){
            var Edge=EdgeOf(Index);
            Next[Index]=Edges.GetValueOrDefault(Edge,-1);
            Edges[Edge]=Index;
        }
        var Faces=new int[Triangles.Count];
        Array.Fill(Faces,-1);
        Stack<int>Waiting=[];
        var Count=0;
        for(var Seed=0;Seed<Faces.Length;Seed++){
            if(Faces[Seed]>=0){ continue; }
            Faces[Seed]=Count;
            Waiting.Push(Seed);
            while(Waiting.TryPop(out var Triangle)){
                for(var Side=0;Side<3;Side++){
                    for(var Edge=Edges[EdgeOf(Triangle*3+Side)];Edge>=0;Edge=Next[Edge]){
                        if(Faces[Edge/3]>=0||Vector3.Dot(Triangles[Edge/3].Forward,Triangles[Seed].Forward)<SameFaceCosine){ continue; }
                        Faces[Edge/3]=Count;
                        Waiting.Push(Edge/3);
                    }
                }
            }
            Count++;
        }
        return Faces;
        // 奇数を掛けても 1 対 1 のまま。2 つの番号を並べただけでは、表の中で同じ場所に集まり、とても遅くなる。
        ulong EdgeOf(int Index){
            var (From,To)=(Corners[Index],Corners[Index-Index%3+(Index+1)%3]);
            return unchecked((((ulong)Math.Min(From,To)<<32)|(uint)Math.Max(From,To))*0x9E3779B97F4A7C15UL);
        }
    }
    private static void Validate(EmissivePatchBuildInput Input){
        if(Input.MaxPatches<1||Input.MaxPatches>16){
            throw new ArgumentOutOfRangeException(nameof(Input.MaxPatches),
                "An object may produce between one and sixteen emissive patches.");
        }
        if(Input.Indices.Count%3!=0){
            throw new ArgumentException("Emissive patch geometry must be a triangle list.",nameof(Input));
        }
        if(!float.IsFinite(Input.EmissiveTextureLuminanceScale)
            ||Input.EmissiveTextureLuminanceScale<0f){
            throw new ArgumentOutOfRangeException(nameof(Input.EmissiveTextureLuminanceScale));
        }
        if(!IsFiniteNonNegative(Input.EmissiveNits)){
            throw new ArgumentOutOfRangeException(nameof(Input.EmissiveNits));
        }
        for(var Index=0;Index<Input.Indices.Count;Index++){
            if(Input.Indices[Index]>=Input.Positions.Count){
                throw new ArgumentOutOfRangeException(nameof(Input.Indices));
            }
        }
    }
    private static bool IsFiniteNonNegative(Vector3 Value)=>
        float.IsFinite(Value.X)&&float.IsFinite(Value.Y)&&float.IsFinite(Value.Z)
        &&Value.X>=0f&&Value.Y>=0f&&Value.Z>=0f;
    private readonly record struct EmissiveTriangle(
        int FirstIndex,
        Vector3 A,
        Vector3 B,
        Vector3 C,
        Vector3 Forward,
        float Area) {
        public Vector3 Centroid=>(this.A+this.B+this.C)/3f;
    }
    /// <summary>三角形と、属する面の番号。面ごとの向きと場所の平均は、面を割らずに分けるために使う。</summary>
    private sealed class Shape {
        internal readonly EmissiveTriangle[]Triangles;
        internal readonly int[]Faces;
        internal readonly (Vector3 Forward,Vector3 Center)[]FaceMeans;
        internal Shape(EmissiveTriangle[]Triangles,int[]Faces){
            (this.Triangles,this.Faces)=(Triangles,Faces);
            this.FaceMeans=new (Vector3,Vector3)[Faces.Max()+1];
            var Areas=new float[this.FaceMeans.Length];
            for(var Index=0;Index<Triangles.Length;Index++){
                ref readonly var Triangle=ref Triangles[Index];
                ref var Mean=ref this.FaceMeans[Faces[Index]];
                Mean.Forward+=Triangle.Forward*Triangle.Area;
                Mean.Center+=Triangle.Centroid*Triangle.Area;
                Areas[Faces[Index]]+=Triangle.Area;
            }
            for(var Index=0;Index<Areas.Length;Index++){ this.FaceMeans[Index]=(this.FaceMeans[Index].Forward/Areas[Index],this.FaceMeans[Index].Center/Areas[Index]); }
        }
    }
    /// <summary>1 つの明かりになる三角形の集まり。</summary>
    private sealed class Cluster {
        private readonly Shape Shape;
        private readonly int[]Members;
        private readonly Vector3 Center,Forward,Right,Up;
        private readonly float Area,Width,Height;
        internal Cluster(Shape Shape,int[]Members){
            (this.Shape,this.Members)=(Shape,Members);
            var (Triangles,Faces)=(Shape.Triangles,Shape.Faces);
            Vector3 NormalSum=Vector3.Zero,CenterSum=Vector3.Zero;
            var Largest=Triangles[Members[0]];
            foreach(var Member in Members){
                ref readonly var Triangle=ref Triangles[Member];
                this.Area+=Triangle.Area;
                NormalSum+=Triangle.Forward*Triangle.Area;
                CenterSum+=Triangle.Centroid*Triangle.Area;
                this.IsMixed|=Faces[Member]!=Faces[Members[0]];
                if(Triangle.Area>Largest.Area){ Largest=Triangle; }
            }
            this.Center=CenterSum/this.Area;
            if(NormalSum.Length()>this.Area*MinimumMeanForward){ this.Forward=Vector3.Normalize(NormalSum); }else{ this.Forward=Largest.Forward; }
            // 四角い面なら、一番大きい三角形の辺のどれかが面の辺と平行になる。囲む長方形が最も小さくなる辺に合わせる。
            var Smallest=float.PositiveInfinity;
            foreach(var Edge in new[]{ Largest.B-Largest.A,Largest.C-Largest.B,Largest.A-Largest.C }){
                var Along=Edge-this.Forward*Vector3.Dot(Edge,this.Forward);
                if(Along.LengthSquared()<=Edge.LengthSquared()*1e-6f){ continue; }
                Along=Vector3.Normalize(Along);
                var Across=Vector3.Normalize(Vector3.Cross(this.Forward,Along));
                var (Width,Height)=(this.Extent(Along),this.Extent(Across));
                // 同じ大きさなら先の辺を使う。丸めの違いで向きが変わらないようにする。
                if(Width*Height>=Smallest*0.9999f){ continue; }
                Smallest=Width*Height;
                (this.Right,this.Up,this.Width,this.Height)=(Along,Across,Width,Height);
            }
            if(this.IsMixed){
                foreach(var Member in Members){
                    ref readonly var Triangle=ref Triangles[Member];
                    this.Error+=Triangle.Area*((Triangle.Centroid-this.Center).LengthSquared()+this.Area*(1f-Vector3.Dot(Triangle.Forward,this.Forward)));
                }
            }else if(Members.Length>1&&this.Area<Smallest*MinimumFill){
                this.Error=Smallest-this.Area;
            }
        }
        /// <summary>違う面が混ざっているか。</summary>
        internal bool IsMixed { get; }
        /// <summary>1 つの長方形で表したときのずれ。0 なら分けない。</summary>
        internal float Error { get;set; }
        private float Extent(Vector3 Axis){
            var (Minimum,Maximum)=(float.PositiveInfinity,float.NegativeInfinity);
            foreach(var Member in this.Members){
                ref readonly var Triangle=ref this.Shape.Triangles[Member];
                var (A,B,C)=(Vector3.Dot(Triangle.A-this.Center,Axis),Vector3.Dot(Triangle.B-this.Center,Axis),Vector3.Dot(Triangle.C-this.Center,Axis));
                Minimum=MathF.Min(Minimum,MathF.Min(A,MathF.Min(B,C)));
                Maximum=MathF.Max(Maximum,MathF.Max(A,MathF.Max(B,C)));
            }
            return Maximum-Minimum;
        }
        /// <summary>向きか場所のうち、一番ばらついている軸の平均で 2 つに分ける。混ざった集まりでは、1 つの面を割らない。</summary>
        internal bool TrySplit(out Cluster First,out Cluster Second){
            (First,Second)=(this,this);
            // 場所は、集まりの面積の平方根を 1 とする長さで測り、向きと比べる。
            var Scale=1f/MathF.Sqrt(this.Area);
            Vector3 ForwardSum=Vector3.Zero,ForwardSquares=Vector3.Zero,PlaceSum=Vector3.Zero,PlaceSquares=Vector3.Zero;
            foreach(var Member in this.Members){
                var (Forward,Place)=this.MeansOf(Member,Scale);
                var Weight=this.Shape.Triangles[Member].Area/this.Area;
                ForwardSum+=Forward*Weight;
                ForwardSquares+=Forward*Forward*Weight;
                PlaceSum+=Place*Weight;
                PlaceSquares+=Place*Place*Weight;
            }
            ForwardSquares-=ForwardSum*ForwardSum;
            PlaceSquares-=PlaceSum*PlaceSum;
            var (Axis,Largest,Middle)=(-1,1e-8f,0f);
            for(var Candidate=0;Candidate<3;Candidate++){
                if(ForwardSquares[Candidate]>Largest){ (Axis,Largest,Middle)=(Candidate,ForwardSquares[Candidate],ForwardSum[Candidate]); }
            }
            for(var Candidate=0;Candidate<3;Candidate++){
                if(PlaceSquares[Candidate]>Largest){ (Axis,Largest,Middle)=(Candidate+3,PlaceSquares[Candidate],PlaceSum[Candidate]); }
            }
            if(Axis<0){ return false; }
            List<int>Low=[],High=[];
            foreach(var Member in this.Members){
                var (Forward,Place)=this.MeansOf(Member,Scale);
                float Value;
                if(Axis<3){ Value=Forward[Axis]; }else{ Value=Place[Axis-3]; }
                if(Value<Middle){ Low.Add(Member); }else{ High.Add(Member); }
            }
            if(Low.Count==0||High.Count==0){ return false; }
            (First,Second)=(new(this.Shape,[..Low]),new(this.Shape,[..High]));
            return true;
        }
        /// <summary>分ける単位の向きと場所。違う面が混ざっていれば面、1 つの面なら三角形を単位にする。</summary>
        private (Vector3 Forward,Vector3 Place)MeansOf(int Member,float Scale){
            if(this.IsMixed){
                var (Forward,Center)=this.Shape.FaceMeans[this.Shape.Faces[Member]];
                return (Forward,(Center-this.Center)*Scale);
            }
            ref readonly var Triangle=ref this.Shape.Triangles[Member];
            return (Triangle.Forward,(Triangle.Centroid-this.Center)*Scale);
        }
        /// <summary>囲む長方形の縦横の比を保ち、面積を元の三角形の合計に合わせる。</summary>
        internal EmissivePatch ToPatch(Vector3 LinearRgb,float LuminanceNits){
            var Fit=MathF.Sqrt(this.Area/(this.Width*this.Height));
            return new(this.Center,this.Forward,this.Right,this.Up,LinearRgb,LuminanceNits,this.Width*Fit,this.Height*Fit,this.Members.Length);
        }
    }
}
