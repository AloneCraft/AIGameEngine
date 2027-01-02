using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 四角い水面。Entity の場所が、静かなときの水面の中心で、+U が上。<see cref="SoftCollider"/> が水面を横切ると波が立ち、縁ではね返る。
/// 物理の剛体は、水面より下の体積だけ浮く力と抵抗を受ける（<see cref="Waters"/>）。浮く力は、波ではなく静かな水面から決めるので、同じ入力からは同じ動きになる。
/// </summary>
/// <name ja="水面" en="Water surface" es="Superficie de agua" zh="水面" ko="수면"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,14)]
public struct WaterSurface(){
    /// <name ja="幅（m）" en="Width (m)" es="Anchura (m)" zh="宽度（米）" ko="너비(m)"/>
    public LogicalScalar Width=LogicalScalar.FromInt64(4);
    /// <name ja="奥行き（m）" en="Length (m)" es="Longitud (m)" zh="长度（米）" ko="길이(m)"/>
    public LogicalScalar Length=LogicalScalar.FromInt64(4);
    /// <summary>この深さまで、浮く力が働く（m）。</summary>
    /// <summary xml:lang="en">Buoyancy acts down to this depth (m).</summary>
    /// <summary xml:lang="es">La flotación actúa hasta esta profundidad (m).</summary>
    /// <summary xml:lang="zh">浮力作用到此深度为止（米）。</summary>
    /// <summary xml:lang="ko">이 깊이까지 부력이 작용한다(m).</summary>
    /// <name ja="浮力の深さ（m）" en="Buoyancy depth (m)" es="Profundidad de flotación (m)" zh="浮力深度（米）" ko="부력 깊이(m)"/>
    public LogicalScalar Depth=LogicalScalar.FromInt64(2);
    /// <summary>水の重さ（kg/m³ を 1000 で割った値）。大きいほど浮きやすい。</summary>
    /// <summary xml:lang="en">Weight of water (kg/m³ divided by 1000). Larger floats more easily.</summary>
    /// <summary xml:lang="es">Peso del agua (kg/m³ dividido por 1000). Cuanto mayor, más se flota.</summary>
    /// <summary xml:lang="zh">水的重量（kg/m³ 除以 1000）。越大越容易浮起。</summary>
    /// <summary xml:lang="ko">물의 무게(kg/m³를 1000으로 나눈 값). 클수록 뜨기 쉽다.</summary>
    /// <name ja="水の密度" en="Density" es="Densidad" zh="密度" ko="밀도"/>
    public LogicalScalar Density=LogicalScalar.One;
    /// <summary>水の抵抗（1 秒あたり）。</summary>
    /// <summary xml:lang="en">Water resistance (per second).</summary>
    /// <summary xml:lang="es">Resistencia del agua (por segundo).</summary>
    /// <summary xml:lang="zh">水的阻力（每秒）。</summary>
    /// <summary xml:lang="ko">물의 저항(초당).</summary>
    /// <name ja="水の抵抗" en="Drag" es="Resistencia" zh="阻力" ko="항력"/>
    public LogicalScalar Drag=LogicalScalar.FromInt64(2);
    /// <summary>長い辺の点の数（8～160）。</summary>
    /// <summary xml:lang="en">Number of points on the long side (8 to 160).</summary>
    /// <summary xml:lang="es">Número de puntos del lado largo (8 a 160).</summary>
    /// <summary xml:lang="zh">长边的点数（8～160）。</summary>
    /// <summary xml:lang="ko">긴 변의 점 수(8～160).</summary>
    /// <name ja="長辺の点の数" en="Points on long side" es="Puntos del lado largo" zh="长边点数" ko="긴 변의 점 수"/>
    public int Points=96;
    /// <summary>波の伝わる速さ（m/s）と、静まる速さ（1 秒あたり）。</summary>
    /// <summary xml:lang="en">Wave propagation speed (m/s) and calming speed (per second).</summary>
    /// <summary xml:lang="es">Velocidad de propagación de las olas (m/s) y de calma (por segundo).</summary>
    /// <summary xml:lang="zh">波的传播速度（米/秒）和平息速度（每秒）。</summary>
    /// <summary xml:lang="ko">파도가 전해지는 속도(m/s)와 잦아드는 속도(초당).</summary>
    /// <name ja="波の速さ（m/s）" en="Wave speed (m/s)" es="Velocidad de ola (m/s)" zh="波速（米/秒）" ko="파도 속도(m/s)"/>
    public float WaveSpeed=2.2f;
    /// <name ja="波の静まる速さ" en="Wave damping" es="Amortiguación de olas" zh="波浪衰减" ko="파도 감쇠"/>
    public float Calming=0.5f;
    /// <summary>いつも立っている、さざ波の高さ（m）。</summary>
    /// <summary xml:lang="en">Height of the ripples that are always present (m).</summary>
    /// <summary xml:lang="es">Altura de los rizos que siempre están presentes (m).</summary>
    /// <summary xml:lang="zh">始终存在的涟漪高度（米）。</summary>
    /// <summary xml:lang="ko">항상 일고 있는 잔물결의 높이(m).</summary>
    /// <name ja="さざ波の高さ（m）" en="Ripple height (m)" es="Altura de rizos (m)" zh="涟漪高度（米）" ko="잔물결 높이(m)"/>
    public float Ripple=0.008f;
}
public struct WaterSurfaceRuntime:IRuntimeComponent<WaterSurface>{
    internal WaterSimulation?Simulation;
}
/// <summary>水面の高さの動き。波の式を、点の並びの上で進める。</summary>
internal sealed class WaterSimulation{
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
            if(Low.Y>0f||High.X<-this.Width*0.5f||Low.X>this.Width*0.5f||High.Z<-this.Length*0.5f||Low.Z>this.Length*0.5f){continue;}
            for(var Index=0;Index<this.Points.Length;Index++){
                var Point=this.Points[Index];
                if(Point.X<Low.X||Point.X>High.X||Point.Z<Low.Z||Point.Z>High.Z){continue;}
                var Center=SoftBodies.Nearest(in Body,Point with{Y=Body.Start.Y});
                var Squared=Body.Radius*Body.Radius-(Point.X-Center.X)*(Point.X-Center.X)-(Point.Z-Center.Z)*(Point.Z-Center.Z);
                if(Squared<=0f){continue;}
                var Half=MathF.Sqrt(Squared);
                var Top=MathF.Min(MathF.Max(Body.Start.Y,Body.End.Y)+Half,0f);
                var Bottom=MathF.Min(Body.Start.Y,Body.End.Y)-Half;
                // 深く沈んだ物は、水面をほとんど動かさない。
                var Below=MathF.Max(Top-Bottom,0f)*MathF.Exp(Top*2f);
                this.Taken[Index]=MathF.Max(this.Taken[Index],Below);
            }
        }
        for(var Index=0;Index<this.Height.Length;Index++){this.Height[Index]+=(this.Taken[Index]-this.TakenBefore[Index])*0.3f;}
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
            for(var Index=0;Index<this.Height.Length;Index++){this.Height[Index]-=Mean;}
        }
        for(var Index=0;Index<this.Points.Length;Index++){
            var Point=this.Points[Index];
            var Ripple=MathF.Sin(Point.X*3.1f+this.Clock*1.9f)*0.5f+MathF.Sin(Point.Z*4.3f-this.Clock*2.3f+Point.X*1.3f)*0.3f+MathF.Sin((Point.X+Point.Z)*7.7f+this.Clock*3.7f)*0.2f;
            this.Points[Index]=Point with{Y=Math.Clamp(this.Height[Index],-1f,1f)+Ripple*Settings.Ripple};
        }
        this.Sheet.Write(this.Points);
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SoftBodiesCollect))]
[RunsBefore(typeof(TransformSync))]
public struct WaterSurfaceUpdate:ISystem{
    public void Update(Entity Entity,in Transform Transform,in WaterSurface Water,ref WaterSurfaceRuntime Runtime,SoftBodies Bodies,EngineHost Host,ref State State){
        if(Host.Roster is not {} Roster||Host.Renderer is not {} Renderer||!Water.Width.TryToSingle(out var Width)||!Water.Length.TryToSingle(out var Length)||!(Width>0f)||!(Length>0f)
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success||!Matrix4x4.Invert(View,out var ToLocal)){return;}
        var Simulation=Runtime.Simulation;
        if(Simulation is null||Simulation.Built.Width!=Water.Width||Simulation.Built.Length!=Water.Length||Simulation.Built.Points!=Water.Points){
            Simulation=new(in Water,Width,Length);
            if(!Roster.SetGeneratedMesh(Entity,in Transform,Simulation.Sheet.Mesh,Host,ref State)){return;}
            Runtime.Simulation=Simulation;
        }
        List<SoftBodies.Body>Near=[];
        Bodies.In(in ToLocal,Near);
        Simulation.Advance(Math.Clamp(State.FrameDeltaSeconds,0f,0.1f),in Water,Near);
        Roster.SetGeneratedVertices(Entity,Simulation.Sheet.Vertices,Renderer);
    }
}
/// <summary>水面の置き方を、<see cref="Waters"/> へ渡す。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(WaterFlowBegin))]
[RunsBefore(typeof(WaterFloatStep))]
public struct WaterSurfaceCollect:ISystem{
    public void Update(Entity Entity,in Transform Transform,in WaterSurface Water,Waters Waters,IPhysicsHost Host,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime||Transform.Frame!=Host.Physics.Frame||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var Placed)!=FixedTransformResolveStatus.Success){return;}
        Waters.Add(Entity,PhysicsDomainRuntime.ResolveStableId(Entity,State.World),in Water,in Placed);
    }
}
