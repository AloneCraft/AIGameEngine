using System.Numerics;
using AIGameEngine.Entities;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Destruction;
public sealed partial class Destruction{
    private const string RuntimeCutAssetPrefix="Assets/Destruction/.runtime/";
    private sealed record RegisteredCut(string Path,DeterministicPhysicsWorld World,
        IReadOnlyList<PlaneCutPiece>Pieces,IReadOnlyList<Entity>Entities);
    private readonly List<RegisteredCut>RuntimeCuts=[];
    private readonly HashSet<Entity>CutSources=[];
    private ulong CutSequence;
    /// <summary>物理ステップ後に、対象の凸形状を所属座標枠の平面で切る。生成・置換は ECS の遅延コマンドで確定する。</summary>
    public bool TryCut(Entity Source,Logical.Vector3 Point,Logical.Vector3 Normal,LogicalScalar Density,
        Vector3 OuterColor,Vector3 CutColor,IPhysicsHost Host,ref State State,out Entity Negative,out Entity Positive,out string Error)=>
        this.TryCut(Source,Point,Normal,Density,OuterColor,CutColor,Host,ref State,out Negative,out Positive,out Error,default);
    private bool TryCut(Entity Source,Logical.Vector3 Point,Logical.Vector3 Normal,LogicalScalar Density,
        Vector3 OuterColor,Vector3 CutColor,IPhysicsHost Host,ref State State,out Entity Negative,out Entity Positive,out string Error,
        LogicalScalar SeparationImpulse,ImpactFracture?FragmentSettings=null){
        Negative=Positive=default;
        if(!this.TryGetCutSource(Source,Host,ref State,out var Pose,out var Domain,out Error)){return false;}
        var World=Domain.MutableWorld;
        var Scene=State.World.GetOwningScene(Source);
        var Id=FormattableString.Invariant($"runtime.cut.{this.CutSequence:X16}");
        var OriginalMesh=GetSourceFragment(Source,State.World);
        if(!World.TryPrepareBodyCut(Source,Id,Point,Normal,Density,out var Cut,out Error,OriginalMesh,SeparationImpulse)||
            !TryPrepareCutVisuals(Source,Pose,State.World,Cut,CutColor,out var Visuals,out Error)||
            !World.TryRegisterCutShapes(Cut.Geometry,out Error)){return false;}
        this.CutSequence++;
        var Asset=Cut.Geometry;
        var Path=$"{RuntimeCutAssetPrefix}{Domain.DebugId:N}/{Id}.cgefracture";
        var FullPath=ContentRoot.Resolve(Path);
        PrefractureAssetCache.Register(FullPath,new PrefractureAsset{
            SourceHash=Id,Seed=0,Fragments=[Asset.Negative.Fragment,Asset.Positive.Fragment],
            Meshes=[Asset.Negative.Mesh,Asset.Positive.Mesh],CollisionShapes=[Asset.Negative.Collision,Asset.Positive.Collision],Bonds=[]
        });
        if(Visuals.Length!=0){RuntimeCutVisualCache.Register(FullPath,Visuals);}
        MeshVisibility Visibility;
        if(State.World.TryGetComponent(Source,out MeshVisibility SourceVisibility)){
            Visibility=SourceVisibility;
        }else{
            Visibility=new MeshVisibility();
        }
        Negative=SpawnCutPiece(Path,0,Cut.Negative,Pose,OuterColor,CutColor,Visibility,FragmentSettings,ref State);
        Positive=SpawnCutPiece(Path,1,Cut.Positive,Pose,OuterColor,CutColor,Visibility,FragmentSettings,ref State);
        if(!Scene.IsNone){
            State.World.AttachToSceneDeferred(Scene,Negative);
            State.World.AttachToSceneDeferred(Scene,Positive);
        }
        this.RuntimeCuts.Add(new(FullPath,World,[Asset.Negative,Asset.Positive],[Negative,Positive]));
        this.CutSources.Add(Source);
        State.World.DestroyDeferred(Source,ref State);
        return true;
    }
    /// <summary>対応する閉じたメッシュを平面で切断し、各連結片を独立した動的剛体に置き換える。</summary>
    public bool TryCutSolid(Entity Source,Logical.Vector3 Point,Logical.Vector3 Normal,LogicalScalar Density,
        Vector3 OuterColor,Vector3 CutColor,IPhysicsHost Host,ref State State,out Entity[]Negative,out Entity[]Positive,out string Error)=>
        this.TryCutSolid(Source,Point,Normal,Density,OuterColor,CutColor,Host,ref State,out Negative,out Positive,out Error,default);
    private bool TryCutSolid(Entity Source,Logical.Vector3 Point,Logical.Vector3 Normal,LogicalScalar Density,
        Vector3 OuterColor,Vector3 CutColor,IPhysicsHost Host,ref State State,out Entity[]Negative,out Entity[]Positive,
        out string Error,LogicalScalar SeparationImpulse,ImpactFracture?FragmentSettings=null){
        Negative=[];Positive=[];
        var PlacedMesh=State.World.TryGetComponent(Source,out StaticMeshCollider _);
        if(!this.TryGetCutSource(Source,Host,ref State,out var Pose,out var Domain,out Error,PlacedMesh)){return false;}
        var Scene=State.World.GetOwningScene(Source);
        if(!Scene.IsNone&&State.World.TryGetComponent(State.World.GetSceneRoot(Scene),out Transform _)){
            Error="CUT007: The generated dynamic bodies need a scene root without a transform.";
            return false;
        }
        var Origin=Logical.Vector3.Zero;
        var RenderPlacement=Matrix4x4.Identity;
        if(PlacedMesh){
            if(RuntimeWorldTransform.TryResolveWorld(Source,State.World,out var Placement,out var Frame)!=FixedTransformResolveStatus.Success||
                Frame!=Pose.Frame||!Placement.Logical.TryCreateCameraRelativeMatrix(Placement.Logical.Translation,out RenderPlacement)){
                Error="CUT018: The placed mesh transform cannot be resolved in the physics frame.";
                return false;
            }
            Origin=Placement.Logical.Translation;
        }
        if(!TryGetCutVisualSource(Source,Pose,State.World,PlacedMesh,RenderPlacement,out var Parts,out Error)){return false;}
        var World=Domain.MutableWorld;
        var Id=FormattableString.Invariant($"runtime.cut.{this.CutSequence:X16}");
        var SourceMesh=GetSourceFragment(Source,State.World);
        if(!World.TryPrepareSolidBodyCut(Source,Id,Point,Normal,Density,SourceMesh,out var Cut,out Error,SeparationImpulse,Origin)){
            return false;
        }
        CutVisualPart[][]Visuals=[];
        if(Parts is not null&&!RuntimeCutVisualGeometry.TryBuildSolid(Parts,Cut.SourceBoundary,Cut.Pieces,Cut.SourceTriangles,
            Cut.ColliderCenter,CreateCapMaterial(CutColor),out Visuals,out Error)){return false;}
        if(!World.TryRegisterCutShapes(Cut.Pieces,out Error)){return false;}
        this.CutSequence++;
        var Path=$"{RuntimeCutAssetPrefix}{Domain.DebugId:N}/{Id}.cgefracture";
        var FullPath=ContentRoot.Resolve(Path);
        PrefractureAssetCache.Register(FullPath,new PrefractureAsset{
            SourceHash=Id,Seed=0,Bonds=[],
            Fragments=[..Cut.Pieces.Select(Piece=>Piece.Fragment)],
            Meshes=[..Cut.Pieces.Select(Piece=>Piece.Mesh)],
            CollisionShapes=[..Cut.Pieces.Select(Piece=>Piece.Collision)]
        });
        if(Visuals.Length!=0){RuntimeCutVisualCache.Register(FullPath,Visuals);}
        MeshVisibility Visibility;
        if(State.World.TryGetComponent(Source,out MeshVisibility SourceVisibility)){
            Visibility=SourceVisibility;
        }else{
            Visibility=new MeshVisibility();
        }
        var NewBodies=new Entity[Cut.Pieces.Length];
        for(var Index=0;Index<NewBodies.Length;Index++){
            var Body=SpawnCutPiece(Path,Index,Cut.Bodies[Index],Pose,OuterColor,CutColor,Visibility,FragmentSettings,ref State);
            NewBodies[Index]=Body;
            if(!Scene.IsNone){State.World.AttachToSceneDeferred(Scene,Body);}
        }
        Negative=NewBodies[..Cut.NegativeCount];
        Positive=NewBodies[Cut.NegativeCount..];
        this.RuntimeCuts.Add(new(FullPath,World,Cut.Pieces,NewBodies));
        this.CutSources.Add(Source);
        State.World.DestroyDeferred(Source,ref State);
        return true;
    }
    private bool TryGetCutSource(Entity Source,IPhysicsHost Host,ref State State,out Transform Pose,
        out PhysicsDomainRuntime Domain,out string Error,bool PlacedMesh=false){
        Pose=default;Domain=null!;
        if(!State.World.IsAlive(Source)||this.Owns(Source)||this.CutSources.Contains(Source)||
            !State.World.TryGetComponent(Source,out Pose)||!PlacedMesh&&!CanCutScale(Source,Pose,State.World)||
            !Host.Physics.TryGetSimulatedDomain(Pose.Frame,out Domain)||Domain.CacheState==PhysicsCachePlaybackState.Playing){
            Error="CUT007: The entity needs a synchronized solid, using unit scale or a matching static box.";
            return false;
        }
        var Scene=State.World.GetOwningScene(Source);
        if(!Scene.IsNone&&State.World.GetSceneRoot(Scene)==Source){
            Error="CUT007: The scene root cannot be replaced by cut fragments.";
            return false;
        }
        Error=string.Empty;
        return true;
    }
    private static bool TryPrepareCutVisuals(Entity Source,in Transform Pose,AIGameEngine.Entities.World World,
        DeterministicPhysicsWorld.PreparedBodyCut Cut,Vector3 CutColor,out CutVisualPart[][]Visuals,out string Error){
        Visuals=[];
        if(!TryGetCutVisualSource(Source,Pose,World,false,Matrix4x4.Identity,out var Parts,out Error)){return false;}
        return Parts is null||RuntimeCutVisualGeometry.TryBuild(Parts,Cut.Geometry,Cut.ColliderCenter,Cut.LocalPoint,Cut.LocalNormal,
            CreateCapMaterial(CutColor),out Visuals,out Error);
    }
    private static StageMaterialCreateInfo CreateCapMaterial(Vector3 Color)=>new(){
        BaseColorFactor=new(Color,1),RoughnessFactor=.95f,MetallicFactor=0};
    private static bool TryGetCutVisualSource(Entity Source,in Transform Pose,AIGameEngine.Entities.World World,
        bool PlacedMesh,Matrix4x4 Placement,out IReadOnlyList<CutVisualPart>?Parts,out string Error){
        Parts=null;Error="";
        if(World.TryGetComponent(Source,out FragmentMesh Fragment)&&!string.IsNullOrEmpty(Fragment.AssetPath)){
            Parts=RuntimeCutVisualCache.Find(ContentRoot.Resolve(Fragment.AssetPath),Fragment.Fragment);
        }
        if(Parts is null&&World.TryGetComponent(Source,out StaticMesh Imported)){
            var Scene=World.GetOwningScene(Source);
            var 物理の回転=LogicalQuaternion.Identity;
            if(World.TryGetComponent(Source,out PhysicsRotation Rotation)){
                物理の回転=Rotation.Value;
            }
            if(!PlacedMesh&&((World.TryGetComponent(Source,out Parent Parent)&&World.IsAlive(Parent.Value)&&
                (Scene.IsNone||World.GetSceneRoot(Scene)!=Parent.Value||World.TryGetComponent(Parent.Value,out Transform _)))||
                Pose.Rotation!=物理の回転)){
                Error="CUT009: The rendered mesh and collider need the same coordinate frame and rotation.";
                return false;
            }
            try{
                List<StageMeshCreateInfo>Meshes=[];
                List<StageMaterialCreateInfo>Materials=[];
                var Model=StageSceneDataBuilder.LoadAsset(ContentRoot.Resolve(Imported.AssetPath),Meshes,Materials,
#if CGE_PLATFORM_BROWSER || CGE_ANDROID_VULKAN_SHADERS
                    Portable:true,PortableBaseColor:true);
#elif CGE_PLATFORM_ANDROID
                    Portable:true);
#else
                    Portable:false);
#endif
                Parts=[..Model.Objects.Select(Object=>new CutVisualPart(
                    Meshes[Object.MeshIndex],Materials[Object.MaterialIndex],Object.LocalTransform*Placement))];
            }catch(Exception Exception)when(Exception is InvalidOperationException or IOException or InvalidDataException or ArgumentException){
                Error="CUT009: "+Exception.Message;
                return false;
            }
        }
        return true;
    }
    private static bool CanCutScale(Entity Source,in Transform Pose,AIGameEngine.Entities.World World){
        if(Pose.Scale==Logical.Vector3.One){return true;}
        if(!World.TryGetComponent(Source,out PrimitiveMesh Mesh)||Mesh.Type!=PrimitiveType.Box||
            !World.TryGetComponent(Source,out Collider Collider)||Collider.Shape!=ColliderShape.Box||
            Collider.Center!=Logical.Vector3.Zero||World.TryGetComponent(Source,out RigidBody _)){return false;}
        if(World.TryGetComponent(Source,out Parent Parent)&&World.IsAlive(Parent.Value)){
            var Scene=World.GetOwningScene(Source);
            if(Scene.IsNone||World.GetSceneRoot(Scene)!=Parent.Value||World.TryGetComponent(Parent.Value,out Transform _)){return false;}
        }
        // PhysicsBodySync uses the collider dimensions directly for a static body. The unit box draws twice the half extents.
        var PhysicalRotation=LogicalQuaternion.Identity;
        if(World.TryGetComponent(Source,out PhysicsRotation Rotation)){
            PhysicalRotation=Rotation.Value;
        }
        return PhysicalRotation==Pose.Rotation&&Pose.Scale/LogicalScalar.FromInt64(2)==Collider.HalfExtents;
    }
    private static FractureMesh?GetSourceFragment(Entity Source,AIGameEngine.Entities.World World){
        if(!World.TryGetComponent(Source,out FragmentMesh Mesh)||string.IsNullOrEmpty(Mesh.AssetPath)||
            !World.TryGetComponent(Source,out Collider Collider)||Collider.Shape is not(ColliderShape.ConvexAsset or ColliderShape.Compound)||
            Collider.Center!=Logical.Vector3.Zero||
            !PrefractureAssetCache.TryGet(ContentRoot.Resolve(Mesh.AssetPath),out var Asset,out _)||
            (uint)Mesh.Fragment>=(uint)Asset.Meshes.Count||Asset.Fragments[Mesh.Fragment].ShapeId!=Collider.Asset){return null;}
        return Asset.Meshes[Mesh.Fragment];
    }
    private static Entity SpawnCutPiece(string Path,int Index,in PhysicsBodyDescription Piece,in Transform Source,
        Vector3 OuterColor,Vector3 CutColor,MeshVisibility Visibility,ImpactFracture?FragmentSettings,ref State State){
        var Placement=new Transform{Frame=Source.Frame,Position=Piece.Position,Rotation=Piece.Rotation,Scale=Logical.Vector3.One};
        var Rotation=new PhysicsRotation{Value=Piece.Rotation};
        var Mesh=new FragmentMesh{AssetPath=Path,Fragment=Index,OuterColor=OuterColor,InteriorColor=CutColor};
        var Rigid=Piece.RigidBody!.Value;
        if(FragmentSettings is{}Impact){
            return State.World.CreateDeferred(Placement,Piece.Collider,Rigid,Rotation,Piece.Velocity,Mesh,Visibility,Impact);
        }else{
            return State.World.CreateDeferred(Placement,Piece.Collider,Rigid,Rotation,Piece.Velocity,Mesh,Visibility);
        }
    }
    internal void CollectRuntimeCuts(ref AIGameEngine.Entities.World World){
        var StateWorld=World;
        for(int Index=this.RuntimeCuts.Count-1;Index>=0;Index--){
            var Cut=this.RuntimeCuts[Index];
            var InUse=false;
            foreach(var Entity in Cut.Entities){
                if(StateWorld.IsAlive(Entity)||StateWorld.IsReserved(Entity)||Cut.World.TryGetBodyState(Entity,out _)){
                    InUse=true;
                    break;
                }
            }
            if(InUse){continue;}
            PrefractureAssetCache.Forget(Cut.Path);
            RuntimeCutVisualCache.Forget(Cut.Path);
            foreach(var Piece in Cut.Pieces){Cut.World.Shapes.Remove(Piece.Collision.Id);}
            this.RuntimeCuts.RemoveAt(Index);
        }
        if(this.CutSources.Count!=0){
            this.CutSources.RemoveWhere(Source=>!StateWorld.IsAlive(Source));
        }
    }
}
