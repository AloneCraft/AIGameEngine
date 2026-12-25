using System.Text.Json.Nodes;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace CharacterGravityProbe;
/// <summary>箱で作った段を、三角形で作った同じ形の段と同じように、設定の高さ（45 cm）まで登れるかを、平らな重力で確かめる。</summary>
internal static class Steps {
    private static readonly LogicalScalar Standing=LogicalScalar.FromRatio(9,10);
    private static readonly LogicalScalar Centimetre=LogicalScalar.FromRatio(1,100);

    [ExternalNumericAdapter]
    internal static JsonObject Measure(){
        var Result=new JsonObject();
        var Missed=new JsonArray();
        var TooHigh=new JsonArray();
        var Slipped=0;
        var Tried=0;
        foreach(var Box in new[]{true,false}){
            var Name=Box?"箱":"三角形";
            foreach(var Speed in new[]{1,4,9}){
                foreach(var Way in new[]{0,60}){
                    // 離れた所から走ってくるときと、段に触れた所から歩き出すとき
                    foreach(var Touching in new[]{false,true}){
                        foreach(var Height in new[]{10,20,36,40,45,46,60}){
                            Tried++;
                            var Climbed=Climbs(Box,Height,Speed,Way,Touching,int.MaxValue);
                            var Case=$"{Name} {Height} cm 速さ {Speed} 斜め {Way} 度 触れた所から {Touching}";
                            if(Height<=45&&!Climbed){Missed.Add(Case);}
                            if(Height>45&&Climbed){TooHigh.Add(Case);}
                        }
                    }
                }
            }
            for(var Stop=1;Stop<=30;Stop++){
                if(!Climbs(Box,45,4,0,true,Stop)){Slipped=Math.Max(Slipped,Stop);}
            }
        }
        Result["triedSteps"]=Tried;
        Result["missedSteps"]=Missed;
        Result["tooHighSteps"]=TooHigh;
        Result["lastSlippedStopTick"]=Slipped;
        Result["boxPerchCentimetres"]=Perch(true);
        Result["trianglePerchCentimetres"]=Perch(false);
        Result["walkOffCentimetres"]=Math.Max(WalkOff(true),WalkOff(false));
        Result["wallSunkMetres"]=Math.Max(Sunk(true),Sunk(false));
        Result["leapsOnto140"]=Leaps(140);
        Result["leapsOnto146"]=Leaps(146)+Leaps(150);
        Result["stairsUp"]=Stairs(true);
        Result["stairsDownFallingTicks"]=Stairs(false);
        return Result;
    }

