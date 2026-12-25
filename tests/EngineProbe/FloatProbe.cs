using System.Diagnostics;
using System.Text.Json.Nodes;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;

namespace AIGameEngine.EngineProbe;

/// <summary>水が剛体を押す力を、重さと密度の式、流れの速さ、水平と比べる。水の格子は使わず、決まった形の水を与える。</summary>
internal static class FloatProbe{
    private const int TickRate=60;
    private const double Gravity=9.80665;

    /// <summary>試験の側で決める水。答える前に値を直しておき、水を読む時間が、力を求める時間に混ざらないようにする。</summary>
    private sealed class Pool:IWaterColumns{
        private LogicalScalar Lean;
        private Fixed64 Rise;
        private Fixed64 Here;
        private WaterColumn Still=new(default,default,default,Near(Number(1)),Near(Number(2)));
        internal double Slope{set=>(this.Lean,this.Rise)=(Number(value),Near(Number(value)));}
        internal Logical.Vector3 Flow{set=>this.Still=this.Still with{FlowR=Near(value.R),FlowF=Near(value.F)};}
        internal double Density{set=>this.Still=this.Still with{Density=Near(Number(value))};}
        internal double Drag{set=>this.Still=this.Still with{Drag=Near(Number(value))};}
        /// <summary>剛体の重心。水は、ここから見た場所で答える。</summary>
        internal Logical.Vector3 Centre{set=>this.Here=Near(value.R*this.Lean-value.U);}
        public bool TryRead(Fixed64 R,Fixed64 F,Fixed64 Bottom,Fixed64 Top,out WaterColumn Water){
            Water=this.Still with{Level=this.Here+R*this.Rise};
            return true;
        }
    }

    /// <summary>1 つの剛体を、水だけがある世界で動かす。</summary>
    private sealed class Scene{
        internal readonly DeterministicPhysicsWorld World=new();
        internal readonly Pool Water=new();
        private static readonly LogicalScalar Second=LogicalScalar.FromRatio(1,TickRate);
        private Fixed64 Cell;
        internal double CellSize{set=>this.Cell=Near(Number(value));}
        private readonly Entity Body=new(1,1);
        private ulong Tick;
        internal Scene(Collider Collider,double Mass,double Height,LogicalQuaternion? Turn=null,PhysicsShapeAsset? Asset=null){
            if(Asset!=null){
                this.World.Shapes.Add(Asset);
                Collider.Asset=Asset.Id;
            }
            var Status=this.World.Upsert(new(this.Body,2,Collider,new RigidBody{Mass=Number(Mass)},new(0,Number(Height),0),Turn??LogicalQuaternion.Identity,PhysicsVelocity.Zero));
            if(Status!=PhysicsUpdateStatus.Success){throw new InvalidOperationException($"剛体を置けません: {Status}");}
        }
        internal PhysicsBodyState State{
            get{
                this.World.TryGetBodyState(this.Body,out var Result);
                return Result;
            }
        }
        internal WaterPush Measure(){
            this.World.TryGetFloating(this.Body,out var Floating);
            this.Water.Centre=Floating.Position;
            return WaterFloat.Measure(in Floating,this.Water,this.Cell,DeterministicPhysicsWorld.GravityStrength,Second);
        }
        internal void Step(int Ticks,Action? Each=null){
            for(var Index=0;Index<Ticks;Index++){
                this.Tick++;
                var Push=this.Measure();
                if(!Push.Under.IsZero){this.World.Commands.Water(this.Tick,1UL<<61,0,this.Body,Push.Force,Push.Torque);}
                this.World.Step(this.Tick,TickRate);
                Each?.Invoke();
            }
        }
    }

