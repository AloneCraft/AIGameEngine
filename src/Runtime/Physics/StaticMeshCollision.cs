using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Runtime.Windows;
using EcsWorld=CSharpGameEngine.Entities.World;
namespace CSharpGameEngine.Runtime.Physics;
/// <summary>
/// <see cref="StaticMesh"/> または <see cref="PrimitiveMesh"/> ノードの三角形メッシュを使って衝突させる（ADR-0067）。<see cref="CollisionMeshPath"/> を指定すると、衝突用に書き出した別のメッシュを使う。
/// 三角形はアセットとワールド配置ごとに一度調理し、ノードのワールド変換全体（スケールを含む）を反映して、静的三角形メッシュのボディとして登録する。同じ Entity に
/// <see cref="Collider"/> を併用しないこと。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,22)]
public struct StaticMeshCollider() {
    /// <summary>衝突とレイ照会に使うモデルのアセットパス。空なら同じノードの描画モデルを使う。</summary>
    public string CollisionMeshPath=string.Empty;
    public PhysicsLayer Layer;
    /// <summary>表面の摩擦と反発（UE のメッシュ物理マテリアル、ADR-0078/M0109）。車両のタイヤは走行中の面の摩擦を読む。</summary>
    public PhysicsMaterial Material=new();
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
[ExecuteInEditor(Realtime=true)]
[RunsAfter(typeof(PhysicsBodySync))]
internal struct StaticMeshColliderSync:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref StaticMesh Mesh,ref StaticMeshCollider MeshCollider,IPhysicsHost Host,ref State State)=>
        Sync(Entity,Transform,Mesh.AssetPath,MeshCollider,Host,ref State);
    public void Update(Entity Entity,ref Transform Transform,ref PrimitiveMesh Mesh,ref StaticMeshCollider MeshCollider,IPhysicsHost Host,ref State State)=>
        Sync(Entity,Transform,StaticMeshCollisionCooker.PrimitivePath(Mesh.Type),MeshCollider,Host,ref State);
    private static void Sync(Entity Entity,in Transform Transform,string MeshPath,in StaticMeshCollider MeshCollider,IPhysicsHost Host,ref State State){
        if(!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)){
            Host.Physics.Active.ReportSyncFailure(Entity,PhysicsFaultType.ReferenceFrameMismatch);
            return;
        }
        if(State.World.TryGetComponent(Entity,out Collider _)){
            Domain.ReportSyncFailure(Entity,PhysicsFaultType.InvalidShape);
            return;
        }
        var CollisionPath=string.IsNullOrEmpty(MeshCollider.CollisionMeshPath)?MeshPath:MeshCollider.CollisionMeshPath;
        PhysicsFaultType? Failure=Domain.StaticMeshPlacements.Resolve(Entity,State.World,Domain.Frame,CollisionPath,
            Domain.StaticMeshes,Domain.MutableWorld.Shapes,out string Id);
        if(Failure is { } Fault){
            Domain.ReportSyncFailure(Entity,Fault);
            return;
        }
        ulong StableId=PhysicsDomainRuntime.ResolveStableId(Entity,State.World);
        if(Domain.TryKeepStaticMesh(Entity,StableId,Id,MeshCollider.Layer,MeshCollider.Material)){ return; }
        Domain.ApplyBody(new PhysicsBodyDescription(
            Entity,StableId,
            new Collider { Shape=ColliderShape.StaticTriangleMesh,Asset=Id,Layer=MeshCollider.Layer,Material=MeshCollider.Material },null,
            Logical.Vector3.Zero,LogicalQuaternion.Identity,PhysicsVelocity.Zero));
    }
}

/// <summary>前回成功したメッシュの配置を、同じ Entity と祖先の値が続く間だけ再利用する。</summary>
internal sealed class StaticMeshColliderPlacements {
    private readonly record struct Node(Entity Entity,Entity? Parent,Transform Transform,bool HasTransform) {
        internal bool Matches(EcsWorld World){
            return RuntimeWorldTransform.TryGetLocalTransform(this.Entity,World,out Transform Current,out bool HasTransform)
                &&this.HasTransform==HasTransform&&this.Transform.Frame==Current.Frame
                &&this.Transform.Position==Current.Position&&this.Transform.Rotation==Current.Rotation
                &&this.Transform.Scale==Current.Scale&&this.Parent==ReadParent(this.Entity,World);
        }
    }

