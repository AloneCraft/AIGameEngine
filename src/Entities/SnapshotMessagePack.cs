using System.Buffers;
using System.Text;
using System.Text.Json;
using CSharpGameEngine.Contracts;
using MessagePack;

namespace CSharpGameEngine.Entities;

public static partial class EcsSnapshotArtifactCodec {
    // 64 bit 整数や IEEE 浮動小数点で表せない値も、元の数値表現のまま保持する。
    private const sbyte ExactNumberExtension=1;
    private const int MaximumComponentBytes=64*1024*1024;
    private const int MaximumValueDepth=64;
    private static readonly UTF8Encoding SnapshotUtf8=new(false,true);

    private static byte[] WriteMessagePack(ulong Tick,string StateHash,string EventHash,WorldCellId[] Cells,EcsSnapshotEntityData[] Entities){
        var Buffer=new ArrayBufferWriter<byte>();
        var Writer=new MessagePackWriter(Buffer);
        Writer.WriteArrayHeader(5);
        Writer.Write(Tick);
        Writer.Write(Convert.FromHexString(StateHash));
        Writer.Write(Convert.FromHexString(EventHash));
        Writer.WriteArrayHeader(Cells.Length);
        foreach(var Cell in Cells){Writer.Write(Cell.ToString());}
        Writer.WriteArrayHeader(Entities.Length);
        foreach(var Entity in Entities){
            Writer.WriteArrayHeader(5);
            Writer.Write(Entity.Cell.ToString());
            Writer.Write(Entity.Persistent.ToString());
            Writer.Write(Convert.FromHexString(Entity.ArchetypeKey));
            Writer.Write(Entity.Enabled);
            Writer.WriteArrayHeader(Entity.Components.Count);
            foreach(var Component in Entity.Components){
                Writer.WriteArrayHeader(3);
                Writer.Write(Component.TypeId);
                Writer.Write(Component.Enabled);
                if(Component.Payload.Length>MaximumComponentBytes){throw new InvalidOperationException("Snapshot component exceeds the maximum size.");}
                using var Value=JsonDocument.Parse(Component.Payload,new JsonDocumentOptions{MaxDepth=MaximumValueDepth});
                EcsSnapshotValueCodec.AssertCanonicalJson(Component.Payload,Value.RootElement);
                WriteComponentValue(ref Writer,Value.RootElement);
            }
        }
        Writer.Flush();
        return Buffer.WrittenSpan.ToArray();
    }

    private static void WriteComponentValue(ref MessagePackWriter Writer,JsonElement Value){
        switch(Value.ValueKind){
            case JsonValueKind.Object:
                Writer.WriteMapHeader(Value.EnumerateObject().Count());
                foreach(var Property in Value.EnumerateObject()){
                    Writer.Write(Property.Name);
                    WriteComponentValue(ref Writer,Property.Value);
                }
                break;
            case JsonValueKind.Array:
                Writer.WriteArrayHeader(Value.GetArrayLength());
                foreach(var Item in Value.EnumerateArray()){WriteComponentValue(ref Writer,Item);}
                break;
            case JsonValueKind.String:Writer.Write(Value.GetString());break;
            case JsonValueKind.Number:
                if(Value.TryGetInt64(out var Signed)&&Signed!=0){Writer.Write(Signed);}
                else if(Value.TryGetUInt64(out var Unsigned)&&Value.GetRawText()!="-0"){Writer.Write(Unsigned);}
                else{Writer.WriteExtensionFormat(new ExtensionResult(ExactNumberExtension,SnapshotUtf8.GetBytes(Value.GetRawText())));}
                break;
            case JsonValueKind.True:Writer.Write(true);break;
            case JsonValueKind.False:Writer.Write(false);break;
            case JsonValueKind.Null:Writer.WriteNil();break;
            default:throw new InvalidDataException("Unsupported snapshot value.");
        }
    }

