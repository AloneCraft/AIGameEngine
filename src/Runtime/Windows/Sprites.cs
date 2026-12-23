using System.Numerics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary><see cref="Sprite"/> の向き。</summary>
public enum SpriteFacing:byte {
    /// <summary>Entity の向きのまま（表は -F）。</summary>
    Fixed,
    /// <summary>立ったまま、カメラの方を向く。</summary>
    Upright,
    /// <summary>カメラの方を、まっすぐ向く。</summary>
    Camera,
}
/// <summary>
/// 1 枚の絵の板。絵は同じ Entity の <see cref="SurfaceMaterial"/> で決める。1 枚の画像に並べたコマを、順に見せて動かせる。Entity の場所が、絵の下の真ん中。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,22)]
public struct Sprite() {
    public float Width=1f;
    public float Height=1f;
    /// <summary>画像に並んでいるコマの、横と縦の数。</summary>
    public int Columns=1;
    public int Rows=1;
    /// <summary>始めのコマの番号（左上が 0、右へ、次の段へ）と、使うコマの数。</summary>
    public int First=0;
    public int Count=1;
    public float FramesPerSecond=0f;
    public bool Loop=true;
    public bool FlipX=false;
    public bool FlipY=false;
    public SpriteFacing Facing=SpriteFacing.Fixed;
}
public struct SpriteRuntime:IRuntimeComponent<Sprite> {
    /// <summary>今のコマの番号（<see cref="Sprite.First"/> から数えた値）。</summary>
    public int Frame;
    /// <summary>始めてからの時間（秒）。0 に戻すと、最初のコマからになる。</summary>
    public float Seconds;
    internal bool Ready;
}
/// <summary>
/// 絵のタイルを文字で並べた面。1 文字が 1 マスで、<see cref="Symbols"/> の何番目の文字かが、画像の中のタイルの番号になる。Entity の場所が左下の角、右が +R、上が +U、表は -F。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,23)]
public struct TileMap() {
    /// <summary>上の段から順に、<c>/</c> で区切って書く。空白と、<see cref="Symbols"/> に無い文字のマスは空く。</summary>
    public string Tiles="";
    public string Symbols="";
    public float TileSize=1f;
    /// <summary>画像に並んでいるタイルの、横と縦の数。</summary>
    public int Columns=1;
    public int Rows=1;
}
public struct TileMapRuntime:IRuntimeComponent<TileMap> {
    internal TileMap Built;
    internal bool Ready;
}
/// <summary><see cref="TileMap"/> のうち、決めた文字のマスを動かない壁にする。</summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,24)]
public struct TileMapCollider() {
    /// <summary>壁にする文字。空なら、絵のあるマス全部。</summary>
    public string Solid="";
    /// <summary>壁の奥行き（m）。面を真ん中にして前後に広がる。</summary>
    public float Thickness=1f;
    public PhysicsLayer Layer=default;
    public PhysicsMaterial Material=new();
}
public struct TileMapColliderRuntime:IRuntimeComponent<TileMapCollider> {
    internal string?Asset;
    internal TileMap Built;
    internal TileMapCollider Settings;
    /// <summary>この Entity だけの番号。消えた Entity の番号が使い回されても、形の名前が重ならない。</summary>
    internal int Serial;
    internal int Version;
}
/// <summary>絵の板とタイルの形。</summary>
internal static class SpriteShapes {
    /// <summary>コマの左上の UV と、1 コマの大きさ。</summary>
    internal static (Vector2 Start,Vector2 Size)Cell(int Index,int Columns,int Rows){
        Columns=Math.Max(Columns,1);
        Rows=Math.Max(Rows,1);
        Index=((Index%(Columns*Rows))+Columns*Rows)%(Columns*Rows);
        var Size=new Vector2(1f/Columns,1f/Rows);
        return (new Vector2(Index%Columns,Index/Columns)*Size,Size);
    }
    /// <summary>左下、右下、左上、右上の順。</summary>
    internal static void Quad(Span<StageDynamicVertex>Result,Vector3 Corner,Vector3 Right,Vector3 Up,Vector2 Start,Vector2 Size){
        var Normal=Vector3.Normalize(Vector3.Cross(Up,Right));
        var Tangent=new Vector4(Vector3.Normalize(Right),1f);
        Result[0]=new(Corner,Normal,Tangent,Start+new Vector2(0f,Size.Y));
        Result[1]=new(Corner+Right,Normal,Tangent,Start+Size);
        Result[2]=new(Corner+Up,Normal,Tangent,Start);
        Result[3]=new(Corner+Right+Up,Normal,Tangent,Start+new Vector2(Size.X,0f));
    }
    internal static readonly uint[]QuadIndices=[0,1,2,1,3,2];
    internal static StageMeshCreateInfo Mesh(ReadOnlySpan<StageDynamicVertex>Vertices,uint[]Indices){
        var Count=Vertices.Length;
        var Positions=new Vector3[Count];
        var Normals=new Vector3[Count];
        var Tangents=new Vector4[Count];
        var Uvs=new Vector2[Count];
        for(var Index=0;Index<Count;Index++){ (Positions[Index],Normals[Index],Tangents[Index],Uvs[Index])=Vertices[Index]; }
        return new(){ Positions=Positions,Normals=Normals,Tangents=Tangents,Uvs=Uvs,Indices=Indices };
    }
    private const float TileInset=1f/16384f;
    internal static StageMeshCreateInfo?Map(in TileMap Map){
        List<StageDynamicVertex>Vertices=[];
        List<uint>Indices=[];
        var Lines=Read(in Map);
        Span<StageDynamicVertex>Quad=stackalloc StageDynamicVertex[4];
        for(var Row=0;Row<Lines.Length;Row++){
            for(var Column=0;Column<Lines[Row].Length;Column++){
                var Tile=IndexOf(Map.Symbols,Lines[Row][Column]);
                if(Tile<0){ continue; }
                var (Start,Size)=Cell(Tile,Map.Columns,Map.Rows);
                // となりのタイルの色がにじまないように内側を読む。内側へ寄せる量は、絵の点がずれないように、画像の 1 点よりずっと小さくする。
                SpriteShapes.Quad(Quad,new(Column*Map.TileSize,(Lines.Length-1-Row)*Map.TileSize,0f),new(Map.TileSize,0f,0f),new(0f,Map.TileSize,0f),Start+new Vector2(TileInset),Size-new Vector2(TileInset*2f));
                var Base=(uint)Vertices.Count;
                Vertices.AddRange(Quad);
                foreach(var Index in QuadIndices){ Indices.Add(Base+Index); }
            }
        }
        return Vertices.Count==0?null:Mesh(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Vertices),[.. Indices]);
    }
    internal static string[]Read(in TileMap Map)=>!(Map.TileSize>0f)||!float.IsFinite(Map.TileSize)?[]:(Map.Tiles??"").Replace("\r","").Split('/','\n');
    internal static int IndexOf(string?Symbols,char Letter)=>Letter==' '||Symbols is null?-1:Symbols.IndexOf(Letter);
    /// <summary>横に続く壁を 1 つの箱にまとめた三角形。となりの箱との継ぎ目に物が引っかからないように、間の面は作らない。</summary>
    internal static (Vector3[]Points,int[]Indices)Walls(in TileMap Map,in TileMapCollider Collider){
        var Lines=Read(in Map);
        var Solid=Collider.Solid;
        var Symbols=Map.Symbols;
        bool Wall(int Row,int Column)=>Row>=0&&Row<Lines.Length&&Column>=0&&Column<Lines[Row].Length&&IndexOf(string.IsNullOrEmpty(Solid)?Symbols:Solid,Lines[Row][Column])>=0;
        List<Vector3>Points=[];
        List<int>Indices=[];
        var Tile=Map.TileSize;
        var Half=MathF.Max(Collider.Thickness,0.01f)*0.5f;
        // 面の外側が見える向きに並べた 4 点。Cross(B-A,C-A) が外と反対を向く。
        void Face(Vector3 Corner,Vector3 Right,Vector3 Up){
            var Base=Points.Count;
            Points.AddRange([Corner,Corner+Right,Corner+Up,Corner+Right+Up]);
            foreach(var Index in QuadIndices){ Indices.Add(Base+(int)Index); }
        }
        for(var Row=0;Row<Lines.Length;Row++){
            var Low=(Lines.Length-1-Row)*Tile;
            for(var Column=0;Column<=Lines[Row].Length;Column++){
                if(!Wall(Row,Column)){ continue; }
                var Left=Column*Tile;
                if(!Wall(Row,Column-1)){ Face(new(Left,Low,Half),new(0f,0f,-Half*2f),new(0f,Tile,0f)); }
                if(!Wall(Row,Column+1)){ Face(new(Left+Tile,Low,-Half),new(0f,0f,Half*2f),new(0f,Tile,0f)); }
            }
            // 上・下・前・後ろの面は、続いている間を 1 枚にする。
            Strip(Lines[Row].Length,Column=>Wall(Row,Column)&&!Wall(Row-1,Column),(From,To)=>Face(new(From*Tile,Low+Tile,-Half),new((To-From)*Tile,0f,0f),new(0f,0f,Half*2f)));
            Strip(Lines[Row].Length,Column=>Wall(Row,Column)&&!Wall(Row+1,Column),(From,To)=>Face(new(From*Tile,Low,Half),new((To-From)*Tile,0f,0f),new(0f,0f,-Half*2f)));
            Strip(Lines[Row].Length,Column=>Wall(Row,Column),(From,To)=>{
                Face(new(From*Tile,Low,-Half),new((To-From)*Tile,0f,0f),new(0f,Tile,0f));
                Face(new(To*Tile,Low,Half),new((From-To)*Tile,0f,0f),new(0f,Tile,0f));
            });
        }
        return ([.. Points],[.. Indices]);
    }
    private static void Strip(int Length,Func<int,bool>Include,Action<int,int>Make){
        var From=-1;
        for(var Column=0;Column<=Length;Column++){
            var On=Column<Length&&Include(Column);
            if(On&&From<0){ From=Column; }
            if(!On&&From>=0){
                Make(From,Column);
                From=-1;
            }
        }
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
internal struct SpriteUpdate:ISystem {
    public void Update(Entity Entity,in Transform Transform,in Sprite Sprite,ref SpriteRuntime Runtime,EngineHost Host,ref State State){
        if(Host.Roster is not{ } Roster||Host.Renderer is not{ } Renderer||!(Sprite.Width>0f)||!(Sprite.Height>0f)
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success){ return; }
        Runtime.Seconds+=Math.Clamp(State.FrameDeltaSeconds,0f,0.1f);
        Runtime.Frame=FrameAt(Runtime.Seconds,Sprite.FramesPerSecond,Sprite.Count,Sprite.Loop);
        var Right=Vector3.UnitX;
        var Up=Vector3.UnitY;
        if(Sprite.Facing!=SpriteFacing.Fixed&&Matrix4x4.Invert(View,out var Back)){
            // カメラは原点にある。Entity から見たカメラの場所を求める。
            var Seen=Back.Translation;
            if(Sprite.Facing==SpriteFacing.Upright){ Seen.Y=0f; } else { Seen.Y-=Sprite.Height*0.5f; }
            if(Seen.LengthSquared()>1e-6f&&MathF.Abs(Vector3.Normalize(Seen).Y)<0.999f){
                var Front=Vector3.Normalize(Seen);
                Right=Vector3.Normalize(Vector3.Cross(Front,Vector3.UnitY));
                Up=Vector3.Cross(Right,Front);
            }
        }
        var (Start,Size)=SpriteShapes.Cell(Sprite.First+Runtime.Frame,Sprite.Columns,Sprite.Rows);
        if(Sprite.FlipX){ (Start.X,Size.X)=(Start.X+Size.X,-Size.X); }
        if(Sprite.FlipY){ (Start.Y,Size.Y)=(Start.Y+Size.Y,-Size.Y); }
        Span<StageDynamicVertex>Vertices=stackalloc StageDynamicVertex[4];
        var Middle=Vector3.Zero;
        if(Sprite.Facing==SpriteFacing.Camera){ Middle=new Vector3(0f,Sprite.Height*0.5f,0f)-Up*(Sprite.Height*0.5f); }
        SpriteShapes.Quad(Vertices,Middle-Right*(Sprite.Width*0.5f),Right*Sprite.Width,Up*Sprite.Height,Start,Size);
        if(!Runtime.Ready){
            Runtime.Ready=Roster.SetGeneratedMesh(Entity,in Transform,SpriteShapes.Mesh(Vertices,SpriteShapes.QuadIndices),Host,ref State);
            return;
        }
        Roster.SetGeneratedVertices(Entity,Vertices,Renderer);
    }
    internal static int FrameAt(float Seconds,float Speed,int Count,bool Loop){
        if(Count<=1||!(Speed>0f)||!float.IsFinite(Seconds*Speed)){ return 0; }
        var Frame=(long)(Seconds*Speed);
        return (int)(Loop?Frame%Count:Math.Min(Frame,Count-1));
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
internal struct TileMapBuild:ISystem {
    public void Update(Entity Entity,in Transform Transform,in TileMap Map,ref TileMapRuntime Runtime,EngineHost Host,ref State State){
        if(Host.Roster is not{ } Roster||Runtime.Ready&&Runtime.Built.Equals(Map)){ return; }
        // 全部のマスが空でも、前の形を残さない。
        var Mesh=SpriteShapes.Map(in Map)??SpriteShapes.Map(new TileMap { Tiles="a",Symbols="a",TileSize=1e-4f })!.Value;
        if(!Roster.SetGeneratedMesh(Entity,in Transform,Mesh,Host,ref State)){ return; }
        Runtime.Built=Map;
        Runtime.Ready=true;
    }
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(PhysicsBodySync))]
[RunsBefore(typeof(PhysicsStep))]
internal struct TileMapColliderSync:ISystem {
    private static int LastSerial;
    public void Update(Entity Entity,in Transform Transform,in TileMap Map,in TileMapCollider Collider,ref TileMapColliderRuntime Runtime,IPhysicsHost Host,ref State State){
        if(!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)){ return; }
        var Placed=Transform;
        if(PhysicsBodySync.TryPlace(Entity,State.World,ref Placed) is{ } Failure){
            Domain.ReportSyncFailure(Entity,Failure);
            return;
        }
        if(Placed.Scale!=Logical.Vector3.One){
            Domain.ReportSyncFailure(Entity,PhysicsFaultType.InvalidScale);
            return;
        }
        if(Runtime.Asset is null||!Runtime.Built.Equals(Map)||Runtime.Settings.Solid!=Collider.Solid||Runtime.Settings.Thickness!=Collider.Thickness){
            var (Points,Indices)=SpriteShapes.Walls(in Map,in Collider);
            Runtime.Built=Map;
            Runtime.Settings=Collider;
            Runtime.Asset="";
            if(Indices.Length>0){
                Runtime.Asset=$"tiles/{Entity.Id}/{Runtime.Serial=(Runtime.Serial==0?System.Threading.Interlocked.Increment(ref LastSerial):Runtime.Serial)}/{Runtime.Version++}";
                Domain.MutableWorld.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(Runtime.Asset,Array.ConvertAll(Points,static Point=>new Logical.Vector3(LogicalScalar.FromSingle(Point.X),LogicalScalar.FromSingle(Point.Y),LogicalScalar.FromSingle(Point.Z))),Indices));
            }
        }
        if(Runtime.Asset.Length==0){ return; }
        Domain.ApplyBody(new PhysicsBodyDescription(Entity,PhysicsDomainRuntime.ResolveStableId(Entity,State.World),
            new Collider { Shape=ColliderShape.StaticTriangleMesh,Asset=Runtime.Asset,Layer=Collider.Layer,Material=Collider.Material },null,Placed.Position,Placed.Rotation,PhysicsVelocity.Zero));
    }
}
