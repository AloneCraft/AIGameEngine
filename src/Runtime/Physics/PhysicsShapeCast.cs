using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Runtime.Physics;

/// <summary>形を動かして最初に触れる所。<see cref="Time"/> は移動量に掛ける倍率。<see cref="Normal"/> は相手の面から、動かした形へ向く。</summary>
internal readonly record struct PhysicsShapeCastHit(LogicalScalar Time,Logical.Vector3 Point,Logical.Vector3 Normal);

/// <summary>
/// 回さずに平行に動かした形が、止まっている形に触れる時刻を求める。
/// 球とカプセルは芯（点、線分）と半径、ほかは頂点の集まりとして扱い、2 つの芯の最短距離（GJK）の分だけ少しずつ進める。
/// 進む量は、2 つを隔てる平面から決めるので、触れる所を通り越さない。
/// </summary>
internal static class PhysicsShapeCast {
    private const int ClosestIterations=32;
    private const int AdvanceIterations=64;
    /// <summary>この隙間まで近づいたら、触れたとする。</summary>
    private static readonly LogicalScalar Touch=LogicalScalar.FromRatio(1,100_000);
    private static readonly LogicalScalar PointTolerance=LogicalScalar.FromRatio(1,1000);
    private static readonly LogicalScalar Converged=LogicalScalar.FromRatio(1,1_000_000);
    /// <summary>連続衝突判定で、かすっただけの相手を除くために、動く形を内側へ縮める幅の上限。</summary>
    internal static readonly LogicalScalar MaximumShrink=LogicalScalar.FromRatio(1,50);

    private enum CoreKind:byte { Point,Segment,Box,Vertices,Triangle }

    /// <summary>芯。座標は、動かす形の始まりの位置を原点にする。遠い場所でも、桁が落ちない。</summary>
    private struct Core {
        internal CoreKind Kind;
        internal Logical.Vector3 Center;
        internal Logical.Vector3 A;
        internal Logical.Vector3 B;
        internal Logical.Vector3 C;
        internal LogicalScalar Radius;
        internal LogicalQuaternion Rotation;
        /// <summary>箱とカプセルの、回す前の半分の大きさ。</summary>
        internal Logical.Vector3 Half;
        internal PhysicsShapeAsset? Asset;
        internal LogicalScalar Scale;

        internal readonly Logical.Vector3 Support(Logical.Vector3 Direction){
            switch(this.Kind){
                case CoreKind.Point:return this.Center;
                case CoreKind.Segment:
                    if(Logical.Vector3.Dot(this.A,Direction)>=LogicalScalar.Zero){ return this.Center+this.A; }
                    return this.Center-this.A;
                case CoreKind.Box:
                    var Result=this.Center;
                    Result+=Logical.Vector3.Dot(this.A,Direction)>=LogicalScalar.Zero?this.A:-this.A;
                    Result+=Logical.Vector3.Dot(this.B,Direction)>=LogicalScalar.Zero?this.B:-this.B;
                    Result+=Logical.Vector3.Dot(this.C,Direction)>=LogicalScalar.Zero?this.C:-this.C;
                    return Result;
                case CoreKind.Triangle:
                    var First=Logical.Vector3.Dot(this.A,Direction);
                    var Second=Logical.Vector3.Dot(this.B,Direction);
                    var Third=Logical.Vector3.Dot(this.C,Direction);
                    return First>=Second&&First>=Third?this.A:Second>=Third?this.B:this.C;
                default:
                    if(!this.Rotation.Conjugate().TryRotate(Direction,out var Local)){ throw new OverflowException(); }
                    var Vertex=this.Asset!.Support(Local);
                    if(this.Scale!=LogicalScalar.One){
                        var Middle=Midpoint(this.Asset.Bounds);
                        Vertex=Middle+(Vertex-Middle)*this.Scale;
                    }
                    if(!this.Rotation.TryRotate(Vertex,out var Rotated)){ throw new OverflowException(); }
                    return this.Center+Rotated;
            }
        }
    }

