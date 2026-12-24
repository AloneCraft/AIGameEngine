using System.Text.Json.Nodes;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Input;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace CharacterGravityProbe;
/// <summary>半径 20 m の球の上を歩き、跳び、指した地点へ向かう。球の形と数式から決まる答えと比べる。</summary>
internal static class Planet {
    [ExternalNumericAdapter]
    private static double Radius=>20;
    [ExternalNumericAdapter]
    private static double Standing=>Radius+0.9;
    [ExternalNumericAdapter]
    private static double Surface=>9.80665;
    private static readonly Logical.Vector3 Center=new(5,-30,7);

    internal static JsonObject Walk(){
        var Result=new JsonObject();
        Lap(Result);
        Jump(Result);
        Travel(Result);
        return Result;
    }

    /// <summary>球と源を置き、球の中心から見て <paramref name="Outward"/> の側の、表面のすぐ上にキャラクターを置く。</summary>
    internal static Entity Place(Session Session,Logical.Vector3 Center,Logical.Vector3 Outward,CharacterMotion Motion,ViewAngles View){
        Session.Solid(Center,LogicalQuaternion.Identity,new Collider{Shape=ColliderShape.Sphere,Radius=20});
        Session.World.Create(At(Center),new GravitySource{SurfaceRadius=20});
        Session.Require(Outward.TryNormalize(out var Out));
        return Session.Hero(Center+Out*LogicalScalar.FromRatio(2095,100),LogicalQuaternion.Identity,Motion,View);
    }

    internal static Transform At(Logical.Vector3 Position)=>new(){Position=Position,Rotation=LogicalQuaternion.Identity,Scale=Logical.Vector3.One};
    [ExternalNumericAdapter]
    internal static double Number(LogicalScalar Value)=>double.Parse(Value.ToStringInvariant(),System.Globalization.CultureInfo.InvariantCulture);
    [ExternalNumericAdapter]
    internal static double Dot(Logical.Vector3 Left,Logical.Vector3 Right)=>Number(Left.R)*Number(Right.R)+Number(Left.U)*Number(Right.U)+Number(Left.F)*Number(Right.F);
    [ExternalNumericAdapter]
    internal static double Length(Logical.Vector3 Value)=>Math.Sqrt(Dot(Value,Value));
    internal static Logical.Vector3 Turn(LogicalQuaternion Rotation,Logical.Vector3 Value)=>Rotation.TryRotate(Value,out var Result)?Result:throw new InvalidOperationException("回せない");
    /// <summary>二つの向きの間の角度（度）。0 に近い角度でも桁を落とさないよう、外積から求める。</summary>
    [ExternalNumericAdapter]
    internal static double Degrees(Logical.Vector3 Left,Logical.Vector3 Right){
        var Cross=new Logical.Vector3(Left.U*Right.F-Left.F*Right.U,Left.F*Right.R-Left.R*Right.F,Left.R*Right.U-Left.U*Right.R);
        return Math.Atan2(Length(Cross),Dot(Left,Right))*180/Math.PI;
    }

