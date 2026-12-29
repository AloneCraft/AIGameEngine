using System.ComponentModel;

namespace CSharpGameEngine.Entities;

public sealed partial class World {
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly SceneInstanceTable SceneInstances=new();
    private readonly Dictionary<ulong,int>SceneOrdinals=new();

    /// <summary>
    /// ADR-0078／M0113：このWorldにおける、次のシーン定義インスタンスの序数（最初は0、その後は生成順に1、2、…）。
    /// 生成された<c>Instantiate</c>で序数を使うと、2つ目以降のシーンインスタンスの物理安定IDが最初のものと異なる
    ///（<see cref="SceneStableIds.ForInstance"/>）。最初のインスタンスは定義そのもののIDを維持する。
    /// </summary>
    public int TakeSceneOrdinal(ulong SceneKey){
        this.SceneOrdinals.TryGetValue(SceneKey,out var Ordinal);
        this.SceneOrdinals[SceneKey]=Ordinal+1;
        return Ordinal;
    }

    /// <summary>新しいSceneインスタンスを確保する。生成された<c>Instantiate</c>だけが呼ぶ。</summary>
    public SceneInstance BeginSceneInstance()=>this.BeginSceneInstance(null);

    public SceneInstance BeginSceneInstance(string? Definition){
        this.AssertDirectStructuralMutationAllowed();
        return this.SceneInstances.Allocate(Definition:Definition);
    }

    public SceneInstance BeginSceneInstanceDeferred()=>this.BeginSceneInstanceDeferred(null);

    public SceneInstance BeginSceneInstanceDeferred(string? Definition){
        var Instance=this.SceneInstances.Allocate(Active:false,Definition:Definition);
        this.Commands.BeginScene(Instance);
        return Instance;
    }

    /// <summary>
    /// 生成済みのEntityをSceneへ帰属させ、<b>そのまま返す</b>(生成コードが
    /// <c>World.AttachToScene(Instance, ArchetypeNN.Create(...))</c>と入れ子で書けるようにするため)。
    /// ゲームプレイが実行時に作ったEntityを後からSceneへ加えることもできる。
    /// </summary>
    public Entity AttachToScene(SceneInstance Instance,Entity Entity){
        this.AssertDirectStructuralMutationAllowed();
        if(this.SceneInstances.Resolve(Instance) is not { } Slot||!this.IsAlive(Entity)){
            return Entity;
        }
        ref var Location=ref this.EntityArchetypeIndices.GetRefUnchecked(Entity.Id);
        Location.Cell=default;
        Location.SceneSlot=Instance.Slot;
        Slot.Entities.Add(Entity);
        return Entity;
    }

    public Entity AttachToSceneDeferred(SceneInstance Instance,Entity Entity){
        if(this.SceneInstances.ResolvePending(Instance)is null||(!this.IsAlive(Entity)&&!this.IsReserved(Entity))){
            throw new InvalidOperationException("A deferred scene attachment requires matching pending handles.");
        }
        this.Commands.AttachScene(Instance,Entity);
        return Entity;
    }

    public void EndSceneInstance(SceneInstance Instance,Entity Root){
        this.AssertDirectStructuralMutationAllowed();
        if(this.SceneInstances.Resolve(Instance) is { } Slot){
            Slot.Root=Root;
        }
    }

    public void EndSceneInstanceDeferred(SceneInstance Instance,Entity Root){
        if(this.SceneInstances.ResolvePending(Instance)is null||(!this.IsAlive(Root)&&!this.IsReserved(Root))){
            throw new InvalidOperationException("A deferred scene root requires matching pending handles.");
        }
        this.Commands.EndScene(Instance,Root);
    }

    public bool IsSceneAlive(SceneInstance Instance){
        return this.SceneInstances.Resolve(Instance) is not null;
    }

    public Entity GetSceneRoot(SceneInstance Instance){
        if(this.SceneInstances.Resolve(Instance) is { } Slot){
            return Slot.Root;
        }
        return default;
    }

    /// <summary>
    /// このシーンインスタンスが追加したエンティティを、追加順で並べた一覧。
    /// 生成されたシーンではノード順（先行順：ノード、続いてその子ノード）となるため、インデックスNはシーンのN番目のノードを指す。
    /// </summary>
    public Entity[]GetSceneEntities(SceneInstance Instance){
        if(this.SceneInstances.Resolve(Instance) is not { } Slot){
            return [];
        }
        var Entities=new Entity[Slot.Entities.Count];
        for(var Index=0;Index<Entities.Length;Index++){
            Entities[Index]=Slot.Entities.GetRefUnchecked(Index);
        }
        return Entities;
    }

    /// <summary>このEntityを生成したScene。Scene直属でなければ<see cref="SceneInstance.None"/>。</summary>
    public SceneInstance GetOwningScene(Entity Entity){
        if(!this.IsAlive(Entity)){
            return SceneInstance.None;
        }
        return this.SceneInstances.ToInstance(this.EntityArchetypeIndices.GetRefUnchecked(Entity.Id).SceneSlot);
    }

    /// <summary>生成された Scene の定義名。手動のインスタンスや所有元のない Entity は null。</summary>
    public string? GetOwningSceneDefinition(Entity Entity)=>this.SceneInstances.Resolve(this.GetOwningScene(Entity))?.Definition;

    /// <summary>
    /// このSceneが生成したEntityだけを破棄する。<b>System実行中に呼んではならない</b> —
    /// swap-backが現在の<c>ref</c>を無効化するため。System内からは
    /// <see cref="UnloadSceneDeferred"/>を使うこと。
    /// </summary>
    public void UnloadScene(SceneInstance Instance){
        this.AssertDirectStructuralMutationAllowed();
        if(this.SceneInstances.Resolve(Instance) is not { } Slot){
            return;
        }
        for(var Index=Slot.Entities.Count-1;Index>=0;Index--){
            var Owned=Slot.Entities.GetRefUnchecked(Index);
            // 所有権は位置表のSceneSlotが正であり、この一覧は追記のみの記録にすぎない。別のSceneへ
            // 付け替えられたEntityは古い側の一覧にも残るため、現在の所有者が自分であることを確認してから
            // 破棄する(この確認が無いと、付け替え元のUnloadで新しいSceneのEntityを巻き添えに壊す)。
            if(this.IsAlive(Owned)&&this.EntityArchetypeIndices.GetRefUnchecked(Owned.Id).SceneSlot==Instance.Slot){
                this.Destroy(Owned);
            }
        }
        this.SceneInstances.Free(Instance);
    }

    public bool UnloadSceneDeferred(SceneInstance Instance){
        this.Commands.UnloadScene(Instance);
        return true;
    }

    /// <summary>
    /// Scene定義からRuntimeのEntity群を構築する唯一の公開API。
    /// <c>new MainScene()</c>は行われず(SGが生成partialへprivateコンストラクターを出す)、
    /// Scene DSL自体も実行されない — 生成された<c>Instantiate</c>が
    /// <c>ArchetypeNN.Create</c>を直接呼ぶだけである。
    /// </summary>
    public SceneInstance InstantiateScene<TScene>()where TScene:ISceneDefinition{
        return TScene.Instantiate(this);
    }

    public SceneInstance InstantiateSceneDeferred<TScene>()where TScene:ISceneDefinition{
        return TScene.InstantiateDeferred(this);
    }
}
