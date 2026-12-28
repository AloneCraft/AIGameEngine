using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Lighting;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
using EcsWorld=CSharpGameEngine.Entities.World;

namespace CSharpGameEngine.Effects;

/// <summary>効果が、エンジンの物理の当たり、地形、形を調べる入口。どれも読むだけで、書き換えない。</summary>
internal sealed class EffectSurroundings(EcsWorld World,PhysicsDomainRuntime Physics,TerrainGround Ground):IEffectSurroundings {
    private readonly EcsWorld World=World;
    private readonly PhysicsDomainRuntime Physics=Physics;
    private readonly TerrainGround Ground=Ground;
    private const int DeepestParent=64;

    public int GroundVersion {
        get {
            if(this.Ground.HasAny){ return this.Ground.Version; }
            return 0;
        }
    }
    public bool TryGround(Logical.Vector3 Place,out LogicalScalar Height)=>this.Ground.TryFind(Place,out Height,out _);

    public bool TryMesh(Entity Entity,Logical.Vector3 Anchor,out EffectTriangles Mesh){
        Mesh=default;
        string?Asset=null;
        for(var Depth=0;Depth<DeepestParent;Depth++){
            if(this.World.TryGetComponent(Entity,out StaticMesh Static)&&!string.IsNullOrEmpty(Static.AssetPath)){ Asset=Static.AssetPath; }
            if(this.World.TryGetComponent(Entity,out PrimitiveMesh Primitive)){ Asset=StaticMeshCollisionCooker.PrimitivePath(Primitive.Type); }
            if(Asset is not null||!this.World.TryGetComponent(Entity,out Parent Parent)){ break; }
            Entity=Parent.Value;
        }
        if(Asset is null||!StaticMeshDomainState.For(this.Physics).Cooker.TryGetTriangles(Asset,out var Positions,out var Indices)
            ||RuntimeWorldTransform.TryResolveWorld(Entity,this.World,out var Placed)!=FixedTransformResolveStatus.Success
            ||!(new Logical.Vector3(Placed.M41,Placed.M42,Placed.M43)-Anchor).TryToSingle(out var Place)
            ||!new Logical.Vector3(Placed.M11,Placed.M12,Placed.M13).TryToSingle(out var Right)
            ||!new Logical.Vector3(Placed.M21,Placed.M22,Placed.M23).TryToSingle(out var Up)
            ||!new Logical.Vector3(Placed.M31,Placed.M32,Placed.M33).TryToSingle(out var Forward)){ return false; }
        Mesh=new(Positions,Indices,Place,Right,Up,Forward);
        return true;
    }

    public bool TryShape(string AssetPath,out Vector3[]Positions,out int[]Indices)=>StaticMeshDomainState.For(this.Physics).Cooker.TryGetTriangles(AssetPath,out Positions,out Indices);

