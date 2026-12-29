using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using CSharpGameEngine.Contracts;

namespace CSharpGameEngine.Entities;

public static class EcsSnapshotArtifactCodec {
    private static readonly byte[]Magic=Encoding.ASCII.GetBytes("CGECSNP1");
    private static readonly UTF8Encoding StrictUtf8=new(false,true);
    /// <summary>区画だけの保存。</summary>
    private const uint CellVersion=2;
    /// <summary>区画の部分は版 2 と同じ形で、後ろに区画に属さない部分が続く。</summary>
    private const uint SceneVersion=3;
    /// <summary>位置表の番号の上限。壊れた保存の番号で、表を際限なく広げない。</summary>
    private const int MaximumSlots=10_000_000;
    private const int HeaderSize=80;
    private const int MaximumArtifactBytes=512*1024*1024;

    private ref struct SpanReader(ReadOnlySpan<byte>Data) {
        private readonly ReadOnlySpan<byte>Data=Data;
        public int Position { get;private set; }
        public readonly int Remaining=>this.Data.Length-this.Position;

        public ReadOnlySpan<byte>ReadSlice(int Length){
            if(Length<0||Length>this.Remaining){ throw new EndOfStreamException(); }
            var Slice=this.Data.Slice(this.Position,Length);
            this.Position+=Length;
            return Slice;
        }
        public byte[]ReadBytes(int Length)=>this.ReadSlice(Length).ToArray();
        public byte ReadByte()=>this.ReadSlice(1)[0];
        public bool ReadBoolean()=>this.ReadByte()!=0;
        public ushort ReadUInt16()=>BinaryPrimitives.ReadUInt16LittleEndian(this.ReadSlice(sizeof(ushort)));
        public int ReadInt32()=>BinaryPrimitives.ReadInt32LittleEndian(this.ReadSlice(sizeof(int)));
        public uint ReadUInt32()=>BinaryPrimitives.ReadUInt32LittleEndian(this.ReadSlice(sizeof(uint)));
        public ulong ReadUInt64()=>BinaryPrimitives.ReadUInt64LittleEndian(this.ReadSlice(sizeof(ulong)));
    }

    /// <summary>区画だけの保存を書く。読み直しても、区画に属さない物は変わらない。</summary>
    public static byte[]Write(string SchemaFingerprint,ulong Tick,string EventHash,IEnumerable<WorldCellId>CapturedCells,IEnumerable<EcsSnapshotEntityData>Entities)=>
        Write(SchemaFingerprint,Tick,EventHash,CapturedCells,Entities,null);