    /// <summary>2 つの芯の差の頂点。<see cref="W"/> が <see cref="A"/>（動く側）引く <see cref="B"/>（相手）。</summary>
    private struct Corner {
        internal Logical.Vector3 W;
        internal Logical.Vector3 B;
    }

    private struct Simplex {
        internal Corner C0;
        internal Corner C1;
        internal Corner C2;
        internal Corner C3;
        internal int Count;
        internal Corner this[int Index]{
            readonly get=>Index switch { 0=>this.C0,1=>this.C1,2=>this.C2,_=>this.C3 };
            set {
                switch(Index){
                    case 0:this.C0=value;break;
                    case 1:this.C1=value;break;
                    case 2:this.C2=value;break;
                    default:this.C3=value;break;
                }
            }
        }
    }

    /// <summary>
    /// <paramref name="Mover"/> を <paramref name="Translation"/> の <paramref name="Limit"/> 倍まで動かし、最初に触れる所を返す。
    /// </summary>
    /// <param name="Continuous">
    /// true は連続衝突判定。動く形を少し縮めても当たる相手だけを数え、床を滑る物や、置いたままの物を止めない。
    /// false は問い合わせ。始めから重なる相手は時刻 0、触れているだけの相手は近づく向きのときだけ当たる。
    /// </param>
    /// <param name="Triangles">三角形を集める作業領域。</param>
    internal static bool TryCast(in PhysicsCollisionShape Mover,Logical.Vector3 Translation,LogicalScalar Limit,in PhysicsCollisionShape Target,
        bool Continuous,List<int> Triangles,out PhysicsShapeCastHit Hit){
        Hit=default;
        var Found=false;
        var Best=Limit;
        var Children=ChildCount(Mover);
        for(var Index=0;Index<Children;Index++){
            var Part=Child(Mover,Index);
            if(Target.Collider.Shape==ColliderShape.StaticTriangleMesh){
                CastMesh(Part,Mover.Position,Translation,Target,Continuous,Triangles,ref Found,ref Best,ref Hit);
                continue;
            }
            var Others=ChildCount(Target);
            for(var Other=0;Other<Others;Other++){
                var Obstacle=CreateCore(Child(Target,Other),Mover.Position,LogicalScalar.Zero);
                CastPart(Part,Mover.Position,Translation,Obstacle,Continuous,ref Found,ref Best,ref Hit);
            }
        }
        return Found;
    }

    /// <summary>
    /// 衝突の力を掛ける点。<paramref name="Mover"/> は触れた位置に置いた形。接触の面の上で、どちらかの中心の正面が両方の形に含まれるなら、そこを使う。
    /// 面どうし、平行なカプセルどうしが、端の 1 点で受けて回らないようにする。含まれないときは、掃引で求めた点。
    /// </summary>
    internal static Logical.Vector3 ImpactPoint(in PhysicsCollisionShape Mover,in PhysicsCollisionShape Target,in PhysicsShapeCastHit Hit){
        if(Hit.Normal==Logical.Vector3.Zero){ return Hit.Point; }
        for(var Index=0;Index<2;Index++){
            if(!PhysicsNarrowPhase.TryColliderCenter(Index==0?Mover:Target,out var Center)){ continue; }
            var Offset=Center-Hit.Point;
            var Point=Center-Hit.Normal*Logical.Vector3.Dot(Offset,Hit.Normal);
            if(Contains(Mover,Point)&&(Target.Collider.Shape==ColliderShape.StaticTriangleMesh||Contains(Target,Point))){ return Point; }
        }
        return Hit.Point;
    }