    private static bool TryReadMessagePack(byte[] Payload,string Schema,out EcsSnapshotDocument? Document,out EcsSnapshotError Error){
        Document=null;
        try{
            var Reader=new MessagePackReader(Payload.AsMemory());
            ExpectArray(ref Reader,5);
            var Tick=Reader.ReadUInt64();
            var StateHash=ReadHash(ref Reader);
            var EventHash=ReadHash(ref Reader);
            var CellCount=ReadArrayCount(ref Reader,10_000_000);
            var Cells=new WorldCellId[CellCount];
            for(var Index=0;Index<Cells.Length;Index++){
                if(!WorldCellId.TryParse(ReadText(ref Reader,ushort.MaxValue),out var Cell)||!Cell.IsValid||
                    (Index>0&&Cells[Index-1].CompareTo(Cell)>=0)){
                    throw new InvalidDataException("Snapshot cells must be valid, canonically ordered and unique.");
                }
                Cells[Index]=Cell;
            }
            var EntityCount=ReadArrayCount(ref Reader,10_000_000);
            var Entities=new EcsSnapshotEntityData[EntityCount];
            for(var Index=0;Index<Entities.Length;Index++){
                ExpectArray(ref Reader,5);
                if(!WorldCellId.TryParse(ReadText(ref Reader,ushort.MaxValue),out var Cell)){
                    throw new InvalidDataException("Snapshot entity cell is invalid.");
                }
                var Persistent=PersistentEntityId.Parse(ReadText(ref Reader,ushort.MaxValue));
                var Archetype=ReadHash(ref Reader);
                var Enabled=Reader.ReadBoolean();
                var Components=new EcsSnapshotComponentData[ReadArrayCount(ref Reader,128)];
                for(var Component=0;Component<Components.Length;Component++){
                    ExpectArray(ref Reader,3);
                    var Type=ReadText(ref Reader,ushort.MaxValue);
                    var Active=Reader.ReadBoolean();
                    var Start=Reader.Consumed;
                    var Buffer=new ArrayBufferWriter<byte>();
                    using(var Json=new Utf8JsonWriter(Buffer)){
                        ReadComponentValue(ref Reader,Json,0);
                    }
                    if(Reader.Consumed-Start>MaximumComponentBytes||Buffer.WrittenCount>MaximumComponentBytes){
                        throw new InvalidDataException("Snapshot component exceeds the maximum size.");
                    }
                    Components[Component]=new(Type,Active,Buffer.WrittenSpan.ToArray());
                }
                if(Index>0){
                    var Previous=Entities[Index-1];
                    var Compare=Previous.Cell.CompareTo(Cell);
                    if(Compare>0||(Compare==0&&string.CompareOrdinal(Previous.Persistent.ToString(),Persistent.ToString())>=0)){
                        throw new InvalidDataException("Snapshot entities are not canonically ordered.");
                    }
                }
                Entities[Index]=new(Cell,Persistent,Archetype,Enabled,Components);
            }
            if(!Reader.End){throw new InvalidDataException("Snapshot payload has trailing bytes.");}
            ValidateCanonical(Cells,Entities,Cells.ToHashSet());
            if(Hash(WriteStateSection(Cells,Entities))!=StateHash){
                Error=Create(EcsSnapshotErrorCode.ChecksumMismatch,"Snapshot deterministic state hash is invalid.");
                return false;
            }
            Document=new(Schema,Tick,StateHash,EventHash,Cells,Entities);
            Error=EcsSnapshotError.None;
            return true;
        }catch(Exception Ex)when(Ex is MessagePackSerializationException or InvalidDataException or IOException or JsonException or ArgumentException or FormatException or OverflowException){
            Error=Create(EcsSnapshotErrorCode.InvalidPayload,$"Snapshot MessagePack payload is invalid: {Ex.Message}");
            return false;
        }
    }

