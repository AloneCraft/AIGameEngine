using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>関節の動きを、手計算の答えと比べる。</summary>
public sealed class JointSpec {
    private static LogicalScalar S(double Value)=>LogicalScalar.FromSingle((float)Value);
    private static double D(LogicalScalar Value){
        Assert.True(Value.TryToSingle(out var Result));
        return Result;
    }
    private static Entity Id(int Value)=>new(Value,1);
    private static void Box(DeterministicPhysicsWorld World,int Id,double?Mass,double R,double U,double F,double Half=0.1,bool Gravity=true,double HalfR=0){
        RigidBody?Rigid=null;
        if(Mass is { } Value){ Rigid=new RigidBody { Mass=S(Value),GravityFactor=S(Gravity?1:0) }; }
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(JointSpec.Id(Id),(ulong)Id,
            new Collider { HalfExtents=new(S(HalfR>0?HalfR:Half),S(Half),S(Half)) },Rigid,new(S(R),S(U),S(F)),LogicalQuaternion.Identity,default)));
    }
    /// <summary>世界の点 (R,U,F) で、軸を Frame の +U にしてつなぐ。</summary>
    private static void Join(DeterministicPhysicsWorld World,int Id,int First,int Second,double R,double U,double F,Joint Settings,LogicalQuaternion?Frame=null){
        var Point=new Logical.Vector3(S(R),S(U),S(F));
        var Turn=Frame??LogicalQuaternion.Identity;
        Assert.True(World.TryGetBodyState(JointSpec.Id(First),out var A));
        var Other=Logical.Vector3.Zero;
        if(Second!=0){
            Assert.True(World.TryGetBodyState(JointSpec.Id(Second),out var B));
            Other=B.Position;
        }
        Assert.Equal(PhysicsUpdateStatus.Success,World.UpsertJoint(new(JointSpec.Id(Id),(ulong)Id,Settings,JointSpec.Id(First),Second==0?default:JointSpec.Id(Second),
            new JointPlacement { FirstPoint=Point-A.Position,FirstFrame=Turn,SecondPoint=Point-Other,SecondFrame=Turn })));
    }
    private static LogicalQuaternion Turn(Logical.Vector3 Axis,double Angle){
        Assert.True(LogicalQuaternion.TryCreateAxisAngle(Axis,S(Angle),out var Result));
        return Result;
    }
    private static (double R,double U,double F) At(DeterministicPhysicsWorld World,int Id){
        Assert.True(World.TryGetBodyState(JointSpec.Id(Id),out var State));
        return (D(State.Position.R),D(State.Position.U),D(State.Position.F));
    }

    [Fact]public void APendulumSwingsWithThePeriodOfTheEquation(){
        var World=new DeterministicPhysicsWorld();
        // 長さ 1 m、小さな箱。周期は 2π√((L²+I/m)/(gL))。
        const double Swing=0.1;
        Box(World,1,2,Math.Sin(Swing),-Math.Cos(Swing),0,0.05);
        Join(World,9,1,0,0,0,0,new Joint { Type=JointType.Ball });
        var Expected=2*Math.PI*Math.Sqrt((1+2*0.05*0.05/3)/9.80665);
        var Crossings=new List<double>();
        var Before=At(World,1).R;
        for(var Tick=1;Tick<=1200;Tick++){
            World.Step((ulong)Tick,240);
            var Now=At(World,1);
            Assert.InRange(Math.Sqrt(Now.R*Now.R+Now.U*Now.U+Now.F*Now.F),0.999,1.001);
            if(Before>0&&Now.R<=0){ Crossings.Add((Tick-1+Before/(Before-Now.R))/240); }
            Before=Now.R;
        }
        Assert.InRange((Crossings[^1]-Crossings[0])/(Crossings.Count-1),Expected*0.99,Expected*1.01);
    }

    [Fact]public void ADoorTurnsOnlyAboutItsHingeAndStopsAtItsLimit(){
        var World=new DeterministicPhysicsWorld();
        Box(World,1,20,0.5,1,0,0.05,HalfR:0.5);
        Join(World,9,1,0,0,1,0,new Joint { Type=JointType.Hinge,Limited=true,MinimumAngle=S(-1.5),MaximumAngle=S(1.5) });
        for(var Tick=1UL;Tick<=600;Tick++){
            // 先を奥へ押し続ける。重さは軸が支える。
            World.Commands.ForceAtPoint(Tick,1,0,Id(1),new(0,0,S(30)),new(S(1),1,0));
            World.Step(Tick);
            Assert.True(World.TryGetBodyState(Id(1),out var State));
            Assert.InRange(D(State.Position.U),0.999,1.001);
            Assert.True(State.Rotation.TryRotate(Logical.Vector3.UnitU,out var Up));
            Assert.True(D(Up.U)>0.9999);
        }
        Assert.True(World.TryGetJointState(Id(9),out var Joint));
        Assert.InRange(Math.Abs(D(Joint.Position)),1.49,1.51);
        var End=At(World,1);
        Assert.InRange(Math.Sqrt(End.R*End.R+End.F*End.F),0.499,0.501);
    }

    [Fact]public void AMotorReachesItsSpeedAndNoMoreThanItsForce(){
        foreach(var (Force,Reaches) in new[]{(100.0,true),(0.001,false)}){
            var World=new DeterministicPhysicsWorld();
            Box(World,1,2,0,0,0,0.25,Gravity:false);
            Join(World,9,1,0,0,0,0,new Joint { Type=JointType.Hinge,MotorForce=S(Force),MotorTurnRate=S(-2) });
            for(var Tick=1UL;Tick<=60;Tick++){ World.Step(Tick); }
            Assert.True(World.TryGetBodyState(Id(1),out var State));
            // 相手（世界）は、1 つ目から見て毎秒 -2 ラジアンで回る。
            if(Reaches){ Assert.InRange(D(State.Velocity.Angular.U),1.99,2.01); } else { Assert.InRange(D(State.Velocity.Angular.U),0,0.1); }
        }
    }

    /// <summary>胴・頭・手足をつないだ体。足先は体の数百分の 1 の重さしかないが、体の全部を支える。</summary>
    [Fact]public void AJointedBodyFallsAndRestsOnTheFloor(){
        // 番号、親、つなぐ点（R,U）、向きと長さ（R,U）、太さ、重さ。
        (int Id,int Parent,double R,double U,double AlongR,double AlongU,double Radius,double Mass)[]Bones=[
            (2,0,0,1.0,0,0.45,0.14,30),(3,2,0,1.47,0,0.22,0.09,5),
            (4,2,0.2,1.4,0.28,0,0.04,2),(5,4,0.48,1.4,0.26,0,0.035,1.2),(6,5,0.74,1.4,0.1,0,0.025,0.1),
            (7,2,-0.2,1.4,-0.28,0,0.04,2),(8,7,-0.48,1.4,-0.26,0,0.035,1.2),(9,8,-0.74,1.4,-0.1,0,0.025,0.1),
            (10,2,0.1,0.95,0,-0.45,0.07,8),(11,10,0.1,0.5,0,-0.4,0.05,4),(12,11,0.1,0.1,0,-0.08,0.02,0.1),
            (13,2,-0.1,0.95,0,-0.45,0.07,8),(14,13,-0.1,0.5,0,-0.4,0.05,4),(15,14,-0.1,0.1,0,-0.08,0.02,0.1),
        ];
        var World=new DeterministicPhysicsWorld();
        Box(World,1,null,0,-20,0,20);
        foreach(var Bone in Bones){
            var Length=Math.Abs(Bone.AlongR+Bone.AlongU);
            var Turned=Bone.AlongR==0?LogicalQuaternion.Identity:Turn(Logical.Vector3.UnitF,Math.PI/2);
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Id(Bone.Id),(ulong)Bone.Id,new Collider {
                Shape=ColliderShape.Capsule,Radius=S(Bone.Radius),HalfHeight=S(Math.Max(Length/2-Bone.Radius,0.005)),Layer=new(30),CollidesWith=new(PhysicsLayerMask.All.Value&~(1UL<<30)),
            },new RigidBody { Mass=S(Bone.Mass),AngularDamping=S(1.5) },new(S(Bone.R+Bone.AlongR/2),S(Bone.U+Bone.AlongU/2),S(0)),Turned,default)));
            if(Bone.Parent==0){ continue; }
            World.TryGetBodyState(Id(Bone.Parent),out var Parent);
            World.TryGetBodyState(Id(Bone.Id),out var Child);
            var Pivot=new Logical.Vector3(S(Bone.R),S(Bone.U),S(0));
            Assert.True(Parent.Rotation.Conjugate().TryRotate(Pivot-Parent.Position,out var FirstPoint));
            Assert.True(Child.Rotation.Conjugate().TryRotate(Pivot-Child.Position,out var SecondPoint));
            Assert.True(LogicalQuaternion.TryMultiply(Parent.Rotation.Conjugate(),Child.Rotation,out var FirstFrame));
            Assert.Equal(PhysicsUpdateStatus.Success,World.UpsertJoint(new(Id(Bone.Id+100),(ulong)Bone.Id+100,
                new Joint { Type=JointType.Ball,SwingLimit=S(0.9),Limited=true,MinimumAngle=S(-0.5),MaximumAngle=S(0.5) },Id(Bone.Parent),Id(Bone.Id),
                new JointPlacement { FirstPoint=FirstPoint,FirstFrame=FirstFrame,SecondPoint=SecondPoint,SecondFrame=LogicalQuaternion.Identity })));
        }
        var Starts=Bones.ToDictionary(Bone=>Bone.Id,Bone=>new Logical.Vector3(S(Bone.R),S(Bone.U),S(0)));
        var Centres=Bones.ToDictionary(Bone=>Bone.Id,Bone=>{ World.TryGetBodyState(Id(Bone.Id),out var State);return (State.Position,State.Rotation); });
        Logical.Vector3 CentreOf(int Bone)=>Centres[Bone].Position;
        Logical.Vector3 PivotOf(int Bone,Logical.Vector3 Offset){
            World.TryGetBodyState(Id(Bone),out var State);
            Centres[Bone].Rotation.Conjugate().TryRotate(Offset,out var Local);
            State.Rotation.TryRotate(Local,out var Turned);
            return State.Position+Turned;
        }
        // 後ろから押して倒す。
        World.Commands.Impulse(1,1,0,Id(2),new(0,0,S(40)));
        for(var Tick=1UL;Tick<=600;Tick++){
            World.Step(Tick);
            foreach(var Bone in Bones){
                var U=At(World,Bone.Id).U;
                Assert.True(U>-0.03,$"tick {Tick}: bone {Bone.Id} sank to {U}");
                if(Bone.Parent!=0){
                    var Open=(PivotOf(Bone.Parent,Starts[Bone.Id]-CentreOf(Bone.Parent))-PivotOf(Bone.Id,Starts[Bone.Id]-CentreOf(Bone.Id))).LengthSquared;
                    Assert.True(D(Open)<0.03*0.03,$"tick {Tick}: joint {Bone.Id} opened by {Math.Sqrt(D(Open))}");
                }
            }
        }
        foreach(var Bone in Bones){
            Assert.True(World.TryGetBodyState(Id(Bone.Id),out var State));
            Assert.True(D(State.Velocity.Linear.LengthSquared)<0.05,$"bone {Bone.Id} still moves at {Math.Sqrt(D(State.Velocity.Linear.LengthSquared))}");
        }
    }

    [Fact]public void AHeavyChainStaysTogether(){
        foreach(var Substeps in new[]{1,4}){
            var World=new DeterministicPhysicsWorld();
            // 1 kg の輪 7 個の先に、100 kg のおもり。横から振り始める。
            for(var Link=1;Link<=8;Link++){
                Box(World,Link,Link==8?100:1,0.25*Link-0.125,0,0,0.05);
                Join(World,100+Link,Link,Link-1,0.25*(Link-1),0,0,new Joint { Type=JointType.Ball });
            }
            var Worst=0.0;
            var Highest=double.MinValue;
            for(var Tick=1UL;Tick<=600;Tick++){
                World.Step(Tick,60,Substeps);
                var End=At(World,8);
                Worst=Math.Max(Worst,Math.Sqrt(End.R*End.R+End.U*End.U+End.F*End.F));
                Highest=Math.Max(Highest,End.U);
            }
            // 伸びず、放した高さより上へも行かない。
            Assert.True(Worst<1.875*1.002&&Highest<0.02,$"{Substeps} {Worst} {Highest}");
        }
    }

    [Fact]public void ALinkageThatClosesOnItselfKeepsItsShape(){
        var World=new DeterministicPhysicsWorld();
        // 4 本の棒を蝶番で輪にする。平面の中の動きを 2 重に止めるので、力は 1 つに決まらない。
        Box(World,1,1,0,-0.5,0,0.05);
        Box(World,2,1,0.5,-1,0,0.05,HalfR:0.5);
        Box(World,3,1,1,-0.5,0,0.05);
        var Axis=Turn(Logical.Vector3.UnitR,Math.PI/2);
        Join(World,11,1,0,0,0,0,new Joint(),Axis);
        Join(World,12,2,1,0,-1,0,new Joint(),Axis);
        Join(World,13,3,2,1,-1,0,new Joint(),Axis);
        Join(World,14,3,0,1,0,0,new Joint(),Axis);
        for(var Tick=1UL;Tick<=300;Tick++){
            if(Tick<=60){ World.Commands.Force(Tick,1,0,Id(2),new(S(10),0,0)); }
            World.Step(Tick);
            var Bar=At(World,2);
            // 下の棒は傾かず、半径 1 m の円の上を動く。
            Assert.InRange(Math.Sqrt((Bar.R-0.5)*(Bar.R-0.5)+Bar.U*Bar.U),0.998,1.002);
            Assert.InRange(Bar.F,-0.001,0.001);
        }
    }

    [Fact]public void ASliderMovesOnlyAlongItsAxisBetweenItsLimits(){
        var World=new DeterministicPhysicsWorld();
        Box(World,1,3,0,0,0);
        // 軸（+U）を R の向きへ倒す。
        Join(World,9,1,0,0,0,0,new Joint { Type=JointType.Slider,Limited=true,MinimumDistance=S(-0.5),MaximumDistance=S(0.5) },Turn(Logical.Vector3.UnitF,-Math.PI/2));
        for(var Tick=1UL;Tick<=240;Tick++){
            World.Commands.Force(Tick,1,0,Id(1),new(S(20),0,0));
            World.Step(Tick);
        }
        var End=At(World,1);
        Assert.InRange(Math.Abs(End.R),0.49,0.51);
        Assert.InRange(End.U,-0.001,0.001);
        Assert.InRange(End.F,-0.001,0.001);
        Assert.True(World.TryGetBodyState(Id(1),out var State));
        Assert.True(D(State.Rotation.W)>0.9999);
    }

    [Fact]public void ASpringSettlesWhereTheWeightBalances(){
        var World=new DeterministicPhysicsWorld();
        Box(World,1,2,0,-1,0);
        // つなぐ点は、世界の原点と箱の中心。
        Assert.Equal(PhysicsUpdateStatus.Success,World.UpsertJoint(new(Id(9),9,new Joint { Type=JointType.Distance,Stiffness=S(200),Damping=S(20),RestDistance=S(1) },
            Id(1),default,new JointPlacement { FirstFrame=LogicalQuaternion.Identity,SecondFrame=LogicalQuaternion.Identity })));
        for(var Tick=1UL;Tick<=600;Tick++){ World.Step(Tick); }
        Assert.InRange(At(World,1).U,-1-2*9.80665/200-0.002,-1-2*9.80665/200+0.002);
        Assert.True(World.TryGetBodyState(Id(1),out var State));
        Assert.True(State.IsSleeping);
    }

    [Fact]public void ARopeIsLooseUntilItIsTight(){
        var World=new DeterministicPhysicsWorld();
        Box(World,1,1,0,-0.2,0);
        Assert.Equal(PhysicsUpdateStatus.Success,World.UpsertJoint(new(Id(9),9,new Joint { Type=JointType.Distance,Limited=true,MaximumDistance=S(1) },
            Id(1),default,new JointPlacement { FirstFrame=LogicalQuaternion.Identity,SecondFrame=LogicalQuaternion.Identity })));
        for(var Tick=1UL;Tick<=12;Tick++){ World.Step(Tick); }
        // たるんでいる間は自由落下と同じ。
        Assert.InRange(At(World,1).U,-0.2-0.5*9.80665*0.2*0.2-0.02,-0.2-0.5*9.80665*0.2*0.2+0.001);
        for(var Tick=13UL;Tick<=400;Tick++){
            World.Step(Tick);
            Assert.True(At(World,1).U>-1.005);
        }
        Assert.InRange(At(World,1).U,-1.005,-0.995);
    }

    [Fact]public void AWeldHoldsUntilTheLoadIsTooMuch(){
        foreach(var (Limit,Breaks) in new[]{(60.0,false),(30.0,true)}){
            var World=new DeterministicPhysicsWorld();
            // 5 kg は約 49 N。
            Box(World,1,5,0.5,0,0);
            Join(World,9,1,0,0,0,0,new Joint { Type=JointType.Fixed,BreakForce=S(Limit) });
            var Told=0;
            for(var Tick=1UL;Tick<=120;Tick++){
                World.Step(Tick);
                Told+=World.Events.Count(Event=>Event.Type==PhysicsEventType.JointBroken&&Event.First==Id(1));
            }
            Assert.Equal(Breaks?1:0,Told);
            Assert.True(World.TryGetJointState(Id(9),out var Joint));
            Assert.Equal(Breaks,Joint.Broken);
            if(Breaks){ Assert.True(At(World,1).U<-5); }
            else{
                Assert.InRange(At(World,1).U,-0.002,0.002);
                Assert.InRange(D(Joint.Force),48.5,49.6);
                Assert.InRange(D(Joint.Torque),24,25);
            }
        }
    }

    [Fact]public void ABallStaysInsideItsCone(){
        var World=new DeterministicPhysicsWorld();
        Box(World,1,1,0,0.5,0,0.05);
        Join(World,9,1,0,0,0,0,new Joint { Type=JointType.Ball,SwingLimit=S(0.6) });
        for(var Tick=1UL;Tick<=300;Tick++){
            World.Commands.Force(Tick,1,0,Id(1),new(S(3),0,S(1)));
            World.Step(Tick);
        }
        Assert.True(World.TryGetBodyState(Id(1),out var State));
        Assert.True(State.Rotation.TryRotate(Logical.Vector3.UnitU,out var Up));
        Assert.InRange(Math.Acos(Math.Min(1,D(Up.U))),0.57,0.62);
    }

    [Fact]public void JoinedBodiesPassThroughEachOtherUnlessAsked(){
        foreach(var Collide in new[]{false,true}){
            var World=new DeterministicPhysicsWorld();
            Box(World,1,1,0,0,0,0.5,Gravity:false);
            Box(World,2,1,0.5,0,0,0.5,Gravity:false);
            Join(World,9,1,2,0.25,0,0,new Joint { Type=JointType.Ball,CollideConnected=Collide });
            World.Step(1);
            var Contacts=new List<PhysicsContactManifold>();
            World.CollectContactManifolds(Contacts);
            Assert.Equal(Collide?1:0,Contacts.Count);
        }
    }

    [Fact]public void ResultsDoNotDependOnWorkersOrOnTheOrderOfAdding(){
        ulong Run(int Workers,bool Reverse){
            var World=new DeterministicPhysicsWorld(Workers);
            Box(World,1000,null,0,-3,0,1);
            var Chains=Enumerable.Range(0,12);
            if(Reverse){ Chains=Chains.Reverse(); }
            foreach(var Chain in Chains){
                for(var Link=1;Link<=5;Link++){
                    var Id=Chain*10+Link;
                    Box(World,Id,1+Link,0.3*Link-0.15,0,Chain*0.15,0.1);
                    Join(World,2000+Id,Id,Link==1?0:Id-1,0.3*(Link-1),0,Chain*0.15,new Joint { Type=Link%2==0?JointType.Ball:JointType.Hinge,Stiffness=S(Link) },Turn(Logical.Vector3.UnitR,Math.PI/2));
                }
            }
            for(var Tick=1UL;Tick<=90;Tick++){ World.Step(Tick); }
            return World.ComputeStateHash();
        }
        var Expected=Run(1,false);
        Assert.Equal(Expected,Run(8,false));
        Assert.Equal(Expected,Run(8,true));
    }

    [Fact]public void RemovingABodyFreesWhatHungFromIt(){
        var World=new DeterministicPhysicsWorld();
        Box(World,1,1,0,0,0);
        Box(World,2,1,0,-0.5,0);
        Join(World,8,1,0,0,0,0,new Joint { Type=JointType.Fixed });
        Join(World,9,2,1,0,-0.25,0,new Joint { Type=JointType.Fixed });
        for(var Tick=1UL;Tick<=200;Tick++){ World.Step(Tick); }
        Assert.True(World.TryGetBodyState(Id(2),out var Hanging));
        Assert.True(Hanging.IsSleeping);
        World.Remove(Id(1));
        Assert.Equal(0,World.JointCount);
        for(var Tick=201UL;Tick<=260;Tick++){ World.Step(Tick); }
        Assert.True(At(World,2).U<-3);
    }
}
