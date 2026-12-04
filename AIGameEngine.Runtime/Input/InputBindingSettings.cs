using System.Buffers;
using System.Text;
using AIGameEngine.Contracts;
using AIGameEngine.Engine.Core;
using MessagePack;

namespace AIGameEngine.Runtime.Input;

/// <summary>生成された入力マップに対する利用者の割り当て変更を保存する。</summary>
public static class InputBindingSettings {
    private const int Version=1;
    private const int MaximumBindings=4096;
    private const int MaximumControlBytes=256;
    private const int MaximumFileBytes=2*1024*1024;
    private static readonly UTF8Encoding Utf8=new(false,true);

    public static byte[] Save(InputServer Server){
        ArgumentNullException.ThrowIfNull(Server);
        var Overrides=Server.GetBindingOverrides();
        if(Overrides.Length>MaximumBindings){throw new InvalidOperationException("Too many input binding overrides.");}
        var Buffer=new ArrayBufferWriter<byte>();
        var Writer=new MessagePackWriter(Buffer);
        Writer.WriteArrayHeader(2);
        Writer.Write(Version);
        Writer.WriteArrayHeader(Overrides.Length);
        foreach(var Override in Overrides){
            if(Utf8.GetByteCount(Override.Control.Code)>MaximumControlBytes){throw new InvalidOperationException("Input control code exceeds the size limit.");}
            Writer.WriteArrayHeader(5);
            Writer.Write(Override.Context.ToString());
            Writer.Write(Override.Action.ToString());
            Writer.Write((int)Override.Control.DeviceKind);
            Writer.Write((int)Override.Control.Kind);
            Writer.Write(Override.Control.Code);
        }
        Writer.Flush();
        return Buffer.WrittenSpan.ToArray();
    }

    public static bool TryLoad(InputServer Server,ReadOnlyMemory<byte> Payload,out string Error){
        ArgumentNullException.ThrowIfNull(Server);
        return TryRead(Payload,out var Overrides,out Error)&&Server.TryApplyBindingOverrides(Overrides,out Error);
    }

    internal static bool TryRead(ReadOnlyMemory<byte> Payload,out InputBindingOverride[] Overrides,out string Error){
        Overrides=[];
        if(Payload.Length==0||Payload.Length>MaximumFileBytes){Error="Invalid input settings length.";return false;}
        try{
            var Reader=new MessagePackReader(Payload);
            if(Reader.ReadArrayHeader()!=2||Reader.ReadInt32()!=Version){Error="Unsupported input settings format or version.";return false;}
            var Count=Reader.ReadArrayHeader();
            if(Count>MaximumBindings){Error="Too many input binding overrides.";return false;}
            var Items=new InputBindingOverride[Count];
            var Seen=new HashSet<(InputContextId,InputActionId)>();
            for(var Index=0;Index<Items.Length;Index++){
                if(Reader.ReadArrayHeader()!=5||!StableId.TryParse(ReadText(ref Reader,36),out var Context)||
                    !StableId.TryParse(ReadText(ref Reader,36),out var Action)){
                    Error="Invalid input binding identity.";return false;
                }
                var Device=(InputDeviceKind)Reader.ReadInt32();
                var Kind=(InputControlKind)Reader.ReadInt32();
                var Control=new InputControl(Device,ReadText(ref Reader,MaximumControlBytes),Kind);
                var Entry=new InputBindingOverride(new(Context),new(Action),Control);
                if(!Entry.Context.IsValid||!Entry.Action.IsValid||!Control.IsValid||!Enum.IsDefined(Device)||!Enum.IsDefined(Kind)||
                    !Seen.Add((Entry.Context,Entry.Action))){
                    Error="Invalid or repeated input binding override.";return false;
                }
                Items[Index]=Entry;
            }
            if(!Reader.End){Error="Input settings have trailing bytes.";return false;}
            Overrides=Items;
            Error=string.Empty;
            return true;
        }catch(Exception Ex)when(Ex is MessagePackSerializationException or IOException or InvalidDataException or ArgumentException or OverflowException){
            Error=$"Invalid MessagePack input settings: {Ex.Message}";
            return false;
        }
    }

    private static string ReadText(ref MessagePackReader Reader,int Limit){
        var Bytes=Reader.ReadStringSequence();
        if(Bytes is not { } Text||Text.Length>Limit){throw new InvalidDataException("Input setting text exceeds its limit or is absent.");}
        return Utf8.GetString(Text.FirstSpan);
    }
}
