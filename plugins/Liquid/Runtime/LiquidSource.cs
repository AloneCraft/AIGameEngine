using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>水が出る所。近くの <see cref="Liquid"/> の箱の、すべてに効く。注ぐ量は、箱の <see cref="Liquid.Pouring"/> で決める。</summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,34)]
public struct LiquidSource() {
    /// <summary>出口の半径（m）。</summary>
    public float Radius=0.06f;
    /// <summary>+U の向きへ出る速さ（m/s）。下へ注ぐには、物を逆さにするか、負にする。</summary>
    public float Speed=-1f;
}

/// <summary>この刻みに水を出している所 1 つ。</summary>
public readonly record struct LiquidOutlet(Logical.Vector3 Place,float Radius,Vector3 Velocity);

/// <summary>箱の近くの <see cref="LiquidSource"/>。</summary>
public readonly struct LiquidSources(EffectTable Table):IEffectSource {
    /// <summary>1 つの箱に効く数。多すぎるときは、近い物を残す。</summary>
    private const int Maximum=16;
    private const uint SourceWords=7u;
    private readonly EffectTable Table=Table;

    public static uint[]Gather(EffectScene Scene,in EffectNear Near,uint[]Last){
        List<(float Away,LiquidOutlet Outlet,Vector3 Place)>Found=[];
        foreach(ref readonly var Outlet in Scene.All<LiquidOutlet>()){
            if(!(Outlet.Radius>=0f)||!(Outlet.Place-Near.Frame.Anchor).TryToSingle(out var Place)){ continue; }
            var Away=Vector3.Distance(Place,Near.Frame.Origin)-Outlet.Radius;
            if(Away<=Near.Reach){ Found.Add((Away,Outlet,Place)); }
        }
        if(Found.Count==0){ return []; }
        Found=[..Found.OrderBy(static Item=>Item.Away).Take(Maximum)];
        var Words=new uint[1u+(uint)Found.Count*SourceWords];
        var Writer=new EffectWriter(Words);
        Writer.Write(Found.Count);
        foreach(var (_,Outlet,Place) in Found){
            Writer.Write(Place);
            Writer.Write(Outlet.Radius);
            Writer.Write(Outlet.Velocity);
        }
        return Words;
    }

    /// <summary>出口の 1 つを選んだ、その円の中の場所と、出る速さ。</summary>
    /// <returns>出口がなければ false。</returns>
    public readonly bool Pick(ref EffectRandom Random,ref Vector3 Position,ref Vector3 Velocity){
        if(this.Table.IsEmpty()){ return false; }
        var Count=this.Table.Word(0u);
        var At=1u+Math.Min((uint)(Random.Unit()*Count),Count-1u)*SourceWords;
        Velocity=this.Table.Vector(At+4u);
        var Spot=Random.InSphere();
        var Length=Velocity.LengthSquared();
        // 出る向きの厚みをなくして、球を円にする。
        if(Length>1e-12f){ Spot-=Velocity*(Vector3.Dot(Spot,Velocity)/Length); }
        Position=this.Table.Vector(At)+Spot*this.Table.Number(At+3u);
        return true;
    }
}

/// <summary>置いてある水の出口を集める。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(EffectSceneBegin))]
[RunsBefore(typeof(EffectSceneReady))]
internal struct LiquidSourceGather:ISystem {
    public void Update(Entity Entity,in LiquidSource Source,EffectServer Effects,in State State){
        if(!Effects.TryPose(Entity,State.World,out var Pose)){ return; }
        var Outlet=new LiquidOutlet(Pose.Place,Source.Radius,Pose.Up*Source.Speed);
        Effects.Scene.Put(in Outlet);
    }
}
