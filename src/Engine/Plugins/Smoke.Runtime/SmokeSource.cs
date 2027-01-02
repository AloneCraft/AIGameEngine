using System.Numerics;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;

namespace AIGameEngine.Effects;

/// <summary>煙と熱が出る所。場所が中に入っている <see cref="Smoke"/> の箱の、すべてに効く。</summary>
/// <name ja="煙の出口" en="Smoke source" es="Fuente de humo" zh="烟雾源" ko="연기 소스"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,34)]
public struct SmokeSource(){
    /// <name ja="半径" en="Radius" es="Radio" zh="半径" ko="반경"/>
    public float Radius=0.25f;
    /// <summary>1 秒に足す煙と熱の量。</summary>
    /// <name ja="煙の量" en="Smoke amount" es="Cantidad de humo" zh="烟量" ko="연기량"/>
    /// <summary xml:lang="en">Amount of smoke and heat added per second.</summary>
    /// <summary xml:lang="es">Cantidad de humo y calor que se añade por segundo.</summary>
    /// <summary xml:lang="zh">每秒添加的烟和热量。</summary>
    /// <summary xml:lang="ko">1초에 더하는 연기와 열의 양.</summary>
    public float Smoke=4f;
    /// <name ja="熱の量" en="Heat amount" es="Cantidad de calor" zh="热量" ko="열량"/>
    public float Heat=6f;
    /// <summary>+U の向きへ吹き出す速さ（m/s）。</summary>
    /// <name ja="噴出速度" en="Emission speed" es="Velocidad de emisión" zh="喷出速度" ko="분출 속도"/>
    /// <summary xml:lang="en">Speed blown out toward +U (m/s).</summary>
    /// <summary xml:lang="es">Velocidad de expulsión hacia +U (m/s).</summary>
    /// <summary xml:lang="zh">朝 +U 方向喷出的速度（m/s）。</summary>
    /// <summary xml:lang="ko">+U 방향으로 뿜어내는 속도(m/s).</summary>
    public float Speed=1.5f;
}

/// <summary>この刻みに煙を出している所 1 つ。</summary>
public readonly record struct SmokeOutlet(Logical.Vector3 Place,float Radius,float Smoke,float Heat,Vector3 Velocity);

/// <summary>箱の近くの <see cref="SmokeSource"/>。</summary>
public readonly struct SmokeSources(EffectTable Table):IEffectSource{
    /// <summary>1 つの箱に効く数。多すぎるときは、近い物を残す。</summary>
    private const int Maximum=16;
    private const uint SourceWords=9u;
    private readonly EffectTable Table=Table;

    public static uint[]Gather(EffectScene Scene,in EffectNear Near,uint[]Last){
        List<(float Away,SmokeOutlet Outlet,Vector3 Place)>Found=[];
        foreach(ref readonly var Outlet in Scene.All<SmokeOutlet>()){
            if(!(Outlet.Radius>0f)||!(Outlet.Place-Near.Frame.Anchor).TryToSingle(out var Place)){continue;}
            var Away=Vector3.Distance(Place,Near.Frame.Origin)-Outlet.Radius;
            if(Away<=Near.Reach){Found.Add((Away,Outlet,Place));}
        }
        if(Found.Count==0){return [];}
        Found=[..Found.OrderBy(static Item=>Item.Away).Take(Maximum)];
        var Words=new uint[1u+(uint)Found.Count*SourceWords];
        var Writer=new EffectWriter(Words);
        Writer.Write(Found.Count);
        foreach(var (_,Outlet,Place) in Found){
            Writer.Write(Place);
            Writer.Write(Outlet.Radius);
            Writer.Write(MathF.Max(Outlet.Smoke,0f));
            Writer.Write(MathF.Max(Outlet.Heat,0f));
            Writer.Write(Outlet.Velocity);
        }
        return Words;
    }

    /// <summary>場所にかかる出口から、煙と熱を足し、空気を吹き出す速さへ近づける。</summary>
    /// <param name="Flicker">出る量に掛ける、ゆらぎ。</param>
    public readonly void Pour(Vector3 Place,float Flicker,float Step,ref Vector3 Flow,ref float Density,ref float Heat){
        if(this.Table.IsEmpty()){return;}
        var Count=this.Table.Word(0u);
        for(var Item=0u;Item<Math.Min(Count,(uint)Maximum);Item++){
            var At=1u+Item*SourceWords;
            var Radius=this.Table.Number(At+3u);
            var Rest=Math.Clamp((Radius-Vector3.Distance(Place,this.Table.Vector(At)))/(Radius*0.4f),0f,1f);
            var Amount=Rest*Rest*(3f-2f*Rest);
            if(Amount>0f){
                Density+=this.Table.Number(At+4u)*Amount*Flicker*Step;
                Heat+=this.Table.Number(At+5u)*Amount*Flicker*Step;
                Flow=Vector3.Lerp(Flow,this.Table.Vector(At+6u),Math.Clamp(Amount*Step*12f,0f,1f));
            }
        }
    }
    /// <summary>出口の 1 つを選んだ、その中の場所。</summary>
    /// <returns>出口がなければ false。</returns>
    public readonly bool Pick(ref EffectRandom Random,ref Vector3 Position,ref Vector3 Velocity){
        if(this.Table.IsEmpty()){return false;}
        var Count=this.Table.Word(0u);
        var At=1u+Math.Min((uint)(Random.Unit()*Count),Count-1u)*SourceWords;
        Position=this.Table.Vector(At)+Random.OnSphere()*(this.Table.Number(At+3u)*0.6f);
        Velocity=this.Table.Vector(At+6u);
        return true;
    }
}

/// <summary>置いてある煙の出口を集める。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(EffectSceneBegin))]
[RunsBefore(typeof(EffectSceneReady))]
public struct SmokeSourceGather:ISystem{
    public void Update(Entity Entity,in SmokeSource Source,EffectServer Effects,in State State){
        if(!Effects.TryPose(Entity,State.World,out var Pose)){return;}
        var Outlet=new SmokeOutlet(Pose.Place,Source.Radius,Source.Smoke,Source.Heat,Pose.Up*Source.Speed);
        Effects.Scene.Put(in Outlet);
    }
}
