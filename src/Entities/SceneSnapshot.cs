using CSharpGameEngine.Contracts;

namespace CSharpGameEngine.Entities;

/// <summary>
/// 区画に属さない Entity 1 つ。<see cref="Handle"/> は保存した時の番号と世代、<see cref="Row"/> は同じ部品の組の中での順番。
/// 順番はシステムが処理する順なので、結果を変えないように戻す。
/// </summary>
internal sealed record EcsSnapshotSceneEntity(Entity Handle,int SceneSlot,int Row,EcsSnapshotEntityData Data);

/// <summary>場面 1 つ。<see cref="Entities"/> は作った順で、消えた物の場所も残す（N 番目の node を番号で引けるように）。</summary>
internal sealed record EcsSnapshotSceneInstance(SceneInstance Handle,string?Definition,EcsSnapshotReference Root,IReadOnlyList<EcsSnapshotReference>Entities);

/// <summary>
/// 区画に属さない部分の状態。空き番号の並びは、次に作る Entity の番号を決めるので持つ。
/// ただし区画に属さない Entity が 1 つも無ければ空にする。区画だけの世界の保存が、区画を出し入れした履歴で変わらないようにするため。
/// </summary>
internal sealed record EcsSnapshotSceneState(
    IReadOnlyList<EcsSnapshotSceneEntity>Entities,IReadOnlyList<EcsSnapshotSceneInstance>Scenes,
    IReadOnlyList<Entity>FreeEntities,IReadOnlyList<SceneInstance>FreeScenes,IReadOnlyList<KeyValuePair<ulong,int>>Ordinals);

public partial struct World {
    internal EcsSnapshotSceneState CaptureSceneState(IReadOnlyList<EcsSnapshotSceneEntity>Entities,Func<Entity,EcsSnapshotReference>ReferenceOf){
        List<Entity>Free=[];
        if(Entities.Count>0){
            for(var Index=0;Index<this.FreeEntityIndices.Count;Index++){
                Free.Add(this.EntityArchetypeIndices.GetRefUnchecked(this.FreeEntityIndices.GetRefUnchecked(Index)).Entity);
            }
        }
        return new(Entities,this.SceneInstances.Capture(ReferenceOf),Free,this.SceneInstances.CaptureFree(),[..this.SceneOrdinals.OrderBy(static Pair=>Pair.Key)]);
    }

    internal readonly Entity ResolveSnapshotReference(EcsSnapshotReference Reference,EcsSnapshotHandles Handles){
        var Found=Reference.Persistent.IsValid
            ?this.PersistentEntities.TryGetValue(Reference.Persistent,out var Entity)
            :Handles.Entities.TryGetValue(Reference.Slot,out Entity);
        return Found&&this.IsAlive(Entity)?Entity:default;
    }

    /// <summary>保存した時の物が、今の World のどれかを返す。番号を変えて読み直した物は、読み直した先の物になる。</summary>
    internal readonly Entity CurrentOf(Entity Saved)=>
        this.RuntimeState.RestoredEntities is { } Entities&&Entities.TryGetValue(Saved,out var Entity)?Entity:Saved;

    internal readonly SceneInstance CurrentOf(SceneInstance Saved)=>
        this.RuntimeState.RestoredScenes is { } Scenes&&Scenes.TryGetValue(Saved,out var Scene)?Scene:Saved;

    /// <summary>保存に出てくる番号まで、位置表を空きの行で広げる。</summary>
    internal void ExtendEntityTable(EcsSnapshotSceneState Scene){
        if(Scene.Entities.Count==0){ return; }
        var Count=Math.Max(Scene.Entities.Max(static Entry=>Entry.Handle.Index),Scene.FreeEntities.Select(static Entry=>Entry.Index).DefaultIfEmpty(-1).Max())+1;
        while(this.EntityArchetypeIndices.Count<Count){
            this.EntityArchetypeIndices.Add(new EntityLocation(new Entity(this.EntityArchetypeIndices.Count,1),Archetype.None,-1));
        }
    }

    /// <summary>
    /// 保存した時と同じ番号の行を取る。別の物が使っていれば、新しい行を足す。行の中身は、呼び出し側が続けて決める。
    /// 世代は戻さない。戻すと、この World で一度消えた Entity を指す古い値が、別の物を指すことがあるため。
    /// </summary>
    internal Entity RestoreEntity(Entity Saved){
        Entity Entity;
        if(this.IsFreeSlot(Saved.Index)){
            Entity=new(Saved.Index,Math.Max(Saved.Generation,this.EntityArchetypeIndices.GetRefUnchecked(Saved.Index).Entity.Generation));
            this.EntityArchetypeIndices.GetRefUnchecked(Saved.Index)=new EntityLocation(Entity,Archetype.None,-1);
        } else {
            Entity=new(this.EntityArchetypeIndices.Count,1);
            this.EntityArchetypeIndices.Add(new EntityLocation(Entity,Archetype.None,-1));
        }
        this.RuntimeState.AliveEntityCount=checked(this.RuntimeState.AliveEntityCount+1);
        return Entity;
    }

