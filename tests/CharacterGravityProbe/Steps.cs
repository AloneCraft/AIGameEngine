using System.Text.Json.Nodes;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace CharacterGravityProbe;
/// <summary>箱で作った段を、三角形で作った同じ形の段と同じ高さまで登れるかを、平らな重力で確かめる。</summary>
internal static class Steps {
    private static readonly LogicalScalar Standing=LogicalScalar.FromRatio(9,10);
    [ExternalNumericAdapter]
    internal static JsonObject Explore(){
        var Result=new JsonObject();
        foreach(var Box in new[]{true,false}){
            var Name=Box?"箱":"三角形";
            foreach(var Speed in new[]{1,2,4,6,9}){
                foreach(var Way in new[]{0,30,60}){
                    var Heights=new List<int>();
                    for(var Height=2;Height<=60;Height++){if(Climbs(Box,Height,Speed,Way,0)){Heights.Add(Height);}}
                    var Missing=Enumerable.Range(2,Math.Max(0,Heights.LastOrDefault()-1)).Except(Heights).ToArray();
                    Result[$"{Name} 速さ{Speed} 斜め{Way}度"]="最高 "+Heights.LastOrDefault()+" 途中で登れない "+string.Join(",",Missing);
                }
            }
            Result[Name+" 縁からはみ出して立てる長さcm"]=Perch(Box);
            Result[Name+" 跳び乗れる高さcm"]=Leap(Box);
            foreach(var Speed in new[]{1,3,6}){Result[$"{Name} 速さ{Speed} 歩いて降りるとき、縁から何cm先まで地面にいるか"]=Leave(Box,Speed);}
        }
        return Result;
    }

    /// <summary>R=3 に段がある床。段の上は R=40 まで続く。</summary>
    private static void Ground(Session Session,bool Box,LogicalScalar Top,int Lean=0){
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

    private static bool Climbs(bool Box,int Centimetres,int Speed,int Degrees,int Unused){
        using Session Session=new();
        var Top=LogicalScalar.FromRatio(Centimetres,100);
        Ground(Session,Box,Top);
        var Hero=Session.Hero(new(1,1,0),LogicalQuaternion.Identity,new CharacterMotion{WalkSpeed=Speed},new ViewAngles());
        LogicalMath.TrySinCos(LogicalMath.Pi*Degrees/180,out var Sin,out var Cos);
        for(var Tick=0;Tick<60+600/Speed;Tick++){
            Session.Set(Hero,Session.Intent(Hero) with{Direction=new(Cos,0,Sin)});
            Session.Step();
        }
        return Session.Moving(Hero).OnGround&&Session.Place(Hero).Position.U-Standing>Top-LogicalScalar.FromRatio(1,100)&&Session.Place(Hero).Position.R>3;
    }

    [ExternalNumericAdapter]
    private static double Perch(bool Box){
        var Best=0;
        for(var Out=0;Out<=40;Out++){
            using Session Session=new();
            Ground(Session,Box,2);
            var Hero=Session.Hero(new(3-LogicalScalar.FromRatio(Out,100),2+Standing+LogicalScalar.FromRatio(1,100),0),LogicalQuaternion.Identity,new CharacterMotion(),new ViewAngles());
            for(var Tick=0;Tick<120;Tick++){Session.Step();}
            if(Session.Place(Hero).Position.U>2){Best=Out;}
        }
        return Best;
    }

    [ExternalNumericAdapter]
    private static string Leave(bool Box,int Speed){
        using Session Session=new();
        Ground(Session,Box,2);
        var Hero=Session.Hero(new(5,2+Standing,0),LogicalQuaternion.Identity,new CharacterMotion{WalkSpeed=Speed},new ViewAngles());
        var Out=0.0;var Low=9.0;
        for(var Tick=0;Tick<900;Tick++){
            Session.Set(Hero,Session.Intent(Hero) with{Direction=new(-1,0,0)});
            Session.Step();
            if(!Session.Moving(Hero).OnGround){break;}
            Out=3-Planet.Number(Session.Place(Hero).Position.R);Low=Planet.Number(Session.Place(Hero).Position.U)-2.9;
        }
        return $"{Out*100:F1}（足の高さ {Low*100:F1}）";
    }

    private static string Leap(bool Box){
        var Best=0;var All=0;
        for(var Height=60;Height<=160;Height+=2){
            var Count=0;
            for(var Jump=20;Jump<34;Jump++){
                using Session Session=new();
                var Top=LogicalScalar.FromRatio(Height,100);
                Ground(Session,Box,Top);
                var Hero=Session.Hero(new(0,1,0),LogicalQuaternion.Identity,new CharacterMotion(),new ViewAngles());
                for(var Tick=0;Tick<120;Tick++){
                    Session.Set(Hero,Session.Intent(Hero) with{Direction=new(1,0,0),JumpRequested=Tick==Jump});
                    Session.Step();
                }
                if(Session.Moving(Hero).OnGround&&Session.Place(Hero).Position.U>Top+LogicalScalar.FromRatio(1,2)){Count++;}
            }
            if(Count>0){Best=Height;}
            if(Count==14&&All==Height-2||Height==60&&Count==14){All=Height;}
        }
        return $"どれかの間合いで {Best}、すべての間合いで {All}";
    }
}
