using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Content.Tiles;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.World.Terrain;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 地形を盛る・ならす・塗る丸い筆。<see cref="Terrain"/> の直接の子に置く。場所を動かすと、地形の形・色・当たりも変わる。
/// 色は、地形の <see cref="Terrain.VirtualTexture"/> が true のときだけ見える。
/// </summary>
/// <name ja="地形ブラシ" en="Landscape brush" es="Pincel de paisaje" zh="地形笔刷" ko="랜드스케이프 브러시"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,16)]
public struct TerrainBrush(){
    /// <summary>筆の半径（m）。</summary>
    /// <summary xml:lang="en">Brush radius (m).</summary>
    /// <summary xml:lang="es">Radio del pincel (m).</summary>
    /// <summary xml:lang="zh">笔刷半径（米）。</summary>
    /// <summary xml:lang="ko">브러시 반지름(m).</summary>
    /// <name ja="半径（m）" en="Radius (m)" es="Radio (m)" zh="半径（米）" ko="반지름(m)"/>
    public float Radius=8f;
    /// <summary>縁をぼかす割合（0～1）。</summary>
    /// <summary xml:lang="en">Fraction of the edge that is feathered (0 to 1).</summary>
    /// <summary xml:lang="es">Proporción del borde que se difumina (0 a 1).</summary>
    /// <summary xml:lang="zh">边缘柔化的比例（0～1）。</summary>
    /// <summary xml:lang="ko">가장자리를 흐리게 하는 비율(0～1).</summary>
    /// <name ja="減衰" en="Falloff" es="Atenuación" zh="衰减" ko="감쇠"/>
    public float Falloff=0.6f;
    /// <summary>盛る高さ（m）。負なら掘る。</summary>
    /// <summary xml:lang="en">Height to raise (m). Negative digs.</summary>
    /// <summary xml:lang="es">Altura que se eleva (m). Si es negativa, excava.</summary>
    /// <summary xml:lang="zh">抬升高度（米）。负值则挖掘。</summary>
    /// <summary xml:lang="ko">쌓는 높이(m). 음수면 판다.</summary>
    /// <name ja="盛り上げ高さ（m）" en="Raise height (m)" es="Altura de elevación (m)" zh="抬升高度（米）" ko="올림 높이(m)"/>
    public float Raise=0f;
    /// <summary>true なら、盛る代わりに、この Entity の高さへならす。</summary>
    /// <summary xml:lang="en">If true, flattens to the height of this Entity instead of raising.</summary>
    /// <summary xml:lang="es">Si es true, en lugar de elevar, nivela a la altura de esta Entity.</summary>
    /// <summary xml:lang="zh">为 true 时不抬升，而是平整到此 Entity 的高度。</summary>
    /// <summary xml:lang="ko">true이면 쌓는 대신 이 Entity의 높이로 평탄하게 한다.</summary>
    /// <name ja="平坦化" en="Flatten" es="Aplanar" zh="平整" ko="평탄화"/>
    public bool Flatten=false;
    /// <summary>塗る濃さ（0～1）。</summary>
    /// <summary xml:lang="en">Paint strength (0 to 1).</summary>
    /// <summary xml:lang="es">Intensidad de la pintura (0 a 1).</summary>
    /// <summary xml:lang="zh">绘制的浓度（0～1）。</summary>
    /// <summary xml:lang="ko">칠하는 진하기(0～1).</summary>
    /// <name ja="塗りの濃さ" en="Paint strength" es="Intensidad de pintura" zh="绘制强度" ko="페인트 강도"/>
    public float Paint=0f;
    /// <name ja="色 R" en="Color R" es="Color R" zh="颜色 R" ko="색 R"/>
    public float ColorR=0.2f;
    /// <name ja="色 G" en="Color G" es="Color G" zh="颜色 G" ko="색 G"/>
    public float ColorG=0.35f;
    /// <name ja="色 B" en="Color B" es="Color B" zh="颜色 B" ko="색 B"/>
    public float ColorB=0.12f;
    /// <summary>重ねる順番。小さい順に効く。</summary>
    /// <summary xml:lang="en">Layering order. Applied from smallest.</summary>
    /// <summary xml:lang="es">Orden de superposición. Se aplican de menor a mayor.</summary>
    /// <summary xml:lang="zh">叠加顺序。从小到大依次生效。</summary>
    /// <summary xml:lang="ko">겹치는 순서. 작은 것부터 적용된다.</summary>
    /// <name ja="重ね順" en="Order" es="Orden" zh="叠加顺序" ko="적용 순서"/>
    public int Order=0;
}
/// <summary>
/// 地形を、剛体と歩くキャラクターがぶつかる物にする。<see cref="Terrain"/> と同じ Entity に付ける。動く物の近くのマスだけを、いちばん細かい段の形で作る。
/// </summary>
/// <name ja="地形コリジョン" en="Landscape collision" es="Colisión de paisaje" zh="地形碰撞" ko="랜드스케이프 콜리전"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,23)]
public struct TerrainCollider(){
    /// <summary>動く物からこの距離（m）までの地面を用意する。</summary>
    /// <summary xml:lang="en">Prepares ground up to this distance (m) from moving objects.</summary>
    /// <summary xml:lang="es">Prepara el suelo hasta esta distancia (m) de los objetos en movimiento.</summary>
    /// <summary xml:lang="zh">为运动物体周围此距离（米）内的地面做准备。</summary>
    /// <summary xml:lang="ko">움직이는 물체에서 이 거리(m)까지의 지면을 준비한다.</summary>
    /// <name ja="当たりの範囲（m）" en="Collision distance (m)" es="Distancia de colisión (m)" zh="碰撞范围（米）" ko="충돌 거리(m)"/>
    public float Distance=24f;
    /// <name ja="物理レイヤー" en="Physics layer" es="Capa física" zh="物理层" ko="물리 레이어"/>
    public PhysicsLayer Layer=default;
    /// <name ja="物理マテリアル" en="Physics material" es="Material físico" zh="物理材质" ko="피지컬 머티리얼"/>
    public PhysicsMaterial Material=new();
}
/// <summary><see cref="TerrainCollider"/> の実行時の状態。</summary>
public struct TerrainColliderRuntime:IRuntimeComponent<TerrainCollider>{
    /// <summary>今、当たりを持つマスの数。</summary>
    public int Cells;
}
/// <summary>地形の当たりのマス 1 つ。エンジンが作り、要らなくなると消す。</summary>
public struct TerrainCellBody:IRuntimeComponent{
    internal Entity Owner;
    internal TerrainCellKey Key;
    internal int Version;
    internal string?Asset;
}
/// <summary>1 つの筆を、地形の計算に使う形にした物。</summary>
internal readonly record struct GroundBrush(Vector3 Place,float Level,float Radius,float Falloff,float Raise,bool Flatten,float Paint,Vector3 Color,int Order,int Id){
    /// <summary>筆の効き目（0～1）。<paramref name="Point"/> は <see cref="ITerrainHeightField"/> の点、<paramref name="PointScale"/> はその 1 の長さ（m）。</summary>
    internal float Weight(Vector3 Point,float PointScale){
        var Offset=(Point-this.Place)*PointScale;
        var Squared=Offset.LengthSquared();
        if(!(Squared<this.Radius*this.Radius)){return 0f;}
        var Soft=this.Radius*this.Falloff;
        if(!(Soft>0f)){return 1f;}
        var Rest=Math.Clamp((this.Radius-MathF.Sqrt(Squared))/Soft,0f,1f);
        return Rest*Rest*(3f-2f*Rest);
    }
}
/// <summary>元の高さに、筆を順に重ねる。</summary>
internal sealed class BrushedHeightField(ITerrainHeightField Base,GroundBrush[]Brushes,float PointScale):ITerrainHeightField{
    public float Height(Vector3 Point){
        var Height=Base.Height(Point);
        foreach(var Brush in Brushes){
            var Weight=Brush.Weight(Point,PointScale);
            if(Weight<=0f){continue;}
            Height+=Brush.Flatten?(Brush.Level-Height)*Weight:Brush.Raise*Weight;
        }
        return Height;
    }
}
/// <summary>下の色に、筆の色を順に重ねる。</summary>
internal sealed class BrushColorLayer(GroundBrush[]Brushes,float PointScale):ITerrainColorLayer{
    public Vector3 Apply(Vector3 Point,float Height,float Slope,Vector3 Below){
        foreach(var Brush in Brushes){
            if(Brush.Paint>0f){Below=Vector3.Lerp(Below,Brush.Color,Brush.Weight(Point,PointScale)*Brush.Paint);}
        }
        return Below;
    }
}
/// <summary>
/// 地形の高さを、描画の外（物理、ばらまき、ゲーム）から調べる入口。System の引数に <c>TerrainGround Ground</c> と書く。
/// 筆は固定の段で集めるので、同じ入力からは同じ地面になる。
/// </summary>
[EngineService]
public sealed class TerrainGround:IDisposable{
    internal sealed class Ground{
        internal Entity Entity;
        internal Logical.Vector3 Origin;
        internal TerrainSettings?Settings;
        internal string Tiles="";
        internal int Level;
        internal TilePyramid?Pyramid;
        internal ITerrainHeightField Base=FlatTerrainHeightField.Instance;
        internal ITerrainHeightField Heights=FlatTerrainHeightField.Instance;
        internal GroundBrush[]Brushes=[];
        internal readonly List<GroundBrush>Pending=[];
        /// <summary>形が変わるたびに新しくなる番号。ほかの地形とも重ならない。</summary>
        internal int Version;
        internal bool Seen;
        internal float PointScale=>this.Settings is{Shape:TerrainShape.Sphere} Sphere&&Sphere.SizeMeters.TryToSingle(out var Radius)?Radius:1f;
    }
    private readonly Dictionary<Entity,Ground>Grounds=[];
    private int LastVersion;
    /// <summary>どれかの地形が変わるたびに増える。</summary>
    public int Version=>this.LastVersion;
    internal bool HasAny=>this.Grounds.Count>0;
    internal Ground?Find(Entity Entity)=>this.Grounds.GetValueOrDefault(Entity);
    internal void Begin(){
        foreach(var Ground in this.Grounds.Values){
            Ground.Seen=false;
            Ground.Pending.Clear();
        }
    }
    internal void Register(Entity Entity,in Terrain Terrain,Logical.Vector3 Origin){
        if(!this.Grounds.TryGetValue(Entity,out var Ground)){this.Grounds.Add(Entity,Ground=new(){Entity=Entity});}
        var Settings=new TerrainSettings(Terrain.Shape,Origin,LogicalScalar.FromSingle(Terrain.SizeMeters),Terrain.GridQuads,Terrain.MaximumDepth,Terrain.HeightRangeMeters,Terrain.PixelThreshold);
        if(Settings.Validate() is not null){return;}
        Ground.Seen=true;
        if(Ground.Settings==Settings&&Ground.Tiles==Terrain.HeightTiles&&Ground.Level==Terrain.HeightLevel){return;}
        if(Ground.Tiles!=Terrain.HeightTiles||Ground.Level!=Terrain.HeightLevel){
            Ground.Pyramid?.Dispose();
            Ground.Pyramid=null;
            Ground.Base=FlatTerrainHeightField.Instance;
            Ground.Tiles=Terrain.HeightTiles;
            Ground.Level=Terrain.HeightLevel;
            if(!string.IsNullOrEmpty(Terrain.HeightTiles)){
                var Path=System.IO.Path.IsPathRooted(Terrain.HeightTiles)?Terrain.HeightTiles:System.IO.Path.Combine(ContentRoot.Directory,Terrain.HeightTiles);
                if(File.Exists(Path)){
                    Ground.Pyramid=TilePyramid.Open(Path);
                    Ground.Base=new TilePyramidHeightField(Ground.Pyramid,Terrain.HeightLevel);
                }
            }
        }
        Ground.Settings=Settings;
        Ground.Origin=Origin;
        this.Renew(Ground);
    }
    internal void Add(Entity Terrain,Entity Source,in Transform Transform,in TerrainBrush Brush){
        if(!this.Grounds.TryGetValue(Terrain,out var Ground)||Ground.Settings is not{} Settings||!Transform.Position.TryToSingle(out Vector3 Place)
            ||!(Brush.Radius>0f)||!float.IsFinite(Brush.Radius)||!float.IsFinite(Brush.Raise)){return;}
        var Level=Place.Y;
        if(Settings.Shape==TerrainShape.Sphere){
            Level=Place.Length()-Ground.PointScale;
            Place=Place.LengthSquared()>0f?Vector3.Normalize(Place):Vector3.UnitY;
        }else{
            Place.Y=0f;
        }
        Ground.Pending.Add(new(Place,Level,Brush.Radius,Math.Clamp(Brush.Falloff,0f,1f),Brush.Raise,Brush.Flatten,Math.Clamp(Brush.Paint,0f,1f),new(Brush.ColorR,Brush.ColorG,Brush.ColorB),Brush.Order,Source.Id));
    }
    internal void End(){
        List<Entity>?Gone=null;
        foreach(var Ground in this.Grounds.Values){
            if(!Ground.Seen){
                (Gone??=[]).Add(Ground.Entity);
                continue;
            }
            Ground.Pending.Sort(static(Left,Right)=>Left.Order!=Right.Order?Left.Order.CompareTo(Right.Order):Left.Id.CompareTo(Right.Id));
            if(Ground.Pending.SequenceEqual(Ground.Brushes)){continue;}
            Ground.Brushes=[.. Ground.Pending];
            this.Renew(Ground);
        }
        if(Gone is null){return;}
        foreach(var Entity in Gone){
            this.Grounds[Entity].Pyramid?.Dispose();
            this.Grounds.Remove(Entity);
        }
        this.LastVersion++;
    }
    private void Renew(Ground Ground){
        Ground.Heights=Ground.Brushes.Length==0?Ground.Base:new BrushedHeightField(Ground.Base,Ground.Brushes,Ground.PointScale);
        Ground.Version=++this.LastVersion;
    }
    /// <summary>
    /// 平らな地形の、<paramref name="Place"/> の真上か真下の地面の高さと、上向きの法線。地形が重なる所では、いちばん高い地面を返す。地形の外なら false。
    /// </summary>
    public bool TryFind(Logical.Vector3 Place,out LogicalScalar Height,out Vector3 Normal){
        var Found=false;
        Height=default;
        Normal=Vector3.UnitY;
        foreach(var Ground in this.Grounds.Values){
            if(Ground.Settings is not{Shape:TerrainShape.Planar} Settings||!(Place-Ground.Origin).TryToSingle(out Vector3 Local)||!Settings.SizeMeters.TryToSingle(out var Size)
                ||MathF.Abs(Local.X)>Size*0.5f||MathF.Abs(Local.Z)>Size*0.5f){continue;}
            Local.Y=0f;
            var Here=Ground.Heights.Height(Local);
            var Level=Ground.Origin.U+LogicalScalar.FromSingle(Here);
            if(Found&&Level<=Height){continue;}
            var Step=MathF.Max(TerrainCells.EdgeLengthMeters(Settings,Settings.MaximumDepth)/Settings.GridQuads,0.05f);
            Normal=Vector3.Normalize(new(Here-Ground.Heights.Height(Local+new Vector3(Step,0f,0f)),Step,Here-Ground.Heights.Height(Local+new Vector3(0f,0f,Step))));
            Height=Level;
            Found=true;
        }
        return Found;
    }
    public void Dispose(){
        foreach(var Ground in this.Grounds.Values){Ground.Pyramid?.Dispose();}
        this.Grounds.Clear();
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
public struct TerrainGroundBegin:IWorldSystem{
    public void Update(TerrainGround Ground,ref State State)=>Ground.Begin();
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(TerrainGroundBegin))]
public struct TerrainGroundCollect:ISystem{
    public void Update(Entity Entity,in Terrain Terrain,TerrainGround Ground,ref State State){
        if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)==FixedTransformResolveStatus.Success){
            Ground.Register(Entity,in Terrain,new(World.M41,World.M42,World.M43));
        }
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(TerrainGroundCollect))]
public struct TerrainBrushCollect:ISystem{
    public void Update(Entity Entity,in TerrainBrush Brush,in Transform Transform,in Parent<Terrain> Owner,TerrainGround Ground)=>Ground.Add(Owner.Entity,Entity,in Transform,in Brush);
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(TerrainBrushCollect))]
public struct TerrainGroundEnd:IWorldSystem{
    public void Update(TerrainGround Ground,ref State State)=>Ground.End();
}
/// <summary>どのマスの当たりが要るか。</summary>
[EngineService]
public sealed class TerrainContacts{
    /// <summary>1 つの地形が同時に持つ、当たりのマスの数の上限。</summary>
    internal const int MaximumCells=512;
    internal readonly List<Logical.Vector3>Movers=[];
    internal readonly Dictionary<Entity,HashSet<TerrainCellKey>>Wanted=[];
    internal readonly HashSet<(Entity Owner,TerrainCellKey Key)>Live=[];
    /// <summary>もう使わない形と、消してよくなる段。</summary>
    internal readonly Queue<(string Asset,ulong Tick)>Retired=new();
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(PhysicsSyncBegin))]
[RunsBefore(typeof(PhysicsStep))]
public struct TerrainContactsBegin:IWorldSystem{
    public void Update(TerrainContacts Contacts,IPhysicsHost Host,ref State State){
        Contacts.Live.Clear();
        Contacts.Movers.Clear();
        // 形は、それを使うボディが物理から消えた後に片付ける。
        while(Contacts.Retired.TryPeek(out var Old)&&Old.Tick<=State.FixedTick){
            Contacts.Retired.Dequeue();
            Host.Physics.Active.MutableWorld.Shapes.Remove(Old.Asset);
        }
    }
}
/// <summary>前の段で決めた、要るマスの当たりを物理へ渡す。要らないマスは消す。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(TerrainContactsBegin))]
[RunsBefore(typeof(PhysicsStep))]
public struct TerrainCellBodySync:ISystem{
    public void Update(Entity Entity,ref TerrainCellBody Body,TerrainContacts Contacts,TerrainGround Ground,IPhysicsHost Host,ref State State){
        if(Ground.Find(Body.Owner) is not{Settings:{} Settings} Found||!State.World.TryGetComponent(Body.Owner,out TerrainCollider Collider)
            ||!Contacts.Wanted.TryGetValue(Body.Owner,out var Wanted)||!Wanted.Contains(Body.Key)||!Contacts.Live.Add((Body.Owner,Body.Key))){
            if(Body.Asset is{} Last){Contacts.Retired.Enqueue((Last,State.FixedTick+2));}
            State.World.DestroyDeferred(Entity);
            return;
        }
        var Domain=Host.Physics.Active;
        if(Body.Asset is null||Body.Version!=Found.Version){
            if(Body.Asset is{} Old){Contacts.Retired.Enqueue((Old,State.FixedTick+2));}
            var Mesh=TerrainCellMesh.Build(Settings,new(Body.Key,0),Found.Heights);
            Body.Asset=$"terrain/{Found.Version}/{Body.Key.Face}/{Body.Key.Depth}/{Body.Key.X}/{Body.Key.Y}/{Entity.Id}";
            Body.Version=Found.Version;
            Domain.MutableWorld.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(Body.Asset,Mesh.WorldPositions,Array.ConvertAll(Mesh.Indices,static Index=>checked((int)Index))));
        }
        var StableId=PhysicsDomainRuntime.ResolveStableId(Entity,State.World);
        if(Domain.TryKeepStaticMesh(Entity,StableId,Body.Asset,Collider.Layer,Collider.Material)){return;}
        Domain.ApplyBody(new PhysicsBodyDescription(Entity,StableId,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=Body.Asset,Layer=Collider.Layer,Material=Collider.Material},null,
            Logical.Vector3.Zero,LogicalQuaternion.Identity,PhysicsVelocity.Zero));
    }
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(TerrainCellBodySync))]
public struct TerrainMoversCollect:ISystem{
    public void Update(Entity Entity,in Transform Transform,in RigidBody Body,TerrainContacts Contacts,ref State State){
        if(Body.MotionType==PhysicsMotionType.Dynamic){Add(Entity,Contacts,ref State);}
    }
    public void Update(Entity Entity,in Transform Transform,in CharacterMotion Motion,TerrainContacts Contacts,ref State State)=>Add(Entity,Contacts,ref State);
    private static void Add(Entity Entity,TerrainContacts Contacts,ref State State){
        if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)==FixedTransformResolveStatus.Success){Contacts.Movers.Add(new(World.M41,World.M42,World.M43));}
    }
}
/// <summary>動く物の近くのマスを選び、まだ無いマスの Entity を作る。作った物は次の段から効くので、<see cref="TerrainCollider.Distance"/> の余裕が要る。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(TerrainMoversCollect))]
public struct TerrainColliderSelect:ISystem{
    public void Spawn(ref Transform Transform,ref TerrainCellBody Body){}
    public void Update(Entity Entity,in Transform Transform,in Terrain Terrain,in TerrainCollider Collider,ref TerrainColliderRuntime Runtime,TerrainContacts Contacts,TerrainGround Ground,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime||Ground.Find(Entity) is not{Settings:{} Settings}){return;}
        if(!Contacts.Wanted.TryGetValue(Entity,out var Wanted)){Contacts.Wanted.Add(Entity,Wanted=[]);}
        Wanted.Clear();
        var Distance=float.IsFinite(Collider.Distance)?MathF.Max(Collider.Distance,0.5f):24f;
        foreach(var Mover in Contacts.Movers){Select(Settings,Mover,Distance,Wanted);}
        foreach(var Key in Wanted){
            if(Contacts.Live.Contains((Entity,Key))){continue;}
            State.World.CreateDeferred(new Transform{Frame=Transform.Frame},new TerrainCellBody{Owner=Entity,Key=Key});
        }
        Runtime.Cells=Wanted.Count;
    }
    /// <summary>四分木を上からたどり、動く物に近いマスだけを、いちばん深い段まで分ける。</summary>
    internal static void Select(TerrainSettings Settings,Logical.Vector3 Mover,float Distance,HashSet<TerrainCellKey>Wanted){
        var Stack=new Stack<TerrainCellKey>();
        for(var Face=0;Face<Settings.FaceCount;Face++){Stack.Push(new(Face,0,0,0));}
        while(Stack.TryPop(out var Key)&&Wanted.Count<TerrainContacts.MaximumCells){
            var Span=(long)Settings.GridQuads<<(Settings.MaximumDepth-Key.Depth);
            var Center=TerrainCells.SurfacePoint(Settings,Key.Face,Key.X*Span+Span/2,Key.Y*Span+Span/2,0f);
            if(!(Mover-Center).TryToSingle(out Vector3 Offset)){continue;}
            var Half=TerrainCells.EdgeLengthMeters(Settings,Key.Depth)*0.5f;
            if(Settings.Shape==TerrainShape.Planar){
                if(MathF.Abs(Offset.X)>Half+Distance||MathF.Abs(Offset.Z)>Half+Distance||MathF.Abs(Offset.Y)>Settings.HeightRangeMeters+Distance){continue;}
            }else if(Offset.Length()>Half*1.5f+Distance+Settings.HeightRangeMeters){
                continue;
            }
            if(Key.Depth==Settings.MaximumDepth){
                Wanted.Add(Key);
                continue;
            }
            for(var Index=0;Index<4;Index++){Stack.Push(new(Key.Face,Key.Depth+1,Key.X*2+(Index&1),Key.Y*2+(Index>>1)));}
        }
    }
}
