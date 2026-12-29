using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 毎フレーム頂点を書き換える形。<see cref="MovingMesh"/> に入れて描く。長さの単位は m で、場所は Entity から見た値。
/// 三角形の並びは <see cref="Resize"/> で決め、描かない頂点は <see cref="Fold"/> で 1 点に集める。書き換えたら <see cref="Changed"/> を呼ぶ。
/// </summary>
/// <param name="HasPieces">追加の値の色・乱数・4 つの値を、材質の計算へ 1 個ごとの値（<c>PieceColor</c> など）としても渡すか。</param>
/// <param name="HasMoreValues">1 個ごとの値の 2～4 組目（<c>PieceMore</c>）も渡すか。<see cref="MoreValues"/> に書く。</param>
public sealed class MovingShape(bool HasPieces,bool HasMoreValues=false) {
    public StageDynamicVertex[]Vertices { get;private set; }=[];
    /// <summary>頂点の色と 2～4 枚目の貼り位置、1 個ごとの値。頂点と同じ数。材質の計算だけが読む。</summary>
    public Span<StageVertexExtra>Extras=>this.AllExtras.AsSpan(0,this.Vertices.Length);
    /// <summary><see cref="Extras"/> の後ろに <see cref="MoreValues"/> を並べた物。描画器へはこのまま渡す。</summary>
    internal StageVertexExtra[]AllExtras { get;private set; }=[];
    /// <summary>頂点ごとの、1 個ごとの値の 2～4 組目。<see cref="StageVertexExtra.More"/> で作って入れる。渡さない形では空。</summary>
    public Span<StageVertexExtra>MoreValues=>this.AllExtras.AsSpan(this.Extras.Length);
    /// <summary>
    /// 前のフレームの頂点の場所。頂点と同じ数を <see cref="Vertices"/> と一緒に書くと、頂点の動きもぶれになる。空なら、Entity の動きだけがぶれになる。
    /// 粒のように頂点の順が変わる形でも使えるよう、前に渡した場所からは求めない。
    /// </summary>
    public Vector3[]Earlier { get;private set; }=[];
    /// <summary><see cref="Earlier"/> を使うか。変えたら <see cref="Resize"/> の後から効く。</summary>
    public bool HasEarlier { get;set; }
    private uint[]Indices=[];
    internal int Layout { get;private set; }
    internal int Version { get;private set; }
    /// <summary>頂点の数と三角形の並びを替える。描画の形を作り直すので、足りなくなったときだけ、多めの数で呼ぶ。</summary>
    public void Resize(int VertexCount,uint[]Indices){
        ArgumentOutOfRangeException.ThrowIfLessThan(VertexCount,1);
        if(Indices.Length==0||Indices.Length%3!=0||Array.Exists(Indices,Index=>Index>=(uint)VertexCount)){ throw new ArgumentException("A moving shape needs triangles whose corners are its vertices.",nameof(Indices)); }
        this.Vertices=new StageDynamicVertex[VertexCount];
        this.Earlier=[];
        if(this.HasEarlier){ this.Earlier=new Vector3[VertexCount]; }
        var ExtraCount=VertexCount;
        if(HasPieces&&HasMoreValues){ ExtraCount*=2; }
        this.AllExtras=new StageVertexExtra[ExtraCount];
        this.Indices=[.. Indices];
        this.Fold(0,VertexCount,Vector3.Zero);
        this.Layout++;
        this.Version++;
    }
    /// <summary>頂点を 1 点に集めて、見えなくする。描く範囲が広がらないよう、<paramref name="Place"/> には描いている物の近くを渡す。</summary>
    public void Fold(int First,int Count,Vector3 Place){
        this.Vertices.AsSpan(First,Count).Fill(new(Place,Vector3.UnitZ,new Vector4(1f,0f,0f,1f),Vector2.Zero));
        this.Extras.Slice(First,Count).Fill(new(){ Color=Vector4.One });
        if(this.Earlier.Length>0){ this.Earlier.AsSpan(First,Count).Fill(Place); }
    }
    public void Changed()=>this.Version++;
    internal StageMeshCreateInfo ToStage()=>new(){
        Positions=Array.ConvertAll(this.Vertices,static Vertex=>Vertex.Position),
        Normals=Array.ConvertAll(this.Vertices,static Vertex=>Vertex.Normal),
        Tangents=Array.ConvertAll(this.Vertices,static Vertex=>Vertex.Tangent),
        Uvs=Array.ConvertAll(this.Vertices,static Vertex=>Vertex.Uv),
        Indices=this.Indices,
        Extras=this.AllExtras,
        HasPieces=HasPieces,
    };
}
/// <summary>毎フレーム変わる形を描く Entity。<see cref="Transform"/> と一緒に付ける。材質は <see cref="SurfaceMaterial"/> か <see cref="PrimitiveMaterial"/> で決める。</summary>
public struct MovingMesh:IRuntimeComponent {
    public MovingShape?Shape;
    internal MovingShape?Shown;
    internal int ShownLayout;
    internal int ShownVersion;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
internal struct MovingMeshBuild:ISystem {
    public void Update(Entity Entity,in Transform Transform,ref MovingMesh Mesh,EngineHost Host,ref State State){
        if(Mesh.Shape is not{ Layout:>0 } Shape||Host.Roster is not{ } Roster||Host.Renderer is not{ } Renderer){ return; }
        if(!ReferenceEquals(Mesh.Shown,Shape)||Mesh.ShownLayout!=Shape.Layout){
            if(!Roster.SetGeneratedMesh(Entity,in Transform,Shape.ToStage(),Host,ref State)){ return; }
            Mesh.Shown=Shape;
            Mesh.ShownLayout=Shape.Layout;
        }else if(Mesh.ShownVersion==Shape.Version){ return; }
        if(Roster.SetGeneratedVertices(Entity,Shape.Vertices,Renderer,Shape.AllExtras,Shape.Earlier)){ Mesh.ShownVersion=Shape.Version; }
    }
}
/// <summary>
/// 同じ模型を大勢並べ、置き方を毎フレーム変える。<see cref="MovingModels"/> に入れて描く。置き方は Entity から見た値で、先頭の <see cref="Count"/> 個だけを描く。
/// 書き換えたら <see cref="Changed"/> を呼ぶ。描ける数は作ったときに決まるので、足りなくなったら、別の Entity にもう 1 つ作る。
/// </summary>
/// <param name="HasPieces"><see cref="Pieces"/> を材質の計算へ渡すか。</param>
public sealed class ModelCrowd(string AssetPath,int Capacity,bool HasPieces) {
    internal string AssetPath { get; }=AssetPath;
    internal bool HasPieces { get; }=HasPieces;
    public StageMeshInstance[]Instances { get; }=new StageMeshInstance[Valid(Capacity)];
    /// <summary>1 つずつの色と値。<c>HasPieces</c> でなければ空。</summary>
    public StageMeshPiece[]Pieces { get; }=PiecesFor(Capacity,HasPieces);
    private static int Valid(int Capacity){
        if(Capacity is >0 and <=StageInstancingCreateInfo.InstanceLimit){ return Capacity; }
        throw new ArgumentOutOfRangeException(nameof(Capacity));
    }
    private static StageMeshPiece[]PiecesFor(int Capacity,bool HasPieces){
        if(HasPieces){ return new StageMeshPiece[Capacity]; }
        return [];
    }
    private int CountValue;
    public int Count {
        get=>this.CountValue;
        set {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value,this.Instances.Length);
            this.CountValue=value;
        }
    }
    internal int Version { get;private set; }=1;
    public void Changed()=>this.Version++;
}
/// <summary>置き方が毎フレーム変わる、同じ模型の群れを描く Entity。<see cref="Transform"/> と一緒に付ける。材質を替えるときは <see cref="MeshMaterials"/> も付ける。</summary>
public struct MovingModels:IRuntimeComponent {
    public ModelCrowd?Crowd;
    internal int ShownVersion;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
internal struct MovingModelsBuild:ISystem {
    public void Update(Entity Entity,in Transform Transform,ref MovingModels Models,EngineHost Host,ref State State){
        if(Models.Crowd is not{ } Crowd||Host.Roster is not{ } Roster){ return; }
        if(Models.ShownVersion==Crowd.Version){ return; }
        if(Roster.SetCrowd(Entity,in Transform,Crowd,Host,ref State)){ Models.ShownVersion=Crowd.Version; }
    }
}
