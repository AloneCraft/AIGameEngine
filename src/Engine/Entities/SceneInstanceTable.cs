namespace AIGameEngine.Entities;

/// <summary>1つのSceneインスタンスが所有する情報。スロットは<see cref="SceneInstanceTable"/>が再利用する。</summary>
public sealed class SceneInstanceSlot{
    /// <summary>スロット再利用時に加算する。古い<see cref="SceneInstance"/>ハンドルはこれで弾かれる。</summary>
    public int Version;

    public bool Alive;

    public bool Reserved;

    public Entity Root;
    public string? Definition;

    /// <summary>
    /// このSceneが生成したEntity。<c>UnloadScene</c>はこれを辿って破棄する。
    /// ゲームプレイ側が個別に破棄したEntityは死んだハンドルとして残るが、破棄は冪等なので問題ない。
    /// </summary>
    public readonly ChunkBuffer<Entity>Entities=new();
}

/// <summary>
/// <c>World</c>が持つSceneインスタンスの表(ADR-0040)。
///
/// <para>
/// <c>List</c>/<c>Stack</c>の使用は「Runtime reflectionと<c>Dictionary&lt;Type,…&gt;</c>による
/// query/archetype dispatchを導入しない」という制約に触れない。禁止されているのは型をキーにした
/// 動的ディスパッチであって、通常のコレクションではない。ここは毎フレーム走る経路でもない。
/// </para>
/// </summary>
public sealed class SceneInstanceTable{
    private readonly List<SceneInstanceSlot>Slots=[];

    private readonly Stack<int>FreeSlots=new();

    public SceneInstance Allocate(bool Active=true,string? Definition=null){
        if(this.FreeSlots.Count>0){
            var ReusedIndex=this.FreeSlots.Pop();
            SceneInstanceSlot Reused=this.Slots[ReusedIndex];
            Reused.Alive=Active;
            Reused.Reserved=!Active;
            Reused.Root=default;
            Reused.Definition=Definition;
            return new SceneInstance(ReusedIndex,Reused.Version);
        }

        // 世代を1から始めることで、default(SceneInstance)(= Slot 0 / Version 0)が
        // 実在するスロット0と一致しなくなる。
        SceneInstanceSlot Created=new(){Version=1,Alive=Active,Reserved=!Active,Definition=Definition};
        this.Slots.Add(Created);
        return new SceneInstance(this.Slots.Count-1,Created.Version);
    }

    /// <summary>世代が一致しない(= 既にUnloadされた)ハンドルは<c>null</c>を返す。</summary>
    public SceneInstanceSlot?Resolve(SceneInstance Instance){
        if((uint)Instance.Slot>=(uint)this.Slots.Count){
            return null;
        }

        SceneInstanceSlot Slot=this.Slots[Instance.Slot];
        return Slot.Alive&&Slot.Version==Instance.Version?Slot:null;
    }

    public SceneInstanceSlot?ResolvePending(SceneInstance Instance){
        if((uint)Instance.Slot>=(uint)this.Slots.Count){return null;}
        SceneInstanceSlot Slot=this.Slots[Instance.Slot];
        return (Slot.Alive||Slot.Reserved)&&Slot.Version==Instance.Version?Slot:null;
    }

    public void Activate(SceneInstance Instance){
        if(this.ResolvePending(Instance)is not {}Slot||!Slot.Reserved){
            throw new InvalidOperationException("The scene reservation is stale or already active.");
        }
        Slot.Reserved=false;
        Slot.Alive=true;
    }

    public void Free(SceneInstance Instance){
        if(this.ResolvePending(Instance) is not {} Slot){
            return;
        }

        Slot.Alive=false;
        Slot.Reserved=false;
        Slot.Version++;
        Slot.Root=default;
        Slot.Definition=null;
        Slot.Entities.Clear();
        this.FreeSlots.Push(Instance.Slot);
    }