    private sealed record Placement(string AssetPath,string Id,Node[] Nodes);
    private readonly Dictionary<Entity,Placement> ByEntity=[];

    internal PhysicsFaultType? Resolve(Entity Entity,EcsWorld EcsWorld,ReferenceFrameId Frame,string AssetPath,StaticMeshCollisionCooker Cooker,
        PhysicsShapeCatalog Shapes,out string Id){
        if(this.ByEntity.TryGetValue(Entity,out var Previous)&&Previous.AssetPath==AssetPath){
            bool Unchanged=true;
            foreach(var Node in Previous.Nodes){
                if(!Node.Matches(EcsWorld)){ Unchanged=false;break; }
            }
            if(Unchanged&&Shapes.TryGet(Previous.Id,out _)){ Id=Previous.Id;return null; }
        }
        if(RuntimeWorldTransform.TryResolveWorld(Entity,EcsWorld,out FixedAffineTransform World,out var ResolvedFrame)!=FixedTransformResolveStatus.Success){
            Id=string.Empty;
            return PhysicsFaultType.InvalidHierarchy;
        }
        if(ResolvedFrame!=Frame){
            Id=string.Empty;
            return PhysicsFaultType.ReferenceFrameMismatch;
        }
        if(!Cooker.TryEnsure(Shapes,AssetPath,World.Logical,out Id,out _)){ return PhysicsFaultType.InvalidShape; }

        // 成功した親チェーンを記録する。入力はこの同期処理中には変更されない。
        List<Node> Nodes=[];
        for(Entity? Current=Entity;Current is { } NodeEntity;){
            RuntimeWorldTransform.TryGetLocalTransform(NodeEntity,EcsWorld,out var Local,out bool HasTransform);
            Current=ReadParent(NodeEntity,EcsWorld);
            Nodes.Add(new(NodeEntity,Current,Local,HasTransform));
        }
        this.ByEntity[Entity]=new(AssetPath,Id,Nodes.ToArray());
        return null;
    }

    internal void Remove(Entity Entity)=>this.ByEntity.Remove(Entity);
    internal void Clear()=>this.ByEntity.Clear();

