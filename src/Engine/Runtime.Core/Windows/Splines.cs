using System.Numerics;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 点を順に通る滑らかな曲線。直接の子に付けた <see cref="SplinePoint"/> をつなぐ。点を動かすと曲線も変わる。
/// 曲線に沿って動かすには <see cref="SplineFollower"/>、形を作るには <see cref="SplineMesh"/> を使う。
/// </summary>
/// <name ja="スプライン" en="Spline" es="Spline" zh="样条" ko="스플라인"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,30)]
public struct Spline{
    /// <summary>最後の点から最初の点へつないで輪にする。3 点以上で効く。</summary>
    /// <summary xml:lang="en">Connects the last point to the first to form a loop. Takes effect with 3 or more points.</summary>
    /// <summary xml:lang="es">Une el último punto con el primero para formar un bucle. Requiere 3 o más puntos.</summary>
    /// <summary xml:lang="zh">从最后一个点连到第一个点形成环。3 个点以上时有效。</summary>
    /// <summary xml:lang="ko">마지막 점에서 첫 점으로 이어 고리를 만듭니다. 점이 3개 이상일 때 효과가 있습니다.</summary>
    /// <name ja="輪にする" en="Closed loop" es="Bucle cerrado" zh="闭合循环" ko="닫힌 루프"/>
    public bool Closed;
}
/// <summary><see cref="Spline"/> の通り道の 1 点。<see cref="Spline"/> の直接の子に置く。</summary>
/// <name ja="曲線の点" en="Spline point" es="Punto de spline" zh="样条点" ko="스플라인 점"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,31)]
public struct SplinePoint{
    /// <summary>通る順番。小さい順につなぐ。同じ番号を 2 つ使わない。</summary>
    /// <summary xml:lang="en">Order of passing. Connected from smallest. Do not use the same number twice.</summary>
    /// <summary xml:lang="es">Orden de paso. Se unen de menor a mayor. No use el mismo número dos veces.</summary>
    /// <summary xml:lang="zh">经过顺序。从小到大连接。不要使用两个相同的编号。</summary>
    /// <summary xml:lang="ko">지나는 순서. 작은 순으로 잇습니다. 같은 번호를 두 번 쓰지 않습니다.</summary>
    /// <name ja="順番" en="Order" es="Orden" zh="顺序" ko="순서"/>
    public int Order;
    /// <summary>この点での進み方（次の点までを 1 とした速さ、親から見た向き）。0 なら、両隣の点から滑らかに決める。</summary>
    /// <summary xml:lang="en">How it moves at this point (speed taking the stretch to the next point as 1, direction seen from the parent). 0 decides it smoothly from the neighboring points.</summary>
    /// <summary xml:lang="es">Forma de avanzar en este punto (velocidad tomando como 1 el tramo hasta el siguiente, dirección vista desde el padre). Con 0 se determina suavemente a partir de los puntos vecinos.</summary>
    /// <summary xml:lang="zh">在该点的行进方式（以到下一点为 1 的速度，方向以父级为基准）。为 0 时由两侧相邻点平滑决定。</summary>
    /// <summary xml:lang="ko">이 점에서의 진행 방식(다음 점까지를 1로 한 속도, 부모 기준 방향). 0이면 양옆 점에서 부드럽게 정합니다.</summary>
    /// <name ja="接線" en="Tangent" es="Tangente" zh="切线" ko="탄젠트"/>
    public Logical.Vector3 Tangent;
}
/// <summary><see cref="Spline"/> の計算済みの曲線。長さと場所を調べるのに使う。座標は <see cref="Spline"/> の Entity から見た値。</summary>
public struct SplineRuntime:IRuntimeComponent<Spline>{
    public SplineCurve?Curve;
}
/// <summary>曲線に沿って動く物。<see cref="Spline"/> の直接の子に置くと、<see cref="Transform"/> の場所と向きが書き換わる。</summary>
/// <name ja="曲線に沿って移動" en="Spline follower" es="Seguidor de spline" zh="样条跟随" ko="스플라인 추종"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,32)]
public struct SplineFollower(){
    /// <summary>始まりからの道のり（m）。</summary>
    /// <summary xml:lang="en">Distance along the path from the start (m).</summary>
    /// <summary xml:lang="es">Distancia recorrida desde el inicio (m).</summary>
    /// <summary xml:lang="zh">从起点算起的路程（m）。</summary>
    /// <summary xml:lang="ko">시작점부터의 경로 거리(m).</summary>
    /// <name ja="道のり" en="Distance" es="Distancia" zh="距离" ko="거리"/>
    public LogicalScalar Distance=LogicalScalar.Zero;
    /// <summary>進む速さ（m/s）。負なら逆に進む。0 なら <see cref="Distance"/> の場所に止まる。</summary>
    /// <summary xml:lang="en">Travel speed (m/s). Negative goes backward. 0 stays at <see cref="Distance"/>.</summary>
    /// <summary xml:lang="es">Velocidad de avance (m/s). Negativa retrocede. Con 0 se detiene en <see cref="Distance"/>.</summary>
    /// <summary xml:lang="zh">前进速度（m/s）。为负时反向前进。为 0 时停在 <see cref="Distance"/> 处。</summary>
    /// <summary xml:lang="ko">나아가는 속도(m/s). 음수면 거꾸로 갑니다. 0이면 <see cref="Distance"/> 위치에 멈춥니다.</summary>
    /// <name ja="速さ" en="Speed" es="Velocidad" zh="速度" ko="속도"/>
    public LogicalScalar Speed=LogicalScalar.One;
    /// <summary>端で折り返す。輪では使わない。false なら端で止まる。</summary>
    /// <summary xml:lang="en">Turns back at the ends. Not used on loops. When false, stops at the end.</summary>
    /// <summary xml:lang="es">Da la vuelta en los extremos. No se usa en bucles. Con false se detiene en el extremo.</summary>
    /// <summary xml:lang="zh">在端点折返。环形时不使用。为 false 时停在端点。</summary>
    /// <summary xml:lang="ko">끝에서 되돌아갑니다. 고리에서는 쓰지 않습니다. false면 끝에서 멈춥니다.</summary>
    /// <name ja="端で折り返す" en="Ping pong" es="Ida y vuelta" zh="往返" ko="왕복"/>
    public bool PingPong=false;
    /// <summary>進む方向（+F）を向く。</summary>
    /// <summary xml:lang="en">Faces the direction of travel (+F).</summary>
    /// <summary xml:lang="es">Mira en la dirección de avance (+F).</summary>
    /// <summary xml:lang="zh">朝向前进方向（+F）。</summary>
    /// <summary xml:lang="ko">진행 방향(+F)을 향합니다.</summary>
    /// <name ja="進む向きを向く" en="Face movement" es="Mirar al avanzar" zh="朝向移动方向" ko="진행 방향 보기"/>
    public bool Turn=true;
}
/// <summary>曲線の断面を押し出した形を描く。<see cref="Spline"/> と同じ Entity に付ける。色と質感は <see cref="PrimitiveMaterial"/> で決める。</summary>
/// <name ja="曲線の形状" en="Spline mesh" es="Malla de spline" zh="样条网格体" ko="스플라인 메시"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,5)]
public struct SplineMesh(){
    /// <name ja="幅" en="Width" es="Ancho" zh="宽度" ko="너비"/>
    public float Width=0.2f;
    /// <name ja="高さ" en="Height" es="Alto" zh="高度" ko="높이"/>
    public float Height=0.2f;
    /// <summary>断面の角の数。0 なら四角、3 以上なら丸い管。</summary>
    /// <summary xml:lang="en">Number of corners of the cross section. 0 is a rectangle; 3 or more is a round tube.</summary>
    /// <summary xml:lang="es">Número de esquinas de la sección. 0 es un rectángulo; 3 o más, un tubo redondo.</summary>
    /// <summary xml:lang="zh">截面的角数。0 为矩形，3 以上为圆管。</summary>
    /// <summary xml:lang="ko">단면의 각 수. 0이면 사각형, 3 이상이면 둥근 관.</summary>
    /// <name ja="断面の角数" en="Sides" es="Lados" zh="边数" ko="변 수"/>
    public int Sides=0;
    /// <summary>曲線を区切る長さ（m）。短いほど滑らかになる。</summary>
    /// <summary xml:lang="en">Length into which the curve is divided (m). Shorter is smoother.</summary>
    /// <summary xml:lang="es">Longitud en que se divide la curva (m). Cuanto más corta, más suave.</summary>
    /// <summary xml:lang="zh">曲线分段的长度（m）。越短越平滑。</summary>
    /// <summary xml:lang="ko">곡선을 나누는 길이(m). 짧을수록 부드럽습니다.</summary>
    /// <name ja="区切る長さ" en="Step length" es="Longitud de paso" zh="分段长度" ko="분할 길이"/>
    public float Step=0.25f;
}
/// <summary>どの曲線から <see cref="SplineMesh"/> の形を作ったか。</summary>
public struct SplineMeshRuntime:IRuntimeComponent<SplineMesh>{
    public int Version;
    public SplineMesh Built;
}
[SystemPhase(SystemPhase.FixedSimulation)]
public struct SplineBegin:ISystem{
    public void Update(in Spline Spline,ref SplineRuntime Runtime)=>(Runtime.Curve??=new()).Begin();
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SplineBegin))]
public struct SplineCollect:ISystem{
    public void Update(in SplinePoint Point,in Transform Transform,in Parent<SplineRuntime> Owner){
        Logical.Vector3?Tangent=null;
        if(Point.Tangent!=default){Tangent=Point.Tangent;}
        Owner.Value.Curve?.Add(new(Point.Order,Transform.Position,Tangent));
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SplineCollect))]
public struct SplineEnd:ISystem{
    public void Update(in Spline Spline,ref SplineRuntime Runtime)=>Runtime.Curve?.End(Spline.Closed);
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SplineEnd))]
public struct SplineFollow:ISystem{
    public void Update(ref SplineFollower Follower,ref Transform Transform,in Parent<SplineRuntime> Owner,in State State){
        if(Owner.Value.Curve is not {IsReady:true} Curve){return;}
        var Next=Follower.Distance+Follower.Speed/LogicalScalar.FromInt64(State.FixedTickRate);
        if(Follower.PingPong&&!Curve.IsClosed&&(Next<LogicalScalar.Zero||Next>Curve.Length)){
            Follower.Speed=-Follower.Speed;
            var End=LogicalScalar.Zero;
            if(Next>Curve.Length){End=Curve.Length;}
            Next=End+End-Next;
        }
        Follower.Distance=Curve.Fit(Next);
        if(!Curve.TryEvaluate(Follower.Distance,out var Position,out var Direction)){return;}
        Transform.Position=Position;
        if(!Follower.Turn){return;}
        if(Follower.Speed<LogicalScalar.Zero){Direction=-Direction;}
        Transform.Rotation=SplineCurve.Facing(Direction);
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
public struct SplineMeshBuild:ISystem{
    /// <summary>1 本の曲線を区切る数の上限。</summary>
    private const int MaximumSegments=4096;
    public void Update(Entity Entity,in Transform Transform,in SplineRuntime Spline,in SplineMesh Mesh,ref SplineMeshRuntime Runtime,EngineHost Host,ref State State){
        if(Host.Roster is not {} Roster||Spline.Curve is not {IsReady:true} Curve||Runtime.Version==Curve.Version&&Runtime.Built.Equals(Mesh)){return;}
        if(!Curve.Length.TryToSingle(out var Length)||!(Mesh.Width>0f)||!(Mesh.Height>0f)){return;}
        var Step=MathF.Max(Mesh.Step,0.01f);
        var Segments=Math.Clamp((int)MathF.Ceiling(Length/Step),2,MaximumSegments);
        var Count=Segments+1;
        if(Curve.IsClosed){Count=Segments;}
        var Frames=new SweepFrame[Count];
        for(var Index=0;Index<Count;Index++){
            if(!Curve.TryEvaluate(Curve.Length*LogicalScalar.FromRatio(Index,Segments),out var Position,out var Direction)
                ||!Position.TryToSingle(out Vector3 Place)||!Direction.TryToSingle(out Vector3 Forward)){return;}
            Frames[Index]=new(Place,Forward);
        }
        if(!Roster.SetGeneratedMesh(Entity,in Transform,SweptMesh.Build(Frames,Curve.IsClosed,Mesh.Width,Mesh.Height,Math.Min(Mesh.Sides,64)),Host,ref State)){return;}
        Runtime.Version=Curve.Version;
        Runtime.Built=Mesh;
    }
}
