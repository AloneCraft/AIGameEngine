using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 点を順に通る滑らかな曲線。直接の子に付けた <see cref="SplinePoint"/> をつなぐ。点を動かすと曲線も変わる。
/// 曲線に沿って動かすには <see cref="SplineFollower"/>、形を作るには <see cref="SplineMesh"/> を使う。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,30)]
public struct Spline {
    /// <summary>最後の点から最初の点へつないで輪にする。3 点以上で効く。</summary>
    public bool Closed;
}
/// <summary><see cref="Spline"/> の通り道の 1 点。<see cref="Spline"/> の直接の子に置く。</summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,31)]
public struct SplinePoint {
    /// <summary>通る順番。小さい順につなぐ。同じ番号を 2 つ使わない。</summary>
    public int Order;
    /// <summary>この点での進み方（次の点までを 1 とした速さ、親から見た向き）。0 なら、両隣の点から滑らかに決める。</summary>
    public Logical.Vector3 Tangent;
}
/// <summary><see cref="Spline"/> の計算済みの曲線。長さと場所を調べるのに使う。座標は <see cref="Spline"/> の Entity から見た値。</summary>
public struct SplineRuntime:IRuntimeComponent<Spline> {
    public SplineCurve?Curve;
}
/// <summary>曲線に沿って動く物。<see cref="Spline"/> の直接の子に置くと、<see cref="Transform"/> の場所と向きが書き換わる。</summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,32)]
public struct SplineFollower() {
    /// <summary>始まりからの道のり（m）。</summary>
    public LogicalScalar Distance=LogicalScalar.Zero;
    /// <summary>進む速さ（m/s）。負なら逆に進む。0 なら <see cref="Distance"/> の場所に止まる。</summary>
    public LogicalScalar Speed=LogicalScalar.One;
    /// <summary>端で折り返す。輪では使わない。false なら端で止まる。</summary>
    public bool PingPong=false;
    /// <summary>進む方向（+F）を向く。</summary>
    public bool Turn=true;
}
/// <summary>曲線の断面を押し出した形を描く。<see cref="Spline"/> と同じ Entity に付ける。色と質感は <see cref="PrimitiveMaterial"/> で決める。</summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,5)]
public struct SplineMesh() {
    public float Width=0.2f;
    public float Height=0.2f;
    /// <summary>断面の角の数。0 なら四角、3 以上なら丸い管。</summary>
    public int Sides=0;
    /// <summary>曲線を区切る長さ（m）。短いほど滑らかになる。</summary>
    public float Step=0.25f;
}
/// <summary>どの曲線から <see cref="SplineMesh"/> の形を作ったか。</summary>
public struct SplineMeshRuntime:IRuntimeComponent<SplineMesh> {
    public int Version;
    public SplineMesh Built;
}
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct SplineBegin:ISystem {
    public void Update(in Spline Spline,ref SplineRuntime Runtime)=>(Runtime.Curve??=new()).Begin();
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SplineBegin))]
internal struct SplineCollect:ISystem {
    public void Update(in SplinePoint Point,in Transform Transform,in Parent<SplineRuntime> Owner){
        Logical.Vector3?Tangent=null;
        if(Point.Tangent!=default){ Tangent=Point.Tangent; }
        Owner.Value.Curve?.Add(new(Point.Order,Transform.Position,Tangent));
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SplineCollect))]
internal struct SplineEnd:ISystem {
    public void Update(in Spline Spline,ref SplineRuntime Runtime)=>Runtime.Curve?.End(Spline.Closed);
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SplineEnd))]
internal struct SplineFollow:ISystem {
    public void Update(ref SplineFollower Follower,ref Transform Transform,in Parent<SplineRuntime> Owner,in State State){
        if(Owner.Value.Curve is not { IsReady:true } Curve){ return; }
        var Next=Follower.Distance+Follower.Speed/LogicalScalar.FromInt64(State.FixedTickRate);
        if(Follower.PingPong&&!Curve.IsClosed&&(Next<LogicalScalar.Zero||Next>Curve.Length)){
            Follower.Speed=-Follower.Speed;
            var End=LogicalScalar.Zero;
            if(Next>Curve.Length){ End=Curve.Length; }
            Next=End+End-Next;
        }
        Follower.Distance=Curve.Fit(Next);
        if(!Curve.TryEvaluate(Follower.Distance,out var Position,out var Direction)){ return; }
        Transform.Position=Position;
        if(!Follower.Turn){ return; }
        if(Follower.Speed<LogicalScalar.Zero){ Direction=-Direction; }
        Transform.Rotation=SplineCurve.Facing(Direction);
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
internal struct SplineMeshBuild:ISystem {
    /// <summary>1 本の曲線を区切る数の上限。</summary>
    private const int MaximumSegments=4096;
    public void Update(Entity Entity,in Transform Transform,in SplineRuntime Spline,in SplineMesh Mesh,ref SplineMeshRuntime Runtime,EngineHost Host,ref State State){
        if(Host.Roster is not { } Roster||Spline.Curve is not { IsReady:true } Curve||Runtime.Version==Curve.Version&&Runtime.Built.Equals(Mesh)){ return; }
        if(!Curve.Length.TryToSingle(out var Length)||!(Mesh.Width>0f)||!(Mesh.Height>0f)){ return; }
        var Step=MathF.Max(Mesh.Step,0.01f);
        var Segments=Math.Clamp((int)MathF.Ceiling(Length/Step),2,MaximumSegments);
        var Count=Segments+1;
        if(Curve.IsClosed){ Count=Segments; }
        var Frames=new SweepFrame[Count];
        for(var Index=0;Index<Count;Index++){
            if(!Curve.TryEvaluate(Curve.Length*LogicalScalar.FromRatio(Index,Segments),out var Position,out var Direction)
                ||!Position.TryToSingle(out Vector3 Place)||!Direction.TryToSingle(out Vector3 Forward)){ return; }
            Frames[Index]=new(Place,Forward);
        }
        if(!Roster.SetGeneratedMesh(Entity,in Transform,SweptMesh.Build(Frames,Curve.IsClosed,Mesh.Width,Mesh.Height,Math.Min(Mesh.Sides,64)),Host,ref State)){ return; }
        Runtime.Version=Curve.Version;
        Runtime.Built=Mesh;
    }
}