    private static bool Contains(in PhysicsCollisionShape Shape,Logical.Vector3 Point){
        var Probe=new Core { Kind=CoreKind.Point };
        var Children=ChildCount(Shape);
        for(var Index=0;Index<Children;Index++){
            var Body=CreateCore(Child(Shape,Index),Point,LogicalScalar.Zero);
            if(!Separation(Probe,Logical.Vector3.Zero,Body,out var Distance,out _,out _)||Distance<=Body.Radius+PointTolerance){ return true; }
        }
        return false;
    }

    private static int ChildCount(in PhysicsCollisionShape Shape){
        if(Shape.Collider.Shape!=ColliderShape.Compound){ return 1; }
        return Shape.Asset?.Children.Count??0;
    }

    private static PhysicsCollisionShape Child(in PhysicsCollisionShape Shape,int Index){
        if(Shape.Collider.Shape!=ColliderShape.Compound){ return Shape; }
        var Part=Shape.Asset!.Children[Index];
        return Shape with { Collider=Shape.Collider with { Shape=ColliderShape.ConvexAsset,Asset=Part.Id },Asset=Part };
    }

    private static void CastMesh(in PhysicsCollisionShape Part,Logical.Vector3 Origin,Logical.Vector3 Translation,in PhysicsCollisionShape Mesh,
        bool Continuous,List<int> Triangles,ref bool Found,ref LogicalScalar Best,ref PhysicsShapeCastHit Hit){
        if(Mesh.Asset is not { Kind:PhysicsShapeAssetKind.StaticTriangleMesh } Asset){ return; }
        // 動く形が通る範囲を、三角形の座標へ移す。
        var Inverse=Mesh.Rotation.Conjugate();
        var Body=CreateCore(Part,Origin,LogicalScalar.Zero);
        var Sweep=Translation*Best;
        Logical.Vector3 Minimum=default;
        Logical.Vector3 Maximum=default;
        for(var Index=0;Index<8;Index++){
            var World=new Logical.Vector3(
                Extent(Body,Logical.Vector3.UnitR,Sweep.R,(Index&1)!=0).R,
                Extent(Body,Logical.Vector3.UnitU,Sweep.U,(Index&2)!=0).U,
                Extent(Body,Logical.Vector3.UnitF,Sweep.F,(Index&4)!=0).F);
            if(!Inverse.TryRotate(World+(Origin-Mesh.Position),out var Local)){ throw new OverflowException(); }
            if(Index==0){
                Minimum=Maximum=Local;
                continue;
            }
            Minimum=new(Min(Minimum.R,Local.R),Min(Minimum.U,Local.U),Min(Minimum.F,Local.F));
            Maximum=new(Max(Maximum.R,Local.R),Max(Maximum.U,Local.U),Max(Maximum.F,Local.F));
        }
        Triangles.Clear();
        Asset.QueryTriangles(new PhysicsAabb(Minimum,Maximum).ExpandClamped(Body.Radius+PhysicsNarrowPhase.TriangleHalfThickness+Touch),Triangles);
        // 同じ時刻なら、番号の小さい三角形を採る。
        Triangles.Sort();
        foreach(var Triangle in Triangles){
            Asset.GetTriangle(Triangle,out var A,out var B,out var C);
            if(!Mesh.Rotation.TryRotate(A,out A)||!Mesh.Rotation.TryRotate(B,out B)||!Mesh.Rotation.TryRotate(C,out C)){ throw new OverflowException(); }
            var Offset=Mesh.Position-Origin;
            var Obstacle=new Core {
                Kind=CoreKind.Triangle,A=A+Offset,B=B+Offset,C=C+Offset,Radius=PhysicsNarrowPhase.TriangleHalfThickness,
            };
            Obstacle.Center=Obstacle.A;
            CastPart(Part,Origin,Translation,Obstacle,Continuous,ref Found,ref Best,ref Hit);
        }
    }

    private static Logical.Vector3 Extent(in Core Body,Logical.Vector3 Axis,LogicalScalar Sweep,bool Upper){
        var Point=Body.Support(Upper?Axis:-Axis);
        if(Upper?Sweep>LogicalScalar.Zero:Sweep<LogicalScalar.Zero){ Point+=Axis*Sweep; }
        return Point;
    }