    /// <summary>落ち着いた深さを、押しのけた水の重さ＝物の重さ、から解いた深さと比べる。箱、球、立てたカプセル、寝かせたカプセル、凸の形、複合の形。</summary>
    internal static JsonObject Depth(){
        var Result=new JsonObject();
        var Worst=0.0;
        void Check(string Name,Scene Scene,double Lowest,double Height,Func<double,double> VolumeUnder,double Mass,double Density){
            Scene.Water.Density=Density;
            Scene.Step(TickRate*20);
            // 式の側は、沈んだ体積が Mass/(1000・Density) になる深さを二分探索で求める。
            var (Low,High)=(0.0,Height);
            for(var Index=0;Index<100;Index++){
                var Try=(Low+High)/2;
                if(VolumeUnder(Try)*Density*1000<Mass){Low=Try;}else{High=Try;}
            }
            var Actual=-(Value(Scene.State.Position.U)+Lowest);
            var Error=Math.Abs(Actual/Low-1)*100;
            Result[Name]=Error;
            Worst=Math.Max(Worst,Error);
        }
        foreach(var Share in (double[])[0.2,0.5,0.9]){
            // 0.6×0.4×1.0 m の箱。
            var BoxVolume=0.6*0.4*1.0;
            Check($"box{Share}",new(Box(0.3,0.2,0.5),BoxVolume*1000*Share,0.3),-0.2,0.4,Depth=>0.6*1.0*Depth,BoxVolume*1000*Share,1);
            var BallVolume=4/3.0*Math.PI*0.027;
            Check($"ball{Share}",new(new(){Shape=ColliderShape.Sphere,Radius=Number(0.3)},BallVolume*1000*Share,0.3),-0.3,0.6,Depth=>Cap(0.3,Depth),BallVolume*1000*Share,1);
            var PillVolume=Math.PI*0.04*0.8+4/3.0*Math.PI*0.008;
            var Pill=new Collider{Shape=ColliderShape.Capsule,Radius=Number(0.2),HalfHeight=Number(0.4)};
            Check($"lying{Share}",new(Pill,PillVolume*1000*Share,0.2,Turn(Logical.Vector3.UnitF,Math.PI/2)),-0.2,0.4,Depth=>Segment(0.2,Depth)*0.8+Cap(0.2,Depth),PillVolume*1000*Share,1);
        }
        // 重い水では、同じ箱が浅く浮く。
        Check("denseWater",new(Box(0.3,0.2,0.5),120,0.3),-0.2,0.4,Depth=>0.6*Depth,120,1.6);
        // 高さ 0.6 m、底面が 1 辺 1 m の四角い台。点だけの形と、面を持つ形。
        Logical.Vector3[] Corners=[At(-0.5,-0.3,-0.5),At(0.5,-0.3,-0.5),At(-0.5,-0.3,0.5),At(0.5,-0.3,0.5),At(-0.3,0.3,-0.3),At(0.3,0.3,-0.3),At(-0.3,0.3,0.3),At(0.3,0.3,0.3)];
        double Table(double Depth){
            var Side=1-0.4*Depth/0.6;
            return Depth/3*(1+Side+Side*Side);
        }
        Check("convexPoints",new(new(){Shape=ColliderShape.ConvexAsset},250,0.3,Asset:PhysicsShapeAsset.CreateConvex("points",Corners)),-0.3,0.6,Table,250,1);
        // 離れた 2 つの箱でできた、いかだ。
        var Compound=PhysicsShapeAsset.CreateCompound("raft",[Block("left",-0.9),Block("right",0.9)]);
        Check("compound",new(new(){Shape=ColliderShape.Compound},200,0.3,Asset:Compound),-0.2,0.4,Depth=>2*0.6*1.0*Depth,200,1);
        Result["worstErrorPercent"]=Worst;
        Result["shapes"]=Result.Count-1;
        // 水面より上では何も受けず、全部沈めば体積の分だけ受ける。
        Scene Above=new(Box(0.3,0.2,0.5),240,0.21);
        Scene Below=new(Box(0.3,0.2,0.5),240,-3);
        Result["nothingAbove"]=Above.Measure()==default;
        Result["fullUnder"]=Math.Abs(Value(Below.Measure().Under)-1);
        return Result;
    }

