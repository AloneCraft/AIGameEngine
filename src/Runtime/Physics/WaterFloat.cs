using System.Numerics;
using System.Runtime.CompilerServices;
using CSharpGameEngine.Entities;
namespace CSharpGameEngine.Runtime.Physics;
/// <summary>ある地点の水。高さは世界の座標、流れは m/s、重さは kg/m³ を 1000 で割った値、抵抗は 1 秒あたり。</summary>
internal readonly record struct WaterColumn(LogicalScalar Level,LogicalScalar Bed,Logical.Vector3 Flow,LogicalScalar Density,LogicalScalar Drag);
/// <summary>地点ごとに水を答える物。</summary>
internal interface IWaterColumns {
    /// <summary>この地点の、<paramref name="Bottom"/> から <paramref name="Top"/> の高さに触れる水。無ければ false。</summary>
    bool TryRead(LogicalScalar R,LogicalScalar F,LogicalScalar Bottom,LogicalScalar Top,out WaterColumn Water);
}
/// <summary>水に浮かべる剛体の、今の状態。</summary>
internal readonly record struct FloatingBody(Entity Entity,ulong StableId,Collider Collider,PhysicsShapeAsset?Asset,
    Logical.Vector3 Position,LogicalQuaternion Rotation,PhysicsVelocity Velocity,LogicalScalar Mass,LogicalScalar GravityFactor,bool IsSleeping);
