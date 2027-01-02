using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Rendering;
namespace AIGameEngine.Runtime.Windows;
/// <summary><see cref="BentMesh"/> で、曲線に沿わせる形の軸。</summary>
public enum BendAxis:byte{
    /// <name ja="右（R）" en="Right (R)" es="Derecha (R)" zh="右（R）" ko="오른쪽(R)"/>
    R,
    /// <name ja="上（U）" en="Up (U)" es="Arriba (U)" zh="上（U）" ko="위(U)"/>
    U,
    /// <name ja="前（F）" en="Forward (F)" es="Adelante (F)" zh="前（F）" ko="앞(F)"/>
    F,
}
/// <summary>
/// 1 つの形を、始めと終わりの点・進み方で決まる曲線に沿って曲げて描く（UE の Spline Mesh）。管、つる、しっぽ、道など。<see cref="StaticMesh"/> の代わりに付ける。
/// 値を変えると、次のフレームに形を作り直す。材質は <see cref="MeshMaterials"/> で替えられる。当たり判定は付かない。
/// </summary>
/// <name ja="曲げたメッシュ" en="Bent mesh" es="Malla curvada" zh="弯曲网格体" ko="구부린 메시"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,12)]
public struct BentMesh(){
    /// <summary>形の素材。アプリケーションのベースディレクトリからの相対パス。</summary>
    /// <summary xml:lang="en">Shape asset. Path relative to the application base directory.</summary>
    /// <summary xml:lang="es">Recurso de forma. Ruta relativa al directorio base de la aplicación.</summary>
    /// <summary xml:lang="zh">形状资产。相对应用程序基目录的路径。</summary>
    /// <summary xml:lang="ko">형태 애셋. 애플리케이션 기본 디렉터리 기준 상대 경로.</summary>
    /// <name ja="形の素材" en="Mesh asset" es="Recurso de malla" zh="网格体资产" ko="메시 애셋"/>
    public string AssetPath=string.Empty;
    /// <summary>曲線に沿わせる軸。形のこの向きの端から端までが、曲線の始めから終わりまでになる。</summary>
    /// <summary xml:lang="en">Axis to follow the curve. The shape from end to end in this direction spans the curve from start to end.</summary>
    /// <summary xml:lang="es">Eje que sigue la curva. La forma de un extremo a otro en esta dirección cubre la curva de principio a fin.</summary>
    /// <summary xml:lang="zh">沿曲线的轴。形状在此方向上的两端对应曲线的起点到终点。</summary>
    /// <summary xml:lang="ko">곡선을 따르는 축. 이 방향의 끝에서 끝까지가 곡선의 시작부터 끝이 됩니다.</summary>
    /// <name ja="曲線に沿わせる軸" en="Forward axis" es="Eje de avance" zh="前向轴" ko="전방 축"/>
    public BendAxis Axis=BendAxis.R;
    /// <name ja="始点" en="Start position" es="Posición inicial" zh="起点位置" ko="시작 위치"/>
    public Logical.Vector3 Start=Logical.Vector3.Zero;
    /// <summary>始めの点での進み方（曲線全体を 1 とした速さ）。</summary>
    /// <summary xml:lang="en">Direction of travel at the start point (speed with the whole curve as 1).</summary>
    /// <summary xml:lang="es">Avance en el punto inicial (velocidad con la curva completa como 1).</summary>
    /// <summary xml:lang="zh">起点处的行进方式（以整条曲线为 1 的速度）。</summary>
    /// <summary xml:lang="ko">시작점에서의 진행 방식(곡선 전체를 1로 한 속도).</summary>
    /// <name ja="始点の進み方" en="Start tangent" es="Tangente inicial" zh="起点切线" ko="시작 탄젠트"/>
    public Logical.Vector3 StartTangent=new(1,0,0);
    /// <name ja="終点" en="End position" es="Posición final" zh="终点位置" ko="끝 위치"/>
    public Logical.Vector3 End=new(1,0,0);
    /// <name ja="終点の進み方" en="End tangent" es="Tangente final" zh="终点切线" ko="끝 탄젠트"/>
    public Logical.Vector3 EndTangent=new(1,0,0);
    /// <summary>断面の上の向き。曲線の進む向きと平行にしない。</summary>
    /// <summary xml:lang="en">Upward direction of the cross section. Do not make it parallel to the curve direction.</summary>
    /// <summary xml:lang="es">Dirección superior de la sección. No la haga paralela al avance de la curva.</summary>
    /// <summary xml:lang="zh">截面的上方向。不要与曲线行进方向平行。</summary>
    /// <summary xml:lang="ko">단면의 위 방향. 곡선 진행 방향과 평행하지 않게 합니다.</summary>
    /// <name ja="断面の上向き" en="Up direction" es="Dirección arriba" zh="上方向" ko="위쪽 방향"/>
    public Logical.Vector3 Up=new(0,1,0);
    /// <summary>断面の、横と縦の大きさ。</summary>
    /// <summary xml:lang="en">Horizontal and vertical size of the cross section.</summary>
    /// <summary xml:lang="es">Tamaño horizontal y vertical de la sección.</summary>
    /// <summary xml:lang="zh">截面的横向与纵向大小。</summary>
    /// <summary xml:lang="ko">단면의 가로와 세로 크기.</summary>
    /// <name ja="始点の幅" en="Start width" es="Ancho inicial" zh="起点宽度" ko="시작 너비"/>
    public float StartWidth=1f;
    /// <name ja="始点の高さ" en="Start height" es="Alto inicial" zh="起点高度" ko="시작 높이"/>
    public float StartHeight=1f;
    /// <name ja="終点の幅" en="End width" es="Ancho final" zh="终点宽度" ko="끝 너비"/>
    public float EndWidth=1f;
    /// <name ja="終点の高さ" en="End height" es="Alto final" zh="终点高度" ko="끝 높이"/>
    public float EndHeight=1f;
    /// <summary>進む向きのまわりの、断面の回り方。</summary>
    /// <summary xml:lang="en">Rotation of the cross section around the travel direction.</summary>
    /// <summary xml:lang="es">Giro de la sección alrededor de la dirección de avance.</summary>
    /// <summary xml:lang="zh">截面绕行进方向的旋转。</summary>
    /// <summary xml:lang="ko">진행 방향을 중심으로 한 단면의 회전.</summary>
    /// <name ja="始点の回り" en="Start roll" es="Alabeo inicial" zh="起点翻滚" ko="시작 롤"/>
    [Angle(AngleUnit.Radians)]public float StartRoll=0f;
    /// <name ja="終点の回り" en="End roll" es="Alabeo final" zh="终点翻滚" ko="끝 롤"/>
    [Angle(AngleUnit.Radians)]public float EndRoll=0f;
}
/// <summary>どの値から <see cref="BentMesh"/> の形を作ったか。</summary>
public struct BentMeshRuntime:IRuntimeComponent<BentMesh>{
    public bool Ready;
    public BentMesh Built;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
public struct BentMeshBuild:ISystem{
    public void Update(Entity Entity,in Transform Transform,in BentMesh Mesh,ref BentMeshRuntime Runtime,EngineHost Host,ref State State){
        if(Runtime.Ready&&Runtime.Built.Equals(Mesh)||Host.Roster is not {} Roster||!Roster.SetBentMesh(Entity,in Transform,in Mesh,Host,ref State)){return;}
        Runtime.Ready=true;
        Runtime.Built=Mesh;
    }
}
/// <summary>形の頂点を曲線に沿わせる計算。</summary>
internal readonly struct MeshBender{
    private readonly Vector3 Start,StartTangent,End,EndTangent,Up;
    private readonly BentMesh Mesh;
    private readonly float Low;
    private readonly float Length;
    private MeshBender(in BentMesh Mesh,Vector3 Start,Vector3 StartTangent,Vector3 End,Vector3 EndTangent,Vector3 Up,float Low,float Length){
        (this.Mesh,this.Start,this.StartTangent,this.End,this.EndTangent,this.Up)=(Mesh,Start,StartTangent,End,EndTangent,Up);
        (this.Low,this.Length)=(Low,Length);
    }
    /// <param name="Low">曲線に沿わせる軸での、形の始まり。</param>
    /// <param name="High">形の終わり。</param>
    internal static bool TryCreate(in BentMesh Mesh,float Low,float High,out MeshBender Bender){
        Bender=default;
        if(!(High-Low>1e-6f)||!Mesh.Start.TryToSingle(out Vector3 Start)||!Mesh.StartTangent.TryToSingle(out Vector3 StartTangent)||!Mesh.End.TryToSingle(out Vector3 End)
            ||!Mesh.EndTangent.TryToSingle(out Vector3 EndTangent)||!Mesh.Up.TryToSingle(out Vector3 Up)){return false;}
        Bender=new(in Mesh,Start,StartTangent,End,EndTangent,Up,Low,High-Low);
        return true;
    }
    internal static float Along(BendAxis Axis,Vector3 Point)=>Axis switch{BendAxis.R=>Point.X,BendAxis.U=>Point.Y,_=>Point.Z};
    /// <summary>曲線の上の、場所と断面の向き。</summary>
    private (Vector3 Place,Vector3 Forward,Vector3 Side,Vector3 Top) Frame(float At){
        var (Square,Cube)=(At*At,At*At*At);
        var Place=this.Start*(2f*Cube-3f*Square+1f)+this.StartTangent*(Cube-2f*Square+At)+this.EndTangent*(Cube-Square)+this.End*(3f*Square-2f*Cube);
        var Forward=Unit(this.Start*(6f*Square-6f*At)+this.StartTangent*(3f*Square-4f*At+1f)+this.EndTangent*(3f*Square-2f*At)+this.End*(6f*At-6f*Square),Unit(this.End-this.Start,Vector3.UnitX));
        var Side=Vector3.Cross(this.Up,Forward);
        if(Side.LengthSquared()<1e-10f){
            var Other=Vector3.UnitX;
            if(MathF.Abs(Forward.X)>0.9f){Other=Vector3.UnitZ;}
            Side=Vector3.Cross(Other,Forward);
        }
        Side=Vector3.Normalize(Side);
        var Top=Vector3.Cross(Forward,Side);
        var (Sine,Cosine)=MathF.SinCos(float.Lerp(this.Mesh.StartRoll,this.Mesh.EndRoll,At));
        return (Place,Forward,Side*Cosine-Top*Sine,Top*Cosine+Side*Sine);
    }
    private static Vector3 Unit(Vector3 Value,Vector3 Fallback){
        if(Value.LengthSquared()<1e-12f){return Fallback;}
        return Vector3.Normalize(Value);
    }
    /// <summary>軸に沿う量、断面の横、断面の縦に分ける。まっすぐな曲線（軸と同じ向き、上は U）では、形が元のままになる。</summary>
    private static (float Along,float Side,float Top) Split(BendAxis Axis,Vector3 Value)=>Axis switch{
        BendAxis.R=>(Value.X,-Value.Z,Value.Y),
        BendAxis.U=>(Value.Y,Value.X,-Value.Z),
        _=>(Value.Z,Value.X,Value.Y),
    };
    internal (Vector3 Position,Vector3 Normal,Vector3 Tangent) Bend(Vector3 Position,Vector3 Normal,Vector3 Tangent){
        var Axis=this.Mesh.Axis;
        var From=Split(Axis,Position);
        var At=(From.Along-this.Low)/this.Length;
        var Frame=this.Frame(At);
        var Width=float.Lerp(this.Mesh.StartWidth,this.Mesh.EndWidth,At);
        var Height=float.Lerp(this.Mesh.StartHeight,this.Mesh.EndHeight,At);
        Vector3 Turn(Vector3 Value){
            var Parts=Split(Axis,Value);
            return Frame.Forward*Parts.Along+Frame.Side*Parts.Side+Frame.Top*Parts.Top;
        }
        return (Frame.Place+Frame.Side*(From.Side*Width)+Frame.Top*(From.Top*Height),Unit(Turn(Normal),Frame.Top),Unit(Turn(Tangent),Frame.Forward));
    }
    internal StageMeshCreateInfo Build(in StageMeshCreateInfo Source,Matrix4x4 Local){
        var Count=Source.Positions.Count;
        var (Positions,Normals,Tangents)=(new Vector3[Count],new Vector3[Count],new Vector4[Count]);
        for(var Index=0;Index<Count;Index++){
            var Old=Source.Tangents[Index];
            var New=this.Bend(Vector3.Transform(Source.Positions[Index],Local),Vector3.TransformNormal(Source.Normals[Index],Local),Vector3.TransformNormal(new(Old.X,Old.Y,Old.Z),Local));
            (Positions[Index],Normals[Index],Tangents[Index])=(New.Position,New.Normal,new(New.Tangent,Old.W));
        }
        return new(){Positions=Positions,Normals=Normals,Tangents=Tangents,Uvs=Source.Uvs,Indices=Source.Indices,Extras=Source.Extras};
    }
}
internal sealed partial class RenderRoster{
    /// <summary>曲げた形の番号。元の形の部分の数だけ並ぶ。</summary>
    private readonly Dictionary<Entity,(string Asset,int[]Meshes)>BentOwners=[];
    internal bool SetBentMesh(Entity Source,in Transform Transform,in BentMesh Mesh,EngineHost Host,ref State State){
        if(Host.Renderer is not {} Renderer||string.IsNullOrEmpty(Mesh.AssetPath)){return false;}
        // 形の素材を替えたときは、部分の数が変わるので割り当て直す。
        if(this.BentOwners.TryGetValue(Source,out var Owned)&&Owned.Asset!=Mesh.AssetPath){
            this.Fail(Mesh.AssetPath,$"The BentMesh on {Source} cannot change its asset after it was drawn.");
            return true;
        }
        if(Owned.Meshes is null&&this.Bound.Contains(Source)||!this.TryGetStaticAsset(ContentRoot.Resolve(Mesh.AssetPath),Renderer,Host,out var Asset)){return false;}
        var (Low,High)=(float.MaxValue,float.MinValue);
        foreach(var Part in Asset.Objects){
            foreach(var Position in Renderer.MeshSource(Part.MeshIndex).Positions){
                var At=MeshBender.Along(Mesh.Axis,Vector3.Transform(Position,Part.LocalTransform));
                (Low,High)=(MathF.Min(Low,At),MathF.Max(High,At));
            }
        }
        if(!MeshBender.TryCreate(in Mesh,Low,High,out var Bender)){return true;}
        var Built=Asset.Objects.Select(Part=>Bender.Build(Renderer.MeshSource(Part.MeshIndex),Part.LocalTransform)).ToArray();
        if(Owned.Meshes is {} Meshes){
            for(var Index=0;Index<Built.Length;Index++){Renderer.ReplaceMesh(Meshes[Index],Built[Index]);}
            return true;
        }
        Meshes=new int[Built.Length];
        for(var Index=0;Index<Built.Length;Index++){
            if(this.FreeGenerated.TryPop(out Meshes[Index])){Renderer.ReplaceMesh(Meshes[Index],Built[Index]);}else{Meshes[Index]=Renderer.AddMesh(Built[Index]);}
        }
        this.BindObjects(Source,in Transform,[.. Asset.Objects.Select((Part,Index)=>Part with{MeshIndex=Meshes[Index],LocalTransform=Matrix4x4.Identity})],Renderer,Host,ref State);
        if(!this.Bound.Contains(Source)){
            foreach(var Index in Meshes){this.FreeGenerated.Push(Index);}
            return false;
        }
        this.BentOwners.Add(Source,(Mesh.AssetPath,Meshes));
        return true;
    }
    private void ReleaseBentMesh(Entity Source){
        if(!this.BentOwners.Remove(Source,out var Owned)){return;}
        foreach(var Index in Owned.Meshes){this.FreeGenerated.Push(Index);}
    }
}