    private static Entity? ReadParent(Entity Entity,EcsWorld EcsWorld)=>
        EcsWorld.TryGetComponent(Entity,out Parent Parent)?Parent.Value:null;
}
/// <summary>StaticMesh と PrimitiveMesh の三角形を取り込み、ワールド配置済み三角形メッシュの形状アセットに調理する。</summary>
internal sealed class StaticMeshCollisionCooker {
    private const string PrimitivePrefix="primitive:";
    private static readonly Dictionary<PrimitiveType,string>PrimitivePaths=Enum.GetValues<PrimitiveType>().ToDictionary(Type=>Type,Type=>PrimitivePrefix+Type);
    /// <summary>ファイルを持たない基本形状を、アセットのパスと同じ引数で表す名前。</summary>
    internal static string PrimitivePath(PrimitiveType Type)=>PrimitivePaths.GetValueOrDefault(Type,PrimitivePrefix);
    private readonly Dictionary<string,(Vector3[]Positions,int[]Indices)>Imported=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,string>ShapeIdByPlacement=[];
    private readonly Dictionary<(string AssetPath,LogicalAffineTransform World),string>ShapeIdByTransform=[];
    /// <summary>
    /// <paramref name="World"/> に配置されたメッシュを保持する三角形メッシュアセットの ID を <paramref name="Shapes"/> から返す。初回使用時に調理する。
    /// アセットを読み込めない、または使用可能な三角形がない場合は false。
    /// </summary>
    internal bool TryEnsure(PhysicsShapeCatalog Shapes,string AssetPath,in LogicalAffineTransform World,out string Id,out string Error){
        // 毎ティックの配置文字列の生成を避け、選択中の数値型の値で照合する。
        if(this.ShapeIdByTransform.TryGetValue((AssetPath,World),out Id!)){
            Error=string.Empty;
            return true;
        }
        if(!this.TryEnsureByPlacement(Shapes,AssetPath,World,out Id,out Error)){
            return false;
        }
        this.ShapeIdByTransform[(AssetPath,World)]=Id;
        return true;
    }
    private bool TryEnsureByPlacement(PhysicsShapeCatalog Shapes,string AssetPath,in LogicalAffineTransform World,out string Id,out string Error){
        var FullPath=AssetPath;
        if(!AssetPath.StartsWith(PrimitivePrefix,StringComparison.Ordinal)){ FullPath=CSharpGameEngine.Entities.ContentRoot.Resolve(AssetPath); }
        var Placement=FullPath+"|"+World;
        Error=string.Empty;
        if(this.ShapeIdByPlacement.TryGetValue(Placement,out Id!)){
            return true;
        }
        if(!this.TryImport(FullPath,out var Positions,out var Indices,out Error)){
            return false;
        }
        Logical.Vector3[]Vertices=new Logical.Vector3[Positions.Length];
        for(var Index=0;Index<Positions.Length;Index++){
            var Local=Positions[Index];
            if(!LogicalScalar.TryFromSingle(Local.X,out var R)||!LogicalScalar.TryFromSingle(Local.Y,out var U)||!LogicalScalar.TryFromSingle(Local.Z,out var F)
                ||!World.TryTransformPoint(new Logical.Vector3(R,U,F),out Vertices[Index])){
                Error=$"StaticMesh '{AssetPath}' does not fit the logical coordinate range at this placement.";
                return false;
            }
        }
        List<int>Kept=new(Indices.Length);
        for(var Index=0;Index<Indices.Length;Index+=3){
            var A=Vertices[Indices[Index]];
            if(TriangleGeometry.HasArea(A,Vertices[Indices[Index+1]],Vertices[Indices[Index+2]])){
                Kept.Add(Indices[Index]);
                Kept.Add(Indices[Index+1]);
                Kept.Add(Indices[Index+2]);
            }
        }
        if(Kept.Count==0){
            Error=$"StaticMesh '{AssetPath}' has no non-degenerate triangle.";
            return false;
        }
        Id="static-mesh:"+Path.GetFileName(FullPath).Replace(':','-')+":"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Placement)),0,8);
        if(!Shapes.TryGet(Id,out _)){
            Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(Id,Vertices,Kept));
        }
        this.ShapeIdByPlacement[Placement]=Id;
        return true;
    }
    private bool TryImport(string FullPath,out Vector3[]Positions,out int[]Indices,out string Error){
        Error=string.Empty;
        if(this.Imported.TryGetValue(FullPath,out var Cached)){
            (Positions,Indices)=Cached;
            return true;
        }
        Positions=[];
        Indices=[];
        if(FullPath.StartsWith(PrimitivePrefix,StringComparison.Ordinal)){
            if(!Enum.TryParse(FullPath.AsSpan(PrimitivePrefix.Length),out PrimitiveType Type)){
                Error=$"'{FullPath}' is not a known primitive.";
                return false;
            }
            var Mesh=PrimitiveRoster.CreateProceduralMesh(Type);
            Positions=[..Mesh.Positions];
            Indices=[..Mesh.Indices.Select(Index=>(int)Index)];
            this.Imported[FullPath]=(Positions,Indices);
            return true;
        }
        try {
            var Root=ContentRoot.Directory;var SourceUri=Path.GetRelativePath(Root,FullPath).Replace('\\','/');
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
            using var Bundle=ModelAssetBundle.OpenPortableAsync(ContentRoot.ModelDirectory,SourceUri).GetAwaiter().GetResult();
#else
            using var Bundle=ModelAssetBundle.OpenAsync(ContentRoot.ModelDirectory,SourceUri).GetAwaiter().GetResult();
#endif
            var Geometry=ModelGeometry.FlattenStatic(Bundle);Positions=[..Geometry.Positions];Indices=[..Geometry.Indices];
        }catch(Exception Failure)when(Failure is IOException or InvalidDataException or ArgumentException or KeyNotFoundException or InvalidOperationException){
            Error=$"StaticMesh '{FullPath}' saved geometry could not be loaded: {Failure.Message}";return false;
        }
        this.Imported[FullPath]=(Positions,Indices);
        return true;
    }
}
