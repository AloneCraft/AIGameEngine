using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Numerics.World;
using AIGameEngine.Numerics.World.Terrain;
namespace AIGameEngine.Runtime.Physics;
/// <summary>一つの参照枠で、掃引範囲に対応する地形セルの物理登録を管理する。</summary>
public sealed class PhysicsTerrainRegion:IDisposable{
    private readonly record struct RegisteredCell(Entity Entity,string?OwnedAsset);
    private readonly PhysicsDomainRegistry Registry;
    internal readonly ReferenceFrameId Frame;
    private readonly TerrainSettings Settings;
    private readonly ITerrainHeightField Heights;
    private readonly string AssetPrefix;
    private readonly Func<TerrainCellKey,Entity>EntityForCell;
    private readonly PhysicsMaterial Material;
    private readonly(ReferenceFrameId Frame,Entity Body)?Receiver;
    private readonly TerrainCell[]Selection;
    private readonly TerrainCells.CollisionBoundsCache?BoundsCache;
    private readonly Dictionary<TerrainCellKey,RegisteredCell>Active=[];
    private readonly Dictionary<TerrainCellKey,RegisteredCell>Pending=[];
    private readonly HashSet<TerrainCellKey>Wanted=[];
    private readonly List<TerrainCell>OrderedSelection=[];
    private readonly List<TerrainCellKey>Retired=[];
    private readonly HashSet<string>ReleasedShapes=new(StringComparer.Ordinal);
    private(Func<ReferenceFrameSnapshot>ReadFrames,Func<ReadOnlyMemory<Entity>>ReadBodies,LogicalScalar Padding)?FixedStep;
    private bool Disposed;
    /// <summary>セルの Entity ID とアセット接頭辞をこの領域用に予約する。レジストリより先に破棄する。</summary>
    public PhysicsTerrainRegion(PhysicsDomainRegistry Registry,ReferenceFrameId Frame,TerrainSettings Settings,
        ITerrainHeightField Heights,string AssetPrefix,Func<TerrainCellKey,Entity>EntityForCell,
        int Capacity,PhysicsMaterial Material,(ReferenceFrameId Frame,Entity Body)?Receiver=null){
        ArgumentNullException.ThrowIfNull(Registry);
        ArgumentNullException.ThrowIfNull(Settings);
        ArgumentNullException.ThrowIfNull(Heights);
        ArgumentException.ThrowIfNullOrWhiteSpace(AssetPrefix);
        ArgumentNullException.ThrowIfNull(EntityForCell);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Capacity);
        if(!Frame.IsValid){throw new ArgumentException("A valid terrain frame is required.",nameof(Frame));}
        this.Registry=Registry;
        this.Frame=Frame;
        this.Settings=Settings;
        this.Heights=Heights;
        this.AssetPrefix=AssetPrefix;
        this.EntityForCell=EntityForCell;
        this.Material=Material;
        this.Receiver=Receiver;
        this.Selection=new TerrainCell[Capacity];
        if(Settings.Shape==TerrainShape.Sphere){
            this.BoundsCache=new(Settings,Math.Clamp(Capacity,16,256)*4);
        }
    }
    public int ActiveCellCount=>this.Active.Count;
    public(ulong Tick,PhysicsUpdateStatus Status)?LastFixedStepSynchronization{get;private set;}
    internal ReferenceFrameSnapshot?ReactionFrames{get;private set;}
    /// <summary>実行中の固定ティックで、物理積分の前にセルを事前同期する。失敗時は前回登録を使い、結果を公開する。</summary>
    public void AttachToFixedStep(Func<ReferenceFrameSnapshot>ReadFrames,Func<ReadOnlyMemory<Entity>>ReadBodies,LogicalScalar Padding=default){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(ReadFrames);
        ArgumentNullException.ThrowIfNull(ReadBodies);
        if(Padding<LogicalScalar.Zero){throw new ArgumentOutOfRangeException(nameof(Padding));}
        this.Registry.RegisterFixedStepTerrain(this);
        this.FixedStep=(ReadFrames,ReadBodies,Padding);
    }
    /// <summary>固定ティックによる同期を止める。登録済みセルは手動同期か破棄まで保持する。</summary>
    public void DetachFromFixedStep(){
        if(!this.FixedStep.HasValue){return;}
        this.FixedStep=null;
        this.Registry.UnregisterFixedStepTerrain(this);
    }
    internal void SynchronizeFixedStep(ulong Tick,LogicalScalar Duration){
        if(this.FixedStep is not{}Binding){return;}
        var Status=this.SynchronizeForBodiesAtTick(Binding.ReadFrames(),Binding.ReadBodies().Span,Tick,Duration,Binding.Padding);
        this.LastFixedStepSynchronization=(Tick,Status);
    }
    /// <summary>同じ参照枠の動的剛体を予測する。予約コマンドや反発による追加移動は余裕幅で指定する。</summary>
    public PhysicsUpdateStatus SynchronizeForBody(ReferenceFrameSnapshot Frames,Entity Body,
        LogicalScalar Duration,LogicalScalar Padding=default)=>
        this.SynchronizeForBodies(Frames,[Body],Duration,Padding);
    /// <summary>指定したティックのテレポート、力、力積、速度設定を含めて剛体の移動を予測する。</summary>
    public PhysicsUpdateStatus SynchronizeForBodyAtTick(ReferenceFrameSnapshot Frames,Entity Body,ulong Tick,
        LogicalScalar Duration,LogicalScalar Padding=default)=>
        this.SynchronizeForBodiesAtTick(Frames,[Body],Tick,Duration,Padding);
    /// <summary>同じ参照枠の剛体に必要なセルを一括で同期する。空の入力は登録をすべて外す。</summary>
    public PhysicsUpdateStatus SynchronizeForBodies(ReferenceFrameSnapshot Frames,ReadOnlySpan<Entity>Bodies,
        LogicalScalar Duration,LogicalScalar Padding=default)=>
        this.SynchronizeForBodies(Frames,Bodies,Duration,Padding,null);
    /// <summary>指定したティックのテレポート、力、力積、速度設定を含め、必要なセルを一括で同期する。</summary>
    public PhysicsUpdateStatus SynchronizeForBodiesAtTick(ReferenceFrameSnapshot Frames,ReadOnlySpan<Entity>Bodies,ulong Tick,
        LogicalScalar Duration,LogicalScalar Padding=default)=>
        this.SynchronizeForBodies(Frames,Bodies,Duration,Padding,Tick);
    private PhysicsUpdateStatus SynchronizeForBodies(ReferenceFrameSnapshot Frames,ReadOnlySpan<Entity>Bodies,
        LogicalScalar Duration,LogicalScalar Padding,ulong?CommandTick){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(Frames);
        if(!Frames.Contains(this.Frame)||Duration<=LogicalScalar.Zero||Padding<LogicalScalar.Zero){
            return PhysicsUpdateStatus.InvalidInput;
        }
        this.RefreshReactionFrames(Frames);
        FrameDynamics?Snapshot;
        if(Frames.TryGetFrameDynamics(this.Frame,out var Dynamics)){
            Snapshot=Dynamics;
        }else{
            Snapshot=null;
        }
        var Domain=this.Registry.Get(this.Frame);
        var World=Domain.MutableWorld;
        ILookup<Entity,PhysicsCommand>?Commands;
        if(CommandTick is{}Tick&&Bodies.Length>0){
            Commands=World.Commands.Pending.Where(Entry=>Entry.TargetTick==Tick
                &&Entry.Payload.Type is PhysicsCommandType.Force or PhysicsCommandType.ForceAtPoint
                    or PhysicsCommandType.Impulse or PhysicsCommandType.SetVelocity or PhysicsCommandType.Teleport)
                .ToLookup(Entry=>Entry.Payload.Entity,Entry=>Entry.Payload);
        }else{
            Commands=null;
        }
        try{
            foreach(var Body in Bodies){
                var Status=World.PredictTerrainSweep(Body,Duration,Padding,out var Sweep,Snapshot,Commands?[Body]);
                if(Status!=PhysicsUpdateStatus.Success){return Status;}
                if(!this.Select(Sweep.Min,Sweep.Max)){return PhysicsUpdateStatus.CapacityExceeded;}
            }
            if(Bodies.Length>1){
                // 入力順に依存せず、地形の四分木と同じ順序でセルを登録する。
                this.OrderedSelection.Sort(static(A,B)=>{
                    var Face=A.Key.Face.CompareTo(B.Key.Face);
                    if(Face!=0){return Face;}
                    var DifferentX=A.Key.X^B.Key.X;
                    var DifferentY=A.Key.Y^B.Key.Y;
                    if(System.Numerics.BitOperations.LeadingZeroCount((uint)DifferentX)<System.Numerics.BitOperations.LeadingZeroCount((uint)DifferentY)){
                        return A.Key.X.CompareTo(B.Key.X);
                    }else{
                        return A.Key.Y.CompareTo(B.Key.Y);
                    }
                });
            }
            return this.ApplySelection(Frames,Domain);
        }finally{
            this.Wanted.Clear();
            this.OrderedSelection.Clear();
        }
    }
    /// <summary>新規セルを先に同期し、全件が成功した時点で範囲外のセルを外す。</summary>
    public PhysicsUpdateStatus Synchronize(ReferenceFrameSnapshot Frames,Logical.Vector3 Minimum,Logical.Vector3 Maximum){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(Frames);
        if(!Frames.Contains(this.Frame)){return PhysicsUpdateStatus.InvalidInput;}
        this.RefreshReactionFrames(Frames);
        try{
            if(this.Select(Minimum,Maximum)){
                return this.ApplySelection(Frames,this.Registry.Get(this.Frame));
            }else{
                return PhysicsUpdateStatus.CapacityExceeded;
            }
        }finally{
            this.Wanted.Clear();
            this.OrderedSelection.Clear();
        }
    }
    private void RefreshReactionFrames(ReferenceFrameSnapshot Frames){
        // セルの選択が容量を超えても、既存セルが受けた力積は現在の軸で変換する。
        if(this.Receiver is{}Owner&&this.Registry.CanRouteTerrainReaction(Frames,this.Frame,Owner.Frame,Owner.Body)){
            this.ReactionFrames=Frames;
        }
    }
    private bool Select(Logical.Vector3 Minimum,Logical.Vector3 Maximum){
        bool Found;
        int Count;
        if(this.BoundsCache is{}Cache){
            Found=Cache.TrySelect(Minimum,Maximum,this.Selection,out Count);
        }else{
            Found=TerrainCells.TrySelectCollisionCells(this.Settings,Minimum,Maximum,this.Selection,out Count);
        }
        if(!Found){return false;}
        foreach(var Cell in this.Selection.AsSpan(0,Count)){
            if(this.Wanted.Add(Cell.Key)){
                if(this.OrderedSelection.Count==this.Selection.Length){return false;}
                this.OrderedSelection.Add(Cell);
            }
        }
        return true;
    }
    private PhysicsUpdateStatus ApplySelection(ReferenceFrameSnapshot Frames,PhysicsDomainRuntime Domain){
        var World=Domain.MutableWorld;
        try{
            foreach(var Cell in this.OrderedSelection){
                if(this.Active.ContainsKey(Cell.Key)){continue;}
                var Entity=this.EntityForCell(Cell.Key);
                if(Entity.Id<=0||Domain.IsManagedTerrain(Entity)||World.TryGetBodyState(Entity,out _)){
                    return PhysicsUpdateStatus.InvalidInput;
                }
                var Key=Cell.Key;
                var AssetId=FormattableString.Invariant($"{this.AssetPrefix}/{Key.Face}/{Key.Depth}/{Key.X}/{Key.Y}");
                var OwnsShape=!World.Shapes.TryGet(AssetId,out _);
                var Mesh=TerrainCellMesh.Build(this.Settings,Cell,this.Heights);
                var Body=PhysicsBodyDescription.CreateStaticTerrainCell(Entity,AssetId,Mesh,World.Shapes);
                var Collider=Body.Collider;
                Collider.Material=this.Material;
                Body=Body with{Collider=Collider};
                var Registered=false;
                try{
                    PhysicsUpdateStatus Status;
                    if(this.Receiver is{}Owner){
                        Status=this.Registry.SynchronizeMovingTerrainCell(this.Frame,Body,Frames,this.Frame,Owner.Frame,Owner.Body,this);
                    }else{
                        Status=this.Registry.SynchronizeTerrainCell(this.Frame,Body,Frames,this.Frame);
                    }
                    if(Status!=PhysicsUpdateStatus.Success){return Status;}
                    Registered=true;
                    string?選んだ値;
                    if(OwnsShape){
                        選んだ値=AssetId;
                    }else{
                        選んだ値=null;
                    }
                    this.Pending.Add(Key,new(Entity,選んだ値));
                }finally{
                    if(!Registered&&OwnsShape){this.ReleasedShapes.Add(AssetId);}
                }
            }
            foreach(var Key in this.Active.Keys){
                if(!this.Wanted.Contains(Key)){this.Retired.Add(Key);}
            }
            foreach(var Key in this.Retired){
                this.Remove(this.Active[Key]);
                this.Active.Remove(Key);
            }
            foreach(var Entry in this.Pending){this.Active.Add(Entry.Key,Entry.Value);}
            this.Pending.Clear();
            return PhysicsUpdateStatus.Success;
        }finally{
            foreach(var Cell in this.Pending.Values){this.Remove(Cell);}
            World.ReleaseUnusedTerrainShapes(this.ReleasedShapes);
            this.ReleasedShapes.Clear();
            this.Pending.Clear();
            this.Retired.Clear();
        }
    }
    private void Remove(in RegisteredCell Cell){
        this.Registry.RemoveTerrainCell(this.Frame,Cell.Entity);
        if(Cell.OwnedAsset is{}Id){this.ReleasedShapes.Add(Id);}
    }
    public void Dispose(){
        if(this.Disposed){return;}
        this.DetachFromFixedStep();
        if(this.Active.Count>0){
            var World=this.Registry.Get(this.Frame).MutableWorld;
            foreach(var Cell in this.Active.Values){this.Remove(Cell);}
            World.ReleaseUnusedTerrainShapes(this.ReleasedShapes);
            this.ReleasedShapes.Clear();
            this.Active.Clear();
        }
        this.Disposed=true;
    }
}