/// <summary>水が剛体を押す力（N）と、重心のまわりに回す力（N·m）。<see cref="Under"/> は、体積のうち水の中にある割合。</summary>
internal readonly record struct WaterPush(Logical.Vector3 Force,Logical.Vector3 Torque,LogicalScalar Under);
/// <summary>
/// 剛体が水から受ける力を求める。形を上から見て縦横に区切り、鉛直の柱ごとに、水面より下の長さ、水の重さ、流れとの速さの差を足し合わせる。
/// 柱ごとに働く場所が違うので、傾いた物は起き上がり、傾いた水面では傾く。
/// </summary>
internal static class WaterFloat {
    /// <summary>1 つの凸の形を区切る数の下限と上限。</summary>
    private const int FewestColumns=6;
    private const int MostColumns=16;
    /// <summary>これより縦に近い面（面の向きの +U 成分）は、鉛直の壁とみなす。</summary>
    private static readonly LogicalScalar Upright=LogicalScalar.FromRatio(1,4096);
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);
    private static readonly LogicalScalar Pi=LogicalScalar.ParseInvariant("3.14159265358979323846");
    /// <summary>水 1 m³ の重さ（kg）。</summary>
    private static readonly LogicalScalar WaterMass=LogicalScalar.FromInt64(1000);
    private static readonly ConditionalWeakTable<PhysicsShapeAsset,Hull[]>Hulls=[];
    /// <summary>体積のある凸の形。面の向きは外向き。</summary>
    private sealed record Hull(Logical.Vector3[]Corners,Logical.Vector3[]Normals,LogicalScalar[]Distances,LogicalScalar Volume);
    private enum Side:byte {
        Ceiling,
        Floor,
        Wall,
    }
    /// <summary>柱が通る、面 1 つ。<c>Level+R*SlopeR+F*SlopeF</c> が、上と下の面では柱を切る高さ、壁では内側までの距離（負なら外）になる。</summary>
    private readonly record struct Cut(Side Side,LogicalScalar Level,LogicalScalar SlopeR,LogicalScalar SlopeF);
    private struct Sum {
        internal Logical.Vector3 Force;
        internal Logical.Vector3 Torque;
        internal LogicalScalar Under;
        internal LogicalScalar Lift;
        internal LogicalScalar LiftR;
        internal LogicalScalar LiftF;
        /// <summary>沈んだ体積を掛けて足した、水の重さの割合。</summary>
        internal LogicalScalar Density;
    }
    /// <summary>1 つの柱が水から受ける力を足す道具。場所は剛体の重心から見た値。</summary>
    private ref struct Collector(in FloatingBody Body,IWaterColumns Water,LogicalScalar Volume,LogicalScalar Gravity,LogicalScalar DeltaSeconds) {
        internal Sum Sum;
        private readonly FloatingBody Body=Body;
        private readonly IWaterColumns Water=Water;
        private readonly LogicalScalar Volume=Volume;
        private readonly LogicalScalar Gravity=Gravity;
        /// <summary>1 ティックに変える速さは、水との差の半分まで。</summary>
        private readonly LogicalScalar MostDrag=Half/DeltaSeconds;
        /// <param name="Size">柱の全長（<paramref name="High"/> - <paramref name="Low"/>）が全部沈んだときの体積。</param>
        internal void Column(LogicalScalar R,LogicalScalar F,LogicalScalar Low,LogicalScalar High,LogicalScalar Size){
            var Origin=this.Body.Position;
            if(!this.Water.TryRead(Origin.R+R,Origin.F+F,Origin.U+Low,Origin.U+High,out var Here)){ return; }
            var Top=Min(Here.Level-Origin.U,High);
            if(Top<=Low){ return; }
            this.Add(new(R,(Low+Top)*Half,F),Size*(Top-Low)/(High-Low),in Here);
        }
        internal void Add(Logical.Vector3 Place,LogicalScalar Under,in WaterColumn Here){
            var Lift=Under*Here.Density*WaterMass*this.Gravity;
            this.Sum.Lift+=Lift;
            this.Sum.LiftR+=Lift*Place.R;
            this.Sum.LiftF+=Lift*Place.F;
            this.Sum.Density+=Under*Here.Density;
            var Share=Under/this.Volume;
            this.Sum.Under+=Share;
            // 流れとの速さの差に掛ける。同じ速さで流れているときは、力が無くなる。
            var Speed=this.Body.Velocity.Linear+Logical.Vector3.Cross(this.Body.Velocity.Angular,Place);
            var Pull=(Here.Flow-Speed)*(this.Body.Mass*Share*Min(Max(Here.Drag,LogicalScalar.Zero),this.MostDrag));
            this.Sum.Force+=Pull;
            this.Sum.Torque+=Logical.Vector3.Cross(Place,Pull);
        }
    }
    /// <summary>水が剛体を押す力。水に触れていなければ <see cref="WaterPush.Under"/> が 0。</summary>
    /// <param name="CellSize">水の様子が変わる細かさ（m）。形をこれより細かく区切る。0 なら、水面は平ら。</param>
    internal static WaterPush Measure(in FloatingBody Body,IWaterColumns Water,LogicalScalar CellSize,LogicalScalar Gravity,LogicalScalar DeltaSeconds){
        var Volume=VolumeOf(in Body);
        if(Volume<=LogicalScalar.Zero){ return default; }
        var Collector=new Collector(in Body,Water,Volume,Gravity,DeltaSeconds);
        var Collider=Body.Collider;
        if(!Body.Rotation.TryRotate(Collider.Center,out var Centre)){ return default; }
        switch(Collider.Shape){
            case ColliderShape.Sphere:
                if(CellSize.IsZero||Collider.Radius<=CellSize){ Ball(ref Collector,in Body,Water,Centre,Collider.Radius); }
                else{ Pill(ref Collector,Centre,Logical.Vector3.Zero,Collider.Radius,Volume,CellSize); }
                break;
            case ColliderShape.Capsule:
                if(!Body.Rotation.TryRotate(new(LogicalScalar.Zero,Collider.HalfHeight,LogicalScalar.Zero),out var Axis)){ return default; }
                Pill(ref Collector,Centre,Axis,Collider.Radius,Volume,CellSize);
                break;
            case ColliderShape.Box:
                Box(ref Collector,Collider.HalfExtents,Body.Rotation,Centre,CellSize);
                break;
            case ColliderShape.ConvexAsset:
            case ColliderShape.Compound:
                foreach(var Hull in HullsOf(Body.Asset!)){ Solid(ref Collector,Hull.Corners,Hull.Normals,Hull.Distances,Hull.Volume,Body.Rotation,Centre,CellSize); }
                break;
        }
        return Settle(in Body,in Collector.Sum,Volume,Gravity);
    }
    /// <summary>
    /// 浮く力を仕上げる。軽い物を持ち上げるときは、まわりの水も一緒に動くので、押しのけた水の半分だけ物が重いとみなす。
    /// つり合う深さは変わらず、薄く軽い物が跳ね続けることも無い。
    /// </summary>
    private static WaterPush Settle(in FloatingBody Body,in Sum Sum,LogicalScalar Volume,LogicalScalar Gravity){
        if(Sum.Under.IsZero){ return default; }
        var Density=Sum.Density/(Sum.Under*Volume);
        var Soft=Body.Mass/(Body.Mass+Volume*Density*WaterMass*Half);
        var Weight=Body.Mass*Gravity*Body.GravityFactor;
        var Lift=Sum.Lift;
        if(Lift>Weight){ Lift=Weight+(Lift-Weight)*Soft; }
        return new(Sum.Force+new Logical.Vector3(LogicalScalar.Zero,Lift,LogicalScalar.Zero),
            Sum.Torque+new Logical.Vector3(-Sum.LiftF*Soft,LogicalScalar.Zero,Sum.LiftR*Soft),Sum.Under);
    }
    /// <summary>形の体積（m³）。体積の無い形では 0。</summary>
    internal static LogicalScalar VolumeOf(in FloatingBody Body){
        var Collider=Body.Collider;
        var Radius=Collider.Radius;
        switch(Collider.Shape){
            case ColliderShape.Box:return Collider.HalfExtents.R*Collider.HalfExtents.U*Collider.HalfExtents.F*LogicalScalar.FromInt64(8);
            case ColliderShape.Sphere:return Radius*Radius*Radius*Pi*LogicalScalar.FromRatio(4,3);
            case ColliderShape.Capsule:return Radius*Radius*Pi*(Collider.HalfHeight*LogicalScalar.FromInt64(2)+Radius*LogicalScalar.FromRatio(4,3));
            case ColliderShape.ConvexAsset:
            case ColliderShape.Compound:
                var Volume=LogicalScalar.Zero;
                if(Body.Asset is{ } Asset){ foreach(var Hull in HullsOf(Asset)){ Volume+=Hull.Volume; } }
                return Volume;
            default:return LogicalScalar.Zero;
        }
    }
    /// <summary>水面より小さい球。沈んだ分は、球を水平に切った式で求める。</summary>
    private static void Ball(ref Collector Collector,in FloatingBody Body,IWaterColumns Water,Logical.Vector3 Centre,LogicalScalar Radius){
        var Place=Body.Position+Centre;
        if(!Water.TryRead(Place.R,Place.F,Place.U-Radius,Place.U+Radius,out var Here)){ return; }
        var Deep=Min(Here.Level-(Place.U-Radius),Radius+Radius);
        if(Deep<=LogicalScalar.Zero){ return; }
        Collector.Add(Centre,Pi*Deep*Deep*(Radius*LogicalScalar.FromInt64(3)-Deep)/LogicalScalar.FromInt64(3),in Here);
    }
    /// <summary>カプセル。<paramref name="Axis"/> は、真ん中から片方の半球の中心まで。0 なら球になる。</summary>
    private static void Pill(ref Collector Collector,Logical.Vector3 Centre,Logical.Vector3 Axis,LogicalScalar Radius,LogicalScalar Volume,LogicalScalar CellSize){
        var Reach=new Logical.Vector3(Magnitude(Axis.R)+Radius,LogicalScalar.Zero,Magnitude(Axis.F)+Radius);
        var Grid=new Columns(Centre-Reach,Centre+Reach,CellSize);
        var Squared=Radius*Radius;
        var Length=Axis.LengthSquared;
        // 胴を、軸に垂直な面へ映したときの、鉛直の線の長さの 2 乗。軸が鉛直なら 0 で、柱は胴の横の面を切らない。
        var Lean=LogicalScalar.Zero;
        if(!Length.IsZero){ Lean=LogicalScalar.One-Axis.U*Axis.U/Length; }
        Span<(LogicalScalar Low,LogicalScalar High)>Found=stackalloc (LogicalScalar,LogicalScalar)[Grid.Count];
        Found.Clear();
        var Total=LogicalScalar.Zero;
        for(var Index=0;Index<Grid.Count;Index++){
            var (R,F)=Grid.At(Index);
            var (AcrossR,AcrossF)=(R-Centre.R,F-Centre.F);
            var Low=LogicalScalar.MaxValue;
            var High=LogicalScalar.MinValue;
            foreach(var End in (ReadOnlySpan<Logical.Vector3>)[Axis,-Axis]){
                var Rest=Squared-(AcrossR-End.R)*(AcrossR-End.R)-(AcrossF-End.F)*(AcrossF-End.F);
                if(Rest<=LogicalScalar.Zero||!LogicalScalar.TrySquareRoot(Rest,out var Root)){ continue; }
                Low=Min(Low,End.U-Root);
                High=Max(High,End.U+Root);
            }
            if(Lean>Upright){
                // 点 (AcrossR, y, AcrossF) と軸の距離が半径になる y。
                var Along=(AcrossR*Axis.R+AcrossF*Axis.F)/Length;
                var Middle=Along*Axis.U/Lean;
                var Offset=AcrossR*AcrossR+AcrossF*AcrossF-Along*Along*Length;
                var Rest=(Squared-Offset)/Lean+Middle*Middle;
                if(Rest>LogicalScalar.Zero&&LogicalScalar.TrySquareRoot(Rest,out var Root)){
                    foreach(var Height in (ReadOnlySpan<LogicalScalar>)[Middle-Root,Middle+Root]){
                        // 胴の両端より外なら、そこは半球が受け持つ。
                        if(Magnitude(Along+Height*Axis.U/Length)>LogicalScalar.One){ continue; }
                        Low=Min(Low,Height);
                        High=Max(High,Height);
                    }
                }
            }
            if(High<=Low){ continue; }
            Found[Index]=(Centre.U+Low,Centre.U+High);
            Total+=High-Low;
        }
        Pour(ref Collector,in Grid,Found,Total,Volume);
    }
    private static void Box(ref Collector Collector,Logical.Vector3 Size,LogicalQuaternion Rotation,Logical.Vector3 Centre,LogicalScalar CellSize){
        Span<Logical.Vector3>Corners=stackalloc Logical.Vector3[8];
        for(var Index=0;Index<8;Index++){ Corners[Index]=new(Signed(Size.R,Index&1),Signed(Size.U,Index&2),Signed(Size.F,Index&4)); }
        ReadOnlySpan<Logical.Vector3>Normals=[Logical.Vector3.UnitR,-Logical.Vector3.UnitR,Logical.Vector3.UnitU,-Logical.Vector3.UnitU,Logical.Vector3.UnitF,-Logical.Vector3.UnitF];
        Solid(ref Collector,Corners,Normals,[Size.R,Size.R,Size.U,Size.U,Size.F,Size.F],Size.R*Size.U*Size.F*LogicalScalar.FromInt64(8),Rotation,Centre,CellSize);
        static LogicalScalar Signed(LogicalScalar Value,int Bit){
            if(Bit!=0){ return Value; }
            return -Value;
        }
    }
    /// <summary>平らな面で囲まれた凸の形。面の向きは外向き。</summary>
    private static void Solid(ref Collector Collector,scoped ReadOnlySpan<Logical.Vector3>Corners,scoped ReadOnlySpan<Logical.Vector3>Normals,scoped ReadOnlySpan<LogicalScalar>Distances,LogicalScalar Volume,
        LogicalQuaternion Rotation,Logical.Vector3 Centre,LogicalScalar CellSize){
        Logical.Vector3 Lowest=default,Highest=default;
        for(var Index=0;Index<Corners.Length;Index++){
            if(!Rotation.TryRotate(Corners[Index],out var Corner)){ return; }
            if(Index==0){ Lowest=Highest=Corner; }
            Lowest=new(Min(Lowest.R,Corner.R),Min(Lowest.U,Corner.U),Min(Lowest.F,Corner.F));
            Highest=new(Max(Highest.R,Corner.R),Max(Highest.U,Corner.U),Max(Highest.F,Corner.F));
        }
        var Grid=new Columns(Lowest+Centre,Highest+Centre,CellSize);
        // 上の面、下の面、鉛直の壁に分ける。上と下の面では、柱を切る高さが 1 次式になる。
        var Count=Normals.Length;
        Span<Cut>Cuts=stackalloc Cut[64];
        if(Count>Cuts.Length){ Cuts=new Cut[Count]; }
        for(var Index=0;Index<Count;Index++){
            if(!Rotation.TryRotate(Normals[Index],out var Normal)){ return; }
            var Distance=Distances[Index]+Normal.R*Centre.R+Normal.F*Centre.F;
            if(Magnitude(Normal.U)<Upright){
                Cuts[Index]=new(Side.Wall,Distance,-Normal.R,-Normal.F);
                continue;
            }
            var Facing=Side.Floor;
            if(Normal.U>LogicalScalar.Zero){ Facing=Side.Ceiling; }
            Cuts[Index]=new(Facing,Distance/Normal.U+Centre.U,-Normal.R/Normal.U,-Normal.F/Normal.U);
        }
        Span<(LogicalScalar Low,LogicalScalar High)>Found=stackalloc (LogicalScalar,LogicalScalar)[Grid.Count];
        Found.Clear();
        var Total=LogicalScalar.Zero;
        for(var Index=0;Index<Grid.Count;Index++){
            var (R,F)=Grid.At(Index);
            var High=Highest.U+Centre.U;
            var Low=Lowest.U+Centre.U;
            foreach(ref readonly var Cut in Cuts[..Count]){
                var Level=Cut.Level+R*Cut.SlopeR+F*Cut.SlopeF;
                if(Cut.Side==Side.Ceiling){ High=Min(High,Level); }
                else if(Cut.Side==Side.Floor){ Low=Max(Low,Level); }
                else if(Level<LogicalScalar.Zero){ High=Low; }
            }
            if(High<=Low){ continue; }
            Found[Index]=(Low,High);
            Total+=High-Low;
        }
        Pour(ref Collector,in Grid,Found,Total,Volume);
    }
    /// <summary>柱に体積を分けて、水に浸す。区切りの粗さで合計が形の体積からずれないように、長さの割合で分ける。</summary>
    private static void Pour(ref Collector Collector,in Columns Grid,scoped ReadOnlySpan<(LogicalScalar Low,LogicalScalar High)>Found,LogicalScalar Total,LogicalScalar Volume){
        if(Total<=LogicalScalar.Zero){ return; }
        var Scale=Volume/Total;
        for(var Index=0;Index<Found.Length;Index++){
            var (Low,High)=Found[Index];
            if(High<=Low){ continue; }
            var (R,F)=Grid.At(Index);
            Collector.Column(R,F,Low,High,(High-Low)*Scale);
        }
    }
    /// <summary>上から見た四角を、同じ大きさに区切る。番号の点は、区切りの真ん中。</summary>
    private readonly struct Columns {
        private readonly LogicalScalar R;
        private readonly LogicalScalar F;
        private readonly LogicalScalar StepR;
        private readonly LogicalScalar StepF;
        private readonly int Across;
        private readonly int Along;
        internal int Count=>this.Across*this.Along;
        internal Columns(Logical.Vector3 Low,Logical.Vector3 High,LogicalScalar CellSize){
            this.Across=Divide(High.R-Low.R,CellSize);
            this.Along=Divide(High.F-Low.F,CellSize);
            this.StepR=(High.R-Low.R)/LogicalScalar.FromInt64(this.Across);
            this.StepF=(High.F-Low.F)/LogicalScalar.FromInt64(this.Along);
            this.R=Low.R+this.StepR*Half;
            this.F=Low.F+this.StepF*Half;
        }
        internal (LogicalScalar R,LogicalScalar F)At(int Index)=>(this.R+this.StepR*LogicalScalar.FromInt64(Index%this.Across),this.F+this.StepF*LogicalScalar.FromInt64(Index/this.Across));
        private static int Divide(LogicalScalar Size,LogicalScalar CellSize){
            if(CellSize.IsZero){ return FewestColumns; }
            var Count=FewestColumns;
            while(Count<MostColumns&&Size>CellSize*LogicalScalar.FromInt64(Count)){ Count++; }
            return Count;
        }
    }
    /// <summary>素材の形を、面を持つ凸の形に直す。素材は変わらないので、1 度だけ作る。</summary>
    private static Hull[]HullsOf(PhysicsShapeAsset Asset)=>Hulls.GetValue(Asset,static Asset=>{
        List<Hull>Result=[];
        IReadOnlyList<PhysicsShapeAsset>Parts=[Asset];
        if(Asset.Kind==PhysicsShapeAssetKind.Compound){ Parts=Asset.Children; }
        foreach(var Part in Parts){
            if(TryHull(Part) is{ } Hull){ Result.Add(Hull); }
        }
        return [.. Result];
    });
    private static Hull?TryHull(PhysicsShapeAsset Asset){
        if(Asset.Kind!=PhysicsShapeAssetKind.Convex){ return null; }
        var Solid=Asset;
        if(Asset.PlaneCount==0){
            // 点だけの形は、点を包む面を作る。
            var Points=new Vector3[Asset.Vertices.Count];
            for(var Index=0;Index<Points.Length;Index++){
                if(!Asset.Vertices[Index].TryToSingle(out Points[Index])){ return null; }
            }
            if(!ConvexHull.TryBuild(Points,out var Cells,out var Faces)){ return null; }
            Solid=PhysicsShapeAsset.CreateConvexPolyhedron(Asset.Id,[.. Cells.Select(static Cell=>Cell.ToPoint())],Faces);
        }
        var Normals=new Logical.Vector3[Solid.PlaneCount];
        var Distances=new LogicalScalar[Solid.PlaneCount];
        for(var Index=0;Index<Normals.Length;Index++){ (Normals[Index],Distances[Index])=(Solid.PlaneNormal(Index),Solid.PlaneDistance(Index)); }
        // 中の 1 点と面で作る四面体の体積を足す。
        var Middle=Logical.Vector3.Zero;
        foreach(var Corner in Solid.Vertices){ Middle+=Corner; }
        Middle/=LogicalScalar.FromInt64(Solid.Vertices.Count);
        var Volume=LogicalScalar.Zero;
        for(var Index=0;Index<Solid.Indices.Count;Index+=3){
            var A=Solid.Vertices[Solid.Indices[Index]]-Middle;
            Volume+=Magnitude(Logical.Vector3.Dot(A,Logical.Vector3.Cross(Solid.Vertices[Solid.Indices[Index+1]]-Middle,Solid.Vertices[Solid.Indices[Index+2]]-Middle)));
        }
        return new([.. Solid.Vertices],Normals,Distances,Volume/LogicalScalar.FromInt64(6));
    }
    private static LogicalScalar Magnitude(LogicalScalar Value){
        if(Value<LogicalScalar.Zero){ return -Value; }
        return Value;
    }
    private static LogicalScalar Min(LogicalScalar Left,LogicalScalar Right){
        if(Left<Right){ return Left; }
        return Right;
    }
    private static LogicalScalar Max(LogicalScalar Left,LogicalScalar Right){
        if(Left>Right){ return Left; }
        return Right;
    }
}