    public static byte[]Write(string SchemaFingerprint,ulong Tick,string EventHash,IEnumerable<WorldCellId>CapturedCells,IEnumerable<EcsSnapshotEntityData>Entities,EcsSnapshotSceneState?Scene){
        if(!IsHash(SchemaFingerprint)){ throw new ArgumentException("Snapshot schema fingerprint must be canonical SHA-256.",nameof(SchemaFingerprint)); }
        if(!IsHash(EventHash)){ throw new ArgumentException("Snapshot event hash must be canonical SHA-256.",nameof(EventHash)); }
        var Cells=CapturedCells.Distinct().Order().ToArray();
        if(Cells.Any(static Cell=>!Cell.IsValid)){ throw new ArgumentException("Snapshot captured cells must be valid.",nameof(CapturedCells)); }
        var CellSet=Cells.ToHashSet();
        EcsSnapshotEntityData[]OrderedEntities=Entities.Select(Canonicalize).OrderBy(static Entity=>Entity.Cell).ThenBy(static Entity=>Entity.Persistent.ToString(),StringComparer.Ordinal).ToArray();
        Scene=Canonicalize(Scene);
        ValidateCanonical(Cells,OrderedEntities,CellSet);
        ValidateScene(Scene,OrderedEntities);
        byte[]StateSection=WriteStateSection(Cells,OrderedEntities,Scene);
        string StateHash=Hash(StateSection);
        byte[]Payload;
        using(var Stream=new MemoryStream()){
            using var Writer=new BinaryWriter(Stream,new UTF8Encoding(false),true);
            Writer.Write(Tick);
            Writer.Write(Convert.FromHexString(StateHash));
            Writer.Write(Convert.FromHexString(EventHash));
            Writer.Write(StateSection);
            WriteGenerations(Writer,Scene);
            Writer.Flush();
            Payload=Stream.ToArray();
        }
        if(Payload.Length>MaximumArtifactBytes){ throw new InvalidOperationException("Snapshot artifact exceeds the maximum size."); }
        byte[]Result=new byte[checked(HeaderSize+Payload.Length)];
        Magic.CopyTo(Result,0);
        uint Version;
        if(Scene is null){ Version=CellVersion; }else{ Version=SceneVersion; }
        BinaryPrimitives.WriteUInt32LittleEndian(Result.AsSpan(8),Version);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(12),Payload.Length);
        Convert.FromHexString(SchemaFingerprint).CopyTo(Result,16);
        SHA256.HashData(Payload,Result.AsSpan(48,32));
        Payload.CopyTo(Result,HeaderSize);
        return Result;
    }

    /// <summary>
    /// 版 2（区画だけ）と版 3 の Snapshot を読む。区画の部分の形は同じなので、版 2 はそのまま読める。
    /// 版 1 は数値の形が違う。1.0 までセーブは互換を約束しないので、保存し直すよう案内して拒否する（ADR-0098 §5 の D）。
    /// </summary>
    public static bool TryRead(ReadOnlySpan<byte>Artifact,string ExpectedSchema,out EcsSnapshotDocument?Document,out EcsSnapshotError Error){
        Document=null;
        if(Artifact.Length<HeaderSize||!Artifact[..Magic.Length].SequenceEqual(Magic)){ Error=Create(EcsSnapshotErrorCode.InvalidHeader,"Snapshot magic/header is invalid.");return false; }
        var FormatVersion=BinaryPrimitives.ReadUInt32LittleEndian(Artifact[8..]);
        if(FormatVersion is not(CellVersion or SceneVersion)){ Error=Create(EcsSnapshotErrorCode.UnsupportedVersion,$"Snapshot version {FormatVersion} is unsupported; this engine reads only versions {CellVersion} and {SceneVersion}. Save the world again with this engine version.");return false; }
        int PayloadLength=BinaryPrimitives.ReadInt32LittleEndian(Artifact[12..]);
        if(PayloadLength<72||PayloadLength>MaximumArtifactBytes||Artifact.Length!=HeaderSize+PayloadLength){ Error=Create(EcsSnapshotErrorCode.InvalidLength,"Snapshot payload length is invalid.");return false; }
        string Schema=Convert.ToHexString(Artifact.Slice(16,32)).ToLowerInvariant();
        if(!string.Equals(Schema,ExpectedSchema,StringComparison.Ordinal)){ Error=Create(EcsSnapshotErrorCode.SchemaMismatch,$"Snapshot schema {Schema} does not match {ExpectedSchema}.");return false; }
        ReadOnlySpan<byte>Payload=Artifact[HeaderSize..];
        Span<byte>Checksum=stackalloc byte[32];
        SHA256.HashData(Payload,Checksum);
        if(!Checksum.SequenceEqual(Artifact.Slice(48,32))){ Error=Create(EcsSnapshotErrorCode.ChecksumMismatch,"Snapshot payload checksum is invalid.");return false; }
        try {
            var Reader=new SpanReader(Payload);
            ulong Tick=Reader.ReadUInt64();
            string StateHash=Convert.ToHexString(Reader.ReadSlice(32)).ToLowerInvariant();
            string EventHash=Convert.ToHexString(Reader.ReadSlice(32)).ToLowerInvariant();
            int StateOffset=Reader.Position;
            WorldCellId[]Cells=ReadCells(ref Reader);
            EcsSnapshotEntityData[]Entities=ReadEntities(ref Reader,Cells.ToHashSet());
            EcsSnapshotSceneState?Scene=null;
            if(FormatVersion==SceneVersion){ Scene=ReadScene(ref Reader); }
            int StateEnd=Reader.Position;
            Scene=ReadGenerations(ref Reader,Scene);
            if(Reader.Remaining!=0){ throw new InvalidDataException("Snapshot payload has trailing bytes."); }
            string ActualStateHash=Hash(Payload[StateOffset..StateEnd]);
            if(!string.Equals(StateHash,ActualStateHash,StringComparison.Ordinal)){ Error=Create(EcsSnapshotErrorCode.ChecksumMismatch,"Snapshot deterministic state hash is invalid.");return false; }
            if(!IsHash(EventHash)){ throw new InvalidDataException("Snapshot event hash is invalid."); }
            ValidateScene(Scene,Entities);
            Document=new EcsSnapshotDocument(Schema,Tick,StateHash,EventHash,Cells,Entities,Scene);
            Error=EcsSnapshotError.None;
            return true;
        } catch(Exception Ex)when(Ex is EndOfStreamException or InvalidDataException or IOException or ArgumentException or OverflowException){ Error=Create(EcsSnapshotErrorCode.InvalidPayload,$"Snapshot payload is invalid: {Ex.Message}");return false; }
    }

    public static byte[]Merge(EcsSnapshotDocument Previous,string SchemaFingerprint,ulong Tick,string EventHash,IEnumerable<WorldCellId>CapturedCells,IEnumerable<EcsSnapshotEntityData>Entities)=>
        Merge(Previous,SchemaFingerprint,Tick,EventHash,CapturedCells,Entities,null);

    /// <summary>前の保存から、今は読み込まれていない区画だけを引き継ぐ。区画に属さない部分は、いつも全部が World にあるので <paramref name="Scene"/> で置き換える。</summary>
    public static byte[]Merge(EcsSnapshotDocument Previous,string SchemaFingerprint,ulong Tick,string EventHash,IEnumerable<WorldCellId>CapturedCells,IEnumerable<EcsSnapshotEntityData>Entities,EcsSnapshotSceneState?Scene){
        ArgumentNullException.ThrowIfNull(Previous);
        if(!string.Equals(Previous.SchemaFingerprint,SchemaFingerprint,StringComparison.Ordinal)){ throw new InvalidOperationException("A snapshot can only merge with the current schema."); }
        WorldCellId[]ReplacementCells=CapturedCells.Distinct().ToArray();
        var Replacement=ReplacementCells.ToHashSet();
        var MergedCells=Previous.CapturedCells.Where(Cell=>!Replacement.Contains(Cell)).Concat(ReplacementCells);
        // 引き継ぐ区画から場面へ移った物は、今の場面の側だけを残す。
        var Moved=(Scene?.Entities??[]).Select(static Entity=>Entity.Data.Persistent).ToHashSet();
        var MergedEntities=Previous.Entities.Where(Entity=>!Replacement.Contains(Entity.Cell)&&!Moved.Contains(Entity.Persistent)).Concat(Entities);
        return Write(SchemaFingerprint,Tick,EventHash,MergedCells,MergedEntities,Scene);
    }

    public static EcsSnapshotDocument Filter(EcsSnapshotDocument Source,IReadOnlySet<WorldCellId>Cells){
        WorldCellId[]FilteredCells=Source.CapturedCells.Where(Cells.Contains).ToArray();
        EcsSnapshotEntityData[]FilteredEntities=Source.Entities.Where(Entity=>Cells.Contains(Entity.Cell)).ToArray();
        return new EcsSnapshotDocument(Source.SchemaFingerprint,Source.Tick,Source.StateHash,Source.EventHash,FilteredCells,FilteredEntities);
    }

    public static EcsSnapshotDocument CreateDocument(string Schema,ulong Tick,string EventHash,IEnumerable<WorldCellId>CapturedCells,IEnumerable<EcsSnapshotEntityData>Entities,EcsSnapshotSceneState?Scene){
        if(!IsHash(Schema)||!IsHash(EventHash)){ throw new ArgumentException("Snapshot hashes must be canonical."); }
        var Cells=CapturedCells.Distinct().Order().ToArray();
        if(Cells.Any(static Cell=>!Cell.IsValid)){ throw new ArgumentException("Snapshot cells must be valid."); }
        var Ordered=Entities.Select(Canonicalize).OrderBy(static Entity=>Entity.Cell).ThenBy(static Entity=>Entity.Persistent.ToString(),StringComparer.Ordinal).ToArray();
        Scene=Canonicalize(Scene);
        ValidateCanonical(Cells,Ordered,Cells.ToHashSet());
        ValidateScene(Scene,Ordered);
        var StateSection=WriteStateSection(Cells,Ordered,Scene);
        if(StateSection.Length>MaximumArtifactBytes-72){ throw new InvalidOperationException("Normalized snapshot exceeds the maximum size."); }
        return new EcsSnapshotDocument(Schema,Tick,Hash(StateSection),EventHash,Cells,Ordered,Scene);
    }

    private static EcsSnapshotEntityData Canonicalize(EcsSnapshotEntityData Entity)=>Entity with{Components=Entity.Components.OrderBy(static Component=>Component.TypeId,StringComparer.Ordinal).Select(static Component=>Component with{Payload=(byte[])Component.Payload.Clone()}).ToArray()};

    private static void ValidateCanonical(WorldCellId[]Cells,EcsSnapshotEntityData[]Entities,HashSet<WorldCellId>CellSet){
        var Persistent=new HashSet<PersistentEntityId>();
        foreach(var Entity in Entities){
            if(!Entity.Cell.IsValid||!Entity.Persistent.IsValid||!CellSet.Contains(Entity.Cell)){ throw new ArgumentException("Snapshot entity identity or captured cell is invalid."); }
            if(!Persistent.Add(Entity.Persistent)){ throw new ArgumentException("Snapshot persistent entity IDs must be globally unique."); }
            ValidateComponents(Entity);
        }
    }

    private static void ValidateComponents(EcsSnapshotEntityData Entity){
        if(!IsHash(Entity.ArchetypeKey)){ throw new ArgumentException("Snapshot archetype key must be canonical SHA-256."); }
        string?Previous=null;
        foreach(var Component in Entity.Components){
            if(string.IsNullOrWhiteSpace(Component.TypeId)||Component.Payload is null||Component.Payload.Length==0){ throw new ArgumentException("Snapshot component metadata/payload is invalid."); }
            if(Previous is not null&&string.CompareOrdinal(Previous,Component.TypeId)>=0){ throw new ArgumentException("Snapshot components must have unique canonical order."); }
            Previous=Component.TypeId;
        }
    }

    private static EcsSnapshotSceneState?Canonicalize(EcsSnapshotSceneState?Scene){
        if(Scene is null){ return null; }
        return Scene with{Entities=[..Scene.Entities.OrderBy(static Entity=>Entity.Handle.Index).Select(static Entity=>Entity with{Data=Canonicalize(Entity.Data)})]};
    }

    /// <summary>番号の重なり、相手のいない番号、抜けのある順番を、World に触れる前に見つける。</summary>
    private static void ValidateScene(EcsSnapshotSceneState?Scene,EcsSnapshotEntityData[]CellEntities){
        if(Scene is null){ return; }
        var SceneSlots=new HashSet<int>();
        void AddScene(SceneInstance Handle){
            if((uint)Handle.Slot>=MaximumSlots||Handle.Version<=0||!SceneSlots.Add(Handle.Slot)){ throw new ArgumentException("Snapshot scene handles must be valid and unique."); }
        }
        foreach(var Entry in Scene.Scenes){ AddScene(Entry.Handle); }
        var Alive=SceneSlots.ToHashSet();
        foreach(var Handle in Scene.FreeScenes){ AddScene(Handle); }
        var Slots=new HashSet<int>();
        void AddEntity(Entity Handle){
            if((uint)Handle.Index>=MaximumSlots||Handle.Generation==0||!Slots.Add(Handle.Index)){ throw new ArgumentException("Snapshot entity handles must be valid and unique."); }
        }
        var Persistent=CellEntities.Select(static Entity=>Entity.Persistent).ToHashSet();
        var Rows=new Dictionary<string,HashSet<int>>(StringComparer.Ordinal);
        var Previous=-1;
        foreach(var Entity in Scene.Entities){
            AddEntity(Entity.Handle);
            if(Entity.Handle.Index<=Previous){ throw new ArgumentException("Snapshot scene entities are not canonically ordered."); }
            Previous=Entity.Handle.Index;
            if(Entity.Data.Cell.IsValid||(Entity.SceneSlot!=-1&&!Alive.Contains(Entity.SceneSlot))){ throw new ArgumentException("Snapshot scene entity has an invalid owner."); }
            if(Entity.Data.Persistent.IsValid&&!Persistent.Add(Entity.Data.Persistent)){ throw new ArgumentException("Snapshot persistent entity IDs must be globally unique."); }
            ValidateComponents(Entity.Data);
            if(!Rows.TryGetValue(Entity.Data.ArchetypeKey,out var Used)){ Rows.Add(Entity.Data.ArchetypeKey,Used=[]); }
            if(Entity.Row<0||!Used.Add(Entity.Row)){ throw new ArgumentException("Snapshot scene entity rows must be unique."); }
        }
        if(Rows.Values.Any(static Used=>Used.Max()!=Used.Count-1)){ throw new ArgumentException("Snapshot scene entity rows must be contiguous."); }
        foreach(var Entry in Scene.Scenes){
            foreach(var Reference in Entry.Entities.Prepend(Entry.Root)){
                if(!Reference.Persistent.IsValid&&Reference.Slot!=-1&&!Slots.Contains(Reference.Slot)){ throw new ArgumentException("Snapshot scene refers to a missing entity."); }
            }
        }
        foreach(var Handle in Scene.FreeEntities){ AddEntity(Handle); }
        for(var Index=0;Index<Scene.Ordinals.Count;Index++){
            if(Scene.Ordinals[Index].Value<=0||(Index>0&&Scene.Ordinals[Index-1].Key>=Scene.Ordinals[Index].Key)){ throw new ArgumentException("Snapshot scene ordinals are not canonical."); }
        }
    }

    private static byte[]WriteStateSection(IReadOnlyList<WorldCellId>Cells,IReadOnlyList<EcsSnapshotEntityData>Entities,EcsSnapshotSceneState?Scene){
        using var Stream=new MemoryStream();
        using var Writer=new BinaryWriter(Stream,new UTF8Encoding(false),true);
        Writer.Write(Cells.Count);
        foreach(WorldCellId Cell in Cells){ WriteString(Writer,Cell.ToString()); }
        Writer.Write(Entities.Count);
        foreach(var Entity in Entities){
            WriteString(Writer,Entity.Cell.ToString());
            WriteString(Writer,Entity.Persistent.ToString());
            WriteComponents(Writer,Entity);
        }
        if(Scene is not null){ WriteScene(Writer,Scene); }
        Writer.Flush();
        return Stream.ToArray();
    }

    private static void WriteComponents(BinaryWriter Writer,EcsSnapshotEntityData Entity){
        Writer.Write(Convert.FromHexString(Entity.ArchetypeKey));
        Writer.Write(Entity.Enabled);
        Writer.Write(Entity.Components.Count);
        foreach(var Component in Entity.Components){ WriteString(Writer,Component.TypeId);Writer.Write(Component.Enabled);Writer.Write(Component.Payload.Length);Writer.Write(Component.Payload); }
    }

    private static void WriteScene(BinaryWriter Writer,EcsSnapshotSceneState Scene){
        Writer.Write(Scene.Entities.Count);
        foreach(var Entity in Scene.Entities){
            Writer.Write(Entity.Handle.Index);
            Writer.Write(Entity.SceneSlot);
            Writer.Write(Entity.Row);
            Writer.Write(Entity.Data.Persistent.IsValid);
            if(Entity.Data.Persistent.IsValid){ WriteString(Writer,Entity.Data.Persistent.ToString()); }
            WriteComponents(Writer,Entity.Data);
        }
        Writer.Write(Scene.Scenes.Count);
        foreach(var Entry in Scene.Scenes){
            Writer.Write(Entry.Handle.Slot);
            Writer.Write(Entry.Definition is not null);
            if(Entry.Definition is not null){ WriteString(Writer,Entry.Definition); }
            WriteReference(Writer,Entry.Root);
            Writer.Write(Entry.Entities.Count);
            foreach(var Reference in Entry.Entities){ WriteReference(Writer,Reference); }
        }
        Writer.Write(Scene.FreeEntities.Count);
        foreach(var Handle in Scene.FreeEntities){ Writer.Write(Handle.Index); }
        Writer.Write(Scene.FreeScenes.Count);
        foreach(var Handle in Scene.FreeScenes){ Writer.Write(Handle.Slot); }
        Writer.Write(Scene.Ordinals.Count);
        foreach(var Pair in Scene.Ordinals){ Writer.Write(Pair.Key);Writer.Write(Pair.Value); }
    }

    /// <summary>
    /// 番号の世代。同じ World の物かを見分け、別に起動した World では番号ごと同じに戻すために持つ。
    /// 巻き戻すと世代だけが進むので、状態の要約値には入れない。
    /// </summary>
    private static void WriteGenerations(BinaryWriter Writer,EcsSnapshotSceneState?Scene){
        if(Scene is null){ return; }
        foreach(var Entity in Scene.Entities){ Writer.Write(Entity.Handle.Generation); }
        foreach(var Entry in Scene.Scenes){ Writer.Write(Entry.Handle.Version); }
        foreach(var Handle in Scene.FreeEntities){ Writer.Write(Handle.Generation); }
        foreach(var Handle in Scene.FreeScenes){ Writer.Write(Handle.Version); }
    }

    private static void WriteReference(BinaryWriter Writer,EcsSnapshotReference Reference){
        Writer.Write(Reference.Persistent.IsValid);
        if(Reference.Persistent.IsValid){ WriteString(Writer,Reference.Persistent.ToString()); }else{ Writer.Write(Reference.Slot); }
    }

    private static EcsSnapshotReference ReadReference(ref SpanReader Reader){
        if(ReadFlag(ref Reader)){ return EcsSnapshotReference.Of(ReadPersistent(ref Reader)); }
        return EcsSnapshotReference.At(Reader.ReadInt32());
    }

    private static EcsSnapshotSceneState ReadScene(ref SpanReader Reader){
        var Entities=new EcsSnapshotSceneEntity[ReadCount(ref Reader,"scene entity")];
        for(var Index=0;Index<Entities.Length;Index++){
            var Handle=new Entity(Reader.ReadInt32());
            var SceneSlot=Reader.ReadInt32();
            var Row=Reader.ReadInt32();
            PersistentEntityId Persistent=default;
            if(ReadFlag(ref Reader)){ Persistent=ReadPersistent(ref Reader); }
            Entities[Index]=new(Handle,SceneSlot,Row,ReadComponents(ref Reader,default,Persistent));
        }
        var Scenes=new EcsSnapshotSceneInstance[ReadCount(ref Reader,"scene")];
        for(var Index=0;Index<Scenes.Length;Index++){
            var Handle=new SceneInstance(Reader.ReadInt32(),1);
            string?Definition=null;
            if(ReadFlag(ref Reader)){ Definition=ReadString(ref Reader); }
            var Root=ReadReference(ref Reader);
            var Members=new EcsSnapshotReference[ReadCount(ref Reader,"scene member")];
            for(var Member=0;Member<Members.Length;Member++){ Members[Member]=ReadReference(ref Reader); }
            Scenes[Index]=new(Handle,Definition,Root,Members);
        }
        var FreeEntities=new Entity[ReadCount(ref Reader,"free entity")];
        for(var Index=0;Index<FreeEntities.Length;Index++){ FreeEntities[Index]=new(Reader.ReadInt32()); }
        var FreeScenes=new SceneInstance[ReadCount(ref Reader,"free scene")];
        for(var Index=0;Index<FreeScenes.Length;Index++){ FreeScenes[Index]=new(Reader.ReadInt32(),1); }
        var Ordinals=new KeyValuePair<ulong,int>[ReadCount(ref Reader,"scene ordinal")];
        for(var Index=0;Index<Ordinals.Length;Index++){ Ordinals[Index]=new(Reader.ReadUInt64(),Reader.ReadInt32()); }
        return new(Entities,Scenes,FreeEntities,FreeScenes,Ordinals);
    }

    private static EcsSnapshotSceneState?ReadGenerations(ref SpanReader Reader,EcsSnapshotSceneState?Scene){
        if(Scene is null){ return null; }
        var Entities=new EcsSnapshotSceneEntity[Scene.Entities.Count];
        for(var Index=0;Index<Entities.Length;Index++){
            var Entry=Scene.Entities[Index];
            Entities[Index]=Entry with{Handle=new(Entry.Handle.Index,Reader.ReadUInt32())};
        }
        var Scenes=new EcsSnapshotSceneInstance[Scene.Scenes.Count];
        for(var Index=0;Index<Scenes.Length;Index++){
            var Entry=Scene.Scenes[Index];
            Scenes[Index]=Entry with{Handle=new(Entry.Handle.Slot,Reader.ReadInt32())};
        }
        var FreeEntities=new Entity[Scene.FreeEntities.Count];
        for(var Index=0;Index<FreeEntities.Length;Index++){ FreeEntities[Index]=new(Scene.FreeEntities[Index].Index,Reader.ReadUInt32()); }
        var FreeScenes=new SceneInstance[Scene.FreeScenes.Count];
        for(var Index=0;Index<FreeScenes.Length;Index++){ FreeScenes[Index]=new(Scene.FreeScenes[Index].Slot,Reader.ReadInt32()); }
        return Scene with{Entities=Entities,Scenes=Scenes,FreeEntities=FreeEntities,FreeScenes=FreeScenes};
    }

    private static WorldCellId[]ReadCells(ref SpanReader Reader){
        int Count=ReadCount(ref Reader,"captured cell",10_000_000);
        var Cells=new WorldCellId[Count];
        WorldCellId Previous=default;
        for(int Index=0;Index<Count;Index++){
            if(!WorldCellId.TryParse(ReadString(ref Reader),out var Cell)||!Cell.IsValid){ throw new InvalidDataException("Snapshot captured cell ID is invalid."); }
            if(Index>0&&Previous.CompareTo(Cell)>=0){ throw new InvalidDataException("Snapshot captured cells are not canonically ordered and unique."); }
            Cells[Index]=Cell;
            Previous=Cell;
        }
        return Cells;
    }

    private static EcsSnapshotEntityData[]ReadEntities(ref SpanReader Reader,HashSet<WorldCellId>Cells){
        int Count=ReadCount(ref Reader,"entity",10_000_000);
        var Entities=new EcsSnapshotEntityData[Count];
        var PersistentIds=new HashSet<PersistentEntityId>();
        WorldCellId PreviousCell=default;
        string?PreviousPersistent=null;
        for(int Index=0;Index<Count;Index++){
            if(!WorldCellId.TryParse(ReadString(ref Reader),out var Cell)||!Cells.Contains(Cell)){ throw new InvalidDataException("Snapshot entity cell is not captured."); }
            var Persistent=ReadPersistent(ref Reader);
            if(!PersistentIds.Add(Persistent)){ throw new InvalidDataException("Snapshot persistent entity IDs are invalid or duplicated."); }
            if(Index>0&&(PreviousCell.CompareTo(Cell)>0||(PreviousCell==Cell&&string.CompareOrdinal(PreviousPersistent,Persistent.ToString())>=0))){ throw new InvalidDataException("Snapshot entities are not canonically ordered."); }
            Entities[Index]=ReadComponents(ref Reader,Cell,Persistent);
            PreviousCell=Cell;
            PreviousPersistent=Persistent.ToString();
        }
        return Entities;
    }

    private static EcsSnapshotEntityData ReadComponents(ref SpanReader Reader,WorldCellId Cell,PersistentEntityId Persistent){
        string ArchetypeKey=Convert.ToHexString(Reader.ReadSlice(32)).ToLowerInvariant();
        bool Enabled=Reader.ReadBoolean();
        int ComponentCount=ReadCount(ref Reader,"component",128);
        var Components=new EcsSnapshotComponentData[ComponentCount];
        string?PreviousType=null;
        for(int ComponentIndex=0;ComponentIndex<ComponentCount;ComponentIndex++){
            string TypeId=ReadString(ref Reader);
            if(string.IsNullOrWhiteSpace(TypeId)||(PreviousType is not null&&string.CompareOrdinal(PreviousType,TypeId)>=0)){ throw new InvalidDataException("Snapshot components are not canonically ordered and unique."); }
            bool ComponentEnabled=Reader.ReadBoolean();
            int Length=ReadCount(ref Reader,"component payload byte",64*1024*1024);
            if(Length==0){ throw new InvalidDataException("Snapshot component payload is empty."); }
            Components[ComponentIndex]=new EcsSnapshotComponentData(TypeId,ComponentEnabled,Reader.ReadBytes(Length));
            PreviousType=TypeId;
        }
        return new EcsSnapshotEntityData(Cell,Persistent,ArchetypeKey,Enabled,Components);
    }

    private static PersistentEntityId ReadPersistent(ref SpanReader Reader){
        PersistentEntityId Persistent;
        try { Persistent=PersistentEntityId.Parse(ReadString(ref Reader)); }catch(FormatException){ throw new InvalidDataException("Snapshot persistent entity ID is invalid."); }
        if(!Persistent.IsValid){ throw new InvalidDataException("Snapshot persistent entity IDs are invalid or duplicated."); }
        return Persistent;
    }

    private static bool ReadFlag(ref SpanReader Reader)=>Reader.ReadByte() switch{ 0=>false,1=>true,_=>throw new InvalidDataException("Snapshot flag is invalid.") };
    /// <summary>1 つに 1 バイト以上を使う物の数。残りのバイト数より多ければ、場所を確保する前に断る。</summary>
    private static int ReadCount(ref SpanReader Reader,string Name)=>ReadCount(ref Reader,Name,Reader.Remaining);
    private static int ReadCount(ref SpanReader Reader,string Name,int Maximum){ int Value=Reader.ReadInt32();if(Value<0||Value>Maximum){ throw new InvalidDataException($"Snapshot {Name} count is invalid."); }return Value; }
    private static void WriteString(BinaryWriter Writer,string Value){ byte[]Bytes=Encoding.UTF8.GetBytes(Value);if(Bytes.Length>ushort.MaxValue){ throw new InvalidOperationException("Snapshot string exceeds the canonical limit."); }Writer.Write((ushort)Bytes.Length);Writer.Write(Bytes); }
    private static string ReadString(ref SpanReader Reader){
        int Length=Reader.ReadUInt16();
        ReadOnlySpan<byte>Bytes=Reader.ReadSlice(Length);
        string Value=StrictUtf8.GetString(Bytes);
        if(Encoding.UTF8.GetByteCount(Value)!=Bytes.Length){ throw new InvalidDataException("Snapshot string is not canonical UTF-8."); }
        if(Length<=256){
            Span<byte>RoundTrip=stackalloc byte[Length];
            Encoding.UTF8.GetBytes(Value,RoundTrip);
            if(!RoundTrip.SequenceEqual(Bytes)){ throw new InvalidDataException("Snapshot string is not canonical UTF-8."); }
        }else{
            var RoundTrip=new byte[Length];
            Encoding.UTF8.GetBytes(Value,RoundTrip);
            if(!RoundTrip.AsSpan().SequenceEqual(Bytes)){ throw new InvalidDataException("Snapshot string is not canonical UTF-8."); }
        }
        return Value;
    }
    private static string Hash(ReadOnlySpan<byte>Bytes){
        Span<byte>Digest=stackalloc byte[32];
        SHA256.HashData(Bytes,Digest);
        return Convert.ToHexString(Digest).ToLowerInvariant();
    }
    private static bool IsHash(string?Value)=>Value is{Length:64}&&Value.All(static Character=>(Character>='0'&&Character<='9')||(Character>='a'&&Character<='f'));
    private static EcsSnapshotError Create(EcsSnapshotErrorCode Code,string Message)=>new(Code,Message);
}
