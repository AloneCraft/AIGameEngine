using System.Text.Json;
using CSharpGameEngine.Contracts;

namespace CSharpGameEngine.Entities;

/// <summary>保存の中で Entity を指す番号。区画の物は <see cref="PersistentEntityId"/>、ほかの物は保存した時の位置表の番号で指す。</summary>
internal readonly record struct EcsSnapshotReference(int Slot,PersistentEntityId Persistent) {
    /// <summary>相手がいない。消えた Entity、作っていない Entity、保存しない Entity はどれもこれになる。</summary>
    internal static EcsSnapshotReference None=>new(-1,default);
    internal static EcsSnapshotReference At(int Slot)=>new(Slot,default);
    internal static EcsSnapshotReference Of(PersistentEntityId Persistent)=>new(-1,Persistent);
}

/// <summary>保存の中の番号から、読み直した World の実物への対応。</summary>
internal sealed class EcsSnapshotHandles {
    internal readonly Dictionary<int,Entity>Entities=[];
    internal readonly Dictionary<int,SceneInstance>Scenes=[];
}

/// <summary>
/// コンポーネントの中の <see cref="Entity"/> と <see cref="SceneInstance"/> を、保存の中の番号と結び付ける。
/// 番号と世代は World ごとに違うので、そのまま書くと、読み直した World で別の物を指す。
/// </summary>
internal abstract class EcsSnapshotReferences {
    protected abstract EcsSnapshotReference Of(Entity Value);
    protected abstract Entity Resolve(EcsSnapshotReference Reference);
    protected abstract int Of(SceneInstance Value);
    protected abstract SceneInstance ResolveScene(int Slot);

    /// <summary>番号は数、変わらない ID は文字列、相手なしは -1。<paramref name="References"/> が無ければ、要約値のために今の番号と世代をそのまま書く。</summary>
    internal static void Write(Utf8JsonWriter Writer,Entity Value,EcsSnapshotReferences?References){
        if(References is null){
            Writer.WriteStartObject();
            Writer.WriteNumber("Generation",Value.Generation);
            Writer.WriteNumber("Id",Value.Id);
            Writer.WriteNumber("Index",Value.Index);
            Writer.WriteEndObject();
            return;
        }
        var Reference=References.Of(Value);
        if(Reference.Persistent.IsValid){ Writer.WriteStringValue(Reference.Persistent.ToString()); } else { Writer.WriteNumberValue(Reference.Slot); }
    }

    internal static void Write(Utf8JsonWriter Writer,SceneInstance Value,EcsSnapshotReferences?References){
        if(References is null){
            Writer.WriteStartObject();
            Writer.WriteBoolean("IsNone",Value.IsNone);
            Writer.WriteNumber("Slot",Value.Slot);
            Writer.WriteNumber("Version",Value.Version);
            Writer.WriteEndObject();
            return;
        }
        Writer.WriteNumberValue(References.Of(Value));
    }

    internal static Entity ReadEntity(JsonElement Element,Utf8JsonWriter Writer,EcsSnapshotReferences References){
        EcsSnapshotReference Reference;
        if(Element.ValueKind==JsonValueKind.String){
            var Persistent=PersistentEntityId.Parse(Element.GetString()!);
            EcsSnapshotValueCodec.AssertText(Element,Persistent.ToString());
            if(!Persistent.IsValid){ throw new JsonException("Snapshot entity reference is invalid."); }
            Reference=EcsSnapshotReference.Of(Persistent);
        } else {
            Reference=EcsSnapshotReference.At(ReadSlot(Element));
        }
        var Value=References.Resolve(Reference);
        Write(Writer,Value,References);
        return Value;
    }

    internal static SceneInstance ReadScene(JsonElement Element,Utf8JsonWriter Writer,EcsSnapshotReferences References){
        var Value=References.ResolveScene(ReadSlot(Element));
        Write(Writer,Value,References);
        return Value;
    }

    private static int ReadSlot(JsonElement Element){
        if(Element.ValueKind!=JsonValueKind.Number||!Element.TryGetInt32(out var Slot)||Slot<-1){ throw new JsonException("Snapshot reference is invalid."); }
        EcsSnapshotValueCodec.AssertNumber(Element,Slot.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Slot;
    }
}

/// <summary>動いている World の物と結び付ける。保存と、読み直した値の書き込みに使う。</summary>
internal sealed class EcsSnapshotWorldReferences(World World,Func<Entity,EcsSnapshotReference>ReferenceOf,EcsSnapshotHandles Handles):EcsSnapshotReferences {
    protected override EcsSnapshotReference Of(Entity Value)=>ReferenceOf(Value);
    protected override Entity Resolve(EcsSnapshotReference Reference)=>World.ResolveSnapshotReference(Reference,Handles);
    protected override int Of(SceneInstance Value)=>World.IsSceneAlive(Value)?Value.Slot:-1;
    protected override SceneInstance ResolveScene(int Slot)=>
        Handles.Scenes.TryGetValue(Slot,out var Scene)&&World.IsSceneAlive(Scene)?Scene:SceneInstance.None;
}

/// <summary>
/// 保存の中だけで閉じた対応。World に触れる前に、値と番号が正しいかを調べるのに使う。
/// <paramref name="ReferenceOf"/> と <paramref name="SceneOf"/> を渡すと、保存した時の物が今も World にいるときだけ、今の番号に直して書く。
/// </summary>
internal sealed class EcsSnapshotDocumentReferences(EcsSnapshotSceneState?Scene,Func<Entity,EcsSnapshotReference>?ReferenceOf,Func<SceneInstance,int>?SceneOf):EcsSnapshotReferences {
    private readonly Dictionary<int,Entity>Entities=Scene?.Entities.ToDictionary(static Entry=>Entry.Handle.Index,static Entry=>Entry.Handle)??[];
    private readonly Dictionary<int,SceneInstance>Scenes=Scene?.Scenes.ToDictionary(static Entry=>Entry.Handle.Slot,static Entry=>Entry.Handle)??[];
    /// <summary>変わらない ID は、負の番号の Entity として値の中を通す。</summary>
    private readonly List<PersistentEntityId>Named=[];

    protected override EcsSnapshotReference Of(Entity Value){
        if(Value.Generation==0){ return EcsSnapshotReference.None; }
        if(Value.Index<0){ return EcsSnapshotReference.Of(this.Named[-1-Value.Index]); }
        return ReferenceOf is null?EcsSnapshotReference.At(Value.Index):ReferenceOf(Value);
    }

    protected override Entity Resolve(EcsSnapshotReference Reference){
        if(Reference.Persistent.IsValid){
            this.Named.Add(Reference.Persistent);
            return new(-this.Named.Count,1);
        }
        if(Reference.Slot<0){ return default; }
        return this.Entities.TryGetValue(Reference.Slot,out var Handle)?Handle:throw new JsonException($"Snapshot refers to entity {Reference.Slot}, which it does not contain.");
    }

    protected override int Of(SceneInstance Value){
        if(Value.Version==0){ return -1; }
        return SceneOf is null?Value.Slot:SceneOf(Value);
    }

    protected override SceneInstance ResolveScene(int Slot){
        if(Slot<0){ return SceneInstance.None; }
        return this.Scenes.TryGetValue(Slot,out var Handle)?Handle:throw new JsonException($"Snapshot refers to scene {Slot}, which it does not contain.");
    }
}
