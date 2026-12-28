using System.ComponentModel;
using CSharpGameEngine.Contracts;

namespace CSharpGameEngine.Entities;

public sealed partial class World {
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly Dictionary<WorldCellId,ChunkBuffer<Entity>>CellEntities=new();
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly Dictionary<PersistentEntityId,Entity>PersistentEntities=new();

    /// <summary>実行中のエンティティに、セルの排他的な所有権と安定IDを割り当てる。</summary>
    public Entity AttachToCell(WorldCellId Cell,PersistentEntityId Persistent,Entity Entity){
        this.AssertDirectStructuralMutationAllowed();
        if(!Cell.IsValid){ throw new ArgumentException("A valid world-cell ID is required.",nameof(Cell)); }
        if(!Persistent.IsValid){ throw new ArgumentException("A valid persistent entity ID is required.",nameof(Persistent)); }
        if(!this.IsAlive(Entity)){ throw new InvalidOperationException("A stale entity cannot be attached to a world cell."); }
        ref var Location=ref this.EntityArchetypeIndices.GetRefUnchecked(Entity.Id);
        if(Location.Persistent.IsValid&&Location.Persistent!=Persistent){
            throw new InvalidOperationException("A live entity cannot change its persistent identity.");
        }
        if(this.PersistentEntities.TryGetValue(Persistent,out var Existing)&&Existing!=Entity&&this.IsAlive(Existing)){
            throw new InvalidOperationException("The persistent entity ID already belongs to another live entity.");
        }
        if(Location.Cell==Cell&&Location.Persistent==Persistent){ return Entity; }
        if(!this.CellEntities.TryGetValue(Cell,out var Owned)){
            Owned=new ChunkBuffer<Entity>();
            this.CellEntities.Add(Cell,Owned);
        }
        Location.SceneSlot=-1;
        Location.Cell=Cell;
        Location.Persistent=Persistent;
        this.PersistentEntities[Persistent]=Entity;
        Owned.Add(Entity);
        return Entity;
    }

    public WorldCellId GetOwningCell(Entity Entity){
        if(this.IsAlive(Entity)){
            return this.EntityArchetypeIndices.GetRefUnchecked(Entity.Id).Cell;
        }
        return default;
    }

    public PersistentEntityId GetPersistentEntityId(Entity Entity){
        if(this.IsAlive(Entity)){
            return this.EntityArchetypeIndices.GetRefUnchecked(Entity.Id).Persistent;
        }
        return default;
    }

    public bool TryResolve(PersistentEntityId Persistent,out Entity Entity){
        if(Persistent.IsValid&&this.PersistentEntities.TryGetValue(Persistent,out Entity)&&this.IsAlive(Entity)){
            return true;
        }
        Entity=default;
        return false;
    }

    public bool HasOwnedCell(WorldCellId Cell)=>Cell.IsValid&&this.CellEntities.ContainsKey(Cell);

    public bool CanAttachToCell(WorldCellId Cell,PersistentEntityId Persistent){
        if(!Cell.IsValid||!Persistent.IsValid){ return false; }
        return !this.PersistentEntities.TryGetValue(Persistent,out var Existing)||!this.IsAlive(Existing);
    }

    public bool UnloadCell(WorldCellId Cell){
        this.AssertDirectStructuralMutationAllowed();
        if(!this.CellEntities.TryGetValue(Cell,out var Owned)){ return false; }
        for(var Index=Owned.Count-1;Index>=0;Index--){
            var Entity=Owned.GetRefUnchecked(Index);
            if(this.IsAlive(Entity)&&this.EntityArchetypeIndices.GetRefUnchecked(Entity.Id).Cell==Cell){
                this.Destroy(Entity);
            }
        }
        this.CellEntities.Remove(Cell);
        return true;
    }

    public void InstantiateCell<TScene>(WorldCellId Cell)where TScene:ISceneDefinition{
        TScene.InstantiateCell(this,Cell);
    }
}
