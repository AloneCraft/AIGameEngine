using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace ColliderSyncProbe;
/// <summary>試験で作る部品の組み合わせを宣言する。</summary>
internal struct ProbeEntities:ISystem {
    public void Spawn(ref Transform Transform){}
    public void Spawn(ref Transform Transform,ref Parent Parent){}
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref StaticMeshCollider Collider){}
    public void Spawn(ref Transform Transform,ref StaticMesh Mesh,ref StaticMeshCollider Collider){}
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref StaticMeshCollider Collider,ref Parent Parent){}
    public void Spawn(ref Transform Transform,ref PlacedMeshes Mesh,ref StaticMeshCollider Collider){}
}
/// <summary>
/// 動かない当たり判定が、変わったときに必ず更新されることを確かめる。変わっていない物の登録は省かれるので、置き方を変える前に必ず 1 ティック以上そのまま動かす。
/// 1 辺 1m の箱を使い、真上からの光線が当たる高さで、位置、向き、大きさ、形を見分ける。
/// </summary>
internal static class Probe {
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);
    /// <summary>箱の角の近く。丸い形には当たらない。</summary>
    private static readonly LogicalScalar Corner=LogicalScalar.FromRatio(45,100);
    private static readonly LogicalScalar Tolerance=LogicalScalar.FromRatio(1,1000);
    private static readonly string EventHash=new('0',64);
    private static int Checks;
    private static int Main(){
        Run("移動、回転、拡大",Placement);
        Run("形、層、素材",Shape);
        Run("モデルのファイル",Model);
        Run("並べた形",Placed);
        Run("追加、削除",Lifetime);
        Run("有効、無効",Enabled);
        Run("親",Hierarchy);
        Run("保存からの復元",Restore);
        Run("区画の外の復元",OutsideCells);
        Run("物理への命令",Commanded);
        Console.WriteLine($"PROBE collider sync ok {Checks}");
        return 0;
    }
    private static void Run(string Name,Action<Session> Body){
        using Session Session=new(Name);
        Body(Session);
    }
    private static void Placement(Session Session){
        var Box=Session.Box(At(0,0,0));
        Session.Box(At(20,0,0));
        Session.Settle();
        Session.Top(0,0,Half);
        Session.Set(Box,At(5,2,0));
        Session.Top(5,0,2+Half);
        Session.Miss(0,0);
        // U 軸まわりに 45 度に近い回転（3:4:5 の半角）。角が外へ出て、元の角の場所には何もない。
        Session.Top(5+Corner,Corner,2+Half);
        Session.Set(Box,At(5,2,0) with { Rotation=new LogicalQuaternion(0,LogicalScalar.FromRatio(5,13),0,LogicalScalar.FromRatio(12,13)) });
        Session.Miss(5+Corner,Corner);
        Session.Top(5+LogicalScalar.FromRatio(65,100),0,2+Half);
        Session.Set(Box,At(5,2,0) with { Scale=new(4,6,1) });
        Session.Top(5+LogicalScalar.FromRatio(19,10),0,5);
        Session.Set(Box,At(0,0,0));
        Session.Top(0,0,Half);
        Session.Miss(5,0);
        Session.Top(20,0,Half);
        Session.Bodies(2);
    }
    private static void Shape(Session Session){
        var Box=Session.Box(At(0,0,0));
        Session.Settle();
        Session.Top(Corner,Corner,Half);
        Assert(Session.World.TrySetComponent(Box,new PrimitiveMesh { Type=PrimitiveType.Sphere }),"形を変えられない");
        Session.Miss(Corner,Corner);
        Session.Top(0,0,Half);
        Assert(Session.World.TrySetComponent(Box,new PrimitiveMesh { Type=PrimitiveType.Box }),"形を戻せない");
        Session.Top(Corner,Corner,Half);
        Assert(Session.World.TrySetComponent(Box,new StaticMeshCollider { Layer=new PhysicsLayer(3) }),"層を変えられない");
        Session.Settle();
        Session.Layers=PhysicsLayerMask.FromLayer(0);
        Session.Miss(0,0);
        Session.Layers=PhysicsLayerMask.FromLayer(3);
        Session.Top(0,0,Half);
        var Slippery=new PhysicsMaterial { Friction=LogicalScalar.Zero,Restitution=Half };
        Assert(Session.World.TrySetComponent(Box,new StaticMeshCollider { Layer=new PhysicsLayer(3),Material=Slippery }),"素材を変えられない");
        Session.Settle();
        Assert(Session.Physics.TryGetMaterial(Box,out var Material)&&Material.Friction==Slippery.Friction&&Material.Restitution==Slippery.Restitution,"素材が変わらない");
    }
    private static void Model(Session Session){
        // Low.glb は 1 辺 1m の箱、High.glb は高さだけ 3m の箱。
        const string Low="Assets/Low.glb",High="Assets/High.glb";
        var Tall=1+Half;
        var Box=Session.World.Create(At(0,0,0),new StaticMesh { AssetPath=Low },new StaticMeshCollider());
        Session.Settle();
        Session.Top(0,0,Half);
        Assert(Session.World.TrySetComponent(Box,new StaticMesh { AssetPath=High }),"モデルを差し替えられない");
        Session.Top(0,0,Tall);
        Assert(Session.World.TrySetComponent(Box,new StaticMesh { AssetPath=Low }),"モデルを戻せない");
        Session.Top(0,0,Half);
        // 当たり判定だけに別のモデルを使う指定。
        Assert(Session.World.TrySetComponent(Box,new StaticMeshCollider { CollisionMeshPath=High }),"当たり判定のモデルを変えられない");
        Session.Top(0,0,Tall);
        Assert(Session.World.TrySetComponent(Box,new StaticMeshCollider()),"当たり判定のモデルを戻せない");
        Session.Top(0,0,Half);
        Session.Bodies(1);
    }
    private static void Placed(Session Session){
        // Two.cgeplaces は 2 つ。R=-3 はそのまま、R=4 は高さだけ 3 倍。Low.collision.json は、上の面だけ高さ 1m に上げた箱。
        const string Low="Assets/Low.glb",Two="Assets/Two.cgeplaces";
        var Box=Session.World.Create(At(0,0,0),new PlacedMeshes { AssetPath=Low,PlacementsPath=Two },new StaticMeshCollider());
        Session.Settle();
        Session.Top(-3,0,Half);
        Session.Top(4,0,1+Half);
        Session.Miss(0,0);
        Session.Set(Box,At(10,2,0));
        Session.Top(7,0,2+Half);
        Session.Miss(-3,0);
        // 当たりだけに、凸の形を使う指定。
        Assert(Session.World.TrySetComponent(Box,new StaticMeshCollider { CollisionMeshPath="Assets/Low.collision.json" }),"当たりの形を変えられない");
        Session.Top(7,0,3);
        Session.Top(14,0,5);
        Session.Bodies(1);
    }
    private static void Lifetime(Session Session){
        var First=Session.Box(At(0,0,0));
        Session.Settle();
        Session.Top(0,0,Half);
        Session.World.Destroy(First);
        Session.Miss(0,0);
        Session.Bodies(0);
        // 同じ番号の場所を使い回す、別の物。前の物の登録を引き継がない。
        var Second=Session.Box(At(3,0,0));
        Assert(Second.Index==First.Index&&Second!=First,"番号が使い回されていない");
        Session.Top(3,0,Half);
        Session.Miss(0,0);
        // 同じ場所に同じ形で作り直しても、新しい物として登録する。
        Session.World.Destroy(Second);
        var Third=Session.Box(At(3,0,0));
        Session.Top(3,0,Half);
        Assert(Session.Body(Third).Entity==Third,"前の物の登録が残っている");
        Session.Bodies(1);
    }
    private static void Enabled(Session Session){
        var Box=Session.Box(At(0,0,0));
        Session.Settle();
        for(var Turn=0;Turn<2;Turn++){
            Session.World.SetComponentEnabled(Box,EcsComponentType.StaticMeshCollider,false);
            Session.Miss(0,0);
            Session.World.SetComponentEnabled(Box,EcsComponentType.StaticMeshCollider,true);
            Session.Top(0,0,Half);
            Session.World.SetEntityEnabled(Box,false);
            Session.Miss(0,0);
            // 無効の間に動かした分も、有効に戻したときに効く。
            Assert(Session.World.TrySetComponent(Box,At(Turn+1,0,0)),"動かせない");
            Session.World.SetEntityEnabled(Box,true);
            Session.Top(Turn+1,0,Half);
            Session.Set(Box,At(0,0,0));
            Session.Top(0,0,Half);
        }
    }
    private static void Hierarchy(Session Session){
        var Grand=Session.World.Create(At(0,0,0));
        var Left=Session.World.Create(At(-10,0,0),new Parent { Value=Grand });
        var Right=Session.World.Create(At(10,0,0),new Parent { Value=Grand });
        var Box=Session.World.Create(At(1,0,0),new PrimitiveMesh { Type=PrimitiveType.Box },new StaticMeshCollider(),new Parent { Value=Left });
        Session.Settle();
        Session.Top(-9,0,Half);
        // 親と、その親を動かす。
        Session.Set(Left,At(-20,0,0));
        Session.Top(-19,0,Half);
        Session.Miss(-9,0);
        Session.Set(Grand,At(0,4,0));
        Session.Top(-19,0,4+Half);
        // 別の親へ付け替える。
        Assert(Session.World.TrySetComponent(Box,new Parent { Value=Right }),"親を変えられない");
        Session.Top(11,0,4+Half);
        Session.Miss(-19,0);
        // 途中の親を付け替える。
        var Far=Session.World.Create(At(100,0,0));
        Assert(Session.World.TrySetComponent(Right,new Parent { Value=Far }),"途中の親を変えられない");
        Session.Top(111,0,Half);
        Session.Miss(11,0);
    }
    private static void Restore(Session Session){
        WorldCellId Cell=new(StableId.New());
        var Box=Session.World.AttachToCell(Cell,new PersistentEntityId(StableId.New()),Session.Box(At(0,0,0)));
        Session.Settle();
        Session.Top(0,0,Half);
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        Session.Set(Box,At(7,0,0));
        Session.Top(7,0,Half);
        Session.Restore(Saved);
        Session.Top(0,0,Half);
        Session.Miss(7,0);
        // 無効にした状態と、無効だった状態の復元。
        Session.World.SetComponentEnabled(Box,EcsComponentType.StaticMeshCollider,false);
        Session.Miss(0,0);
        var Disabled=Session.World.CaptureSnapshot(2,EventHash);
        Session.Restore(Saved);
        Session.Top(0,0,Half);
        Session.Restore(Disabled);
        Session.Miss(0,0);
        // 保存した後に作った物は、復元で消える。
        Session.Restore(Saved);
        Session.World.AttachToCell(Cell,new PersistentEntityId(StableId.New()),Session.Box(At(3,0,0)));
        Session.Top(3,0,Half);
        Session.Restore(Saved);
        Session.Miss(3,0);
        Session.Top(0,0,Half);
        Session.Bodies(1);
    }
    private static void OutsideCells(Session Session){
        var Parent=Session.World.Create(At(5,0,0));
        var Box=Session.World.Create(At(1,0,0),new PrimitiveMesh { Type=PrimitiveType.Box },new StaticMeshCollider(),new Parent { Value=Parent });
        var Gone=Session.Box(At(20,0,0));
        Session.Settle();
        Session.Top(6,0,Half);
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        // 同じ世界を巻き戻す。
        Session.Set(Parent,At(9,0,0));
        Session.World.Destroy(Gone);
        Session.Top(10,0,Half);
        Session.Miss(20,0);
        Session.Restore(Saved);
        Session.Top(6,0,Half);
        Session.Miss(10,0);
        Session.Top(20,0,Half);
        Session.Bodies(2);
        // 別に起動した世界へ読み直す。
        using var Other=new Session("別の世界");
        Other.Box(At(-7,0,0));
        Other.Settle();
        Other.Top(-7,0,Half);
        Other.Restore(Saved);
        Other.Miss(-7,0);
        Other.Top(6,0,Half);
        Other.Top(20,0,Half);
        Other.Bodies(2);
        // 読み直した親が、本当に親として働く。
        Other.Set(Parent,At(30,0,0));
        Other.Top(31,0,Half);
    }
    private static void Commanded(Session Session){
        // 動かない物の置き方の持ち主は ECS なので、物理への命令では動かない。
        var Box=Session.Box(At(0,0,0));
        Session.Settle();
        Session.Host.Physics.Commands(ReferenceFrameId.Root).Teleport(Session.Tick,1,0,Box,new(0,9,0),LogicalQuaternion.Identity);
        Session.Settle();
        Session.Settle();
        Session.Top(0,0,Half);
        Assert(Session.Body(Box).Position==Logical.Vector3.Zero,"ずれたまま残っている");
    }
    private static Transform At(LogicalScalar Right,LogicalScalar Up,LogicalScalar Forward)=>new(){ Position=new(Right,Up,Forward) };
    private static void Assert(bool Condition,string Message){
        Checks++;
        if(!Condition){ throw new InvalidOperationException(Message); }
    }
    /// <summary>1 つの世界。生成したループで 1 ティックずつ進める。</summary>
    private sealed class Session:IDisposable {
        internal readonly EngineHost Host=new();
        private readonly string Name;
        private readonly List<PhysicsRayHit> Hits=[];
        private State State;
        private GeneratedSystemSet Systems;
        internal Session(string Name){
            this.Name=Name;
            this.State=this.Host.CreateState();
            this.State.Enabled=true;
            this.State.ExecutionMode=EngineExecutionMode.Runtime;
        }
        internal PhysicsLayerMask Layers=PhysicsLayerMask.All;
        internal DeterministicPhysicsWorld Physics=>(DeterministicPhysicsWorld)this.Host.Physics.World(ReferenceFrameId.Root);
        internal ref World World=>ref this.Host.World;
        internal ulong Tick=>this.State.FixedTick;
        internal Entity Box(Transform Transform)=>this.World.Create(Transform,new PrimitiveMesh { Type=PrimitiveType.Box },new StaticMeshCollider());
        internal void Set(Entity Entity,Transform Transform)=>Assert(this.World.TrySetComponent(Entity,Transform),this.Name+"：動かせない");
        /// <summary>変えた直後の 1 ティックと、何も変えない 2 ティックを進める。</summary>
        internal void Settle(){
            for(var Index=0;Index<3;Index++){ GeneratedGameLoop.RunBakeTick(ref this.State,ref this.Systems,this.Host); }
        }
        internal void Restore(byte[] Saved){
            var Result=this.World.RestoreSnapshot(Saved);
            Assert(Result.Succeeded,this.Name+"："+Result.Error);
        }
        internal PhysicsBodyState Body(Entity Entity){
            Assert(this.Physics.TryGetBodyState(Entity,out var Body),this.Name+"：登録がない");
            return Body;
        }
        internal void Bodies(int Count){
            Assert(this.Physics.BodyCount==Count,$"{this.Name}：登録が {Count} 個のはずが {this.Physics.BodyCount} 個");
        }
        /// <summary>1 ティック進めた時点と、そのまま進めた後の両方で、真上からの光線が当たる高さを確かめる。</summary>
        internal void Top(LogicalScalar Right,LogicalScalar Forward,LogicalScalar Height)=>this.Expect(Right,Forward,Height);
        internal void Miss(LogicalScalar Right,LogicalScalar Forward)=>this.Expect(Right,Forward,null);
        private void Expect(LogicalScalar Right,LogicalScalar Forward,LogicalScalar? Height){
            for(var Index=0;Index<3;Index++){
                GeneratedGameLoop.RunBakeTick(ref this.State,ref this.Systems,this.Host);
                this.Hits.Clear();
                _=this.Physics.Raycast(new PhysicsRay(new(Right,50,Forward),new(0,-1,0),100),this.Layers,this.Hits);
                LogicalScalar? Found=null;
                foreach(var Hit in this.Hits){
                    if(Found is null||Hit.Point.U>Found){ Found=Hit.Point.U; }
                }
                var Matches=Found is null&&Height is null;
                if(Found is { } Actual&&Height is { } Expected){ Matches=Actual-Expected<Tolerance&&Expected-Actual<Tolerance; }
                Assert(Matches,$"{this.Name}：({Right},{Forward}) の {Index+1} ティック後。高さ {Height?.ToString()??"なし"} のはずが {Found?.ToString()??"なし"}");
            }
        }
        public void Dispose(){
            GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems,this.Host);
            this.Host.Dispose();
        }
    }
}
