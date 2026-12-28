using System.Buffers.Binary;
using System.Buffers.Text;
using System.Text.Json;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Entities;

public static class EcsSnapshotValueCodec {
    public static byte[]ReadNumber(JsonElement Element){
        if(Element.ValueKind!=JsonValueKind.String||!NumericValueCodec.TryReadCanonicalText(Element.GetString(),out var Value)){ throw new JsonException("Snapshot number is not canonical."); }
        return Value;
    }
    public static void WriteSingle(Utf8JsonWriter Writer,float Value,JsonElement Source=default,EcsSnapshotProfileValues?Precision=null)=>WriteReal(Writer,NumericValueCodec.ToText(NumericValueCodec.WriteSingle(Value)),Source,Precision);
    [ExternalNumericAdapter]
    public static void WriteDouble(Utf8JsonWriter Writer,double Value,JsonElement Source=default,EcsSnapshotProfileValues?Precision=null)=>WriteReal(Writer,NumericValueCodec.ToText(NumericValueCodec.WriteDouble(Value)),Source,Precision);
    public static void WriteReal(Utf8JsonWriter Writer,string Value,JsonElement Source,EcsSnapshotProfileValues?Precision){
        Precision?.CompareValue(Source,Value);
        Writer.WriteStringValue(Value);
    }
    public static float ReadSingle(JsonElement Element){
        if(NumericValueCodec.TryReadSingle(ReadNumber(Element),out var Result)){ return Result; }
        throw new JsonException("Snapshot number is outside the selected range.");
    }
    [ExternalNumericAdapter]
    public static double ReadDouble(JsonElement Element){
        if(NumericValueCodec.TryReadDouble(ReadNumber(Element),out var Result)){ return Result; }
        throw new JsonException("Snapshot number is outside the selected range.");
    }
    /// <summary>下位の語から並べた値を 1 つの文字列で書く。URL 用の Base64 なので、JSON のエスケープで形が変わらない。</summary>
    public static void WriteFixedSeries<TFormat>(Utf8JsonWriter Writer,FixedScalar<TFormat>[]?Values)where TFormat:unmanaged,IFixedCoordinateFormat<TFormat>{
        if(Values is null){ Writer.WriteNullValue();return; }
        var Bytes=new byte[checked(Values.Length*TFormat.WordCount*sizeof(ulong))];
        Span<ulong>Words=stackalloc ulong[TFormat.WordCount];
        var Rest=Bytes.AsSpan();
        foreach(var Value in Values){
            Value.Raw.CopyWords(Words);
            foreach(var Word in Words){ BinaryPrimitives.WriteUInt64LittleEndian(Rest,Word);Rest=Rest[sizeof(ulong)..]; }
        }
        Writer.WriteStringValue(Base64Url.EncodeToUtf8(Bytes));
    }
    /// <summary>必ず新しい並びを作る。同じ値になる別の書き方は受け付けない。</summary>
    public static FixedScalar<TFormat>[]?ReadFixedSeries<TFormat>(JsonElement Element)where TFormat:unmanaged,IFixedCoordinateFormat<TFormat>{
        if(Element.ValueKind==JsonValueKind.Null){ return null; }
        if(Element.ValueKind!=JsonValueKind.String){ throw new JsonException("Snapshot series must be a string."); }
        var Text=Element.GetString()!;
        ReadOnlySpan<byte>Rest=Base64Url.DecodeFromChars(Text);
        // 復号は空白と詰め物を読み飛ばす。余りのビットが 0 でない文字列は、復号が拒む。
        if(Text.Length!=Base64Url.GetEncodedLength(Rest.Length)){ throw new JsonException("Snapshot series is not canonical."); }
        Span<ulong>Words=stackalloc ulong[TFormat.WordCount];
        var Size=Words.Length*sizeof(ulong);
        if(Rest.Length%Size!=0){ throw new JsonException("Snapshot series ends in the middle of a value."); }
        var Values=new FixedScalar<TFormat>[Rest.Length/Size];
        for(var Index=0;Index<Values.Length;Index++){
            for(var Word=0;Word<Words.Length;Word++){ Words[Word]=BinaryPrimitives.ReadUInt64LittleEndian(Rest);Rest=Rest[sizeof(ulong)..]; }
            Values[Index]=new(TFormat.FromWords(Words));
        }
        return Values;
    }
    public static void AssertNumber(JsonElement Element,string Expected){
        if(Element.ValueKind!=JsonValueKind.Number||!string.Equals(Element.GetRawText(),Expected,StringComparison.Ordinal)){ throw new JsonException("Snapshot number is not canonical."); }
    }
    public static void AssertText(JsonElement Element,string?Expected){
        if(!string.Equals(Element.GetString(),Expected,StringComparison.Ordinal)){ throw new JsonException("Snapshot text is not canonical."); }
    }
    public static void AssertObject(JsonElement Element,params string[]Names){
        if(Element.ValueKind!=JsonValueKind.Object||!Element.EnumerateObject().Select(static Property=>Property.Name).SequenceEqual(Names,StringComparer.Ordinal)){ throw new JsonException("Snapshot members or their order are not canonical."); }
    }
    public static void AssertCanonicalJson(byte[]Payload,JsonElement Element){
        using var Buffer=new MemoryStream();
        using(var Writer=new Utf8JsonWriter(Buffer)){ WriteJson(Writer,Element); }
        if(!Payload.AsSpan().SequenceEqual(Buffer.GetBuffer().AsSpan(0,(int)Buffer.Length))){ throw new JsonException("Snapshot JSON is not canonical."); }
    }
    private static void WriteJson(Utf8JsonWriter Writer,JsonElement Element){
        switch(Element.ValueKind){
            case JsonValueKind.Object:
                Writer.WriteStartObject();
                foreach(var Property in Element.EnumerateObject()){ Writer.WritePropertyName(Property.Name);WriteJson(Writer,Property.Value); }
                Writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                Writer.WriteStartArray();
                foreach(var Value in Element.EnumerateArray()){ WriteJson(Writer,Value); }
                Writer.WriteEndArray();
                break;
            case JsonValueKind.String:Writer.WriteStringValue(Element.GetString());break;
            case JsonValueKind.Number:Writer.WriteRawValue(Element.GetRawText(),true);break;
            case JsonValueKind.True:Writer.WriteBooleanValue(true);break;
            case JsonValueKind.False:Writer.WriteBooleanValue(false);break;
            case JsonValueKind.Null:Writer.WriteNullValue();break;
            default:throw new JsonException("Unsupported snapshot JSON value.");
        }
    }
}