    public void Collect(Entity Self,Logical.Vector3 Anchor,Logical.Vector3 From,Logical.Vector3 To,List<EffectPiece>Pieces){
        var Bounds=new PhysicsAabb(From,To);
        List<PhysicsOverlapHit>Hits=[];
        this.Physics.World.Overlap(in Bounds,PhysicsLayerMask.All,Hits);
        // 集める順を、いつも同じにする。
        Hits.Sort(static (Left,Right)=>Left.StableId.CompareTo(Right.StableId));
        foreach(var Hit in Hits){
            // 地形の高さは別に調べる。効果を付けた物自身には、ぶつからない。
            if(Hit.Entity==Self||this.World.TryGetComponent(Hit.Entity,out TerrainCellBody _)
                ||!this.Physics.MutableWorld.TryGetSurface(Hit.StableId,out var Collider,out var Asset,out var State)||Collider.IsTrigger
                ||!State.Rotation.TryToSingle(out var Turn)||!State.Velocity.Linear.TryToSingle(out var Velocity)
                ||!(State.Position-Anchor).TryToSingle(out var Place)||!Collider.Center.TryToSingle(out var Center)){ continue; }
            Place+=Vector3.Transform(Center,Turn);
            switch(Collider.Shape){
                case ColliderShape.Box:
                    if(Collider.HalfExtents.TryToSingle(out var Half)){ Pieces.Add(EffectPiece.Box(Place,Half,Turn,Velocity)); }
                    break;
                case ColliderShape.Sphere:
                    if(Collider.Radius.TryToSingle(out var Radius)){ Pieces.Add(EffectPiece.Capsule(Place,Radius,0f,Turn,Velocity)); }
                    break;
                case ColliderShape.Capsule:
                    if(Collider.Radius.TryToSingle(out var Round)&&Collider.HalfHeight.TryToSingle(out var Tall)){ Pieces.Add(EffectPiece.Capsule(Place,Round,Tall,Turn,Velocity)); }
                    break;
                default:
                    if(Asset is null){ break; }
                    var Local=Asset.Bounds;
                    if(State.Rotation==LogicalQuaternion.Identity&&Collider.Center==Logical.Vector3.Zero){ Local=new(Bounds.Min-State.Position,Bounds.Max-State.Position); }
                    AddAsset(Asset,in Local,Place,Turn,Velocity,Pieces);
                    break;
            }
        }
    }
    private static void AddAsset(PhysicsShapeAsset Asset,in PhysicsAabb Local,Vector3 Place,Quaternion Turn,Vector3 Velocity,List<EffectPiece>Pieces){
        if(Asset.Children.Count>0){
            foreach(var Child in Asset.Children){ AddAsset(Child,in Local,Place,Turn,Velocity,Pieces); }
            return;
        }
        if(!Asset.Bounds.Min.TryToSingle(out var Low)||!Asset.Bounds.Max.TryToSingle(out var High)){ return; }
        var Middle=(Low+High)*0.5f;
        if(Asset.Indices.Count==0){
            // 面の分からない凸の形は、囲む箱で代える。
            Pieces.Add(EffectPiece.Box(Place+Vector3.Transform(Middle,Turn),(High-Low)*0.5f,Turn,Velocity));
            return;
        }
        List<int>Triangles=[];
        if(Asset.Kind==PhysicsShapeAssetKind.StaticTriangleMesh){
            Asset.QueryTriangles(in Local,Triangles);
        }else{
            Triangles.AddRange(Enumerable.Range(0,Asset.Indices.Count/3));
        }
        foreach(var Index in Triangles){
            Asset.GetTriangle(Index,out var First,out var Second,out var Third);
            if(!First.TryToSingle(out var A)||!Second.TryToSingle(out var B)||!Third.TryToSingle(out var C)){ continue; }
            // 凸の形では、面の並びの向きが決まっていない。
            if(Asset.Kind!=PhysicsShapeAssetKind.StaticTriangleMesh&&Vector3.Dot(Vector3.Cross(B-A,C-A),Middle-A)>0f){ (B,C)=(C,B); }
            Pieces.Add(EffectPiece.Triangle(Place+Vector3.Transform(A,Turn),Place+Vector3.Transform(B,Turn),Place+Vector3.Transform(C,Turn)));
        }
    }
}

/// <summary>固定ティックごとに、場面の周囲問い合わせ先を EffectServer へ供給する。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
[RunsBefore(typeof(EffectSceneBegin))]
public struct EffectSurroundingsBegin:IWorldSystem {
    public void Update(EffectServer Effects,IPhysicsHost Host,TerrainGround Ground,ref State State)=>
        Effects.Scene.SetSurroundings(new EffectSurroundings(State.World,Host.Physics.Active,Ground));
}

/// <summary>点いている平行光を、太陽として集める。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(EffectSceneBegin))]
[RunsBefore(typeof(EffectSceneReady))]
public struct SunLightGather:ISystem {
    public void Update(Entity Entity,in DirectionalLight Light,EffectServer Effects,in State State){
        if(!Light.Color.IsValid||!Light.Illuminance.IsValid||LightValidation.Hidden(Entity,State.World)||!Effects.TryPose(Entity,State.World,out var Pose)||Pose.Forward==Vector3.Zero){ return; }
        var Sun=new EffectSun(-Pose.Forward,Light.Illuminance.Lux);
        Effects.Scene.Put(in Sun);
    }
}

/// <summary><see cref="WaterSurface"/> を、静かな水面として集める。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(EffectSceneBegin))]
[RunsBefore(typeof(EffectSceneReady))]
public struct WaterGather:ISystem {
    public void Update(Entity Entity,in WaterSurface Water,EffectServer Effects,in State State){
        if(!Effects.TryPose(Entity,State.World,out var Pose)||!Water.Width.TryToSingle(out var Width)||!Water.Length.TryToSingle(out var Length)||!Water.Depth.TryToSingle(out var Depth)||!(Width>0f)||!(Length>0f)){ return; }
        // ますは正方形なので、短い辺で割り切れる大きさにそろえる。はみ出す分は 1 ます未満になる。
        const int Cells=32;
        var Cell=MathF.Max(Width,Length)/Cells;
        var Columns=Math.Max((int)(Width/Cell+0.5f),1)+1;
        var Rows=Math.Max((int)(Length/Cell+0.5f),1)+1;
        var Corner=Pose.Place-new Logical.Vector3(LogicalScalar.FromSingle((Columns-1)*Cell*0.5f),LogicalScalar.Zero,LogicalScalar.FromSingle((Rows-1)*Cell*0.5f));
        var Still=new float[Columns*Rows];
        var Deep=new float[Columns*Rows];
        Array.Fill(Deep,Depth);
        Effects.Scene.Add(new EffectWater(Corner,Cell,Columns,Rows,Still,Deep,Still,Still));
    }
}
