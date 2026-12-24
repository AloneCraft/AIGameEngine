using System.Runtime.InteropServices;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Character;
/// <summary>
/// 決定的な物理ワールドに対して<see cref="LogicalScalar"/>で実行する、キネマティックなキャラクター移動の固定ティック1回分（ADR-0067）。
/// 貫通解消による押し戻しで衝突後に滑らせる。サブステップごとの移動をカプセル半径の半分以下に制限し、最も深い接触から押し出して、
/// そこへ向かう速度成分を除去する。最大<see cref="ResolveIterations"/>回繰り返す。歩行中は、歩行可能面との接触ならカプセルを真上に持ち上げて速度を変えず
///（坂道でも水平速度を維持。Unrealと同じ）、それ以外の接触は壁として水平成分だけを押し出す。床は自身の法線が歩行可能な面なので、段差の端にも立てる。
/// 歩行時はStepHeight以内の床へ吸着し、ブロックされた移動はStepHeightだけ高い位置から再試行する。
/// ワールドへの変更は行わない。
/// 計算はすべて、キャラクターの「上」を+Uとする座標で行う。「上」がワールドの+Uなら、その座標はワールドと同じで、変換は値を変えない。
/// 傾いているときは、ティックの始めのカプセルの中心を原点にする。
/// </summary>
public sealed class CharacterMotor {
    public const int ResolveIterations=4;
    private const int MaximumSubSteps=16;
    private const int FloorBisections=10;
    private static readonly LogicalScalar Skin=LogicalScalar.FromSingle(0.001f);
    private static readonly LogicalScalar FloorProbeDistance=LogicalScalar.FromSingle(0.02f);
    private static readonly LogicalScalar SpeedEpsilon=LogicalScalar.FromSingle(0.001f);
    private static readonly LogicalScalar DegreesToRadians=LogicalMath.Pi/LogicalScalar.FromInt64(180);
    private static readonly LogicalScalar Half=LogicalScalar.One/LogicalScalar.FromInt64(2);
    private readonly List<PhysicsShapeContact>Contacts=[];
    private readonly DeterministicPhysicsWorld World;
    private Logical.Vector3 LastContactPosition;
    private bool HasContactResult;
    private bool LastContactSupportOnly;
    private bool LastContactForFloor;
    private CharacterMotion Settings;
    private Collider Capsule;
    private LogicalScalar WalkableCos;
    /// <summary>傾いた座標で水平の距離の2乗を比べるとき、これより小さい差(m²)は、座標を移すときの端数とみなす。</summary>
    private static readonly LogicalScalar DistanceEpsilon=LogicalScalar.FromRatio(1,1_000_000_000);
    /// <summary>この弱さの重力(m/s²)では、向きがあてにならないので「上」を変えない。</summary>
    private static readonly LogicalScalar WeakestPull=LogicalScalar.FromRatio(1,1000);
    /// <summary>計算に使う座標の原点と、その座標からワールドへの回転。</summary>
    private Logical.Vector3 Origin;
    private LogicalQuaternion Rotation=LogicalQuaternion.Identity;
    /// <summary>「上」がワールドの+U。水平な床だけに使える速い経路を選ぶ。</summary>
    private bool Upright=true;
    /// <summary>今の座標で表した、この場所の重力(m/s²)。</summary>
    private Logical.Vector3 Pull;
    public CharacterMotor(DeterministicPhysicsWorld World){
        this.World=World??throw new ArgumentNullException(nameof(World));
    }
    /// <summary><paramref name="DeltaSeconds"/>分、<paramref name="Position"/>（カプセル中心）と<paramref name="State"/>を進め、ジャンプ要求を消費する。</summary>
    public void Step(in CharacterMotion Settings,ref Logical.Vector3 Position,ref CharacterMotionState State,ref MoveIntent Input,LogicalScalar DeltaSeconds){
        // ワールドはティック間に変わるため、接触結果を再利用できるのはこの Step の中だけ。
        this.HasContactResult=false;
        var Moving=State;
        this.Face(Settings,Position,ref Moving,DeltaSeconds);
        this.Configure(Settings);
        var Local=this.ToLocal(Position-this.Origin);
        Moving.Velocity=this.ToLocal(Moving.Velocity);
        Moving.Facing=this.ToLocal(Moving.Facing);
        this.StepLocal(ref Local,ref Moving,ref Input,DeltaSeconds);
        Position=this.Origin+this.ToWorld(Local);
        Moving.Velocity=this.ToWorld(Moving.Velocity);
        Moving.Facing=this.ToWorld(Moving.Facing);
        State=Moving;
    }
    /// <summary>
    /// 「上」がまだ決まっていないキャラクターを、その場所の重力の反対へすぐに向ける。<paramref name="Rotation"/> の向いている方は、できるだけ保つ。
    /// 重力がまっすぐ下なら、<paramref name="Rotation"/> は変えない。
    /// </summary>
    internal void Begin(in CharacterMotion Settings,in Logical.Vector3 Position,ref LogicalQuaternion Rotation,ref CharacterMotionState State){
        if(State.Tilt==default){
            this.Face(Settings,Position,ref State,LogicalScalar.Zero);
            if(!this.Upright){Rotation=CharacterTilt.ToWorld(State.Tilt,FacingRotation(FacingOf(CharacterTilt.ToLocal(State.Tilt,Rotation))));}
        }
        if(State.Facing.LengthSquared.IsZero){State.Facing=CharacterTilt.ToWorld(State.Tilt,FacingOf(CharacterTilt.ToLocal(State.Tilt,Rotation)));}
    }
    /// <summary>今の「上」と <see cref="CharacterMotionState.Facing"/> から決まる、体の回転。</summary>
    internal static LogicalQuaternion BodyRotation(in CharacterMotionState State)=>
        CharacterTilt.ToWorld(State.Tilt,FacingRotation(CharacterTilt.ToLocal(State.Tilt,State.Facing)));
    /// <summary>「上」を重力の反対へ、1ティックに回れる分だけ回し、このティックの座標を決める。</summary>
    private void Face(in CharacterMotion Settings,in Logical.Vector3 Position,ref CharacterMotionState State,LogicalScalar DeltaSeconds){
        var Acceleration=GravityQuery.At(this.World.Gravity,Position,Settings.GravityResponse);
        var Before=CharacterTilt.Of(State.Tilt);
        var Up=CharacterTilt.Rotate(Before,Logical.Vector3.UnitU);
        var Target=Up;
        if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Acceleration.R,Acceleration.U,Acceleration.F),out var Strength,out var Down)){throw new OverflowException();}
        if(Strength>=WeakestPull){Target=new(-Down.R,-Down.U,-Down.F);}
        var Limit=LogicalMath.Pi;
        if(State.Tilt!=default&&Settings.UpTurnRateDegrees>LogicalScalar.Zero){Limit=Settings.UpTurnRateDegrees*DegreesToRadians*DeltaSeconds;}
        State.Tilt=Before;
        if(Target!=Up){
            var Axis=State.Facing;
            if(Axis.LengthSquared.IsZero){Axis=CharacterTilt.Rotate(Before,Logical.Vector3.UnitF);}
            var Turn=CharacterTilt.Toward(Up,Target,Axis,Limit,out var Reached);
            State.Tilt=CharacterTilt.Multiply(Turn,Before);
            State.Facing=CharacterTilt.Rotate(Turn,State.Facing);
            // 歩く速さは、足の下の面に沿って向きを変える。空中の速さは、ワールドの向きのまま保つ。
            if(State.Mode==CharacterMotionMode.Walking){State.Velocity=CharacterTilt.Rotate(Turn,State.Velocity);}
            Up=Target;
            if(!Reached){Up=CharacterTilt.Rotate(State.Tilt,Logical.Vector3.UnitU);}
        }
        this.Upright=Up==Logical.Vector3.UnitU;
        this.Origin=Logical.Vector3.Zero;
        this.Rotation=LogicalQuaternion.Identity;
        if(!this.Upright){
            this.Origin=Position;
            this.Rotation=State.Tilt;
        }
        this.Pull=this.ToLocal(Acceleration);
    }
    private Logical.Vector3 ToLocal(in Logical.Vector3 Value)=>CharacterTilt.Rotate(this.Rotation.Conjugate(),Value);
    private Logical.Vector3 ToWorld(in Logical.Vector3 Value)=>CharacterTilt.Rotate(this.Rotation,Value);
    /// <summary>「上」を+Uとする座標での、固定ティック1回分。</summary>
    private void StepLocal(ref Logical.Vector3 Position,ref CharacterMotionState State,ref MoveIntent Input,LogicalScalar DeltaSeconds){
        var Settings=this.Settings;
        if(Settings.ConstrainToPlane&&Settings.SnapToPlaneAtStart&&!State.PlaneSnapped){
            Position=this.ConstrainLocation(Position);
        }
        State.PlaneSnapped=true;
        var Wanted=this.ToLocal(Input.Direction);
        var Move=this.ConstrainDirection(new Logical.Vector3(Wanted.R,LogicalScalar.Zero,Wanted.F));
        var InputAmount=Length(Move);
        if(InputAmount>LogicalScalar.One){
            Move/=InputAmount;
            InputAmount=LogicalScalar.One;
        }
        var Direction=InputAmount.IsZero?Logical.Vector3.Zero:Move/InputAmount;
        if(Input.JumpRequested&&State.Mode==CharacterMotionMode.Walking){
            State.Velocity=new Logical.Vector3(State.Velocity.R,Settings.JumpSpeed,State.Velocity.F);
            State.Mode=CharacterMotionMode.Falling;
        }
        Input.JumpRequested=false;
        this.UpdateVelocity(ref State,Direction,InputAmount,DeltaSeconds);
        State.Velocity=this.ConstrainDirection(State.Velocity);
        this.Move(ref Position,ref State,DeltaSeconds);
        if(Settings.FaceMovement&&!InputAmount.IsZero){
            State.Facing=this.RotateToward(State.Facing,Direction,Settings.TurnRateDegrees*DegreesToRadians*DeltaSeconds);
        }
    }
    /// <summary>+Fを<paramref name="Facing"/>（水平な単位ベクトル）へ向けるYaw回転。向きがゼロなら恒等回転。</summary>
    public static LogicalQuaternion FacingRotation(Logical.Vector3 Facing){
        if(Facing.LengthSquared.IsZero){
            return LogicalQuaternion.Identity;
        }
        // cos(theta) = F、sin(theta) = R。逆三角関数を使わず、半角の公式で求める。
        var Cos=Facing.F;
        LogicalScalar.TrySquareRoot(Clamp((LogicalScalar.One+Cos)*Half,LogicalScalar.Zero,LogicalScalar.One),out var HalfCos);
        LogicalScalar.TrySquareRoot(Clamp((LogicalScalar.One-Cos)*Half,LogicalScalar.Zero,LogicalScalar.One),out var HalfSin);
        if(Facing.R<LogicalScalar.Zero){
            HalfSin=-HalfSin;
        }
        return new LogicalQuaternion(LogicalScalar.Zero,HalfSin,LogicalScalar.Zero,HalfCos);
    }
    /// <summary>回転の水平向き（+F軸を水平面に投影したもの）。真上または真下を向く回転では+Fを返す。</summary>
    public static Logical.Vector3 FacingOf(LogicalQuaternion Rotation){
        if(!Rotation.TryRotate(Logical.Vector3.UnitF,out var Forward)){
            return Logical.Vector3.UnitF;
        }
        return new Logical.Vector3(Forward.R,LogicalScalar.Zero,Forward.F).TryNormalize(out var Facing)?Facing:Logical.Vector3.UnitF;
    }
    private void Configure(in CharacterMotion Settings){
        this.Settings=Settings with { PlaneNormal=this.ToLocal(Settings.PlaneNormal),PlaneOrigin=this.ToLocal(Settings.PlaneOrigin-this.Origin) };
        var Radius=Settings.CapsuleRadius;
        var SegmentHalf=Settings.CapsuleHalfHeight-Radius;
        this.Capsule=new Collider { Shape=ColliderShape.Capsule,Radius=Radius,HalfHeight=SegmentHalf<LogicalScalar.Zero?LogicalScalar.Zero:SegmentHalf };
        LogicalMath.TrySinCos(Settings.MaxSlopeDegrees*DegreesToRadians,out _,out this.WalkableCos);
    }
    private void UpdateVelocity(ref CharacterMotionState State,Logical.Vector3 Direction,LogicalScalar InputAmount,LogicalScalar DeltaSeconds){
        var Settings=this.Settings;
        var Horizontal=new Logical.Vector3(State.Velocity.R,LogicalScalar.Zero,State.Velocity.F);
        var Vertical=State.Velocity.U;
        if(State.Mode==CharacterMotionMode.Walking){
            var MaxSpeed=Max(Settings.WalkSpeed*InputAmount,Settings.MinAnalogWalkSpeed);
            Horizontal=CalculateVelocity(Horizontal,Direction,Settings.Acceleration*InputAmount,Settings.GroundFriction,Settings.BrakingFriction,Settings.Braking,MaxSpeed,DeltaSeconds);
            Vertical=LogicalScalar.Zero;
        }
        else {
            var AirControl=Settings.AirControl;
            if(Horizontal.LengthSquared<Settings.AirControlBoostVelocityThreshold*Settings.AirControlBoostVelocityThreshold){
                AirControl*=Settings.AirControlBoostMultiplier;
            }
            Horizontal=CalculateVelocity(Horizontal,Direction,Settings.Acceleration*InputAmount*AirControl,LogicalScalar.Zero,LogicalScalar.Zero,Settings.AirBraking,Settings.WalkSpeed,DeltaSeconds);
            var FallScale=Settings.GravityScale;
            Vertical+=this.Pull.U*FallScale*DeltaSeconds;
            // 「上」が新しい重力の向きへ回っている間だけ、横へも引かれる。
            Horizontal+=new Logical.Vector3(this.Pull.R,LogicalScalar.Zero,this.Pull.F)*FallScale*DeltaSeconds;
        }
        State.Velocity=new Logical.Vector3(Horizontal.R,Vertical,Horizontal.F);
    }
    /// <summary>水平面に対するUnrealのCalcVelocity。</summary>
    private static Logical.Vector3 CalculateVelocity(Logical.Vector3 Velocity,Logical.Vector3 Direction,LogicalScalar Acceleration,LogicalScalar Friction,LogicalScalar BrakingFriction,LogicalScalar BrakingDeceleration,LogicalScalar MaxSpeed,LogicalScalar DeltaSeconds){
        if(Acceleration.IsZero){
            var Speed=Length(Velocity);
            if(Speed<=SpeedEpsilon){
                return Logical.Vector3.Zero;
            }
            var Braked=Velocity+(Velocity*(-BrakingFriction)-Velocity/Speed*BrakingDeceleration)*DeltaSeconds;
            return Logical.Vector3.Dot(Braked,Velocity)<=LogicalScalar.Zero?Logical.Vector3.Zero:Braked;
        }
        var CurrentSpeed=Length(Velocity);
        var Turn=Min(DeltaSeconds*Friction,LogicalScalar.One);
        Velocity-=(Velocity-Direction*CurrentSpeed)*Turn;
        Velocity+=Direction*(Acceleration*DeltaSeconds);
        var NewSpeed=Length(Velocity);
        return NewSpeed>MaxSpeed?Velocity/NewSpeed*MaxSpeed:Velocity;
    }
    private void Move(ref Logical.Vector3 Position,ref CharacterMotionState State,LogicalScalar DeltaSeconds){
        var Origin=Position;
        var Displacement=this.ConstrainDirection(State.Velocity*DeltaSeconds);
        var MaxSubStep=this.Settings.CapsuleRadius*Half;
        var Distance=Length(Displacement);
        var SubSteps=1;
        while(SubSteps<MaximumSubSteps&&Distance>MaxSubStep*LogicalScalar.FromInt64(SubSteps)){
            SubSteps++;
        }
        var SubDisplacement=Displacement/LogicalScalar.FromInt64(SubSteps);
        for(var Index=0;Index<SubSteps;Index++){
            this.MoveSubStep(ref Position,ref State,SubDisplacement);
        }
        if(State.Mode==CharacterMotionMode.Walking){
            if(this.TryFindFloor(Position,State.Velocity,this.Settings.StepHeight+FloorProbeDistance,out var FloorHeight,out _)){
                Position=new Logical.Vector3(Position.R,FloorHeight,Position.F);
            }
            else {
                State.Mode=CharacterMotionMode.Falling;
            }
        }
        // 貫通解消と床への吸着では法線方向にも押し出されることがある。UEのSafeMoveUpdatedComponentと同様、移動全体を平面へ投影する。
        Position=Origin+this.ConstrainDirection(Position-Origin);
    }
    /// <summary>UEのConstrainDirectionToPlane。<paramref name="Direction"/>から平面法線方向の成分を取り除く。制約がない場合、または法線がゼロの場合は変更しない。</summary>
    private Logical.Vector3 ConstrainDirection(Logical.Vector3 Direction){
        if(!this.Settings.ConstrainToPlane||!this.Settings.PlaneNormal.TryNormalize(out var Normal)){
            return Direction;
        }
        return Direction-(Normal*Logical.Vector3.Dot(Direction,Normal));
    }
    /// <summary>UEのConstrainLocationToPlane。原点を通る平面へ点を投影する（SnapToPlaneAtStartで一度だけ使用）。制約がない場合、または法線がゼロの場合は変更しない。</summary>
    private Logical.Vector3 ConstrainLocation(Logical.Vector3 Point){
        if(!this.Settings.ConstrainToPlane||!this.Settings.PlaneNormal.TryNormalize(out var Normal)){
            return Point;
        }
        return Point-(Normal*Logical.Vector3.Dot(Point-this.Settings.PlaneOrigin,Normal));
    }
    private void MoveSubStep(ref Logical.Vector3 Position,ref CharacterMotionState State,Logical.Vector3 Displacement){
        var Start=Position;
        var StartVelocity=State.Velocity;
        Position+=Displacement;
        var Blocked=this.Resolve(ref Position,ref State);
        if(!Blocked||State.Mode!=CharacterMotionMode.Walking||this.Settings.StepHeight<=LogicalScalar.Zero){
            return;
        }
        // 壁によって歩行移動が止められた場合、StepHeightだけ上げて再試行する。次の条件を満たせばその移動を採用する。
        // 歩行可能な床に着地し、その接触点が足元からStepHeight以内にある（Unrealの規則）。
        // かつ、ブロックされた元の移動より遠くまで進める。
        var Raised=Start+Logical.Vector3.UnitU*this.Settings.StepHeight;
        if(this.Collect(Raised)>0){
            return;
        }
        var Stepped=Raised+new Logical.Vector3(Displacement.R,LogicalScalar.Zero,Displacement.F);
        var SteppedState=State with { Velocity=StartVelocity };
        if(this.Resolve(ref Stepped,ref SteppedState)&&!this.IsFarther(Stepped,Position,Start)){
            return;
        }
        var Feet=Start.U-this.Settings.CapsuleHalfHeight;
        if(!this.TryFindFloor(Stepped,Displacement,this.Settings.StepHeight+FloorProbeDistance,out var FloorHeight,out var FloorPoint)
            ||FloorPoint-Feet>this.Settings.StepHeight+Skin
            ||!this.IsFarther(Stepped,Position,Start)){
            return;
        }
        Position=new Logical.Vector3(Stepped.R,FloorHeight,Stepped.F);
        State.Velocity=SteppedState.Velocity;
    }
    /// <summary>最も深い接触から最大4回押し出す。歩行中に壁（歩行不可の接触）が移動を妨げた場合はtrue。</summary>
    private bool Resolve(ref Logical.Vector3 Position,ref CharacterMotionState State){
        var Blocked=false;
        for(var Iteration=0;Iteration<ResolveIterations;Iteration++){
            if(this.Collect(Position)==0){
                break;
            }
            var Deepest=this.Contacts[0];
            foreach(var Contact in this.Contacts){
                if(Contact.Penetration>Deepest.Penetration){
                    Deepest=Contact;
                }
            }
            var Outward=-Deepest.Normal;
            if(State.Mode==CharacterMotionMode.Walking&&Outward.U>=this.WalkableCos){
                Position+=Logical.Vector3.UnitU*(Deepest.Penetration/Outward.U+Skin);
                continue;
            }
            var Push=Outward;
            var PushDistance=Deepest.Penetration;
            if(State.Mode==CharacterMotionMode.Walking){
                var Flat=new Logical.Vector3(Outward.R,LogicalScalar.Zero,Outward.F);
                var FlatLength=Length(Flat);
                if(FlatLength>SpeedEpsilon){
                    Push=Flat/FlatLength;
                    PushDistance=Deepest.Penetration/FlatLength;
                }
                Blocked=true;
            }
            Position+=Push*(PushDistance+Skin);
            // 床の面へ向かって動いていたら着地とする。押し戻した後の速さで決めると、坂を駆け上がるときや、
            // 三角形の床で接触の向きがわずかに傾いて求まるときに、上向きの速さが残って着地できない。
            // 床に触れていても、床から離れる向きに動いているとき(めり込んだ所からの跳び始めなど)は着地としない。
            var Landing=Logical.Vector3.Dot(State.Velocity,Deepest.SurfaceNormal)<LogicalScalar.Zero;
            var Into=Logical.Vector3.Dot(State.Velocity,Push);
            if(Into<LogicalScalar.Zero){
                State.Velocity-=Push*Into;
            }
            if(State.Mode==CharacterMotionMode.Falling&&this.Supports(Deepest)&&(Landing||State.Velocity.U<=LogicalScalar.Zero)){
                State.Mode=CharacterMotionMode.Walking;
                State.Velocity=new Logical.Vector3(State.Velocity.R,LogicalScalar.Zero,State.Velocity.F);
            }
        }
        return Blocked;
    }
    /// <summary>カプセルを上向きに押し出す、歩行可能面との接触。床面またはその端。</summary>
    private bool Supports(in PhysicsShapeContact Contact)=>Contact.SurfaceNormal.U>=this.WalkableCos&&-Contact.Normal.U>SpeedEpsilon;
    /// <summary>
    /// <paramref name="Position"/>より<paramref name="Distance"/>以内の下方にある、最も高い歩行可能な床面でカプセル中心が静止する高さ。
    /// Unrealの下向き床スイープと同様に、床を支える接触が見つかるまでカプセルを半径の半分ずつ下降させ、その後、最初に接触する高さを二分探索する。
    /// 壁は無視するため、段差の端も上から検出できる（端に立つ）。<paramref name="Heading"/> の向きに段があるときは、間を飛ばした端も探す。カプセルが既に床へめり込んでいる場合は、真上へ持ち上げて抜け出す。
    /// </summary>
    private bool TryFindFloor(Logical.Vector3 Position,Logical.Vector3 Heading,LogicalScalar Distance,out LogicalScalar Height,out LogicalScalar FloorPoint){
#if ANDROID
        var FloorStarted=Android.AndroidFrameReport.StartPhysicsDetail();
        try {
#endif
        return this.FindFloor(Position,Heading,Distance,out Height,out FloorPoint);
#if ANDROID
        }
        finally {
            Android.AndroidFrameReport.RecordPhysicsDetail("CharacterMotor.Floor",FloorStarted);
        }
#endif
    }

    private bool FindFloor(Logical.Vector3 Position,Logical.Vector3 Heading,LogicalScalar Distance,out LogicalScalar Height,out LogicalScalar FloorPoint){
        Height=Position.U;
        FloorPoint=Position.U;
        if(this.HasSupport(Position,out FloorPoint)){
            var Lifted=Position;
            for(var Iteration=0;Iteration<ResolveIterations+2;Iteration++){
                this.CollectFloor(Lifted);
                var Rise=LogicalScalar.Zero;
                foreach(var Contact in this.Contacts){
                    if(this.Supports(Contact)){
                        var Candidate=Contact.Penetration/(-Contact.Normal.U);
                        if(Candidate>Rise){
                            Rise=Candidate;
                        }
                    }
                }
                if(Rise.IsZero){
                    break;
                }
                Lifted+=Logical.Vector3.UnitU*Rise;
            }
            Height=Lifted.U;
            return true;
        }
        var StepSize=this.Settings.CapsuleRadius*Half;
        var Free=Position.U;
        var Bottom=Position.U-Distance;
        var Touching=Free;
        var Hit=false;
        while(Free>Bottom){
            var Sample=Max(Free-StepSize,Bottom);
            var Supported=this.HasSupport(new Logical.Vector3(Position.R,Sample,Position.F),out var SamplePoint);
            if(this.IsBeside(Heading)&&this.TryFindEdge(Position,Free,Sample,out Height,out var EdgePoint)){
                FloorPoint=EdgePoint;
                return true;
            }
            if(Supported){
                FloorPoint=SamplePoint;
                Touching=Sample;
                Hit=true;
                break;
            }
            Free=Sample;
        }
        if(!Hit){
            return false;
        }
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        if(this.Upright&&this.TryFindHorizontalFloor(Position,Free,Touching,FloorPoint,out Height,out var VerifiedFloor)){
            FloorPoint=VerifiedFloor;
            return true;
        }
#endif
#if ANDROID
        var BisectionStarted=Android.AndroidFrameReport.StartPhysicsDetail();
#endif
        for(var Iteration=0;Iteration<FloorBisections;Iteration++){
            var Middle=Midpoint(Free,Touching);
            if(this.HasSupport(new Logical.Vector3(Position.R,Middle,Position.F),out var MiddlePoint)){
                FloorPoint=MiddlePoint;
                Touching=Middle;
            }
            else {
                Free=Middle;
            }
        }
#if ANDROID
        Android.AndroidFrameReport.RecordPhysicsDetail("CharacterMotor.FloorBisection",BisectionStarted);
#endif
        Height=Free;
        return true;
    }

    /// <summary>直前に調べた高さで、<paramref name="Heading"/> の向きにある壁か段の横腹に触れているか。段の端が、調べた高さの間にあるかもしれない。</summary>
    private bool IsBeside(Logical.Vector3 Heading){
        if(this.Contacts.Count==0||Heading.R.IsZero&&Heading.F.IsZero){return false;}
        foreach(var Contact in this.Contacts){
            if(Contact.Normal.U<=SpeedEpsilon&&Contact.Normal.U>=-SpeedEpsilon&&Contact.Normal.R*Heading.R+Contact.Normal.F*Heading.F>LogicalScalar.Zero){return true;}
        }
        return false;
    }

    /// <summary>
    /// <paramref name="Free"/> から <paramref name="Beside"/> まで下ろすとき、最初に触れる所が歩ける面の端なら、その直前の高さを返す。
    /// 段へ少ししか踏み込んでいないと、端がカプセルを支える高さの幅は狭く、半径の半分ずつの探索では飛び越える。
    /// </summary>
    private bool TryFindEdge(Logical.Vector3 Position,LogicalScalar Free,LogicalScalar Beside,out LogicalScalar Height,out LogicalScalar FloorPoint){
        for(var Iteration=0;Iteration<FloorBisections;Iteration++){
            var Middle=Midpoint(Free,Beside);
            if(this.CollectFloor(Position with { U=Middle })>0){Beside=Middle;}
            else{Free=Middle;}
        }
        Height=Free;
        return this.HasSupport(Position with { U=Beside },out FloorPoint);
    }

    private bool TryFindHorizontalFloor(Logical.Vector3 Position,LogicalScalar Free,LogicalScalar Touching,LogicalScalar Floor,
        out LogicalScalar Height,out LogicalScalar VerifiedFloor){
        Height=Free;
        VerifiedFloor=Floor;
        var Radius=this.Capsule.Radius;
        bool HasHorizontalContact=false;
        foreach(var Contact in this.Contacts){
            if(Contact.Point.U==Floor&&Contact.SurfaceNormal.R.IsZero&&Contact.SurfaceNormal.F.IsZero&&this.Supports(Contact)){
                HasHorizontalContact=true;
                break;
            }
        }
        if(!HasHorizontalContact){ return false; }
        // 区間全体で下端が床より十分高いとき、接触法線の上向き成分がしきい値付近にならない。
        // 下方の水平面だけなら、上下の接触判定が切り替わる区間を通常の照会2回で確定できる。
        if(!LogicalScalar.TrySubtract(Touching,this.Capsule.HalfHeight,out var LowestAxis)
            ||!LogicalScalar.TrySubtract(LowestAxis,Radius*Half,out var HighestPlane)
            ||Floor>=HighestPlane
            ||!LogicalScalar.TryAdd(Floor,this.Capsule.HalfHeight,out var AxisAtFloor)
            ||!LogicalScalar.TryAdd(AxisAtFloor,Radius,out var NominalSurface)
            ||!this.World.HasOnlyHorizontalFloor(this.Capsule,Position,Free,Touching,HighestPlane,this.WalkableCos,this.Settings.CollidesWith)){
            return false;
        }
        if(this.CheckHorizontalFloor(Position,Free,Touching,NominalSurface,out Height,out VerifiedFloor)){ return true; }
        return LogicalScalar.TryAdd(NominalSurface,PhysicsNarrowPhase.TriangleHalfThickness,out var ContactSurface)
            &&this.CheckHorizontalFloor(Position,Free,Touching,ContactSurface,out Height,out VerifiedFloor);
    }
    /// <summary>高さの中点。和の半分は、端数の切り捨て方が原点からの向きで変わる。差は場所によらないので、差の半分を足す。</summary>
    private static LogicalScalar Midpoint(LogicalScalar First,LogicalScalar Second)=>First+(Second-First)*Half;
    private bool CheckHorizontalFloor(Logical.Vector3 Position,LogicalScalar Free,LogicalScalar Touching,
        LogicalScalar Threshold,out LogicalScalar Height,out LogicalScalar VerifiedFloor){
        Height=Free;
        VerifiedFloor=default;
        if(Threshold<Touching||Threshold>Free){ return false; }
        // 元の二分探索と同じ高さの格子上で候補を選ぶ。境界は通常の接触判定で検証する。
        for(int Index=0;Index<FloorBisections;Index++){
            var Middle=Midpoint(Free,Touching);
            if(Middle<=Threshold){ Touching=Middle; }
            else { Free=Middle; }
        }
        Height=Free;
        return !this.HasSupport(Position with { U=Free },out _)
            &&this.HasSupport(Position with { U=Touching },out VerifiedFloor);
    }
    /// <summary>支持接触がある場合true。<paramref name="PointHeight"/>は最も高い支持接触点の高さ。</summary>
    private bool HasSupport(Logical.Vector3 Position,out LogicalScalar PointHeight){
        this.CollectFloor(Position);
        var Found=false;
        PointHeight=LogicalScalar.Zero;
        foreach(var Contact in this.Contacts){
            if(this.Supports(Contact)&&(!Found||Contact.Point.U>PointHeight)){
                PointHeight=Contact.Point.U;
                Found=true;
            }
        }
        return Found;
    }
    /// <summary>
    /// 歩いて立つ床を探すための接触。箱の角は、触れているうちいちばん上を向いた面とみなすので、三角形で作った段と同じ高さまで登れる。
    /// 空中では使わない。角をかすめただけで着地して、跳び乗れる高さが伸びる。
    /// </summary>
    private int CollectFloor(Logical.Vector3 Position){
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
        return this.Collect(Position,ForFloor:true);
#else
        return this.Collect(Position,SupportOnly:true,ForFloor:true);
#endif
    }
    private int Collect(Logical.Vector3 Position,bool SupportOnly=false,bool ForFloor=false){
        if(this.HasContactResult&&Position==this.LastContactPosition&&(SupportOnly||!this.LastContactSupportOnly)&&(ForFloor==this.LastContactForFloor||this.Contacts.Count==0)){
            return this.Contacts.Count;
        }
        this.Contacts.Clear();
#if ANDROID
        var ContactStarted=Android.AndroidFrameReport.StartPhysicsDetail();
        try {
#endif
            // 登れない面を先に除く処理は、ワールドの+Uと面の角度を見るので、傾いているときは使わない。
            var Up=Logical.Vector3.Zero;
            if(ForFloor){Up=this.ToWorld(Logical.Vector3.UnitU);}
            this.World.CollectContacts(this.Capsule,this.Origin+this.ToWorld(Position),this.Rotation,this.Settings.CollidesWith,this.Contacts,
                SupportOnly&&this.Upright?this.WalkableCos:null,Up);
            if(!this.Upright){
                foreach(ref var Contact in CollectionsMarshal.AsSpan(this.Contacts)){
                    Contact=Contact with { Point=this.ToLocal(Contact.Point-this.Origin),Normal=this.ToLocal(Contact.Normal),SurfaceNormal=this.ToLocal(Contact.SurfaceNormal) };
                }
            }
#if ANDROID
        }
        finally {
            Android.AndroidFrameReport.RecordPhysicsDetail(SupportOnly?"CharacterMotor.SupportContacts":"CharacterMotor.FullContacts",ContactStarted);
        }
#endif
        this.LastContactSupportOnly=SupportOnly;
        this.LastContactForFloor=ForFloor;
        this.LastContactPosition=Position;
        this.HasContactResult=true;
        return this.Contacts.Count;
    }
    private Logical.Vector3 RotateToward(Logical.Vector3 Facing,Logical.Vector3 Target,LogicalScalar MaxRadians){
        if(Facing.LengthSquared.IsZero){
            return Target;
        }
        var Cos=Logical.Vector3.Dot(Facing,Target);
        LogicalMath.TrySinCos(MaxRadians,out var StepSin,out var StepCos);
        if(Cos>=StepCos){
            return Target;
        }
        var Toward=Target-Facing*Cos;
        if(!Toward.TryNormalize(out var Perpendicular)){
            // 特異な場合を避けるため、+Uまわりの反対方向へ回転する（右手系）。
            Perpendicular=new Logical.Vector3(Facing.F,LogicalScalar.Zero,-Facing.R);
        }
        var Rotated=Facing*StepCos+Perpendicular*StepSin;
        return Rotated.TryNormalize(out var Result)?Result:Target;
    }
    /// <summary><paramref name="Start"/> から水平に、<paramref name="Other"/> より遠いか。低い壁を押し続けると距離はちょうど等しくなるので、傾いた座標では端数の差を数えない。</summary>
    private bool IsFarther(Logical.Vector3 Value,Logical.Vector3 Other,Logical.Vector3 Start){
        var Allowed=LogicalScalar.Zero;
        if(!this.Upright){Allowed=DistanceEpsilon;}
        return HorizontalDistanceSquared(Value,Start)>HorizontalDistanceSquared(Other,Start)+Allowed;
    }
    private static LogicalScalar HorizontalDistanceSquared(Logical.Vector3 Left,Logical.Vector3 Right){
        var R=Left.R-Right.R;
        var F=Left.F-Right.F;
        return R*R+F*F;
    }
    private static LogicalScalar Length(Logical.Vector3 Value)=>LogicalScalar.TrySquareRoot(Value.LengthSquared,out var Result)?Result:LogicalScalar.Zero;
    private static LogicalScalar Min(LogicalScalar Left,LogicalScalar Right)=>Left<Right?Left:Right;
    private static LogicalScalar Max(LogicalScalar Left,LogicalScalar Right)=>Left>Right?Left:Right;
    private static LogicalScalar Clamp(LogicalScalar Value,LogicalScalar Low,LogicalScalar High)=>Value<Low?Low:Value>High?High:Value;
}