    /// <summary>一様な流れに置いた物は、流れの速さに近づき、追い越さない。流れが無ければ止まる。</summary>
    internal static JsonObject Drift(){
        var Fastest=0.0;
        var Slowest=double.MaxValue;
        var Sideways=0.0;
        var Turned=0.0;
        foreach(var (Shape,Mass) in ((Collider,double)[])[(Box(0.3,0.2,0.5),120),(new(){Shape=ColliderShape.Sphere,Radius=Number(0.3)},50),(new(){Shape=ColliderShape.Capsule,Radius=Number(0.2),HalfHeight=Number(0.4)},60)]){
            foreach(var Speed in (double[])[0.2,1.5,6]){
                var Turning=LogicalQuaternion.Identity;
                if(Shape.Shape==ColliderShape.Capsule){Turning=Turn(Logical.Vector3.UnitF,Math.PI/2);}
                var Scene=new Scene(Shape,Mass,0,Turning);
                Scene.Water.Flow=new(Number(Speed*0.6),0,Number(Speed*0.8));
                Scene.Step(TickRate*12,()=>{
                    var Moving=Scene.State.Velocity.Linear;
                    var Along=Value(Moving.R)*0.6+Value(Moving.F)*0.8;
                    Fastest=Math.Max(Fastest,Along/Speed);
                    Sideways=Math.Max(Sideways,Math.Abs(Value(Moving.R)*0.8-Value(Moving.F)*0.6)/Speed);
                });
                var Last=Scene.State.Velocity;
                Slowest=Math.Min(Slowest,(Value(Last.Linear.R)*0.6+Value(Last.Linear.F)*0.8)/Speed);
                Turned=Math.Max(Turned,Math.Abs(Value(Last.Angular.U)));
            }
        }
        // 止まった水へ、速さを持って入った物は止まる。
        var Thrown=new Scene(Box(0.3,0.2,0.5),120,0);
        Thrown.World.Commands.SetVelocity(1,1,0,new(1,1),new(5,0,0),new(0,3,0));
        Thrown.Step(TickRate*12);
        return new(){["fastestShare"]=Fastest,["slowestShare"]=Slowest,["sidewaysShare"]=Sideways,["turnSpeed"]=Turned,["stopSpeed"]=Math.Abs(Value(Thrown.State.Velocity.Linear.R))+Math.Abs(Value(Thrown.State.Velocity.Angular.U))};
    }

    /// <summary>傾けて置いた船（平たい箱）は起き上がり、揺れが小さくなる。傾いた水面では、水面に沿って傾く。</summary>
    internal static JsonObject Upright(){
        double Tilt(Scene Scene){
            Scene.State.Rotation.TryRotate(Logical.Vector3.UnitU,out var Up);
            return Math.Atan2(Math.Sqrt(Value(Up.R)*Value(Up.R)+Value(Up.F)*Value(Up.F)),Value(Up.U))*180/Math.PI;
        }
        // 幅 2 m、長さ 4 m、高さ 0.6 m、半分まで沈む船を、30 度傾ける。
        var Ship=new Scene(Box(1,0.3,2),2400,0,Turn(Logical.Vector3.UnitF,Math.PI/6)){CellSize=0.25};
        var Swings=new double[4];
        for(var Index=0;Index<Swings.Length;Index++){
            Ship.Step(TickRate*3,()=>Swings[Index]=Math.Max(Swings[Index],Tilt(Ship)));
        }
        Ship.Step(TickRate*8);
        // 100 分の 5 傾いた水面。
        var Leaning=new Scene(Box(1,0.3,2),2400,0){CellSize=0.25};
        Leaning.Water.Slope=0.05;
        Leaning.Step(TickRate*20);
        Leaning.State.Rotation.TryRotate(Logical.Vector3.UnitR,out var Side);
        // 沈んでいる形が同じなら、向きを反転しても同じ力で反対に回る。
        var Left=new Scene(Box(1,0.3,2),2400,0,Turn(Logical.Vector3.UnitF,0.3)).Measure();
        var Right=new Scene(Box(1,0.3,2),2400,0,Turn(Logical.Vector3.UnitF,-0.3)).Measure();
        return new(){["finalTiltDegrees"]=Tilt(Ship),["swingsShrink"]=Swings[0]>Swings[1]&&Swings[1]>Swings[2]&&Swings[2]>Swings[3],["firstSwingDegrees"]=Swings[0],["lastSwingDegrees"]=Swings[3],
            ["slopeErrorPercent"]=Math.Abs(Value(Side.U)/Value(Side.R)/0.05-1)*100,["mirrorError"]=Math.Abs(Value(Left.Torque.F)+Value(Right.Torque.F))/Math.Max(Math.Abs(Value(Left.Torque.F)),1e-6)};
    }