    /// <summary>保存のために、生きている場面を番号順に書き出す。</summary>
    public EcsSnapshotSceneInstance[]Capture(Func<Entity,EcsSnapshotReference>ReferenceOf){
        List<EcsSnapshotSceneInstance>Result=[];
        for(var Index=0;Index<this.Slots.Count;Index++){
            var Slot=this.Slots[Index];
            if(!Slot.Alive){continue;}
            var Members=new EcsSnapshotReference[Slot.Entities.Count];
            for(var Member=0;Member<Members.Length;Member++){Members[Member]=ReferenceOf(Slot.Entities.GetRefUnchecked(Member));}
            Result.Add(new(new SceneInstance(Index,Slot.Version),Slot.Definition,ReferenceOf(Slot.Root),Members));
        }
        return [..Result];
    }

    /// <summary>空いた番号の並び。最後の物を、次の場面が使う。</summary>
    public SceneInstance[]CaptureFree()=>[..this.FreeSlots.Reverse().Select(Index=>new SceneInstance(Index,this.Slots[Index].Version))];

    /// <summary>保存した場面のうち、今も同じ物が生きている番号。</summary>
    public HashSet<int>Matching(IReadOnlyList<EcsSnapshotSceneInstance>Saved)=>
        [..Saved.Where(Entry=>this.Resolve(Entry.Handle)is {}Slot&&Slot.Definition==Entry.Definition).Select(static Entry=>Entry.Handle.Slot)];

    /// <summary>保存した場面と同じ番号の組にする。生き続けている場面はそのまま残す。Entity と同じく、世代は戻さない。中の一覧は、呼び出し側が続けて決める。</summary>
    public void Restore(EcsSnapshotSceneState Saved,HashSet<int>Kept,Dictionary<int,SceneInstance>Handles){
        for(var Index=0;Index<this.Slots.Count;Index++){
            if(this.Slots[Index].Alive&&!Kept.Contains(Index)){this.Free(new SceneInstance(Index,this.Slots[Index].Version));}
        }
        foreach(var Entry in Saved.Scenes){
            var Slot=this.Extend(Entry.Handle);
            Slot.Alive=true;
            Slot.Definition=Entry.Definition;
            Handles.Add(Entry.Handle.Slot,new SceneInstance(Entry.Handle.Slot,Slot.Version));
        }
        foreach(var Entry in Saved.FreeScenes){this.Extend(Entry);}
        var Listed=Saved.FreeScenes.Select(static Entry=>Entry.Slot).ToHashSet();
        this.FreeSlots.Clear();
        for(var Index=this.Slots.Count-1;Index>=0;Index--){
            if(!this.Slots[Index].Alive&&!Listed.Contains(Index)){this.FreeSlots.Push(Index);}
        }
        foreach(var Entry in Saved.FreeScenes){this.FreeSlots.Push(Entry.Slot);}
    }

    private SceneInstanceSlot Extend(SceneInstance Saved){
        while(this.Slots.Count<=Saved.Slot){this.Slots.Add(new(){Version=1});}
        var Slot=this.Slots[Saved.Slot];
        Slot.Version=Math.Max(Slot.Version,Saved.Version);
        return Slot;
    }

    /// <summary>位置表が持つスロット番号から、世代付きのハンドルへ復元する。</summary>
    public SceneInstance ToInstance(int SlotIndex){
        if((uint)SlotIndex>=(uint)this.Slots.Count){
            return SceneInstance.None;
        }

        SceneInstanceSlot Slot=this.Slots[SlotIndex];
        return Slot.Alive?new SceneInstance(SlotIndex,Slot.Version):SceneInstance.None;
    }

    /// <summary>生きている全 Scene インスタンスを順に訪れる。一覧のコピーは作らない。</summary>
    public void ForEachAlive(Action<SceneInstanceSlot> Visit){
        ArgumentNullException.ThrowIfNull(Visit);
        for(var Index=0;Index<this.Slots.Count;Index++){
            var Slot=this.Slots[Index];
            if(Slot.Alive){Visit(Slot);}
        }
    }
}