    private static void CastPart(in PhysicsCollisionShape Part,Logical.Vector3 Origin,Logical.Vector3 Translation,in Core Obstacle,
        bool Continuous,ref bool Found,ref LogicalScalar Best,ref PhysicsShapeCastHit Hit){
        if(Continuous){
            var Margin=Shrink(Part);
            // この幅より短い移動では、縮めた形は何にも届かない。置いたままの物は、ここで終わる。
            var Travel=Translation*Best;
            if(Abs(Travel.R)<=Margin&&Abs(Travel.U)<=Margin&&Abs(Travel.F)<=Margin&&Logical.Vector3.Dot(Travel,Travel)<=Margin*Margin){ return; }
            // 縮めた形でも当たるときだけ、本来の形が触れる時刻を使う。
            var Shrunk=CreateCore(Part,Origin,Margin);
            if(!Advance(Shrunk,Translation,Best,Obstacle,true,out _,out _,out _)){ return; }
        }
        var Body=CreateCore(Part,Origin,LogicalScalar.Zero);
        if(!Advance(Body,Translation,Best,Obstacle,Continuous,out var Time,out var Point,out var Normal)||Found&&Time>=Best){ return; }
        Found=true;
        Best=Time;
        Hit=new(Time,Origin+Point,Normal);
    }

    /// <summary>連続衝突判定で縮める幅。小さい形は、厚みの 4 分の 1 まで。</summary>
    private static LogicalScalar Shrink(in PhysicsCollisionShape Shape){
        var Collider=Shape.Collider;
        var Smallest=Collider.Radius;
        if(Collider.Shape==ColliderShape.Box){
            Smallest=Min(Collider.HalfExtents.R,Min(Collider.HalfExtents.U,Collider.HalfExtents.F));
        }else if(Collider.Shape==ColliderShape.ConvexAsset&&Shape.Asset is { } Asset){
            var Size=(Asset.Bounds.Max-Asset.Bounds.Min)*LogicalScalar.FromRatio(1,2);
            Smallest=Min(Size.R,Min(Size.U,Size.F));
        }
        return Min(MaximumShrink,Smallest*LogicalScalar.FromRatio(1,4));
    }

    private static Core CreateCore(in PhysicsCollisionShape Shape,Logical.Vector3 Origin,LogicalScalar Shrink){
        var Collider=Shape.Collider;
        var Offset=Rotate(Shape.Rotation,Collider.Center);
        var Result=new Core { Center=Shape.Position-Origin+Offset,Rotation=Shape.Rotation,Scale=LogicalScalar.One };
        switch(Collider.Shape){
            case ColliderShape.Sphere:
                Result.Kind=CoreKind.Point;
                Result.Radius=Collider.Radius-Shrink;
                return Result;
            case ColliderShape.Capsule:
                Result.Kind=CoreKind.Segment;
                Result.Radius=Collider.Radius-Shrink;
                Result.Half=new(LogicalScalar.Zero,Collider.HalfHeight,LogicalScalar.Zero);
                Result.A=Rotate(Shape.Rotation,Result.Half);
                return Result;
            case ColliderShape.Box:
                var Extents=Collider.HalfExtents;
                Result.Kind=CoreKind.Box;
                Result.Half=new(Extents.R-Shrink,Extents.U-Shrink,Extents.F-Shrink);
                Result.A=Rotate(Shape.Rotation,new(Result.Half.R,LogicalScalar.Zero,LogicalScalar.Zero));
                Result.B=Rotate(Shape.Rotation,new(LogicalScalar.Zero,Result.Half.U,LogicalScalar.Zero));
                Result.C=Rotate(Shape.Rotation,new(LogicalScalar.Zero,LogicalScalar.Zero,Result.Half.F));
                return Result;
            case ColliderShape.ConvexAsset when Shape.Asset is { Kind:PhysicsShapeAssetKind.Convex } Asset:
                Result.Kind=CoreKind.Vertices;
                Result.Asset=Asset;
                if(!Shrink.IsZero){
                    var Size=(Asset.Bounds.Max-Asset.Bounds.Min)*LogicalScalar.FromRatio(1,2);
                    var Smallest=Min(Size.R,Min(Size.U,Size.F));
                    if(Smallest>Shrink){ Result.Scale=LogicalScalar.One-Shrink/Smallest; }
                }
                return Result;
            default:
                throw new InvalidOperationException("The collider cannot be cast.");
        }
    }

