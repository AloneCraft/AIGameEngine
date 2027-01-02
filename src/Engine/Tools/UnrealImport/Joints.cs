using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>UE の関節（PhysicsConstraint）を、エンジンの関節に直す。</summary>
internal static class Joints{
    private const string Physics="AIGameEngine.Runtime.Physics.";
    private static readonly double Half=Math.Sqrt(0.5);
    /// <summary>つなぎ先の部品。物の名前が空なら、同じ物の中を指す。</summary>
    internal readonly record struct End(string Actor,string Part){
        /// <summary>つなぎ先の名前。同じ Blueprint をいくつ置いても、近い物どうしがつながる。</summary>
        internal string Socket=>this.Actor+"/"+this.Part;
    }
    internal static bool Is(Part Part)=>Part.Class=="PhysicsConstraintComponent";
    /// <summary>関節の両端。何も書いていない端は、世界に固定する。</summary>
    internal static (End? First,End? Second) Ends(Part Part)=>(EndOf(Part,"1"),EndOf(Part,"2"));
    private static End? EndOf(Part Part,string Number){
        var Name=UnrealText.Unquote(UnrealText.Struct(Part.Value("ComponentName"+Number)).GetValueOrDefault("ComponentName","None"));
        var Actor=UnrealText.Reference(Part.Value("ConstraintActor"+Number))??"";
        Actor=Actor[(Actor.LastIndexOfAny(['.',':'])+1)..];
        if(Name=="None"){Name="";}
        if(Actor.Length==0&&Name.Length==0){return null;}
        return new(Actor,Name);
    }
    /// <summary>
    /// 関節の部品を書く。UE の関節は X がひねりの軸で、3 つの軸の動きを別々に選べる。エンジンの関節は種類が決まっているので、いちばん近い種類を選ぶ。
    /// </summary>
    /// <param name="Mass">ばねの強さを決める、動く側の重さ。UE のばねは、重さに関係なく同じ速さで戻す。</param>
    internal static void Write(Source Source,Part Part,Pieces Result,End? First,End? Second,double Mass){
        // UE の向きは「2 つ目から見た 1 つ目」、エンジンの向きは「1 つ目から見た 2 つ目」。
        var Sign=-1;
        if(First is null){(First,Second,Sign)=(Second,null,1);}
        if(!double.IsFinite(Mass)){Mass=1;}
        if(First is null){return;}
        var Profile=UnrealText.Struct(UnrealText.Struct(Part.Value("ConstraintInstance")).GetValueOrDefault("ProfileInstance"));
        Dictionary<string,string> Group(string Name)=>UnrealText.Struct(Profile.GetValueOrDefault(Name));
        var (Linear,Cone,Twist)=(Group("LinearLimit"),Group("ConeLimit"),Group("TwistLimit"));
        var (Pull,Turn)=(Group("LinearDrive"),Group("AngularDrive"));
        string[] Moves=[Linear.GetValueOrDefault("XMotion","LCM_Locked"),Linear.GetValueOrDefault("YMotion","LCM_Locked"),Linear.GetValueOrDefault("ZMotion","LCM_Locked")];
        // X まわりがひねり、Y まわりが揺れ 2、Z まわりが揺れ 1。
        string[] Turns=[Twist.GetValueOrDefault("TwistMotion","ACM_Free"),Cone.GetValueOrDefault("Swing2Motion","ACM_Free"),Cone.GetValueOrDefault("Swing1Motion","ACM_Free")];
        double[] Angles=[UnrealText.Number(Twist.GetValueOrDefault("TwistLimitDegrees"),45),UnrealText.Number(Cone.GetValueOrDefault("Swing2LimitDegrees"),45),UnrealText.Number(Cone.GetValueOrDefault("Swing1LimitDegrees"),45)];
        int[] Slides=[.. Enumerable.Range(0,3).Where(Axis=>Moves[Axis]!="LCM_Locked")];
        int[] Spins=[.. Enumerable.Range(0,3).Where(Axis=>Turns[Axis]!="ACM_Locked")];
        var Members=new JsonObject{["First"]=First.Value.Socket};
        if(Second is {} Other){Members["Second"]=Other.Socket;}
        if(!UnrealText.Bool(Profile.GetValueOrDefault("bDisableCollision"),false)){Members["CollideConnected"]=true;}
        if(UnrealText.Bool(Profile.GetValueOrDefault("bLinearBreakable"),false)){Members["BreakForce"]=Place.Round(UnrealText.Number(Profile.GetValueOrDefault("LinearBreakThreshold"),300)*0.01);}
        if(UnrealText.Bool(Profile.GetValueOrDefault("bAngularBreakable"),false)){Members["BreakTorque"]=Place.Round(UnrealText.Number(Profile.GetValueOrDefault("AngularBreakThreshold"),500)*0.0001);}
        var Axis=0;
        var Limit=UnrealText.Number(Linear.GetValueOrDefault("Limit"),0)*0.01;
        // 重さから、同じ重さの立方体の大きさと、回しにくさを見積もる。
        var Side=Math.Cbrt(Math.Pow(Mass,4.0/3)/1000);
        var Inertia=Mass*Side*Side/6;
        if(Slides.Length==0){
            if(Spins.Length==0){Members["Type"]="Fixed";}else if(Spins.Length==1){
                Axis=Spins[0];
                Members["Type"]="Hinge";
                Range(Members,Turns[Axis]=="ACM_Limited",Angles[Axis]);
                Spin(Members,Turn,Axis,Inertia,Sign);
            }else{
                Members["Type"]="Ball";
                var Twisted=0.0;
                if(Turns[0]=="ACM_Limited"){Twisted=Angles[0];}
                Range(Members,Turns[0]!="ACM_Free",Twisted);
                var Swings=new[]{1,2}.Where(Item=>Turns[Item]=="ACM_Limited").Select(Item=>Angles[Item]).ToArray();
                if(Swings.Length>0){Members["SwingLimit"]=Rounds(Swings.Min());}
                if(Turns[1]!=Turns[2]){Source.Miss(T("関節：2 つの揺れの向きで範囲が違う物","Joints: different limits on the two swing axes","Articulaciones: límites distintos en los dos ejes de balanceo","关节：两个摆动方向的范围不同","조인트: 두 스윙 축의 범위가 다른 것"));}
                Spin(Members,Turn,0,Inertia,Sign);
            }
        }else if(Slides.Length==1&&Spins.Length==0){
            Axis=Slides[0];
            Members["Type"]="Slider";
            if(Moves[Axis]=="LCM_Limited"){(Members["Limited"],Members["MinimumDistance"],Members["MaximumDistance"])=(true,Place.Round(-Limit),Place.Round(Limit));}
            Drive(Members,Pull,Axis,Mass);
            var Target=UnrealText.Number(UnrealText.Struct(Pull.GetValueOrDefault("VelocityTarget")).GetValueOrDefault("XYZ"[Axis].ToString()),0);
            if(Target!=0){Members["MotorSpeed"]=Place.Round(Sign*Target*0.01);}
            var Rest=UnrealText.Number(UnrealText.Struct(Pull.GetValueOrDefault("PositionTarget")).GetValueOrDefault("XYZ"[Axis].ToString()),0);
            if(Rest!=0){Members["RestDistance"]=Place.Round(Sign*Rest*0.01);}
        }else{
            // 決まった距離まで離れられる物と、ばねで元の場所へ戻る物。
            Members["Type"]="Distance";
            Members["SharedPoint"]=true;
            if(Slides.Any(Item=>Moves[Item]=="LCM_Limited")){(Members["Limited"],Members["MaximumDistance"])=(true,Place.Round(Limit));}
            Drive(Members,Pull,Slides[0],Mass);
            if(!Members.ContainsKey("Limited")&&!Members.ContainsKey("Stiffness")){
                Source.Miss(T("関節：どこへも自由に動く物","Joints: free to move in any direction","Articulaciones: movimiento libre en cualquier dirección","关节：可向任意方向自由移动","조인트: 어느 방향으로든 자유롭게 움직이는 것"));
                return;
            }
            if(Spins.Length!=3){Source.Miss(T("関節：動く範囲があり、向きを止める物","Joints: limited movement with locked rotation","Articulaciones: movimiento limitado con rotación bloqueada","关节：有移动范围且锁定朝向","조인트: 이동 범위가 있고 방향을 고정하는 것"));}
        }
        // エンジンの関節の軸は上向き（U）。UE の軸をそこへ向ける。
        double[] Facing=[0,0,0,1];
        if(Axis==0){Facing=[0,0,-Half,Half];}else if(Axis==1){Facing=[-Half,0,0,Half];}
        var (Position,Rotation,_)=Part.Relative.ToEngine();
        Result.Items[0]=(Convert.TransformType,Place.Transform(Position,Convert.Turn(Rotation,Facing),[1,1,1]));
        Result.Add(Physics+"Joint",Members);
    }
    /// <summary>場面のファイルでは、角度を回転数で書く。</summary>
    private static JsonNode Rounds(double Degrees)=>Place.Round(Degrees/360);
    private static void Range(JsonObject Members,bool Limited,double Degrees){
        if(!Limited){return;}
        (Members["Limited"],Members["MinimumAngle"],Members["MaximumAngle"])=(true,Rounds(-Degrees),Rounds(Degrees));
    }
    private static void Strength(JsonObject Members,Dictionary<string,string> Drive,double Scale){
        if(UnrealText.Bool(Drive.GetValueOrDefault("bEnablePositionDrive"),false)){Members["Stiffness"]=Place.Round(UnrealText.Number(Drive.GetValueOrDefault("Stiffness"),50)*Scale);}
        if(UnrealText.Bool(Drive.GetValueOrDefault("bEnableVelocityDrive"),false)){Members["Damping"]=Place.Round(UnrealText.Number(Drive.GetValueOrDefault("Damping"),5)*Scale);}
    }
    private static void Drive(JsonObject Members,Dictionary<string,string> Pull,int Axis,double Mass){
        var Scale=0.001;
        if(UnrealText.Bool(Pull.GetValueOrDefault("bAccelerationMode"),true)){Scale=Mass;}
        var Own=UnrealText.Struct(Pull.GetValueOrDefault("XYZ"[Axis]+"Drive"));
        Strength(Members,Own,Scale);
        Force(Members,Own,UnrealText.Struct(Pull.GetValueOrDefault("VelocityTarget")).Values.Any(static Value=>UnrealText.Number(Value,0)!=0),0.01);
    }
    /// <summary>目指す速さがあるときだけ、モーターにする。強さの上限が無い物は、十分に強くする。</summary>
    private static void Force(JsonObject Members,Dictionary<string,string> Own,bool Moving,double Unit){
        if(!Moving||!UnrealText.Bool(Own.GetValueOrDefault("bEnableVelocityDrive"),false)){return;}
        var Most=UnrealText.Number(Own.GetValueOrDefault("MaxForce"),0)*Unit;
        if(Most<=0){Most=1e6;}
        Members["MotorForce"]=Place.Round(Most);
        Members.Remove("Damping");
    }
    private static void Spin(JsonObject Members,Dictionary<string,string> Turn,int Axis,double Inertia,int Sign){
        var Scale=0.0001;
        if(UnrealText.Bool(Turn.GetValueOrDefault("bAccelerationMode"),true)){Scale=Inertia;}
        var Name="SlerpDrive";
        if(Turn.GetValueOrDefault("AngularDriveMode")=="TwistAndSwing"||Turn.GetValueOrDefault("AngularDriveMode")=="EAngularDriveMode::TwistAndSwing"){
            Name="SwingDrive";
            if(Axis==0){Name="TwistDrive";}
        }
        var Own=UnrealText.Struct(Turn.GetValueOrDefault(Name));
        Strength(Members,Own,Scale);
        // 目指す速さは、毎秒の回転数。
        var Rate=UnrealText.Number(UnrealText.Struct(Turn.GetValueOrDefault("AngularVelocityTarget")).GetValueOrDefault("XYZ"[Axis].ToString()),0);
        Force(Members,Own,Rate!=0,0.0001);
        if(Members.ContainsKey("MotorForce")){Members["MotorTurnRate"]=Place.Round(Sign*Rate);}
        var Rest=UnrealText.Struct(Turn.GetValueOrDefault("OrientationTarget"));
        string[] Names=["Roll","Pitch","Yaw"];
        var Angle=UnrealText.Number(Rest.GetValueOrDefault(Names[Axis]),0);
        if(Angle!=0){Members["RestAngle"]=Rounds(Sign*Angle);}
    }
    /// <summary>つなぎ先の印。1 つの部品に、印は 1 つだけ付く。</summary>
    internal static void Mark(Source Source,Pieces Pieces,End End){
        var Known=Pieces.Items.Find(static Item=>Item.Type==Physics+"JointSocket").Members;
        if(Known is null){Pieces.Add(Physics+"JointSocket",new(){["Name"]=End.Socket});}else if(Known["Name"]!.GetValue<string>()!=End.Socket){Source.Miss(T("関節：中と外の両方からつながれた部品","Joints: components attached both from inside and outside","Articulaciones: componentes conectados desde dentro y desde fuera","关节：同时从内部和外部连接的组件","조인트: 안과 밖 양쪽에서 연결된 컴포넌트"));}
    }
    internal static double MassOf(Pieces? Pieces){
        var Body=Pieces?.Items.Find(static Item=>Item.Type==Physics+"RigidBody").Members;
        if(Body is null||Body["MotionType"]?.GetValue<string>()!="Dynamic"){return 0;}
        return (double)Body["Mass"]!.GetValue<decimal>();
    }
}