    /// <summary>薄く軽い板を深く沈めて放しても、跳ね続けず、水面で落ち着いて眠る。眠った後に水面が変わると起きるかは、部品の試験で見る。</summary>
    internal static JsonObject Light(){
        var Highest=double.MinValue;
        var Late=0.0;
        var Faulted=0;
        foreach(var (R,U,F,Mass) in ((double,double,double,double)[])[(0.5,0.025,0.5,0.5),(0.05,0.05,0.05,0.01),(1,0.01,0.2,0.2),(0.02,1,0.02,0.1)]){
            var Scene=new Scene(Box(R,U,F),Mass,-1.5,Turn(new(Number(0.6),0,Number(0.8)),0.4));
            Scene.Step(TickRate*10,()=>Highest=Math.Max(Highest,Value(Scene.State.Position.U)));
            Scene.Step(TickRate*10,()=>Late=Math.Max(Late,Math.Abs(Value(Scene.State.Velocity.Linear.U))));
            Faulted+=Scene.World.Events.Count(Item=>Item.Type==PhysicsEventType.Fault);
        }
        // 毎ティック水に押されていても、眠りに入る。
        var Calm=new Scene(Box(0.3,0.2,0.5),120,0);
        var Slept=-1;
        var Tick=0;
        Calm.Step(TickRate*20,()=>{
            Tick++;
            if(Slept<0&&Calm.State.IsSleeping){Slept=Tick;}
        });
        return new(){["highestMetres"]=Highest,["lateSpeed"]=Late,["faults"]=Faulted,["sleptAtTick"]=Slept};
    }

    /// <summary>1.2 m の箱 100 個を、0.25 m のマスの水に浮かべたときに、水が押す力を求める時間。</summary>
    internal static JsonObject Speed(){
        const int Bodies=100;
        var Scene=new Scene(Box(0.6,0.3,0.6),400,0,Turn(new(Number(0.6),0,Number(0.8)),0.2)){CellSize=0.25};
        double Best=double.MaxValue;
        // 初めの回は、実行しながらの最適化がまだ済んでいない。一番速い回が、計算そのものの時間に近い。
        for(var Round=0;Round<600;Round++){
            var Started=Stopwatch.GetTimestamp();
            for(var Index=0;Index<Bodies;Index++){Scene.Measure();}
            Best=Math.Min(Best,Stopwatch.GetElapsedTime(Started).TotalMilliseconds);
        }
        return new(){["millisecondsFor100"]=Best};
    }

    /// <summary>水と箱を置いたゲーム（tests/WaterBodyProbe）を、窓なしで動かす。1 本と 8 本のスレッドで、結果を比べる。</summary>
    internal static JsonObject Game(){
        var Result=GameProcess.Play("WaterBodyProbe","float",1);
        var Many=GameProcess.Play("WaterBodyProbe","float",8);
        Result["threadsSame"]=JsonNode.DeepEquals(Result["digest"],Many["digest"]);
        return Result;
    }

    private static Collider Box(double R,double U,double F)=>new(){Shape=ColliderShape.Box,HalfExtents=At(R,U,F)};
    private static PhysicsShapeAsset Block(string Name,double Middle)=>PhysicsShapeAsset.CreateConvex(Name,[..
        from R in (double[])[-0.3,0.3] from U in (double[])[-0.2,0.2] from F in (double[])[-0.5,0.5] select At(Middle+R,U,F)]);
    private static Logical.Vector3 At(double R,double U,double F)=>new(Number(R),Number(U),Number(F));
    private static LogicalScalar Number(double Value)=>LogicalScalar.ParseInvariant(Value.ToString("F12",System.Globalization.CultureInfo.InvariantCulture));
    private static Fixed64 Near(LogicalScalar Value){
        Value.TryToScaledInt64(32,out var Bits);
        return new(new(Bits));
    }
    private static double Value(LogicalScalar Number){
        Number.TryToSingle(out var Result);
        return Result;
    }
    private static LogicalQuaternion Turn(Logical.Vector3 Axis,double Angle){
        LogicalQuaternion.TryCreateAxisAngle(Axis,Number(Angle),out var Result);
        return Result;
    }
    /// <summary>球を下から Depth まで切った体積。</summary>
    private static double Cap(double Radius,double Depth)=>Math.PI*Depth*Depth*(3*Radius-Depth)/3;
    /// <summary>円を下から Depth まで切った面積。</summary>
    private static double Segment(double Radius,double Depth)=>Radius*Radius*Math.Acos((Radius-Depth)/Radius)-(Radius-Depth)*Math.Sqrt(Math.Max(2*Radius*Depth-Depth*Depth,0));
}