    /// <summary>横から歩き始め、裏側を通って 1 周する。前へ進む人と、体を視点に合わせて斜めに歩く人の両方で測る。</summary>
    [ExternalNumericAdapter]
    private static void Lap(JsonObject Result){
        var Falling=0;
        var Gap=0.0;
        var Sunk=0.0;
        var OffPlane=0.0;
        var Leaning=0.0;
        var CameraLeaning=0.0;
        var CameraStep=0.0;
        var Turns=double.MaxValue;
        var SpeedError=0.0;
        var Steps=int.MaxValue;
        var Animation=0.0;
        var Foot=0.0;
        List<PhysicsRayHit> Hits=[];
        foreach(var (Outward,First,Move) in new[]{
            (new Logical.Vector3(1,0,0),false,new Stick(0,1)),
            (new Logical.Vector3(0,-1,0),false,new Stick(1,1)),
            (new Logical.Vector3(3,-2,5),true,new Stick(1,0.5f)),
            (new Logical.Vector3(0,1,0),true,new Stick(0,-1))
        }){
            using Session Session=new();
            var Hero=Place(Session,Center,Outward,new CharacterMotion{FaceMovement=!First},new ViewAngles{YawDegrees=25,PitchDegrees=-20});
            var Eye=Session.Camera(Hero,new OrbitCamera{Pivot=new(0,LogicalScalar.FromRatio(1,2),0),Distance=4});
            for(var Tick=0;Tick<60;Tick++){Session.Step();}
            Logical.Vector3 Normal=default;
            var Before=Session.Place(Hero).Position-Center;
            var Look=Session.Eye(Hero,Eye).Rotation;
            var Angle=0.0;
            var StepsBefore=Heard.Steps;
            // 半径 20.9 m を 6 m/s で 1 周すると約 1313 ティック。加速の分だけ余分に歩く
            for(var Tick=0;Tick<1400;Tick++){
                var View=Session.View(Hero);
                Session.Set(Hero,Session.Intent(Hero) with{Direction=View.Planar(Move)});
                if(First){Session.Set(Hero,Session.Place(Hero) with{Rotation=PlayerControl.YawRotation(View)});}
                Session.Step();
                var Moving=Session.Moving(Hero);
                if(!Moving.OnGround){Falling++;}
                var Now=Session.Place(Hero).Position-Center;
                Gap=Math.Max(Gap,Length(Now)-Standing);
                Sunk=Math.Max(Sunk,Standing-Length(Now));
                if(Tick==30){Normal=new(Before.U*Now.F-Before.F*Now.U,Before.F*Now.R-Before.R*Now.F,Before.R*Now.U-Before.U*Now.R);}
                if(Tick>30){OffPlane=Math.Max(OffPlane,Math.Abs(Dot(Now,Normal))/Length(Normal));}
                Angle+=Degrees(Before,Now);
                Before=Now;
                var Body=Session.Place(Hero).Rotation;
                Leaning=Math.Max(Leaning,Degrees(Turn(Body,Logical.Vector3.UnitU),Now));
                var Seen=Session.Eye(Hero,Eye).Rotation;
                CameraLeaning=Math.Max(CameraLeaning,Math.Abs(Dot(Turn(Seen,Logical.Vector3.UnitR),Now))/Length(Now));
                CameraStep=Math.Max(CameraStep,Math.Max(Degrees(Turn(Look,Logical.Vector3.UnitF),Turn(Seen,Logical.Vector3.UnitF)),Degrees(Turn(Look,Logical.Vector3.UnitU),Turn(Seen,Logical.Vector3.UnitU))));
                Look=Seen;
                // 足の IK が使う、足の下の地面の高さ。カプセルの中心から 0.9 m 下にある
                Session.Require(RuntimeWorldTransform.TryResolveWorld(Hero,Session.World,out FixedAffineTransform World,out _)==FixedTransformResolveStatus.Success);
                var Ground=FootIkUpdate.GroundHeight(Hits,Session.Physics,World,new(0,-0.4f,0),0.5f,1f,FootIkUpdate.TiltAbove(Eye,Session.World));
                Foot=Math.Max(Foot,Math.Abs((Ground??0)+0.9));
                if(Tick>120){
                    SpeedError=Math.Max(SpeedError,Math.Abs(Length(Moving.Velocity)-6));
                    Locomotion Animator=new();
                    LocomotionObserver.Observe(ref Animator,Moving,Session.Intent(Hero),Session.Settings(Hero),Session.Place(Hero));
                    var Heading=First?Math.Atan2(Move.X,Move.Y)*180/Math.PI:0;
                    if(!Animator.ShouldMove||Animator.Falling){Animation=double.MaxValue;}
                    Animation=Math.Max(Animation,Math.Max(Math.Abs(Animator.Speed-6),Math.Max(Math.Abs(Animator.VerticalSpeed),Math.Abs(Math.IEEERemainder(Animator.Direction-Heading,360)))));
                }
            }
            Turns=Math.Min(Turns,Angle/360);
            Steps=Math.Min(Steps,Heard.Steps-StepsBefore);
        }
        Result["lapTurns"]=Turns;
        Result["lapFallingTicks"]=Falling;
        Result["lapGapMetres"]=Gap;
        Result["lapSunkMetres"]=Sunk;
        Result["lapOffPlaneMetres"]=OffPlane;
        Result["lapLeaningDegrees"]=Leaning;
        Result["lapCameraLeaning"]=CameraLeaning;
        Result["lapCameraStepDegrees"]=CameraStep;
        Result["lapFootErrorMetres"]=Foot;
        Result["lapSpeedError"]=SpeedError;
        Result["lapSteps"]=Steps;
        Result["lapAnimationError"]=Animation;
    }

