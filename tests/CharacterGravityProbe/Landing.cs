using System.Text.Json.Nodes;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace CharacterGravityProbe;
/// <summary>床に着いたらすぐ歩く状態に戻るか、跳んで段に乗れるか、床から離れる途中で着地にならないかを、平らな重力で確かめる。</summary>
internal static class Landing {
    [ExternalNumericAdapter]
    internal static JsonObject Measure(){
        var Level=0;
        var Slopes=0;
        var Lands=int.MaxValue;
        foreach(var Triangles in new[]{false,true}){
            var Floor=Hover(0,Triangles);
            Level=Math.Max(Level,Floor.Longest);
            Lands=Math.Min(Lands,Floor.Lands);
            foreach(var Degrees in new[]{20,30,40}){
                var Slope=Hover(Degrees,Triangles);
                Slopes=Math.Max(Slopes,Slope.Longest);
                // 40 度を全力で登りながら跳んでも、足が面から離れないので、着地は起きない
                if(Degrees<40){Lands=Math.Min(Lands,Slope.Lands);}
            }
        }
        var Lost=0;
        var Reached=0;
        foreach(var Box in new[]{true,false}){
            foreach(var Height in new[]{60,80,100,110}){
                // 走る速さは 1 ティックに 10 cm。始める場所をずらし、角へ 2 cm おきに当てる
                for(var Tick=20;Tick<32;Tick++){
                    for(var Shift=0;Shift<5;Shift++){
                        var Jump=Ledge(Box,Height,Tick,LogicalScalar.FromRatio(Shift,50));
                        if(Jump.Cut&&!Jump.Reached){Lost++;}
                        if(Jump.Reached){Reached++;}
                    }
                }
            }
        }
        return new(){["levelHoveringTicks"]=Level,["slopeHoveringTicks"]=Slopes,["fewestLandings"]=Lands,["lostJumps"]=Lost,["reachedLedges"]=Reached,["risesFromInside"]=Rises(false)&&Rises(true)};
    }

    /// <summary>16 の向きへ走りながら 3 回跳ぶ。足が面に着いているのに落下中のままの、続いたティックの最大を返す。</summary>
    [ExternalNumericAdapter]
    private static (int Longest,int Lands) Hover(int Degrees,bool Triangles){
        Session.Require(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,LogicalMath.Pi*Degrees/180,out var Lean));
        var Normal=Planet.Turn(Lean,Logical.Vector3.UnitU);
        // 下の半球の中心は、カプセルの中心から 0.55 m 下にある
        var Standing=0.35+0.55*Math.Cos(Degrees*Math.PI/180);
        var Longest=0;
        var Fewest=int.MaxValue;
        for(var Way=0;Way<16;Way++){
            using Session Session=new();
            if(Triangles){
                Session.Physics.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("floor",[new(-90,0,-80),new(-90,0,100),new(100,0,-80),new(100,0,100)],[0,1,2,2,1,3]));
                Session.Solid(default,Lean,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="floor"});
            }else{
                Session.Solid(-Normal,Lean,new Collider{HalfExtents=new(90,1,90)});
            }
            var Hero=Session.Hero(new(0,LogicalScalar.FromRatio(13,10),0),LogicalQuaternion.Identity,new CharacterMotion(),new ViewAngles());
            LogicalMath.TrySinCos(LogicalMath.Pi*2*Way/16,out var Sin,out var Cos);
            var Before=Heard.Lands;
            var Stuck=0;
            for(var Tick=0;Tick<500;Tick++){
                Session.Set(Hero,Session.Intent(Hero) with{Direction=new(Cos,0,Sin),JumpRequested=Tick%150==70});
                Session.Step();
                if(Session.Moving(Hero).OnGround||Planet.Dot(Session.Place(Hero).Position,Normal)-Standing>0.002){Stuck=0;}
                else{Stuck++;}
                Longest=Math.Max(Longest,Stuck);
            }
            Fewest=Math.Min(Fewest,Heard.Lands-Before);
        }
        return (Longest,Fewest);
    }

    /// <summary>床へ 10 cm めり込んだ所から上へ動いている人は、床の外へ押し出されても着地せず、上がり続ける。</summary>
    [ExternalNumericAdapter]
    private static bool Rises(bool Triangles){
        using Session Session=new();
        if(Triangles){
            Session.Physics.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("floor",[new(-20,0,-20),new(-20,0,20),new(20,0,-20),new(20,0,20)],[0,1,2,2,1,3]));
            Session.Solid(default,LogicalQuaternion.Identity,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="floor"});
        }else{
            Session.Solid(new(0,-1,0),LogicalQuaternion.Identity,new Collider{HalfExtents=new(20,1,20)});
        }
        var Hero=Session.Hero(new(3,LogicalScalar.FromRatio(8,10),1),LogicalQuaternion.Identity,new CharacterMotion(),new ViewAngles());
        Session.Set(Hero,new CharacterMotionState{Mode=CharacterMotionMode.Falling,Velocity=new(0,3,0)});
        Session.Step();
        var Moving=Session.Moving(Hero);
        return !Moving.OnGround&&Planet.Number(Moving.Velocity.U)>2.8;
    }

    /// <summary>段へ走って跳ぶ。上昇中に着地して跳躍が切れたか、段の上へ着いたかを返す。</summary>
    [ExternalNumericAdapter]
    private static (bool Cut,bool Reached) Ledge(bool Box,int Centimetres,int JumpTick,LogicalScalar Start){
        using Session Session=new();
        var Top=LogicalScalar.FromRatio(Centimetres,100);
        if(Box){
            Session.Solid(new(0,-1,0),LogicalQuaternion.Identity,new Collider{HalfExtents=new(50,1,50)});
            Session.Solid(new(23,Top-5,0),LogicalQuaternion.Identity,new Collider{HalfExtents=new(20,5,5)});
        }else{
            Session.Physics.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("ledge",
                [new(-20,0,-20),new(-20,0,20),new(3,0,-20),new(3,0,20),new(3,Top,-20),new(3,Top,20),new(40,Top,-20),new(40,Top,20)],
                [0,1,2,2,1,3,2,3,4,4,3,5,4,5,6,6,5,7]));
            Session.Solid(default,LogicalQuaternion.Identity,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="ledge"});
        }
        var Hero=Session.Hero(new(Start,1,0),LogicalQuaternion.Identity,new CharacterMotion(),new ViewAngles());
        var Cut=false;
        for(var Tick=0;Tick<120;Tick++){
            var Before=Session.Moving(Hero);
            Session.Set(Hero,Session.Intent(Hero) with{Direction=new(1,0,0),JumpRequested=Tick==JumpTick});
            Session.Step();
            Cut|=!Before.OnGround&&Planet.Number(Before.Velocity.U)>0.5&&Session.Moving(Hero).OnGround;
        }
        var Place=Session.Place(Hero).Position;
        return (Cut,Session.Moving(Hero).OnGround&&Place.U>Top);
    }
}