    /// <summary>R=3 から先が <paramref name="Top"/> だけ高い床。</summary>
    private static void Ground(Session Session,bool Box,LogicalScalar Top){
        if(Box){
            Session.Solid(new(0,-1,0),LogicalQuaternion.Identity,new Collider{HalfExtents=new(50,1,50)});
            Session.Solid(new(23,Top-5,0),LogicalQuaternion.Identity,new Collider{HalfExtents=new(20,5,40)});
        }else{
            Session.Physics.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("step",
                [new(-50,0,-40),new(-50,0,40),new(3,0,-40),new(3,0,40),new(3,Top,-40),new(3,Top,40),new(43,Top,-40),new(43,Top,40)],
                [0,1,2,2,1,3,2,3,4,4,3,5,4,5,6,6,5,7]));
            Session.Solid(default,LogicalQuaternion.Identity,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="step"});
        }
    }

    /// <summary>段へ歩き、<paramref name="Stop"/> ティックで入力をやめる。最後に段の上にいるかを返す。</summary>
    private static bool Climbs(bool Box,int Centimetres,int Speed,int Degrees,bool Touching,int Stop){
        using Session Session=new();
        var Top=Centimetre*Centimetres;
        Ground(Session,Box,Top);
        LogicalMath.TrySinCos(LogicalMath.Pi*Degrees/180,out var Sin,out var Cos);
        var Start=Touching?new Logical.Vector3(3-Centimetre*36,Standing+Centimetre,0):new Logical.Vector3(2,Standing+Centimetre,0);
        var Hero=Session.Hero(Start,LogicalQuaternion.Identity,new CharacterMotion{WalkSpeed=Speed},new ViewAngles());
        // 落ち着くまで待ってから歩く
        for(var Tick=0;Tick<10;Tick++){Session.Step();}
        for(var Tick=0;Tick<60+240/Speed;Tick++){
            Session.Set(Hero,Session.Intent(Hero) with{Direction=Tick<Stop?new(Cos,0,Sin):default});
            Session.Step();
        }
        var Place=Session.Place(Hero).Position;
        // 端に立つと、足は段の上の面より少し低い
        return Session.Moving(Hero).OnGround&&Place.U-Standing>Top-Centimetre*25;
    }

    /// <summary>高さ 2 m の台の端で、体の中心を何 cm 外へ出しても立っていられるか。</summary>
    private static int Perch(bool Box){
        var Best=0;
        for(var Out=5;Out<=40;Out+=5){
            using Session Session=new();
            Ground(Session,Box,2);
            var Hero=Session.Hero(new(3-Centimetre*Out,2+Standing+Centimetre,0),LogicalQuaternion.Identity,new CharacterMotion(),new ViewAngles());
            for(var Tick=0;Tick<120;Tick++){Session.Step();}
            if(Session.Place(Hero).Position.U>2){Best=Out;}
        }
        return Best;
    }

    /// <summary>高さ 2 m の台の端から、毎秒 1 m で歩いて降りる。床から離れる前に、体の中心が端から出た長さ（cm）を返す。</summary>
    [ExternalNumericAdapter]
    private static double WalkOff(bool Box){
        using Session Session=new();
        Ground(Session,Box,2);
        var Hero=Session.Hero(new(LogicalScalar.FromRatio(7,2),2+Standing+Centimetre,0),LogicalQuaternion.Identity,new CharacterMotion{WalkSpeed=1},new ViewAngles());
        for(var Tick=0;Tick<10;Tick++){Session.Step();}
        var Out=0.0;
        for(var Tick=0;Tick<120&&Session.Moving(Hero).OnGround;Tick++){
            Out=(3-Planet.Number(Session.Place(Hero).Position.R))*100;
            Session.Set(Hero,Session.Intent(Hero) with{Direction=new(-1,0,0)});
            Session.Step();
        }
        return Out;
    }

    /// <summary>登れない低い壁を、正面と斜めから押し続ける。体が壁へめり込んだ長さの最大を返す。</summary>
    [ExternalNumericAdapter]
    private static double Sunk(bool Box){
        var Deepest=0.0;
        foreach(var Height in new[]{46,50,60,79}){
            foreach(var Side in new[]{0,1,3}){
                using Session Session=new();
                Ground(Session,Box,Centimetre*Height);
                var Hero=Session.Hero(new(2,1,0),LogicalQuaternion.Identity,new CharacterMotion{WalkSpeed=4},new ViewAngles());
                for(var Tick=0;Tick<90;Tick++){
                    Session.Set(Hero,Session.Intent(Hero) with{Direction=new(1,0,LogicalScalar.FromRatio(Side,2))});
                    Session.Step();
                    // 壁は R=3、体の半径は 0.35 m
                    Deepest=Math.Max(Deepest,Planet.Number(Session.Place(Hero).Position.R)-2.65);
                }
            }
        }
        return Deepest;
    }

    /// <summary>決まった高さの箱と三角形へ、7 通りの間合いで走って跳ぶ。乗れた数を返す。</summary>
    private static int Leaps(int Centimetres){
        var Count=0;
        foreach(var Box in new[]{true,false}){
            for(var Jump=20;Jump<34;Jump+=2){
                using Session Session=new();
                var Top=Centimetre*Centimetres;
                Ground(Session,Box,Top);
                var Hero=Session.Hero(new(0,1,0),LogicalQuaternion.Identity,new CharacterMotion(),new ViewAngles());
                for(var Tick=0;Tick<110;Tick++){
                    Session.Set(Hero,Session.Intent(Hero) with{Direction=new(1,0,0),JumpRequested=Tick==Jump});
                    Session.Step();
                }
                if(Session.Moving(Hero).OnGround&&Session.Place(Hero).Position.U>Top+Centimetre*50){Count++;}
            }
        }
        return Count;
    }

    /// <summary>27 度回した箱の階段（1 段 40 cm、奥行き 50 cm、8 段）。上りは、いちばん上に着いた段数を、下りは、床から離れたティックの数を返す。</summary>
    private static int Stairs(bool Up){
        using Session Session=new();
        Session.Require(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,LogicalMath.Pi*27/180,out var Turn));
        Session.Solid(new(0,-1,0),Turn,new Collider{HalfExtents=new(50,1,50)});
        for(var Index=0;Index<8;Index++){
            var Half=Centimetre*20*(Index+1);
            var Length=Centimetre*25*(8-Index)+3;
            Session.Solid(Planet.Turn(Turn,new(Centimetre*50*Index+Length,Half,0)),Turn,new Collider{HalfExtents=new(Length,Half,4)});
        }
        var Start=Up?new Logical.Vector3(-2,Standing+Centimetre,0):new Logical.Vector3(6,Centimetre*320+Standing+Centimetre,0);
        var Hero=Session.Hero(Planet.Turn(Turn,Start),Turn,new CharacterMotion{WalkSpeed=3},new ViewAngles());
        for(var Tick=0;Tick<10;Tick++){Session.Step();}
        var Falling=0;
        for(var Tick=0;Tick<200;Tick++){
            Session.Set(Hero,Session.Intent(Hero) with{Direction=Planet.Turn(Turn,new(Up?1:-1,0,0))});
            Session.Step();
            if(!Session.Moving(Hero).OnGround){Falling++;}
        }
        if(!Up){return Falling;}
        var Reached=0;
        while(Reached<8&&Session.Place(Hero).Position.U-Standing>Centimetre*(40*Reached+30)){Reached++;}
        return Reached;
    }
}
