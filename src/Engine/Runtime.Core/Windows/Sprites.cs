using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Runtime.Windows;
/// <summary><see cref="Sprite"/> の向き。</summary>
public enum SpriteFacing:byte{
    /// <summary>Entity の向きのまま（表は -F）。</summary>
    /// <name ja="固定" en="Fixed" es="Fija" zh="固定" ko="고정"/>
    Fixed,
    /// <summary>立ったまま、カメラの方を向く。</summary>
    /// <name ja="直立でカメラ向き" en="Upright" es="Vertical" zh="直立朝向摄像机" ko="직립 카메라 향"/>
    Upright,
    /// <summary>カメラの方を、まっすぐ向く。</summary>
    /// <name ja="カメラ正対" en="Face camera" es="Mirar a la cámara" zh="正对摄像机" ko="카메라 정면"/>
    Camera,
}
/// <summary>
/// 1 枚の絵の板。絵は同じ Entity の <see cref="SurfaceMaterial"/> で決める。1 枚の画像に並べたコマを、順に見せて動かせる。Entity の場所が、絵の下の真ん中。
/// </summary>
/// <name ja="スプライト" en="Sprite" es="Sprite" zh="精灵" ko="스프라이트"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,22)]
public struct Sprite(){
    /// <name ja="幅" en="Width" es="Ancho" zh="宽度" ko="너비"/>
    public float Width=1f;
    /// <name ja="高さ" en="Height" es="Alto" zh="高度" ko="높이"/>
    public float Height=1f;
    /// <summary>画像に並んでいるコマの、横と縦の数。</summary>
    /// <summary xml:lang="en">Number of frames across and down in the image.</summary>
    /// <summary xml:lang="es">Número de fotogramas a lo ancho y a lo alto de la imagen.</summary>
    /// <summary xml:lang="zh">图像中横向和纵向排列的帧数。</summary>
    /// <summary xml:lang="ko">이미지에 배열된 프레임의 가로와 세로 수.</summary>
    /// <name ja="横のコマ数" en="Columns" es="Columnas" zh="列数" ko="열 수"/>
    public int Columns=1;
    /// <name ja="縦のコマ数" en="Rows" es="Filas" zh="行数" ko="행 수"/>
    public int Rows=1;
    /// <summary>始めのコマの番号（左上が 0、右へ、次の段へ）と、使うコマの数。</summary>
    /// <summary xml:lang="en">Number of the first frame (top left is 0, rightward, then the next row) and number of frames used.</summary>
    /// <summary xml:lang="es">Número del primer fotograma (arriba a la izquierda es 0, hacia la derecha y luego la fila siguiente) y cantidad de fotogramas usados.</summary>
    /// <summary xml:lang="zh">起始帧编号（左上为 0，向右，再到下一行）和使用的帧数。</summary>
    /// <summary xml:lang="ko">시작 프레임 번호(왼쪽 위가 0, 오른쪽으로, 다음 줄로)와 사용하는 프레임 수.</summary>
    /// <name ja="始めのコマ" en="First frame" es="Primer fotograma" zh="起始帧" ko="시작 프레임"/>
    public int First=0;
    /// <name ja="コマの数" en="Frame count" es="Número de fotogramas" zh="帧数" ko="프레임 수"/>
    public int Count=1;
    /// <name ja="毎秒のコマ数" en="Frames per second" es="Fotogramas por segundo" zh="每秒帧数" ko="초당 프레임 수"/>
    public float FramesPerSecond=0f;
    /// <name ja="繰り返す" en="Loop" es="Bucle" zh="循环" ko="반복"/>
    public bool Loop=true;
    /// <name ja="左右反転" en="Flip X" es="Voltear X" zh="水平翻转" ko="좌우 반전"/>
    public bool FlipX=false;
    /// <name ja="上下反転" en="Flip Y" es="Voltear Y" zh="垂直翻转" ko="상하 반전"/>
    public bool FlipY=false;
    /// <name ja="向き" en="Facing" es="Orientación" zh="朝向" ko="방향"/>
    public SpriteFacing Facing=SpriteFacing.Fixed;
}
public struct SpriteRuntime:IRuntimeComponent<Sprite>{
    /// <summary>今のコマの番号（<see cref="Sprite.First"/> から数えた値）。</summary>
    public int Frame;
    /// <summary>始めてからの時間（秒）。0 に戻すと、最初のコマからになる。</summary>
    public float Seconds;
    internal bool Ready;
}
/// <summary>
/// 絵のタイルを文字で並べた面。1 文字が 1 マスで、<see cref="Symbols"/> の何番目の文字かが、画像の中のタイルの番号になる。Entity の場所が左下の角、右が +R、上が +U、表は -F。
/// </summary>
/// <name ja="タイルマップ" en="Tile map" es="Mapa de mosaicos" zh="瓦片地图" ko="타일 맵"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,23)]
public struct TileMap(){
    /// <summary>上の段から順に、<c>/</c> で区切って書く。空白と、<see cref="Symbols"/> に無い文字のマスは空く。</summary>
    /// <summary xml:lang="en">Written from the top row, separated by <c>/</c>. Spaces and characters not in <see cref="Symbols"/> leave the cell empty.</summary>
    /// <summary xml:lang="es">Se escribe desde la fila superior, separando con <c>/</c>. Los espacios y los caracteres que no están en <see cref="Symbols"/> dejan la celda vacía.</summary>
    /// <summary xml:lang="zh">从最上面一行开始按顺序书写，用 <c>/</c> 分隔。空格和 <see cref="Symbols"/> 中没有的字符所在格子为空。</summary>
    /// <summary xml:lang="ko">위 줄부터 순서대로 <c>/</c>로 구분해 쓴다. 공백과 <see cref="Symbols"/>에 없는 문자의 칸은 비워진다.</summary>
    /// <name ja="タイルの並び" en="Tiles" es="Mosaicos" zh="瓦片排列" ko="타일 배치"/>
    public string Tiles="";
    /// <name ja="タイルの文字" en="Symbols" es="Símbolos" zh="瓦片符号" ko="타일 문자"/>
    public string Symbols="";
    /// <name ja="タイルの大きさ" en="Tile size" es="Tamaño de mosaico" zh="瓦片大小" ko="타일 크기"/>
    public float TileSize=1f;
    /// <summary>画像に並んでいるタイルの、横と縦の数。</summary>
    /// <summary xml:lang="en">Number of tiles arranged horizontally and vertically in the image.</summary>
    /// <summary xml:lang="es">Número de mosaicos en horizontal y vertical dentro de la imagen.</summary>
    /// <summary xml:lang="zh">图像中横向和纵向排列的瓦片数量。</summary>
    /// <summary xml:lang="ko">이미지에 배치된 타일의 가로와 세로 개수.</summary>
    /// <name ja="画像の列数" en="Image columns" es="Columnas de la imagen" zh="图像列数" ko="이미지 열 수"/>
    public int Columns=1;
    /// <name ja="画像の行数" en="Image rows" es="Filas de la imagen" zh="图像行数" ko="이미지 행 수"/>
    public int Rows=1;
}
public struct TileMapRuntime:IRuntimeComponent<TileMap>{
    internal TileMap Built;
    internal bool Ready;
}
/// <summary><see cref="TileMap"/> のうち、決めた文字のマスを動かない壁にする。</summary>
/// <name ja="タイルマップのコリジョン" en="Tile map collision" es="Colisión del mapa de mosaicos" zh="瓦片地图碰撞" ko="타일 맵 콜리전"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,24)]
public struct TileMapCollider(){
    /// <summary>壁にする文字。空なら、絵のあるマス全部。</summary>
    /// <summary xml:lang="en">Characters that become walls. If empty, all cells with a picture.</summary>
    /// <summary xml:lang="es">Caracteres que serán paredes. Si está vacío, todas las celdas con dibujo.</summary>
    /// <summary xml:lang="zh">作为墙壁的字符。为空则为所有有图像的格子。</summary>
    /// <summary xml:lang="ko">벽으로 만들 문자. 비어 있으면 그림이 있는 모든 칸.</summary>
    /// <name ja="壁にする文字" en="Solid symbols" es="Símbolos sólidos" zh="实体符号" ko="벽 문자"/>
    public string Solid="";
    /// <summary>壁の奥行き（m）。面を真ん中にして前後に広がる。</summary>
    /// <summary xml:lang="en">Depth of the wall (m). Extends front and back around the surface.</summary>
    /// <summary xml:lang="es">Profundidad de la pared (m). Se extiende hacia delante y atrás desde la superficie.</summary>
    /// <summary xml:lang="zh">墙的纵深（米）。以面为中心向前后延伸。</summary>
    /// <summary xml:lang="ko">벽의 깊이(m). 면을 가운데 두고 앞뒤로 펼쳐진다.</summary>
    /// <name ja="厚み（m）" en="Thickness (m)" es="Grosor (m)" zh="厚度（米）" ko="두께(m)"/>
    public float Thickness=1f;
    /// <name ja="物理レイヤー" en="Physics layer" es="Capa física" zh="物理层" ko="물리 레이어"/>
    public PhysicsLayer Layer=default;
    /// <name ja="物理マテリアル" en="Physics material" es="Material físico" zh="物理材质" ko="피지컬 머티리얼"/>
    public PhysicsMaterial Material=new();
}
public struct TileMapColliderRuntime:IRuntimeComponent<TileMapCollider>{
    internal string?Asset;
    internal TileMap Built;
    internal TileMapCollider Settings;
    /// <summary>この Entity だけの番号。消えた Entity の番号が使い回されても、形の名前が重ならない。</summary>
    internal int Serial;
    internal int Version;
}
/// <summary>絵の板とタイルの形。</summary>
internal static class SpriteShapes{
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
        for(var Index=0;Index<Count;Index++){(Positions[Index],Normals[Index],Tangents[Index],Uvs[Index])=Vertices[Index];}
        return new(){Positions=Positions,Normals=Normals,Tangents=Tangents,Uvs=Uvs,Indices=Indices};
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
                if(Tile<0){continue;}
                var (Start,Size)=Cell(Tile,Map.Columns,Map.Rows);
                // となりのタイルの色がにじまないように内側を読む。内側へ寄せる量は、絵の点がずれないように、画像の 1 点よりずっと小さくする。
                SpriteShapes.Quad(Quad,new(Column*Map.TileSize,(Lines.Length-1-Row)*Map.TileSize,0f),new(Map.TileSize,0f,0f),new(0f,Map.TileSize,0f),Start+new Vector2(TileInset),Size-new Vector2(TileInset*2f));
                var Base=(uint)Vertices.Count;
                Vertices.AddRange(Quad);
                foreach(var Index in QuadIndices){Indices.Add(Base+Index);}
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
            foreach(var Index in QuadIndices){Indices.Add(Base+(int)Index);}
        }
        for(var Row=0;Row<Lines.Length;Row++){
            var Low=(Lines.Length-1-Row)*Tile;
            for(var Column=0;Column<=Lines[Row].Length;Column++){
                if(!Wall(Row,Column)){continue;}
                var Left=Column*Tile;
                if(!Wall(Row,Column-1)){Face(new(Left,Low,Half),new(0f,0f,-Half*2f),new(0f,Tile,0f));}
                if(!Wall(Row,Column+1)){Face(new(Left+Tile,Low,-Half),new(0f,0f,Half*2f),new(0f,Tile,0f));}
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
            if(On&&From<0){From=Column;}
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
public struct SpriteUpdate:ISystem{
    public void Update(Entity Entity,in Transform Transform,in Sprite Sprite,ref SpriteRuntime Runtime,EngineHost Host,ref State State){
        if(Host.Roster is not{} Roster||Host.Renderer is not{} Renderer||!(Sprite.Width>0f)||!(Sprite.Height>0f)
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success){return;}
        Runtime.Seconds+=Math.Clamp(State.FrameDeltaSeconds,0f,0.1f);
        Runtime.Frame=FrameAt(Runtime.Seconds,Sprite.FramesPerSecond,Sprite.Count,Sprite.Loop);
        var Right=Vector3.UnitX;
        var Up=Vector3.UnitY;
        if(Sprite.Facing!=SpriteFacing.Fixed&&Matrix4x4.Invert(View,out var Back)){
            // カメラは原点にある。Entity から見たカメラの場所を求める。
            var Seen=Back.Translation;
            if(Sprite.Facing==SpriteFacing.Upright){Seen.Y=0f;}else{Seen.Y-=Sprite.Height*0.5f;}
            if(Seen.LengthSquared()>1e-6f&&MathF.Abs(Vector3.Normalize(Seen).Y)<0.999f){
                var Front=Vector3.Normalize(Seen);
                Right=Vector3.Normalize(Vector3.Cross(Front,Vector3.UnitY));
                Up=Vector3.Cross(Right,Front);
            }
        }
        var (Start,Size)=SpriteShapes.Cell(Sprite.First+Runtime.Frame,Sprite.Columns,Sprite.Rows);
        if(Sprite.FlipX){(Start.X,Size.X)=(Start.X+Size.X,-Size.X);}
        if(Sprite.FlipY){(Start.Y,Size.Y)=(Start.Y+Size.Y,-Size.Y);}
        Span<StageDynamicVertex>Vertices=stackalloc StageDynamicVertex[4];
        var Middle=Vector3.Zero;
        if(Sprite.Facing==SpriteFacing.Camera){Middle=new Vector3(0f,Sprite.Height*0.5f,0f)-Up*(Sprite.Height*0.5f);}
        SpriteShapes.Quad(Vertices,Middle-Right*(Sprite.Width*0.5f),Right*Sprite.Width,Up*Sprite.Height,Start,Size);
        if(!Runtime.Ready){
            Runtime.Ready=Roster.SetGeneratedMesh(Entity,in Transform,SpriteShapes.Mesh(Vertices,SpriteShapes.QuadIndices),Host,ref State);
            return;
        }
        Roster.SetGeneratedVertices(Entity,Vertices,Renderer);
    }
    internal static int FrameAt(float Seconds,float Speed,int Count,bool Loop){
        if(Count<=1||!(Speed>0f)||!float.IsFinite(Seconds*Speed)){return 0;}
        var Frame=(long)(Seconds*Speed);
        return (int)(Loop?Frame%Count:Math.Min(Frame,Count-1));
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
public struct TileMapBuild:ISystem{
    public void Update(Entity Entity,in Transform Transform,in TileMap Map,ref TileMapRuntime Runtime,EngineHost Host,ref State State){
        if(Host.Roster is not{} Roster||Runtime.Ready&&Runtime.Built.Equals(Map)){return;}
        // 全部のマスが空でも、前の形を残さない。
        var Mesh=SpriteShapes.Map(in Map)??SpriteShapes.Map(new TileMap{Tiles="a",Symbols="a",TileSize=1e-4f})!.Value;
        if(!Roster.SetGeneratedMesh(Entity,in Transform,Mesh,Host,ref State)){return;}
        Runtime.Built=Map;
        Runtime.Ready=true;
    }
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(PhysicsBodySync))]
[RunsBefore(typeof(PhysicsStep))]
public struct TileMapColliderSync:ISystem{
    private static int LastSerial;
    public void Update(Entity Entity,in Transform Transform,in TileMap Map,in TileMapCollider Collider,ref TileMapColliderRuntime Runtime,IPhysicsHost Host,ref State State){
        if(!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)){return;}
        var Placed=Transform;
        if(PhysicsBodySync.TryPlace(Entity,State.World,ref Placed) is{} Failure){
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
        if(Runtime.Asset.Length==0){return;}
        Domain.ApplyBody(new PhysicsBodyDescription(Entity,PhysicsDomainRuntime.ResolveStableId(Entity,State.World),
            new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=Runtime.Asset,Layer=Collider.Layer,Material=Collider.Material},null,Placed.Position,Placed.Rotation,PhysicsVelocity.Zero));
    }
}