    /// <summary>エンジンは、速度を先に進めてから場所を進める。これは、半ティック分だけ遅い速さで跳んだことと同じになる。</summary>
    [ExternalNumericAdapter]
    private static double Leap=>5-Surface*Radius*Radius/(Standing*Standing)/120;

    /// <summary>表面から v で跳び、同じ高さへ戻るまでの時間。エネルギーの保存から dr/dt を出し、上りの時間を 2 倍する。</summary>
    [ExternalNumericAdapter]
    private static double Airtime(double Speed){
        var Pull=2*Surface*Radius*Radius;
        var Top=1/(1/Standing-Speed*Speed/Pull);
        // r = Top - (Top-Standing)·s² と置くと、頂点の近くで 0 で割らない
        const int Parts=20000;
        var Sum=0.0;
        for(var Index=0;Index<Parts;Index++){
            var S=(Index+0.5)/Parts;
            var R=Top-(Top-Standing)*S*S;
            Sum+=2*(Top-Standing)*S/Math.Sqrt(Pull*(1/R-1/Top))/Parts;
        }
        return Sum*2;
    }

    [ExternalNumericAdapter]
    private static void Jump(JsonObject Result){
        var TickError=0.0;
        var HeightError=0.0;
        var Drift=0.0;
        var Impact=0.0;
        foreach(var Outward in new Logical.Vector3[]{new(1,0,0),new(0,-1,0),new(0,0,-1),new(2,-3,1)}){
            using Session Session=new();
            var Hero=Place(Session,Center,Outward,new CharacterMotion(),new ViewAngles());
            for(var Tick=0;Tick<60;Tick++){Session.Step();}
            var Start=Session.Place(Hero).Position-Center;
            Session.Set(Hero,Session.Intent(Hero) with{JumpRequested=true});
            var Ticks=0;
            var Highest=0.0;
            do{
                Session.Step();
                Ticks++;
                Highest=Math.Max(Highest,Length(Session.Place(Hero).Position-Center)-Standing);
            }while(!Session.Moving(Hero).OnGround&&Ticks<300);
            TickError=Math.Max(TickError,Math.Abs(Ticks-Airtime(Leap)*60));
            HeightError=Math.Max(HeightError,Math.Abs(Highest-(1/(1/Standing-Leap*Leap/(2*Surface*Radius*Radius))-Standing)));
            Drift=Math.Max(Drift,Length(Session.Place(Hero).Position-Center-Start));
            Impact=Math.Max(Impact,Math.Abs(Heard.Impact-Leap/8));
        }
        Result["jumpTickError"]=TickError;
        Result["jumpHeightErrorMetres"]=HeightError;
        Result["jumpDriftMetres"]=Drift;
        Result["jumpImpactError"]=Impact;
    }

    /// <summary>球の上の遠い地点を指して歩かせる。大円に沿って進み、着いたら止まる。</summary>
    [ExternalNumericAdapter]
    private static void Travel(JsonObject Result){
        using Session Session=new();
        var Hero=Place(Session,Center,new(0,1,0),new CharacterMotion(),new ViewAngles());
        for(var Tick=0;Tick<60;Tick++){Session.Step();}
        Session.Require(new Logical.Vector3(1,-2,2).TryNormalize(out var Out));
        var Goal=Center+Out*20;
        var Intent=Session.Intent(Hero);
        Intent.MoveTo(Goal);
        Session.Set(Hero,Intent);
        var Away=0.0;
        var Ticks=0;
        for(;Ticks<1200&&Session.Intent(Hero).HasDestination;Ticks++){
            Session.Step();
            var Now=Session.Place(Hero).Position-Center;
            // 始めの場所(+U)と目的地を通る大円の面は、2R = F
            Away=Math.Max(Away,Math.Abs(Number(Now.R)*2-Number(Now.F))/Math.Sqrt(5));
        }
        for(var Tick=0;Tick<60;Tick++){Session.Step();}
        Result["travelTicks"]=Ticks;
        Result["travelOffPathMetres"]=Away;
        Result["travelMissMetres"]=Degrees(Session.Place(Hero).Position-Center,Out)*Math.PI/180*Radius;
        Result["travelStopped"]=Length(Session.Moving(Hero).Velocity)==0;
    }
}
