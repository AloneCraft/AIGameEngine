using System.Numerics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 四角い水面。Entity の場所が、静かなときの水面の中心で、+U が上。<see cref="SoftCollider"/> が水面を横切ると波が立ち、縁ではね返る。
/// 物理の剛体は、水面より下の割合だけ浮く力と抵抗を受ける。浮く力は、波ではなく静かな水面から決めるので、同じ入力からは同じ動きになる。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,14)]
public struct WaterSurface() {
    public LogicalScalar Width=LogicalScalar.FromInt64(4);
    public LogicalScalar Length=LogicalScalar.FromInt64(4);
    /// <summary>この深さまで、浮く力が働く（m）。</summary>
    public LogicalScalar Depth=LogicalScalar.FromInt64(2);
    /// <summary>水の重さ（kg/m³ を 1000 で割った値）。大きいほど浮きやすい。</summary>
    public LogicalScalar Density=LogicalScalar.One;
    /// <summary>水の抵抗（1 秒あたり）。</summary>
    public LogicalScalar Drag=LogicalScalar.FromInt64(2);
    /// <summary>長い辺の点の数（8～160）。</summary>
    public int Points=96;
    /// <summary>波の伝わる速さ（m/s）と、静まる速さ（1 秒あたり）。</summary>
    public float WaveSpeed=2.2f;
    public float Calming=0.5f;
    /// <summary>いつも立っている、さざ波の高さ（m）。</summary>
    public float Ripple=0.008f;
}
public struct WaterSurfaceRuntime:IRuntimeComponent<WaterSurface> {
    internal WaterSimulation?Simulation;
    internal uint Sequence;
}
/// <summary>水面の高さの動き。波の式を、点の並びの上で進める。</summary>
internal sealed class WaterSimulation {
    private const float Step=1f/120f;
    internal readonly WaterSurface Built;
    internal readonly DynamicSheet Sheet;
    private readonly int Columns;
    private readonly int Rows;
    private readonly float Cell;
    private readonly float[]Height;
    private readonly float[]Speed;
    /// <summary>物が水面の下で占めている高さ。変わった分だけ、水が押し出される。</summary>
    private float[]Taken;
    private float[]TakenBefore;
    private readonly Vector3[]Points;
    private readonly float Width;
    private readonly float Length;
    private float Owed;
    private float Clock;
    internal WaterSimulation(in WaterSurface Settings,float Width,float Length){
        this.Built=Settings;
        this.Width=Width;
        this.Length=Length;
        this.Cell=MathF.Max(Width,Length)/(Math.Clamp(Settings.Points,8,160)-1);
        this.Columns=Math.Max((int)(Width/this.Cell)+1,4);
        this.Rows=Math.Max((int)(Length/this.Cell)+1,4);
        var Count=this.Columns*this.Rows;
        this.Height=new float[Count];
        this.Speed=new float[Count];
        this.Taken=new float[Count];
        this.TakenBefore=new float[Count];
        this.Points=new Vector3[Count];
        for(var Row=0;Row<this.Rows;Row++){
            for(var Column=0;Column<this.Columns;Column++){
                // 縦は -F から +F へ並べると、法線が上を向く。
                this.Points[Row*this.Columns+Column]=new((Column/(float)(this.Columns-1)-0.5f)*Width,0f,(Row/(float)(this.Rows-1)-0.5f)*Length);
            }
        }
        this.Sheet=new(this.Columns,this.Rows,this.Points);
    }
    internal void Advance(float Seconds,in WaterSurface Settings,List<SoftBodies.Body>Bodies){
        (this.Taken,this.TakenBefore)=(this.TakenBefore,this.Taken);
        Array.Clear(this.Taken);
        foreach(var Body in Bodies){
            var Low=Vector3.Min(Body.Start,Body.End)-new Vector3(Body.Radius);
            var High=Vector3.Max(Body.Start,Body.End)+new Vector3(Body.Radius);
            if(Low.Y>0f||High.X<-this.Width*0.5f||Low.X>this.Width*0.5f||High.Z<-this.Length*0.5f||Low.Z>this.Length*0.5f){ continue; }
            for(var Index=0;Index<this.Points.Length;Index++){
                var Point=this.Points[Index];
                if(Point.X<Low.X||Point.X>High.X||Point.Z<Low.Z||Point.Z>High.Z){ continue; }
                var Center=SoftBodies.Nearest(in Body,Point with{ Y=Body.Start.Y });
                var Squared=Body.Radius*Body.Radius-(Point.X-Center.X)*(Point.X-Center.X)-(Point.Z-Center.Z)*(Point.Z-Center.Z);
                if(Squared<=0f){ continue; }
                var Half=MathF.Sqrt(Squared);
                var Top=MathF.Min(MathF.Max(Body.Start.Y,Body.End.Y)+Half,0f);
                var Bottom=MathF.Min(Body.Start.Y,Body.End.Y)-Half;
                // 深く沈んだ物は、水面をほとんど動かさない。
                var Below=MathF.Max(Top-Bottom,0f)*MathF.Exp(Top*2f);
                this.Taken[Index]=MathF.Max(this.Taken[Index],Below);
            }
        }
        for(var Index=0;Index<this.Height.Length;Index++){ this.Height[Index]+=(this.Taken[Index]-this.TakenBefore[Index])*0.3f; }
        this.Owed=MathF.Min(this.Owed+Seconds,Step*12f);
        // 1 度に 1 マスより先へは伝えられない。
        var Speed=MathF.Min(MathF.Max(Settings.WaveSpeed,0f),this.Cell/Step*0.6f);
        var Pull=Speed*Speed/(this.Cell*this.Cell);
        var Keep=MathF.Exp(-MathF.Max(Settings.Calming,0f)*Step);
        while(this.Owed>=Step){
            this.Owed-=Step;
            this.Clock+=Step;
            for(var Row=0;Row<this.Rows;Row++){
                for(var Column=0;Column<this.Columns;Column++){
                    var Index=Row*this.Columns+Column;
                    var Here=this.Height[Index];
                    var Around=this.Height[Row*this.Columns+Math.Max(Column-1,0)]+this.Height[Row*this.Columns+Math.Min(Column+1,this.Columns-1)]
                        +this.Height[Math.Max(Row-1,0)*this.Columns+Column]+this.Height[Math.Min(Row+1,this.Rows-1)*this.Columns+Column];
                    this.Speed[Index]=(this.Speed[Index]+(Around-Here*4f)*Pull*Step)*Keep;
                }
            }
            var Sum=0f;
            for(var Index=0;Index<this.Height.Length;Index++){
                this.Height[Index]+=this.Speed[Index]*Step;
                Sum+=this.Height[Index];
            }
            // 水の量は変わらない。平均を 0 に保つ。
            var Mean=Sum/this.Height.Length;
            for(var Index=0;Index<this.Height.Length;Index++){ this.Height[Index]-=Mean; }
        }
        for(var Index=0;Index<this.Points.Length;Index++){
            var Point=this.Points[Index];
            var Ripple=MathF.Sin(Point.X*3.1f+this.Clock*1.9f)*0.5f+MathF.Sin(Point.Z*4.3f-this.Clock*2.3f+Point.X*1.3f)*0.3f+MathF.Sin((Point.X+Point.Z)*7.7f+this.Clock*3.7f)*0.2f;
            this.Points[Index]=Point with{ Y=Math.Clamp(this.Height[Index],-1f,1f)+Ripple*Settings.Ripple };
        }
        this.Sheet.Write(this.Points);
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SoftBodiesCollect))]
[RunsBefore(typeof(TransformSync))]
internal struct WaterSurfaceUpdate:ISystem {
    public void Update(Entity Entity,in Transform Transform,in WaterSurface Water,ref WaterSurfaceRuntime Runtime,SoftBodies Bodies,EngineHost Host,ref State State){
        if(Host.Roster is not { } Roster||Host.Renderer is not { } Renderer||!Water.Width.TryToSingle(out var Width)||!Water.Length.TryToSingle(out var Length)||!(Width>0f)||!(Length>0f)
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success||!Matrix4x4.Invert(View,out var ToLocal)){ return; }
        var Simulation=Runtime.Simulation;
        if(Simulation is null||Simulation.Built.Width!=Water.Width||Simulation.Built.Length!=Water.Length||Simulation.Built.Points!=Water.Points){
            Simulation=new(in Water,Width,Length);
            if(!Roster.SetGeneratedMesh(Entity,in Transform,Simulation.Sheet.Mesh,Host,ref State)){ return; }
            Runtime.Simulation=Simulation;
        }
        List<SoftBodies.Body>Near=[];
        Bodies.In(in ToLocal,Near);
        Simulation.Advance(Math.Clamp(State.FrameDeltaSeconds,0f,0.1f),in Water,Near);
        Roster.SetGeneratedVertices(Entity,Simulation.Sheet.Vertices,Renderer);
    }
}
/// <summary>水の中の剛体を浮かせる。力は次のティックに加わる。水面は水平とみなす。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(PhysicsStep))]
internal struct WaterBuoyancy:ISystem {
    public void Update(Entity Entity,in Transform Transform,in WaterSurface Water,ref WaterSurfaceRuntime Runtime,IPhysicsHost Host,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime||Transform.Frame!=Host.Physics.Frame||Water.Density<=LogicalScalar.Zero
            ||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var Placed)!=FixedTransformResolveStatus.Success){ return; }
        var Center=new Logical.Vector3(Placed.M41,Placed.M42,Placed.M43);
        var Half=LogicalScalar.One/LogicalScalar.FromInt64(2);
        var Domain=Host.Physics.Active;
        List<PhysicsOverlapHit>Hits=[];
        Domain.World.Overlap(new PhysicsAabb(Center-new Logical.Vector3(Water.Width*Half,Water.Depth,Water.Length*Half),Center+new Logical.Vector3(Water.Width*Half,LogicalScalar.Zero,Water.Length*Half)),PhysicsLayerMask.All,Hits);
        Hits.Sort(static(Left,Right)=>Left.StableId.CompareTo(Right.StableId));
        var Step=LogicalScalar.One/LogicalScalar.FromInt64(State.FixedTickRate);
        var Gravity=LogicalScalar.FromSingle(9.80665f);
        foreach(var Hit in Hits){
            if(!Domain.World.TryGetBodyState(Hit.Entity,out var Body)||Body.MotionType!=PhysicsMotionType.Dynamic
                ||!State.World.TryGetComponent(Hit.Entity,out RigidBody Rigid)||!State.World.TryGetComponent(Hit.Entity,out Collider Collider)){ continue; }
            var (Reach,Volume)=Size(in Collider);
            if(Reach<=LogicalScalar.Zero||Rigid.Mass<=LogicalScalar.Zero){ continue; }
            var Under=(Center.U-(Body.Position.U-Reach))/(Reach+Reach);
            if(Under<=LogicalScalar.Zero){ continue; }
            if(Under>LogicalScalar.One){ Under=LogicalScalar.One; }
            // 押しのけた水の重さだけ、上へ押す。
            var Lift=Volume*Under*Water.Density*LogicalScalar.FromInt64(1000)*Gravity*Step;
            var Slow=Water.Drag*Under*Step;
            if(Slow>Half){ Slow=Half; }
            var Impulse=Body.Velocity.Linear*(Rigid.Mass*-Slow)+new Logical.Vector3(LogicalScalar.Zero,Lift,LogicalScalar.Zero);
            Domain.Commands.Impulse(State.FixedTick+1,(1UL<<61)|(ulong)(uint)Entity.Index,Runtime.Sequence++,Hit.Entity,Impulse);
        }
    }
    /// <summary>形の中心から上下の端までの長さと、体積。</summary>
    internal static (LogicalScalar Reach,LogicalScalar Volume)Size(in Collider Collider){
        var Pi=LogicalScalar.FromSingle(MathF.PI);
        switch(Collider.Shape){
            case ColliderShape.Sphere:return (Collider.Radius,Collider.Radius*Collider.Radius*Collider.Radius*Pi*LogicalScalar.FromInt64(4)/LogicalScalar.FromInt64(3));
            case ColliderShape.Capsule:return (Collider.Radius+Collider.HalfHeight,Collider.Radius*Collider.Radius*Pi*(Collider.HalfHeight*LogicalScalar.FromInt64(2)+Collider.Radius*LogicalScalar.FromInt64(4)/LogicalScalar.FromInt64(3)));
            case ColliderShape.Box:return (Collider.HalfExtents.U,Collider.HalfExtents.R*Collider.HalfExtents.U*Collider.HalfExtents.F*LogicalScalar.FromInt64(8));
            default:return (LogicalScalar.Zero,LogicalScalar.Zero);
        }
    }
}