    private static void ExpectArray(ref MessagePackReader Reader,int Size){
        if(Reader.ReadArrayHeader()!=Size){throw new InvalidDataException("Snapshot record has an unexpected field count.");}
    }

    private static int ReadArrayCount(ref MessagePackReader Reader,int Limit)=>CheckCount(ref Reader,Reader.ReadArrayHeader(),Limit,1);

    private static int CheckCount(ref MessagePackReader Reader,int Count,int Limit,int MinimumBytes){
        if(Count<0||Count>Limit||(long)Count*MinimumBytes>Reader.Sequence.Length-Reader.Consumed){
            throw new InvalidDataException("Snapshot collection count exceeds the payload or its limit.");
        }
        return Count;
    }

    private static string ReadHash(ref MessagePackReader Reader){
        var Bytes=Reader.ReadBytes();
        if(Bytes is not {Length:32} HashBytes){throw new InvalidDataException("Snapshot hash must contain exactly 32 bytes.");}
        return Convert.ToHexString(HashBytes.FirstSpan).ToLowerInvariant();
    }

    private static string ReadText(ref MessagePackReader Reader,int Limit){
        var Bytes=Reader.ReadStringSequence();
        if(Bytes is not { } Text||Text.Length>Limit){throw new InvalidDataException("Snapshot text is absent or exceeds its limit.");}
        return SnapshotUtf8.GetString(Text.FirstSpan);
    }

    private static void ReadComponentValue(ref MessagePackReader Reader,Utf8JsonWriter Json,int Depth){
        var Type=Reader.NextMessagePackType;
        if(Depth>=MaximumValueDepth&&Type is (MessagePackType.Map or MessagePackType.Array)){
            throw new InvalidDataException("Snapshot component exceeds the maximum nesting depth.");
        }
        switch(Type){
            case MessagePackType.Map:
                var Members=CheckCount(ref Reader,Reader.ReadMapHeader(),MaximumComponentBytes/2,2);
                Json.WriteStartObject();
                for(var Index=0;Index<Members;Index++){
                    Json.WritePropertyName(ReadText(ref Reader,MaximumComponentBytes));
                    ReadComponentValue(ref Reader,Json,Depth+1);
                }
                Json.WriteEndObject();
                break;
            case MessagePackType.Array:
                var Items=ReadArrayCount(ref Reader,MaximumComponentBytes);
                Json.WriteStartArray();
                for(var Index=0;Index<Items;Index++){ReadComponentValue(ref Reader,Json,Depth+1);}
                Json.WriteEndArray();
                break;
            case MessagePackType.String:Json.WriteStringValue(ReadText(ref Reader,MaximumComponentBytes));break;
            case MessagePackType.Integer:
                if(Reader.NextCode>=0xe0||Reader.NextCode is >=0xd0 and <=0xd3){Json.WriteNumberValue(Reader.ReadInt64());}
                else{Json.WriteNumberValue(Reader.ReadUInt64());}
                break;
            case MessagePackType.Extension:
                var Exact=Reader.ReadExtensionFormat();
                if(Exact.TypeCode!=ExactNumberExtension||Exact.Data.Length is <1 or >128){throw new InvalidDataException("Snapshot numeric extension is invalid.");}
                var Number=new Utf8JsonReader(Exact.Data.FirstSpan);
                if(!Number.Read()||Number.TokenType!=JsonTokenType.Number||Number.BytesConsumed!=Exact.Data.Length){
                    throw new InvalidDataException("Snapshot numeric extension must contain exactly one number.");
                }
                Json.WriteRawValue(Exact.Data.FirstSpan,skipInputValidation:true);
                break;
            case MessagePackType.Boolean:Json.WriteBooleanValue(Reader.ReadBoolean());break;
            case MessagePackType.Nil:Reader.ReadNil();Json.WriteNullValue();break;
            default:throw new InvalidDataException("Snapshot component contains an unsupported MessagePack type.");
        }
    }
}