    private static Logical.Vector3 Rotate(LogicalQuaternion Rotation,Logical.Vector3 Value){
        if(Rotation==LogicalQuaternion.Identity||Value==Logical.Vector3.Zero){ return Value; }
        if(!Rotation.TryRotate(Value,out var Result)){ throw new OverflowException(); }
        return Result;
    }

    private static Logical.Vector3 Midpoint(in PhysicsAabb Bounds)=>Bounds.Min+(Bounds.Max-Bounds.Min)*LogicalScalar.FromRatio(1,2);

    /// <summary>
    /// 繰り返し計算をせずに距離が求まる組。相手を動く側の大きさだけ広げた箱にすると、点と箱の距離になる。
    /// 対象は、点と箱、点と点、向きがそろった箱どうし、箱の上下の軸にそろったカプセルと箱。
    /// </summary>
    private struct Box {
        internal Logical.Vector3 Center;
        internal Logical.Vector3 Extents;
        internal Logical.Vector3 Padding;
        internal LogicalQuaternion Rotation;

        internal readonly bool Separate(Logical.Vector3 Point,out LogicalScalar Distance,out Logical.Vector3 Normal,out Logical.Vector3 Surface){
            Distance=LogicalScalar.Zero;
            Normal=Surface=default;
            var Turned=this.Rotation!=LogicalQuaternion.Identity;
            var Local=Point-this.Center;
            if(Turned&&!this.Rotation.Conjugate().TryRotate(Local,out Local)){ throw new OverflowException(); }
            var Nearest=new Logical.Vector3(Clamp(Local.R,this.Extents.R),Clamp(Local.U,this.Extents.U),Clamp(Local.F,this.Extents.F));
            var Delta=Local-Nearest;
            if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Delta.R,Delta.U,Delta.F),out Distance,out var Unit)){
                throw new OverflowException();
            }
            if(Distance<=Converged){ return false; }
            Normal=new(Unit.R,Unit.U,Unit.F);
            // 相手の表面の点は、広げた分を戻す。
            Surface=new(Clamp(Nearest.R,this.Extents.R-this.Padding.R),Clamp(Nearest.U,this.Extents.U-this.Padding.U),Clamp(Nearest.F,this.Extents.F-this.Padding.F));
            if(Turned&&(!this.Rotation.TryRotate(Normal,out Normal)||!this.Rotation.TryRotate(Surface,out Surface))){ throw new OverflowException(); }
            Surface+=this.Center;
            return true;
        }

        private static LogicalScalar Clamp(LogicalScalar Value,LogicalScalar Limit)=>Value>Limit?Limit:Value<-Limit?-Limit:Value;
    }

    private static bool TryMerge(in Core Body,in Core Obstacle,out Box Result){
        Result=default;
        var Padding=Logical.Vector3.Zero;
        if(Obstacle.Kind==CoreKind.Box){
            if(Body.Kind==CoreKind.Box){
                if(Body.Rotation!=Obstacle.Rotation){ return false; }
                Padding=Body.Half;
            }else if(Body.Kind==CoreKind.Segment){
                if(Body.Rotation!=Obstacle.Rotation){ return false; }
                Padding=new(LogicalScalar.Zero,Body.Half.U,LogicalScalar.Zero);
            }else if(Body.Kind!=CoreKind.Point){
                return false;
            }
            Result=new() { Center=Obstacle.Center,Extents=Obstacle.Half+Padding,Padding=Padding,Rotation=Obstacle.Rotation };
            return true;
        }
        if(Obstacle.Kind==CoreKind.Point&&Body.Kind==CoreKind.Point){
            Result=new() { Center=Obstacle.Center,Rotation=LogicalQuaternion.Identity };
            return true;
        }
        return false;
    }

    private static bool Advance(in Core Body,Logical.Vector3 Translation,LogicalScalar Limit,in Core Obstacle,bool Continuous,
        out LogicalScalar Time,out Logical.Vector3 Point,out Logical.Vector3 Normal){
        Time=LogicalScalar.Zero;
        Point=Normal=default;
        var Radius=Body.Radius+Obstacle.Radius;
        var Direct=TryMerge(Body,Obstacle,out var Merged);
        // 手前の回の向き。半径のない形が接すると距離が 0 になり、向きが求まらないため。
        var Outward=Logical.Vector3.Zero;
        var Surface=Logical.Vector3.Zero;
        for(var Iteration=0;;Iteration++){
            bool Separated;
            LogicalScalar Distance;
            Logical.Vector3 Direction,Near;
            if(Direct){
                Separated=Merged.Separate(Body.Center+Translation*Time,out Distance,out Direction,out Near);
            }else{
                Separated=Separation(Body,Translation*Time,Obstacle,out Distance,out Direction,out Near);
            }
            if(Separated){ (Outward,Surface)=(Direction,Near); }
            var Gap=Distance-Radius;
            // 外向きの向きに沿って、移動量 1 あたり近づく距離。
            var Closing=LogicalScalar.Zero;
            if(Outward!=Logical.Vector3.Zero){ Closing=-Logical.Vector3.Dot(Translation,Outward); }
            if(Gap<=Touch){
                if(Iteration==0){
                    // 連続衝突判定は、始めから重なる相手を通常の接触に任せる。問い合わせは、重なるか近づくときに当たり。
                    if(!Separated){
                        if(Continuous){ return false; }
                    }else if(Closing<=LogicalScalar.Zero&&(Continuous||Gap>=-Touch)){ return false; }
                }
                if(Outward!=Logical.Vector3.Zero){
                    Point=Surface+Outward*Obstacle.Radius;
                    Normal=Outward;
                }
                return true;
            }
            // 隔てる平面の向きへ近づいていなければ、この先も触れない。
            if(Closing<=LogicalScalar.Zero){ return false; }
            if(Gap>Closing*(Limit-Time)){ return false; }
            // 隙間を少し残して止まると、次の回でも向きが求まる。
            var Step=(Gap-Touch*LogicalScalar.FromRatio(1,2))/Closing;
            if(Step.IsZero||Iteration>=AdvanceIterations){
                Point=Surface+Outward*Obstacle.Radius;
                Normal=Outward;
                return true;
            }
            Time+=Step;
        }
    }

    /// <summary>
    /// 2 つの芯の距離。<paramref name="Distance"/> は隔てる平面から求めた下限、<paramref name="Normal"/> は相手から動く側への向き。
    /// 重なっているときは false。
    /// </summary>
    private static bool Separation(in Core Body,Logical.Vector3 Offset,in Core Obstacle,
        out LogicalScalar Distance,out Logical.Vector3 Normal,out Logical.Vector3 Surface){
        Distance=LogicalScalar.Zero;
        Normal=Surface=default;
        var Seed=Body.Center+Offset-Obstacle.Center;
        if(Seed==Logical.Vector3.Zero){ Seed=Logical.Vector3.UnitU; }
        var Simplex=new Simplex();
        var First=Support(Body,Offset,Obstacle,-Seed);
        Simplex.C0=First;
        Simplex.Count=1;
        var Closest=First.W;
        var Witness=First.B;
        var Found=false;
        for(var Iteration=0;Iteration<ClosestIterations;Iteration++){
            if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Closest.R,Closest.U,Closest.F),out var Length,out var Unit)){
                throw new OverflowException();
            }
            if(Length<=Converged){ return false; }
            var Direction=new Logical.Vector3(Unit.R,Unit.U,Unit.F);
            var Next=Support(Body,Offset,Obstacle,-Direction);
            var Bound=Logical.Vector3.Dot(Direction,Next.W);
            if(!Found||Bound>Distance){
                Found=true;
                Distance=Bound;
                Normal=Direction;
                Surface=Witness;
            }
            if(Length-Distance<=Converged){ break; }
            var Repeated=false;
            for(var Index=0;Index<Simplex.Count;Index++){ Repeated|=Simplex[Index].W==Next.W; }
            if(Repeated){ break; }
            Simplex[Simplex.Count]=Next;
            Simplex.Count++;
            if(!Reduce(ref Simplex,out Closest,out Witness)){ return false; }
        }
        return Found&&Distance>LogicalScalar.Zero;
    }

    private static Corner Support(in Core Body,Logical.Vector3 Offset,in Core Obstacle,Logical.Vector3 Direction){
        var A=Body.Support(Direction)+Offset;
        var B=Obstacle.Support(-Direction);
        return new Corner { W=A-B,B=B };
    }

    /// <summary>単体の中で原点に最も近い点を求め、その点を作る頂点だけを残す。原点を含むときは false。</summary>
    private static bool Reduce(ref Simplex Simplex,out Logical.Vector3 Closest,out Logical.Vector3 Witness){
        Closest=Witness=default;
        // 重みは大きさに依らないので、縮めた座標で求める。大きい三角形でも、4 乗の計算が桁あふれしない。
        var Scale=LogicalScalar.Zero;
        for(var Index=0;Index<Simplex.Count;Index++){
            var W=Simplex[Index].W;
            Scale=Max(Scale,Max(Abs(W.R),Max(Abs(W.U),Abs(W.F))));
        }
        if(Scale.IsZero){ return false; }
        Span<Logical.Vector3> Points=stackalloc Logical.Vector3[4];
        for(var Index=0;Index<Simplex.Count;Index++){
            var W=Simplex[Index].W;
            Points[Index]=new(W.R/Scale,W.U/Scale,W.F/Scale);
        }
        Span<LogicalScalar> Weights=stackalloc LogicalScalar[4];
        if(Simplex.Count==2){
            Segment(Points,0,1,Weights);
        }else if(Simplex.Count==3){
            Triangle(Points,0,1,2,Weights);
        }else if(!Tetrahedron(Points,Weights)){
            return false;
        }
        var Kept=new Simplex();
        for(var Index=0;Index<Simplex.Count;Index++){
            if(Weights[Index]<=LogicalScalar.Zero){ continue; }
            var Corner=Simplex[Index];
            Kept[Kept.Count]=Corner;
            Kept.Count++;
            Closest+=Corner.W*Weights[Index];
            Witness+=Corner.B*Weights[Index];
        }
        Simplex=Kept;
        return Kept.Count>0;
    }

    private static void Segment(ReadOnlySpan<Logical.Vector3> P,int I,int J,Span<LogicalScalar> Weights){
        Weights.Clear();
        var Edge=P[J]-P[I];
        var Squared=Logical.Vector3.Dot(Edge,Edge);
        var Along=-Logical.Vector3.Dot(P[I],Edge);
        if(Along<=LogicalScalar.Zero||Squared.IsZero){
            Weights[I]=LogicalScalar.One;
        }else if(Along>=Squared){
            Weights[J]=LogicalScalar.One;
        }else{
            Weights[J]=Along/Squared;
            Weights[I]=LogicalScalar.One-Weights[J];
        }
    }

    /// <summary>原点に最も近い三角形の点の重み。頂点、辺、面の順に領域を調べる。</summary>
    private static void Triangle(ReadOnlySpan<Logical.Vector3> P,int I,int J,int K,Span<LogicalScalar> Weights){
        Weights.Clear();
        var A=P[I];
        var AB=P[J]-A;
        var AC=P[K]-A;
        var D1=-Logical.Vector3.Dot(AB,A);
        var D2=-Logical.Vector3.Dot(AC,A);
        if(D1<=LogicalScalar.Zero&&D2<=LogicalScalar.Zero){ Weights[I]=LogicalScalar.One;return; }
        var D3=-Logical.Vector3.Dot(AB,P[J]);
        var D4=-Logical.Vector3.Dot(AC,P[J]);
        if(D3>=LogicalScalar.Zero&&D4<=D3){ Weights[J]=LogicalScalar.One;return; }
        var VC=D1*D4-D3*D2;
        if(VC<=LogicalScalar.Zero&&D1>=LogicalScalar.Zero&&D3<=LogicalScalar.Zero){ Segment(P,I,J,Weights);return; }
        var D5=-Logical.Vector3.Dot(AB,P[K]);
        var D6=-Logical.Vector3.Dot(AC,P[K]);
        if(D6>=LogicalScalar.Zero&&D5<=D6){ Weights[K]=LogicalScalar.One;return; }
        var VB=D5*D2-D1*D6;
        if(VB<=LogicalScalar.Zero&&D2>=LogicalScalar.Zero&&D6<=LogicalScalar.Zero){ Segment(P,I,K,Weights);return; }
        var VA=D3*D6-D5*D4;
        var Sum=VA+VB+VC;
        if(VA<=LogicalScalar.Zero&&D4-D3>=LogicalScalar.Zero&&D5-D6>=LogicalScalar.Zero||Sum<=LogicalScalar.Zero){ Segment(P,J,K,Weights);return; }
        Weights[J]=VB/Sum;
        Weights[K]=VC/Sum;
        Weights[I]=LogicalScalar.One-Weights[J]-Weights[K];
    }

    private static bool Tetrahedron(ReadOnlySpan<Logical.Vector3> P,Span<LogicalScalar> Weights){
        var Found=false;
        var Best=LogicalScalar.Zero;
        Span<LogicalScalar> Face=stackalloc LogicalScalar[4];
        ReadOnlySpan<int> Faces=[0,1,2,3,0,1,3,2,0,2,3,1,1,2,3,0];
        for(var Index=0;Index<Faces.Length;Index+=4){
            var (I,J,K,Opposite)=(Faces[Index],Faces[Index+1],Faces[Index+2],Faces[Index+3]);
            var Normal=Logical.Vector3.Cross(P[J]-P[I],P[K]-P[I]);
            var Inner=Logical.Vector3.Dot(Normal,P[Opposite]-P[I]);
            var Side=-Logical.Vector3.Dot(Normal,P[I]);
            // 原点が面の内側にあれば、この面は調べない。つぶれた四面体は、どの面も調べる。
            if(!Inner.IsZero&&(Side.IsZero||Side>LogicalScalar.Zero==Inner>LogicalScalar.Zero)){ continue; }
            Triangle(P,I,J,K,Face);
            var Point=P[I]*Face[I]+P[J]*Face[J]+P[K]*Face[K];
            var Squared=Logical.Vector3.Dot(Point,Point);
            if(Found&&Squared>=Best){ continue; }
            Found=true;
            Best=Squared;
            Face.CopyTo(Weights);
        }
        return Found;
    }

    private static LogicalScalar Abs(LogicalScalar Value)=>Value<LogicalScalar.Zero?-Value:Value;
    private static LogicalScalar Min(LogicalScalar Left,LogicalScalar Right)=>Left<Right?Left:Right;
    private static LogicalScalar Max(LogicalScalar Left,LogicalScalar Right)=>Left>Right?Left:Right;
}
