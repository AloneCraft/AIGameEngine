using System.Numerics;
using System.Runtime.CompilerServices;
using CSharpGameEngine.Entities;
using static CSharpGameEngine.Runtime.Physics.Fixed64Math;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;
namespace CSharpGameEngine.Runtime.Physics;
/// <summary>ある地点の水。高さは剛体の重心から見た値、流れは m/s、重さは kg/m³ を 1000 で割った値、抵抗は 1 秒あたり。</summary>
internal readonly record struct WaterColumn(Fixed64 Level,Fixed64 FlowR,Fixed64 FlowF,Fixed64 Density,Fixed64 Drag);
/// <summary>剛体のまわりの水を答える物。場所と高さは、剛体の重心から見た値。</summary>
internal interface IWaterColumns {
    /// <summary>
    /// この地点の、<paramref name="Bottom"/> から <paramref name="Top"/> の高さにある水。水面が <paramref name="Bottom"/> より低くても答える。
    /// 乾いている所では、水面を <paramref name="Bottom"/> 以下にして答える。水の範囲の外では false。
    /// </summary>
    bool TryRead(Fixed64 R,Fixed64 F,Fixed64 Bottom,Fixed64 Top,out WaterColumn Water);
}
/// <summary>水に浮かべる剛体の、今の状態。</summary>
internal readonly record struct FloatingBody(Entity Entity,ulong StableId,Collider Collider,PhysicsShapeAsset?Asset,
    Logical.Vector3 Position,LogicalQuaternion Rotation,PhysicsVelocity Velocity,LogicalScalar Mass,LogicalScalar GravityFactor,bool IsSleeping);