    private bool IsFreeSlot(int Index){
        ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(Index);
        return Row.Archetype==Archetype.None&&!Row.Reserved&&Row.Entity.Generation!=0;
    }

    /// <summary>部品の行を置き終えた Entity に、場面と変わらない ID を付け、場面の一覧と空き番号を戻す。</summary>
    internal void RestoreSceneOwnership(EcsSnapshotSceneState Scene,EcsSnapshotHandles Handles){
        foreach(var Entry in Scene.Entities){
            ref var Location=ref this.EntityArchetypeIndices.GetRefUnchecked(Handles.Entities[Entry.Handle.Index].Index);
            if(Location.Persistent.IsValid){ this.PersistentEntities.Remove(Location.Persistent); }
            Location.SceneSlot=Entry.SceneSlot;
            Location.Persistent=Entry.Data.Persistent;
        }
        foreach(var Entry in Scene.Entities){
            if(Entry.Data.Persistent.IsValid){ this.PersistentEntities[Entry.Data.Persistent]=Handles.Entities[Entry.Handle.Index]; }
        }
        foreach(var Entry in Scene.Scenes){
            var Members=new Entity[Entry.Entities.Count];
            for(var Index=0;Index<Members.Length;Index++){ Members[Index]=this.ResolveSnapshotReference(Entry.Entities[Index],Handles); }
            var Slot=this.SceneInstances.Resolve(Handles.Scenes[Entry.Handle.Slot])!;
            Slot.Root=this.ResolveSnapshotReference(Entry.Root,Handles);
            this.ReplaceSceneMembers(Slot,Entry.Handle.Slot,Members);
        }
        this.SceneOrdinals.Clear();
        foreach(var Pair in Scene.Ordinals){ this.SceneOrdinals.Add(Pair.Key,Pair.Value); }
        this.RestoreFreeEntities(Scene);
        this.RuntimeState.RestoredEntities=Scene.Entities.Where(Entry=>Handles.Entities[Entry.Handle.Index]!=Entry.Handle)
            .ToDictionary(static Entry=>Entry.Handle,Entry=>Handles.Entities[Entry.Handle.Index]);
        this.RuntimeState.RestoredScenes=Scene.Scenes.Where(Entry=>Handles.Scenes[Entry.Handle.Slot]!=Entry.Handle)
            .ToDictionary(static Entry=>Entry.Handle,Entry=>Handles.Scenes[Entry.Handle.Slot]);
    }

    /// <summary>保存しない物で、この場面に付いている物は、一覧に残す。残さないと、場面を消しても消えない。前と同じ場所が空いていれば、そこに置く。</summary>
    private void ReplaceSceneMembers(SceneInstanceSlot Slot,int SceneSlot,Entity[]Members){
        var Listed=Members.ToHashSet();
        List<Entity>Kept=[];
        for(var Index=0;Index<Slot.Entities.Count;Index++){
            var Entity=Slot.Entities.GetRefUnchecked(Index);
            if(this.IsAlive(Entity)&&this.EntityArchetypeIndices.GetRefUnchecked(Entity.Index).SceneSlot==SceneSlot&&Listed.Add(Entity)){
                if(Index<Members.Length&&Members[Index]==default){ Members[Index]=Entity; } else { Kept.Add(Entity); }
            }
        }
        Slot.Entities.Clear();
        foreach(var Entity in Members){ Slot.Entities.Add(Entity); }
        foreach(var Entity in Kept){ Slot.Entities.Add(Entity); }
    }

    /// <summary>空き番号は後ろから使う。保存した並びを後ろに、保存した時は空いていなかった番号を、小さい方から使うように前へ置く。</summary>
    private void RestoreFreeEntities(EcsSnapshotSceneState Scene){
        if(Scene.Entities.Count==0){ return; }
        var Listed=Scene.FreeEntities.Select(static Entry=>Entry.Index).ToHashSet();
        this.FreeEntityIndices.Clear();
        for(var Index=this.EntityArchetypeIndices.Count-1;Index>=0;Index--){
            if(!Listed.Contains(Index)&&this.IsFreeSlot(Index)){ this.FreeEntityIndices.Add(Index); }
        }
        foreach(var Entry in Scene.FreeEntities){
            if(!this.IsFreeSlot(Entry.Index)){ continue; }
            ref var Row=ref this.EntityArchetypeIndices.GetRefUnchecked(Entry.Index);
            Row.Entity=new(Entry.Index,Math.Max(Entry.Generation,Row.Entity.Generation));
            this.FreeEntityIndices.Add(Entry.Index);
        }
    }
}
