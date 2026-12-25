using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 計算で作る形。点と三角形を足して作り、<see cref="ProceduralMesh"/> に入れて描く。長さの単位は m で、UV も m のまま入れると、大きさを変えても模様の細かさが変わらない。
/// 描き始めた後に点を足したときは、<see cref="Changed"/> を呼ぶと作り直す。
/// </summary>
public sealed class ProceduralShape {
    private readonly List<Vector3>Places=[];
    private readonly List<Vector3>Normals=[];
    private readonly List<Vector4>Tangents=[];
    private readonly List<Vector2>Uvs=[];
    private readonly List<uint>Indices=[];
    /// <summary>頂点の色と 2～4 枚目の貼り位置。1 つも渡されなければ空。</summary>
    private readonly List<StageVertexExtra>Extras=[];
    private Task<MeshDistanceField?>?Field;
    public int PointCount=>this.Places.Count;
    public int TriangleCount=>this.Indices.Count/3;
    internal int Version { get;private set; }
    /// <summary>点を 1 つ足し、番号を返す。<paramref name="Tangent"/> は、UV の横が増える向き。</summary>
    public int Point(Vector3 Place,Vector3 Normal,Vector3 Tangent,Vector2 Uv){
        this.Places.Add(Place);
        this.Normals.Add(Normal);
        this.Tangents.Add(new Vector4(Tangent,1f));
        this.Uvs.Add(Uv);
        return this.Places.Count-1;
    }
    /// <summary>
    /// 頂点の色と、2～4 枚目の貼り位置も持つ点を足す。<paramref name="Tangent"/> の W は、従法線の符号。色と貼り位置は、材質の計算（<see cref="SurfaceMaterial.Program"/>）だけが読む。
    /// 色を渡さない <see cref="Point(Vector3,Vector3,Vector3,Vector2)"/> と混ぜると、そちらの点は白になる。
    /// </summary>
    public int Point(Vector3 Place,Vector3 Normal,Vector4 Tangent,Vector2 Uv,in StageVertexExtra Extra){
        this.FillExtras();
        var Index=this.Point(Place,Normal,new Vector3(Tangent.X,Tangent.Y,Tangent.Z),Uv);
        this.Tangents[Index]=Tangent;
        this.Extras.Add(Extra);
        return Index;
    }
    private void FillExtras(){
        while(this.Extras.Count<this.Places.Count){
            var Uv=this.Uvs[this.Extras.Count];
            this.Extras.Add(new StageVertexExtra { Color=Vector4.One,Uv1=Uv,Uv2=Uv,Uv3=Uv });
        }
    }
    /// <summary>三角形を足す。点の並び順は、<paramref name="Outside"/>（表の向き）に合わせて直す。つぶれた三角形は足さない。</summary>
    public void Triangle(int A,int B,int C,Vector3 Outside){
        var Turn=Vector3.Cross(this.Places[B]-this.Places[A],this.Places[C]-this.Places[A]);
        if(Turn.LengthSquared()<1e-14f){ return; }
        if(Vector3.Dot(Turn,Outside)>0f){ (B,C)=(C,B); }
        this.Indices.Add((uint)A);
        this.Indices.Add((uint)B);
        this.Indices.Add((uint)C);
    }
    /// <summary>平らな四角。<paramref name="Across"/> と <paramref name="Up"/> は、角からの 2 辺。</summary>
    public void Quad(Vector3 Corner,Vector3 Across,Vector3 Up,Vector3 Normal){
        var Side=Vector3.Normalize(Across);
        var High=Vector3.Normalize(Up);
        var A=this.Flat(Corner,Normal,Side,High);
        var B=this.Flat(Corner+Across,Normal,Side,High);
        var C=this.Flat(Corner+Across+Up,Normal,Side,High);
        var D=this.Flat(Corner+Up,Normal,Side,High);
        this.Triangle(A,B,C,Normal);
        this.Triangle(A,C,D,Normal);
    }
    private int Flat(Vector3 Place,Vector3 Normal,Vector3 Side,Vector3 High)=>this.Point(Place,Normal,Side,new Vector2(Vector3.Dot(Place,Side),Vector3.Dot(Place,High)));
    /// <summary>軸にそろった箱。</summary>
    public void Box(Vector3 Low,Vector3 High){
        var Size=High-Low;
        var X=new Vector3(Size.X,0f,0f);
        var Y=new Vector3(0f,Size.Y,0f);
        var Z=new Vector3(0f,0f,Size.Z);
        this.Quad(Low,X,Y,-Vector3.UnitZ);
        this.Quad(Low+Z,X,Y,Vector3.UnitZ);
        this.Quad(Low,Z,Y,-Vector3.UnitX);
        this.Quad(Low+X,Z,Y,Vector3.UnitX);
        this.Quad(Low,X,Z,-Vector3.UnitY);
        this.Quad(Low+Y,X,Z,Vector3.UnitY);
    }
    /// <summary>
    /// 断面の線を <paramref name="Along"/> の向きへ伸ばした面。<paramref name="Line"/> の進む向きと <paramref name="Along"/> を決めると、表は <paramref name="Outside"/> の側になる。
    /// 折れ目が <paramref name="CreaseDegrees"/> より急な所は、角として残す。
    /// </summary>
    public void Sheet(ReadOnlySpan<Vector3>Line,ReadOnlySpan<Vector3>Outside,Vector3 Along,float CreaseDegrees=35f){
        if(Line.Length<2||Outside.Length!=Line.Length-1){ throw new ArgumentException("A sheet needs one outside direction for each of its segments.",nameof(Outside)); }
        var Side=Vector3.Normalize(Along);
        var Depth=Along.Length();
        var Smooth=MathF.Cos(CreaseDegrees*MathF.PI/180f);
        var Run=0f;
        for(var Index=0;Index+1<Line.Length;Index++){
            var Normal=Face(Line,Outside,Side,Index);
            if(Normal==Vector3.Zero){ continue; }
            var From=Normal;
            var To=Normal;
            if(Index>0&&Face(Line,Outside,Side,Index-1) is var Before&&Vector3.Dot(Before,Normal)>Smooth){ From=Vector3.Normalize(Before+Normal); }
            if(Index+2<Line.Length&&Face(Line,Outside,Side,Index+1) is var After&&Vector3.Dot(After,Normal)>Smooth){ To=Vector3.Normalize(After+Normal); }
            var Next=Run+(Line[Index+1]-Line[Index]).Length();
            var A=this.Point(Line[Index],From,Side,new Vector2(0f,Run));
            var B=this.Point(Line[Index]+Along,From,Side,new Vector2(Depth,Run));
            var C=this.Point(Line[Index+1]+Along,To,Side,new Vector2(Depth,Next));
            var D=this.Point(Line[Index+1],To,Side,new Vector2(0f,Next));
            this.Triangle(A,B,C,Normal);
            this.Triangle(A,C,D,Normal);
            Run=Next;
        }
    }
    private static Vector3 Face(ReadOnlySpan<Vector3>Line,ReadOnlySpan<Vector3>Outside,Vector3 Side,int Index){
        var Normal=Vector3.Cross(Line[Index+1]-Line[Index],Side);
        if(Normal.LengthSquared()<1e-14f){ return Vector3.Zero; }
        if(Vector3.Dot(Normal,Outside[Index])<0f){ Normal=-Normal; }
        return Vector3.Normalize(Normal);
    }
    /// <summary>
    /// 厚みのある帯を伸ばした立体。<paramref name="Inner"/> と <paramref name="Outer"/> は、同じ数の点を持つ、断面の内側と外側の線。
    /// 門の枠や、丸みのある壁に使う。両端と両脇もふさぐ。
    /// </summary>
    public void Band(ReadOnlySpan<Vector3>Inner,ReadOnlySpan<Vector3>Outer,Vector3 Along){
        if(Inner.Length!=Outer.Length||Inner.Length<2){ throw new ArgumentException("A band needs the same number of inner and outer points.",nameof(Outer)); }
        var Into=new Vector3[Inner.Length-1];
        var Out=new Vector3[Inner.Length-1];
        for(var Index=0;Index<Into.Length;Index++){
            Out[Index]=(Outer[Index]+Outer[Index+1]-Inner[Index]-Inner[Index+1])*0.5f;
            Into[Index]=-Out[Index];
        }
        this.Sheet(Inner,Into,Along);
        this.Sheet(Outer,Out,Along);
        var Side=Vector3.Normalize(Along);
        this.Cap(Inner,Outer,Vector3.Zero,-Side);
        this.Cap(Inner,Outer,Along,Side);
        this.End(Inner[0],Outer[0],Along,Inner[0]-Inner[1]);
        this.End(Inner[^1],Outer[^1],Along,Inner[^1]-Inner[^2]);
    }
    private void Cap(ReadOnlySpan<Vector3>Inner,ReadOnlySpan<Vector3>Outer,Vector3 Offset,Vector3 Normal){
        var Side=Vector3.Normalize(Outer[0]-Inner[0]);
        var High=Vector3.Cross(Normal,Side);
        for(var Index=0;Index+1<Inner.Length;Index++){
            var A=this.Flat(Inner[Index]+Offset,Normal,Side,High);
            var B=this.Flat(Outer[Index]+Offset,Normal,Side,High);
            var C=this.Flat(Outer[Index+1]+Offset,Normal,Side,High);
            var D=this.Flat(Inner[Index+1]+Offset,Normal,Side,High);
            this.Triangle(A,B,C,Normal);
            this.Triangle(A,C,D,Normal);
        }
    }
    private void End(Vector3 Inner,Vector3 Outer,Vector3 Along,Vector3 Outside){
        var Normal=Vector3.Cross(Outer-Inner,Along);
        if(Normal.LengthSquared()<1e-14f){ return; }
        if(Vector3.Dot(Normal,Outside)<0f){ Normal=-Normal; }
        this.Quad(Inner,Outer-Inner,Along,Vector3.Normalize(Normal));
    }
    /// <summary>点や三角形を変えた後に呼ぶ。描いている形を作り直す。</summary>
    public void Changed(){
        this.Version++;
        this.Field=null;
    }
    /// <summary>
    /// 間接光をさえぎる計算（距離の場）を、別のスレッドで先に始める。大きな形をいくつも作るときに呼んでおくと、描き始めの待ちが短くなる。
    /// </summary>
    public void PrepareLightBlocking(){
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        if(this.Field is not null||this.Indices.Count==0){ return; }
        Vector3[]Positions=[.. this.Places];
        uint[]Corners=[.. this.Indices];
        this.Field=Task.Run(()=>MeshDistanceFieldBuilder.Build(Positions,Corners));
#endif
    }
    internal StageMeshCreateInfo?ToStage(bool BlocksIndirectLight){
        if(this.Indices.Count==0){ return null; }
        MeshDistanceField?Blocking=null;
        if(BlocksIndirectLight){
            this.PrepareLightBlocking();
            Blocking=this.Field?.GetAwaiter().GetResult();
        }
        StageVertexExtra[]?Extras=null;
        if(this.Extras.Count>0){
            this.FillExtras();
            Extras=[.. this.Extras];
        }
        return new StageMeshCreateInfo { Positions=[.. this.Places],Normals=[.. this.Normals],Tangents=[.. this.Tangents],Uvs=[.. this.Uvs],Indices=[.. this.Indices],DistanceField=Blocking,Extras=Extras };
    }
}
/// <summary>
/// 計算で作った形を描く Entity。<see cref="Transform"/> と一緒に付ける。色と質感は、同じ Entity の <see cref="SurfaceMaterial"/> か <see cref="PrimitiveMaterial"/> で決める。
/// 当たりは付かないので、要るときは <c>Collider</c> を別に置く。
/// </summary>
public struct ProceduralMesh:IRuntimeComponent {
    public ProceduralShape?Shape;
    /// <summary>間接光をさえぎるか。壁や床のような大きな物は true にする。</summary>
    public bool BlocksIndirectLight;
    internal ProceduralShape?Shown;
    internal int ShownVersion;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
internal struct ProceduralMeshBuild:ISystem {
    public void Update(Entity Entity,in Transform Transform,ref ProceduralMesh Mesh,EngineHost Host,ref State State){
        if(Mesh.Shape is not{ } Shape||Host.Roster is not{ } Roster||ReferenceEquals(Mesh.Shown,Shape)&&Mesh.ShownVersion==Shape.Version){ return; }
        if(Shape.ToStage(Mesh.BlocksIndirectLight) is not{ } Stage||!Roster.SetGeneratedMesh(Entity,in Transform,Stage,Host,ref State)){ return; }
        Mesh.Shown=Shape;
        Mesh.ShownVersion=Shape.Version;
    }
}