/// <summary>水が剛体を押す力（N）と、重心のまわりに回す力（N·m）。<see cref="Under"/> は、体積のうち水の中にある割合。</summary>
internal readonly record struct WaterPush(Logical.Vector3 Force,Logical.Vector3 Torque,LogicalScalar Under);
/// <summary>
/// 剛体が水から受ける力を求める。形の表面を三角形に分け、水面より下の部分に、水面からの深さに比例する水圧を掛けて足す。
/// 平らな水面では、沈んだ体積と、それが押し上げる場所が、ちょうど求まる。傾いた物は起き上がり、傾いた水面では水面に沿って傾く。
/// 傾いた水面が横へ押す力は、回す向きにだけ使う。横へも押すと、物が流れを追い越す。
/// 抵抗は重心にまとめて働く。水の中の部分だけで引くと、揺れている物の重心が、流れを追い越したり横へずれたりする。
/// </summary>
internal static class WaterFloat {
    /// <summary>三角形の辺を、水のマスのこの数より短くする。</summary>
    private const int CellsPerEdge=3;
    /// <summary>1 つの面を、縦横に分ける数の上限（2 を何回掛けるか）。</summary>
    private const int MostSplits=3;
    private const int Around=16;
    private const int Rings=6;
    private static readonly Fixed64 Third=Unit/Whole(3);
    private static readonly LogicalScalar Pi=LogicalScalar.ParseInvariant("3.14159265358979323846");
    /// <summary>水 1 m³ の重さ（kg）。</summary>
    private static readonly LogicalScalar WaterMass=LogicalScalar.FromInt64(1000);
    private static readonly ConditionalWeakTable<PhysicsShapeAsset,Solid>Solids=[];
    /// <summary>閉じた形の表面。三角形は、下を向いた面を上から見たとき、面積が正になる向きに並べる。</summary>
    private sealed record Surface(Fixed64Vector[]Corners,int[]Faces);
    /// <param name="Stretch">重さを 1 としたときの、物の軸のまわりの回りにくさ（m²）。</param>
    private sealed record Solid(Surface[]Parts,LogicalScalar Volume,Fixed64Vector Stretch);
    private static readonly Surface Cube=Facing([.. from Index in Enumerable.Range(0,8) select new Fixed64Vector(Sign(Index&1),Sign(Index&2),Sign(Index&4))],
        [0,1,3,0,3,2,4,6,7,4,7,5,0,4,5,0,5,1,2,3,7,2,7,6,0,2,6,0,6,4,1,5,7,1,7,3]);
    /// <summary>半径 1 の球。上下の半分の間に、カプセルの胴になる輪がある。円に囲まれた面積が変わらないように、角を少し外へ出してある。</summary>
    private static readonly Surface Globe=Facing(Circles(),[..
        from Ring in Enumerable.Range(0,Rings+1) from Step in Enumerable.Range(0,Around) let Here=Ring*Around+Step let Next=Ring*Around+(Step+1)%Around
        from Corner in (int[])[Here,Next,Next+Around,Here,Next+Around,Here+Around] select Corner]);
    private static Fixed64 Sign(int Bit){
        if(Bit!=0){ return Unit; }
        return -Unit;
    }
    private static Fixed64Vector[]Circles(){
        var Result=new List<Fixed64Vector>();
        var Step=Pi/LogicalScalar.FromInt64(Around/2);
        LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,Step,out var Once);
        Once.TryRotate(Logical.Vector3.UnitR,out var Side);
        LogicalScalar.TrySquareRoot(Step/Magnitude(Side.F),out var Wide);
        for(var Ring=0;Ring<=Rings+1;Ring++){
            var Turn=Ring;
            if(Ring>Rings/2){ Turn--; }
            LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,Pi*LogicalScalar.FromRatio(Turn,Rings),out var Rise);
            Rise.TryRotate(-Logical.Vector3.UnitU,out var Start);
            for(var Index=0;Index<Around;Index++){
                LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,Step*LogicalScalar.FromInt64(Index),out var Spin);
                Spin.TryRotate(Start*Wide,out var Point);
                Result.Add(Fixed64Vector.Narrow(Point));
            }
        }
        return [.. Result];
    }
    /// <summary>面の並ぶ向きをそろえる。元の並びは、全部が外向きか、全部が内向き。</summary>
    private static Surface Facing(Fixed64Vector[]Corners,int[]Faces){
        var Total=default(Fixed64);
        for(var Index=0;Index<Faces.Length;Index+=3){
            var (A,B,C)=(Corners[Faces[Index]],Corners[Faces[Index+1]],Corners[Faces[Index+2]]);
            Total-=Area(in A,in B,in C)*(A.U+B.U+C.U);
        }
        if(Total.Raw.Value>=0){ return new(Corners,Faces); }
        return new(Corners,[.. Faces.Reverse()]);
    }
    /// <summary>真上から見た面積の 2 倍。</summary>
    private static Fixed64 Area(in Fixed64Vector A,in Fixed64Vector B,in Fixed64Vector C)=>(B.R-A.R)*(C.F-A.F)-(B.F-A.F)*(C.R-A.R);
    /// <summary>表面の 1 点。場所は、計算の細かさをそろえるために拡大した値。</summary>
    private record struct Spot(Fixed64Vector Place,Fixed64 Deep,Fixed64 FlowR,Fixed64 FlowF,Fixed64 Density,Fixed64 Drag);
    /// <summary>水の中にある部分の合計。体積と面積は、どれも同じ倍率で大きい。</summary>
    private ref struct Collector(IWaterColumns Water,Fixed64 Bottom,Fixed64 Top,int Zoom) {
        private readonly IWaterColumns Water=Water;
        private readonly Fixed64 Bottom=Bottom;
        private readonly Fixed64 Top=Top;
        /// <summary>場所を 2 の何乗倍に拡大して計算するか。</summary>
        internal readonly int Zoom=Zoom;
        /// <summary>形の全体と、水の中の体積。</summary>
        internal Fixed64 Total;
        internal Fixed64 Under;
        /// <summary>水の重さを掛けた体積と、それを上へ押す場所に掛けた値。横から押す水が回す分も入る。</summary>
        internal Fixed64 Weight;
        internal Fixed64 WeightR;
        internal Fixed64 WeightF;
        internal Fixed64 Drag;
        internal Fixed64 MiddleR;
        internal Fixed64 MiddleF;
        /// <summary>流れと、流れが重心のまわりに回す向き。</summary>
        internal Fixed64 FlowR;
        internal Fixed64 FlowF;
        internal Fixed64 Spin;
        /// <summary>水の中の、下を向いた面積と、水面で切った面積。</summary>
        internal Fixed64 Front;
        internal Fixed64 Plane;
        internal Spot Read(Fixed64Vector Place){
            var Result=new Spot(){ Place=new(this.Enlarge(Place.R),this.Enlarge(Place.U),this.Enlarge(Place.F)) };
            if(this.Water.TryRead(Place.R,Place.F,this.Bottom,this.Top,out var Here)){
                (Result.Deep,Result.FlowR,Result.FlowF,Result.Density,Result.Drag)=(this.Enlarge(Here.Level-Place.U),Here.FlowR,Here.FlowF,Here.Density,Here.Drag);
            }
            return Result;
        }
        private readonly Fixed64 Enlarge(Fixed64 Value)=>Shift(Value,this.Zoom);
        internal void Face(in Spot A,in Spot B,in Spot C){
            // 内向きの、長さが面積の 2 倍の矢印。水が押す向きになる。
            var (ToB,ToC)=(B.Place-A.Place,C.Place-A.Place);
            var Area=new Fixed64Vector(ToB.F*ToC.U-ToB.U*ToC.F,ToB.R*ToC.F-ToB.F*ToC.R,ToB.U*ToC.R-ToB.R*ToC.U);
            this.Total-=Area.U*(A.Place.U+B.Place.U+C.Place.U);
            var (WetA,WetB,WetC)=(A.Deep.Raw.Value>0,B.Deep.Raw.Value>0,C.Deep.Raw.Value>0);
            if(!WetA&&!WetB&&!WetC){ return; }
            var Density=Max(Max(A.Density,B.Density),C.Density);
            var Drag=Max(Max(A.Drag,B.Drag),C.Drag);
            // 水面をまたぐ面では、1 つだけ離れた角の三角形を足すか引く。角の外では深さの式が同じなので、ちょうどの値になる。
            if(WetA&&WetB&&WetC){ this.Add(in A,in B,in C,Area,Density,Drag); }
            else if(WetA==WetB){ this.Corner(in C,in A,in B,Area,Density,Drag,WetC); }
            else if(WetB==WetC){ this.Corner(in A,in B,in C,Area,Density,Drag,WetA); }
            else{ this.Corner(in B,in C,in A,Area,Density,Drag,WetB); }
        }
        private void Corner(in Spot A,in Spot B,in Spot C,Fixed64Vector Area,Fixed64 Density,Fixed64 Drag,bool Wet){
            var ToB=A.Deep/(A.Deep-B.Deep);
            var ToC=A.Deep/(A.Deep-C.Deep);
            var Part=Area*(ToB*ToC);
            var (OnB,OnC)=(Between(in A,in B,ToB),Between(in A,in C,ToC));
            if(Wet){
                this.Add(in A,in OnB,in OnC,Part,Density,Drag);
                return;
            }
            this.Add(in A,in B,in C,Area,Density,Drag);
            this.Add(in A,in OnB,in OnC,default(Fixed64Vector)-Part,Density,Drag);
        }
        private static Spot Between(in Spot A,in Spot B,Fixed64 Share)=>new(){
            Place=A.Place+(B.Place-A.Place)*Share,FlowR=A.FlowR+(B.FlowR-A.FlowR)*Share,FlowF=A.FlowF+(B.FlowF-A.FlowF)*Share,
        };
        /// <summary>深さと、深さ × 場所を、三角形の上で足し合わせる。角の値だけから、ちょうどの値が決まる。</summary>
        private void Add(in Spot A,in Spot B,in Spot C,Fixed64Vector Push,Fixed64 Density,Fixed64 Drag){
            var Area=Push.U;
            var Deep=A.Deep+B.Deep+C.Deep;
            // 合計は、体積の 6 倍で持つ。
            var Under=Area*Deep;
            var Quarter=Of(Area.Raw.Value>>2);
            var R=Quarter*Weighed(in A,in B,in C,A.Place.R,B.Place.R,C.Place.R);
            var F=Quarter*Weighed(in A,in B,in C,A.Place.F,B.Place.F,C.Place.F);
            var High=Of(Weighed(in A,in B,in C,A.Place.U,B.Place.U,C.Place.U).Raw.Value>>2);
            this.Under+=Under;
            this.Drag+=Under*Drag;
            this.Weight+=Under*Density;
            this.WeightR+=(R-High*Push.R)*Density;
            this.WeightF+=(F-High*Push.F)*Density;
            this.MiddleR+=R;
            this.MiddleF+=F;
            this.Plane+=Area;
            if(Area.Raw.Value>0){ this.Front+=Area; }
            if((A.FlowR.Raw.Value|B.FlowR.Raw.Value|C.FlowR.Raw.Value|A.FlowF.Raw.Value|B.FlowF.Raw.Value|C.FlowF.Raw.Value)==0){ return; }
            this.FlowR+=Quarter*Weighed(in A,in B,in C,A.FlowR,B.FlowR,C.FlowR);
            this.FlowF+=Quarter*Weighed(in A,in B,in C,A.FlowF,B.FlowF,C.FlowF);
            this.Spin+=Quarter*Weighed(in A,in B,in C,Turning(in A),Turning(in B),Turning(in C));
        }
        /// <summary>角で決まる値に深さを掛けて、三角形の上で平均した値の 12 倍。</summary>
        private static Fixed64 Weighed(in Spot A,in Spot B,in Spot C,Fixed64 AtA,Fixed64 AtB,Fixed64 AtC){
            var Sum=AtA+AtB+AtC;
            return A.Deep*(Sum+AtA)+B.Deep*(Sum+AtB)+C.Deep*(Sum+AtC);
        }
        private static Fixed64 Turning(in Spot Spot)=>Spot.Place.F*Spot.FlowR-Spot.Place.R*Spot.FlowF;
        /// <summary>辺が <paramref name="Longest"/> より長い面を、4 つずつに分けて足す。</summary>
        internal void Split(in Spot A,in Spot B,in Spot C,Fixed64 Longest,int Splits){
            if(Splits==0||!Long(in A,in B)&&!Long(in B,in C)&&!Long(in C,in A)){
                this.Face(in A,in B,in C);
                return;
            }
            var (AB,BC,CA)=(this.Middle(in A,in B),this.Middle(in B,in C),this.Middle(in C,in A));
            this.Split(in A,in AB,in CA,Longest,Splits-1);
            this.Split(in AB,in B,in BC,Longest,Splits-1);
            this.Split(in CA,in BC,in C,Longest,Splits-1);
            this.Split(in AB,in BC,in CA,Longest,Splits-1);
            bool Long(in Spot From,in Spot To)=>Abs(From.Place.R-To.Place.R)>Longest||Abs(From.Place.F-To.Place.F)>Longest;
        }
        private Spot Middle(in Spot A,in Spot B){
            var Place=(A.Place+B.Place)*OneHalf;
            return this.Read(new(Shift(Place.R,-this.Zoom),Shift(Place.U,-this.Zoom),Shift(Place.F,-this.Zoom)));
        }
    }
    private static Fixed64 Shift(Fixed64 Value,int Bits){
        if(Bits>=0){
            if(Bits>=64){
                if(Value.Raw.Value!=0){ throw new OverflowException(); }
                return default;
            }
            var Shifted=Value.Raw.Value<<Bits;
            if((Shifted>>Bits)!=Value.Raw.Value){ throw new OverflowException(); }
            return Of(Shifted);
        }
        var Right=-Bits;
        if(Right>=64){
            if(Value.Raw.Value<0){ return Of(-1); }
            return default;
        }
        return Of(Value.Raw.Value>>Right);
    }
    /// <summary>水が剛体を押す力。水に触れていなければ <see cref="WaterPush.Under"/> が 0。</summary>
    /// <param name="CellSize">水の様子が変わる細かさ（m）。表面をこれに合わせて細かく分ける。0 なら、水面は平ら。</param>
    /// <exception cref="OverflowException">形か速さが大きすぎて、64 ビットで計算できない。</exception>
    internal static WaterPush Measure(in FloatingBody Body,IWaterColumns Water,Fixed64 CellSize,LogicalScalar Gravity,LogicalScalar DeltaSeconds){
        var Collider=Body.Collider;
        var Axes=Fixed64Axes.Narrow(Body.Rotation);
        var Centre=default(Fixed64Vector);
        if(!Collider.Center.Equals(default)){ Centre=Axes.Rotate(Fixed64Vector.Narrow(Collider.Center)); }
        Fixed64Vector Reach,Stretch;
        LogicalScalar Volume;
        Collector Sum;
        switch(Collider.Shape){
            case ColliderShape.Box: {
                var Size=Fixed64Vector.Narrow(Collider.HalfExtents);
                Reach=Axes.R.Size*Size.R+Axes.U.Size*Size.U+Axes.F.Size*Size.F;
                Volume=Collider.HalfExtents.R*Collider.HalfExtents.U*Collider.HalfExtents.F*LogicalScalar.FromInt64(8);
                Stretch=Spread(Size);
                Sum=Zoomed(Water,Centre-Reach,Centre+Reach);
                Skin(ref Sum,Cube,new(Axes.R*Size.R,Axes.U*Size.U,Axes.F*Size.F),Centre,default,CellSize);
                break;
            }
            case ColliderShape.Sphere:
            case ColliderShape.Capsule: {
                var Radius=Narrow(Collider.Radius);
                var Half=default(Fixed64);
                if(Collider.Shape==ColliderShape.Capsule){ Half=Narrow(Collider.HalfHeight); }
                Volume=Collider.Radius*Collider.Radius*Pi*(Widen(Half+Half)+Collider.Radius*LogicalScalar.FromRatio(4,3));
                Stretch=Spread(new(Radius,Radius+Half,Radius));
                if(Half.Raw.Value==0){ Stretch=new Fixed64Vector(Radius*Radius,Radius*Radius,Radius*Radius)*(Whole(2)/Whole(5)); }
                Reach=(Axes.U*Half).Size+new Fixed64Vector(Radius,Radius,Radius);
                Sum=Zoomed(Water,Centre-Reach,Centre+Reach);
                // 水のマスより小さい球は、球を水平に切った式で求める。
                if(Half.Raw.Value==0&&(CellSize.Raw.Value==0||Radius<=CellSize)){ Ball(ref Sum,Water,Centre,Radius); }
                else{ Skin(ref Sum,Globe,new(Axes.R*Radius,Axes.U*Radius,Axes.F*Radius),Centre,Axes.U*Half,CellSize); }
                break;
            }
            case ColliderShape.ConvexAsset when Body.Asset is not null:
            case ColliderShape.Compound when Body.Asset is not null: {
                var Solid=SolidOf(Body.Asset);
                (Volume,Stretch)=(Solid.Volume,Solid.Stretch);
                var Lowest=new Fixed64Vector(Of(long.MaxValue),Of(long.MaxValue),Of(long.MaxValue));
                var Highest=new Fixed64Vector(Of(long.MinValue),Of(long.MinValue),Of(long.MinValue));
                foreach(var Part in Solid.Parts){
                    foreach(var Corner in Part.Corners){
                        var Place=Axes.Rotate(Corner)+Centre;
                        Lowest=new(Min(Lowest.R,Place.R),Min(Lowest.U,Place.U),Min(Lowest.F,Place.F));
                        Highest=new(Max(Highest.R,Place.R),Max(Highest.U,Place.U),Max(Highest.F,Place.F));
                    }
                }
                Sum=Zoomed(Water,Lowest,Highest);
                foreach(var Part in Solid.Parts){ Skin(ref Sum,Part,in Axes,Centre,default,CellSize); }
                break;
            }
            default:return default;
        }
        if(Volume<=LogicalScalar.Zero||Sum.Under.Raw.Value<=0||Sum.Total.Raw.Value<=0){ return default; }
        return Settle(in Body,in Sum,in Axes,Stretch,Narrow(Volume*WaterMass/Body.Mass),Narrow(Gravity),Narrow(DeltaSeconds));
    }
    /// <summary>形の半分の大きさから、箱とみなした回りにくさを求める。</summary>
    private static Fixed64Vector Spread(Fixed64Vector Size){
        var (R,U,F)=(Size.R*Size.R*Third,Size.U*Size.U*Third,Size.F*Size.F*Third);
        return new(U+F,R+F,R+U);
    }
    /// <summary>形の大きさが 1～2 ほどになるように拡大する。小石も大きな船も、同じ細かさで計算できる。</summary>
    private static Collector Zoomed(IWaterColumns Water,Fixed64Vector Lowest,Fixed64Vector Highest){
        var Size=Highest-Lowest;
        var Bits=(ulong)Math.Max(Max(Max(Size.R,Size.U),Size.F).Raw.Value,1);
        return new(Water,Lowest.U,Highest.U,Math.Clamp(BitOperations.LeadingZeroCount(Bits)-31,-16,16));
    }
    /// <summary>表面の全部の三角形を足す。</summary>
    /// <param name="Half">上半分を上へ、下半分を下へずらす長さ（カプセルの胴）。</param>
    private static void Skin(ref Collector Sum,Surface Surface,in Fixed64Axes Axes,Fixed64Vector Centre,Fixed64Vector Half,Fixed64 CellSize){
        const int Few=160;
        var Count=Surface.Corners.Length;
        Span<Spot>Spots=stackalloc Spot[Few];
        if(Count>Few){ Spots=new Spot[Count]; }
        for(var Index=0;Index<Count;Index++){
            var Place=Axes.Rotate(Surface.Corners[Index])+Centre;
            if(Index*2<Count){ Place-=Half; }
            else{ Place+=Half; }
            Spots[Index]=Sum.Read(Place);
        }
        var Faces=Surface.Faces;
        var Longest=Shift(CellSize*Whole(CellsPerEdge),Sum.Zoom);
        for(var Index=0;Index<Faces.Length;Index+=3){
            ref readonly var A=ref Spots[Faces[Index]];
            ref readonly var B=ref Spots[Faces[Index+1]];
            ref readonly var C=ref Spots[Faces[Index+2]];
            if(CellSize.Raw.Value==0){ Sum.Face(in A,in B,in C); }
            else{ Sum.Split(in A,in B,in C,Longest,MostSplits); }
        }
    }
    private static void Ball(ref Collector Sum,IWaterColumns Water,Fixed64Vector Centre,Fixed64 Radius){
        if(!Water.TryRead(Centre.R,Centre.F,Centre.U-Radius,Centre.U+Radius,out var Here)){ return; }
        // 直径を 1 とした深さ x では、体積の割合が x²(3-2x) になる。
        var Deep=Min((Here.Level-(Centre.U-Radius))/(Radius+Radius),Unit);
        if(Deep.Raw.Value<=0){ return; }
        var Share=Deep*Deep*(Whole(3)-Deep-Deep);
        var Place=new Fixed64Vector(Shift(Centre.R,Sum.Zoom),default,Shift(Centre.F,Sum.Zoom))*Share;
        (Sum.Total,Sum.Under,Sum.Weight,Sum.Drag)=(Unit,Share,Share*Here.Density,Share*Here.Drag);
        (Sum.MiddleR,Sum.MiddleF,Sum.WeightR,Sum.WeightF)=(Place.R,Place.F,Place.R*Here.Density,Place.F*Here.Density);
        (Sum.FlowR,Sum.FlowF,Sum.Spin)=(Share*Here.FlowR,Share*Here.FlowF,Place.F*Here.FlowR-Place.R*Here.FlowF);
        // ほかの形では、面積を 2 倍、体積を 6 倍で持つ。
        var Broad=Third/Shift(Radius,Sum.Zoom);
        Sum.Plane=Broad*Whole(3)*Deep*(Unit-Deep);
        Sum.Front=Broad*Min(Deep*Whole(3)*(Unit-Deep),Unit-Of(Unit.Raw.Value>>2));
        if(Deep>OneHalf){ Sum.Front=Broad*(Unit-Of(Unit.Raw.Value>>2)); }
    }
    /// <summary>合計から力を求める。途中は、物の重さを 1 として計算する。</summary>
    /// <param name="Heavy">全部沈んだときに押しのける水（密度 1）が、物の何倍重いか。</param>
    private static WaterPush Settle(in FloatingBody Body,in Collector Sum,in Fixed64Axes Axes,Fixed64Vector Stretch,Fixed64 Heavy,Fixed64 Strength,Fixed64 DeltaSeconds){
        var Share=Min(Sum.Under/Sum.Total,Unit);
        if(Share.Raw.Value<=0){ return default; }
        var Density=Sum.Weight/Sum.Under;
        var Displaced=Sum.Weight/Sum.Total*Heavy;
        // 面積は 2 倍、体積は 6 倍で足してあるので、3 を掛ける。1 m 沈むと増える、押しのけた水の重さになる。
        var PerMetre=Shift(Density*Heavy*Whole(3)/Sum.Total,Sum.Zoom);
        var Front=PerMetre*Sum.Front;
        var Plane=PerMetre*Max(Sum.Plane,default);
        var Fall=Strength*DeltaSeconds;
        // 水の中の物が上下に動くときは、まわりの水も一緒に動く。押しのけている水の半分だけ物が重いとみなすので、軽い物が弾け飛ばない。
        // 最後の項は、1 ティックで釣り合う深さを通り過ぎるほど薄い物が、震え続けるのを防ぐ。
        var Soft=Unit/(Unit+Displaced*OneHalf+Front*Fall*DeltaSeconds);
        var Velocity=Fixed64Vector.Narrow(Body.Velocity.Linear);
        // 浮く力は、このティックで進んだ先の深さから決める。今の深さで決めると、薄い物は水面を飛び越えて跳ね続ける。
        var Weight=Strength*Narrow(Body.GravityFactor);
        var Lift=Max(Weight+(Displaced*Strength-Plane*Fall*Velocity.U-Weight)*Soft,default);
        // 水に支えられている物には Drag がそのまま、沈んでいく物には、沈んだ割合だけ働く。1 ティックに変える速さは、水との差の半分まで。
        var Fastest=OneHalf/DeltaSeconds;
        var Rate=Min(Max(Sum.Drag/Sum.Under,default)*Max(Share,Min(Displaced,Unit)),Fastest);
        // 上下に動く物は、速さの 2 乗に比例する力でも水を押し分ける。
        var RateUp=Min(Rate+OneHalf*Front*Abs(Velocity.U)*Soft,Fastest);
        var (FlowR,FlowF)=(Sum.FlowR/Sum.Under,Sum.FlowF/Sum.Under);
        var Force=new Fixed64Vector((FlowR-Velocity.R)*Rate,Lift-Velocity.U*RateUp,(FlowF-Velocity.F)*Rate);
        // 回る動きも、同じ割合で遅くなる。流れが場所で違えば、その差が物を水平に回す。
        var Turning=Fixed64Vector.Narrow(Body.Velocity.Angular);
        var Slow=new Fixed64Vector(Axes.R.Dot(Turning)*Stretch.R,Axes.U.Dot(Turning)*Stretch.U,Axes.F.Dot(Turning)*Stretch.F)*Rate;
        var Torque=default(Fixed64Vector)-Axes.Rotate(Slow);
        if((FlowR.Raw.Value|FlowF.Raw.Value)!=0){
            var Spin=(Sum.Spin-(Sum.MiddleF*FlowR-Sum.MiddleR*FlowF))/Sum.Under;
            Torque+=new Fixed64Vector(default,Shift(Spin,-Sum.Zoom)*Rate,default);
        }
        var Raise=Heavy*Strength*Soft;
        Torque+=new Fixed64Vector(-(Shift(Sum.WeightF/Sum.Total,-Sum.Zoom)*Raise),default,Shift(Sum.WeightR/Sum.Total,-Sum.Zoom)*Raise);
        return new(Force.Widen()*Body.Mass,Torque.Widen()*Body.Mass,Widen(Share));
    }
    /// <summary>当たりの形を、物の軸で見た三角形の並びで表す。球とカプセルは多面体にする。</summary>
    internal static IEnumerable<(Fixed64Vector[]Corners,int[]Faces)>SurfacesOf(in PlacedShape Body){
        switch(Body.Shape){
            case ColliderShape.Box:return [Scaled(Cube,Fixed64Vector.Narrow(Body.HalfExtents),default)];
            case ColliderShape.Sphere:return [Scaled(Globe,Even(Body.Radius),default)];
            case ColliderShape.Capsule:return [Scaled(Globe,Even(Body.Radius),Narrow(Body.HalfHeight))];
        }
        if(Body.Asset is not{ } Asset){ return []; }
        if(Asset.Kind==PhysicsShapeAssetKind.StaticTriangleMesh){ return [([.. Asset.Vertices.Select(Fixed64Vector.Narrow)],[.. Asset.Indices])]; }
        return SolidOf(Asset).Parts.Select(static Part=>(Part.Corners,Part.Faces));
    }
    private static Fixed64Vector Even(LogicalScalar Radius)=>new(Narrow(Radius),Narrow(Radius),Narrow(Radius));
    private static (Fixed64Vector[],int[])Scaled(Surface Surface,Fixed64Vector Size,Fixed64 Half){
        var Corners=new Fixed64Vector[Surface.Corners.Length];
        for(var Index=0;Index<Corners.Length;Index++){
            var Corner=Surface.Corners[Index];
            var Lift=Half;
            if(Index*2<Corners.Length){ Lift=-Half; }
            Corners[Index]=new(Corner.R*Size.R,Corner.U*Size.U+Lift,Corner.F*Size.F);
        }
        return (Corners,Surface.Faces);
    }
    /// <summary>素材の形を、三角形で囲まれた形に直す。素材は変わらないので、1 度だけ作る。</summary>
    private static Solid SolidOf(PhysicsShapeAsset Asset)=>Solids.GetValue(Asset,static Asset=>{
        List<Surface>Parts=[];
        var Volume=LogicalScalar.Zero;
        IReadOnlyList<PhysicsShapeAsset>Children=[Asset];
        if(Asset.Kind==PhysicsShapeAssetKind.Compound){ Children=Asset.Children; }
        foreach(var Child in Children){
            if(!TryClose(Child,out var Corners,out var Faces)){ continue; }
            Parts.Add(Facing([.. Corners.Select(Fixed64Vector.Narrow)],[.. Faces]));
            // 中の 1 点と面で作る四面体の体積を足す。
            var Middle=Logical.Vector3.Zero;
            foreach(var Corner in Corners){ Middle+=Corner; }
            Middle/=LogicalScalar.FromInt64(Corners.Count);
            var Six=LogicalScalar.Zero;
            for(var Index=0;Index<Faces.Count;Index+=3){
                Six+=Magnitude(Logical.Vector3.Dot(Corners[Faces[Index]]-Middle,Logical.Vector3.Cross(Corners[Faces[Index+1]]-Middle,Corners[Faces[Index+2]]-Middle)));
            }
            Volume+=Six/LogicalScalar.FromInt64(6);
        }
        return new([.. Parts],Volume,Spread(Fixed64Vector.Narrow((Asset.Bounds.Max-Asset.Bounds.Min)/LogicalScalar.FromInt64(2))));
    });
    private static bool TryClose(PhysicsShapeAsset Asset,out IReadOnlyList<Logical.Vector3>Corners,out IReadOnlyList<int>Faces){
        (Corners,Faces)=(Asset.Vertices,Asset.Indices);
        if(Asset.Kind!=PhysicsShapeAssetKind.Convex){ return false; }
        if(Asset.PlaneCount>0){ return true; }
        // 点だけの形は、点を包む面を作る。
        var Points=new Vector3[Asset.Vertices.Count];
        for(var Index=0;Index<Points.Length;Index++){
            if(!Asset.Vertices[Index].TryToSingle(out Points[Index])){ return false; }
        }
        if(!ConvexHull.TryBuild(Points,out var Cells,out var Indices)){ return false; }
        (Corners,Faces)=([.. Cells.Select(static Cell=>Cell.ToPoint())],Indices);
        return true;
    }
    private static LogicalScalar Magnitude(LogicalScalar Value){
        if(Value<LogicalScalar.Zero){ return -Value; }
        return Value;
    }
}
