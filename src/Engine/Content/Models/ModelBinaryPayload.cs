using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace CSharpGameEngine.Content.Models;
/// <summary>固定スキーマのバイナリープロジェクション。書くときだけ使う。JSONは項目を名前順に取り出すための仲立ちで、保存形式には現れない。読むのは <see cref="ModelBinaryReader"/>。</summary>
internal static class ModelBinaryPayload {
    private static readonly UTF8Encoding Utf8=new(false,true);
    internal static void Write(BinaryWriter Writer,Type Type,JsonElement Value,int MaximumBytes){
        if(Writer.BaseStream.Position>MaximumBytes){ throw new InvalidDataException("IMP803: model payload exceeds its configured bound."); }
        var Shape=ModelBinarySchema.Get(Type);
        if(Shape.HasPresence){
            var Present=Value.ValueKind!=JsonValueKind.Null;
            Writer.Write(Present);
            if(!Present){ return; }
        }
        if(Shape.Kind==ModelBinaryKind.Single){
            var Number=Value.GetSingle();
            if(!float.IsFinite(Number)){ throw new InvalidDataException("IMP102: nonfinite scalar."); }
            Writer.Write(Number==0f?0f:Number);return;
        }
        if(Shape.Kind==ModelBinaryKind.Int32){ Writer.Write(Value.GetInt32());return; }
        if(Shape.Kind==ModelBinaryKind.UInt32){ Writer.Write(Value.GetUInt32());return; }
        if(Shape.Kind==ModelBinaryKind.UInt16){ Writer.Write(Value.GetUInt16());return; }
        if(Shape.Kind==ModelBinaryKind.Byte){ Writer.Write(Value.GetByte());return; }
        if(Shape.Kind==ModelBinaryKind.Boolean){ Writer.Write(Value.GetBoolean());return; }
        if(Shape.Kind==ModelBinaryKind.Int128){
            Span<byte>Bytes=stackalloc byte[16];
            BinaryPrimitives.WriteInt128LittleEndian(Bytes,Int128.Parse(Value.GetRawText(),CultureInfo.InvariantCulture));
            Writer.Write(Bytes);return;
        }
        if(Shape.Kind==ModelBinaryKind.Text){ WriteText(Writer,Value.GetString()!,MaximumBytes);return; }
        if(Shape.Kind==ModelBinaryKind.Array){
            Writer.Write(Value.GetArrayLength());
            var ElementType=Shape.ElementType!;
            foreach(var Element in Value.EnumerateArray()){ Write(Writer,ElementType,Element,MaximumBytes); }
            return;
        }
        foreach(var Property in Shape.Members){ Write(Writer,Property.PropertyType,Value.GetProperty(Property.Name),MaximumBytes); }
    }
    private static void WriteText(BinaryWriter Writer,string Text,int MaximumBytes){
        if(Writer.BaseStream.Position+4L+Utf8.GetByteCount(Text)>MaximumBytes){ throw new InvalidDataException("IMP803: model text exceeds its configured bound."); }
        var Bytes=Utf8.GetBytes(Text);
        Writer.Write(Bytes.Length);Writer.Write(Bytes);
    }
}
