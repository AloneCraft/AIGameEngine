using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;

namespace CSharpGameEngine.Destruction;

/// <summary>接触開始時の力積がしきい値に達したとき、実際の衝突位置から切断面を決める。</summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,23)]
public struct ImpactFracture() {
    public const int MaximumBreakDepth=3;
    /// <summary>元の物体から数えた衝突破壊の段数。1 では初回の破壊だけを行う。</summary>
    public int BreakDepth=1;
    /// <summary>ひとつの相手との接触面全体が受ける法線力積（N·s）。</summary>
    public LogicalScalar MinimumImpulse=LogicalScalar.FromInt64(500);
    /// <summary>静的な元の形状を分けたときの密度（kg/m³）。</summary>
    public LogicalScalar Density=LogicalScalar.FromInt64(700);
    public float OuterColorR=.6f;
    public float OuterColorG=.6f;
    public float OuterColorB=.6f;
    public float InteriorColorR=.62f;
    public float InteriorColorG=.21f;
    public float InteriorColorB=.09f;
}

[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(PhysicsStep))]
internal struct ImpactFractureUpdate:ISystem {
    public void Update(Entity Entity,in Transform Transform,in ImpactFracture Settings,
        Destruction Destruction,IPhysicsHost Host,ref State State){
        if(State.ExecutionMode==EngineExecutionMode.Runtime){
            Destruction.TryFractureAtContact(Entity,Transform,Settings,Host,ref State);
        }
    }
}

public sealed partial class Destruction {
    private readonly record struct FractureContact(ulong Pair,Logical.Vector3 Point,Logical.Vector3 Outward,
        LogicalScalar Impulse,LogicalScalar Penetration);
    private ulong ImpactTick;
    private readonly HashSet<DeterministicPhysicsWorld> ImpactWorlds=[];
    private readonly HashSet<ulong> StartedImpactPairs=[];
    private readonly Dictionary<Entity,FractureContact> ImpactContacts=[];
    private readonly List<PhysicsContactManifold> ImpactManifolds=[];

    internal bool TryFractureAtContact(Entity Body,in Transform Pose,in ImpactFracture Settings,IPhysicsHost Host,ref State State){
        if(Settings.MinimumImpulse<=LogicalScalar.Zero||Settings.Density<=LogicalScalar.Zero||
            !Host.Physics.TryGetSimulatedDomain(Pose.Frame,out var Domain)||Domain.CacheState==PhysicsCachePlaybackState.Playing){
            return false;
        }
        var World=Domain.MutableWorld;
        if(this.ImpactTick!=State.FixedTick){
            this.ImpactTick=State.FixedTick;
            this.ImpactWorlds.Clear();
            this.ImpactContacts.Clear();
        }
        if(this.ImpactWorlds.Add(World)){this.IndexFractureContacts(World,State.World);}
        if(!this.ImpactContacts.TryGetValue(Body,out var Contact)||Contact.Impulse<Settings.MinimumImpulse){return false;}
        var Outer=new Vector3(Settings.OuterColorR,Settings.OuterColorG,Settings.OuterColorB);
        var Interior=new Vector3(Settings.InteriorColorR,Settings.InteriorColorG,Settings.InteriorColorB);
        ImpactFracture? FragmentSettings=null;
        if(Settings.BreakDepth>1){
            var Next=Settings;
            Next.BreakDepth=Math.Min(Next.BreakDepth,ImpactFracture.MaximumBreakDepth)-1;
            FragmentSettings=Next;
        }
        if(State.World.TryGetComponent(Body,out StaticMeshCollider _)||State.World.TryGetComponent(Body,out Collider Collider)&&
            Collider.Shape is ColliderShape.StaticTriangleMesh or ColliderShape.Compound){
            var SourceMesh=GetSourceFragment(Body,State.World);
            if(!World.TryBuildSolidImpactCutPlane(Body,Contact.Point,Contact.Outward,Contact.Penetration,SourceMesh,
                out var InteriorPoint,out var Tilted,out var SurfaceNormal)){return false;}
            return this.TryCutSolid(Body,InteriorPoint,Tilted,Settings.Density,Outer,Interior,Host,ref State,out _,out _,out _,Contact.Impulse,FragmentSettings)||
                Tilted!=SurfaceNormal&&
                this.TryCutSolid(Body,InteriorPoint,SurfaceNormal,Settings.Density,Outer,Interior,Host,ref State,out _,out _,out _,Contact.Impulse,FragmentSettings);
        }
        return World.TryBuildImpactCutPlane(Body,Contact.Point,Contact.Outward,out var Point,out var Normal)&&
            this.TryCut(Body,Point,Normal,Settings.Density,Outer,Interior,Host,ref State,out _,out _,out _,Contact.Impulse,FragmentSettings);
    }

    private void IndexFractureContacts(DeterministicPhysicsWorld World,CSharpGameEngine.Entities.World Entities){
        this.StartedImpactPairs.Clear();
        foreach(var Event in World.Events){
            if(Event.Type==PhysicsEventType.ContactBegin){this.StartedImpactPairs.Add(Event.PairId);}
        }
        if(this.StartedImpactPairs.Count==0){return;}
        this.ImpactManifolds.Clear();
        World.CollectContactManifolds(this.ImpactManifolds);
        foreach(var Face in this.ImpactManifolds){
            if(!this.StartedImpactPairs.Contains(Face.PairId)){continue;}
            // 切った直後に隣り合う破片同士の接触を、独立した衝突として扱わない。
            if(Entities.TryGetComponent(Face.First,out FragmentMesh First)&&
                Entities.TryGetComponent(Face.Second,out FragmentMesh Second)&&
                First.AssetPath is { } Path&&Path.StartsWith(RuntimeCutAssetPrefix,StringComparison.Ordinal)&&
                Path==Second.AssetPath){continue;}
            LogicalScalar Total=LogicalScalar.Zero;
            PhysicsContactPoint Strongest=default;
            foreach(var Point in Face.Points){
                if(Point.AccumulatedNormalImpulse<=LogicalScalar.Zero){continue;}
                Total+=Point.AccumulatedNormalImpulse;
                if(Point.AccumulatedNormalImpulse>Strongest.AccumulatedNormalImpulse){Strongest=Point;}
            }
            if(Total<=LogicalScalar.Zero){continue;}
            // 接触法線は First から Second へ向く。各面の外向きに直して切断面を作る。
            this.RecordFractureContact(Face.First,new(Face.PairId,Strongest.Position,Strongest.Normal,Total,Strongest.Penetration));
            this.RecordFractureContact(Face.Second,new(Face.PairId,Strongest.Position,-Strongest.Normal,Total,Strongest.Penetration));
        }
    }

    private void RecordFractureContact(Entity Body,FractureContact Candidate){
        if(!this.ImpactContacts.TryGetValue(Body,out var Previous)||Candidate.Impulse>Previous.Impulse||
            Candidate.Impulse==Previous.Impulse&&Candidate.Pair<Previous.Pair){
            this.ImpactContacts[Body]=Candidate;
        }
    }
}
