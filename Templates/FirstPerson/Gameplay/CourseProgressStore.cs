using System.Buffers;
using AIGameEngine.Engine.Core.Authoring;
using MessagePack;

namespace CgeFirstPerson;

[EngineService]
public sealed partial class CourseProgressStore {
    private static readonly string Slot=typeof(CheckpointCourse).Namespace+".checkpoint-course";
    public string? Error {get;private set;}
#if CGE_PLATFORM_BROWSER
    [System.Runtime.InteropServices.JavaScript.JSImport("globalThis.aigeGameReadSave")]
    private static partial string? ReadBrowser(string Key);
    [System.Runtime.InteropServices.JavaScript.JSImport("globalThis.aigeGameWriteSave")]
    private static partial void WriteBrowser(string Key,string Value);
#else
    private static string SavePath=>Path.Combine(Environment.GetEnvironmentVariable("CGE_GAME_SAVE_DIRECTORY")
        ??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AIGameEngine"),Slot,"progress.msgpack");
#endif
    public bool Load(ref CheckpointCourse Course){
        try{
            Error=null;
#if CGE_PLATFORM_BROWSER
            var Saved=ReadBrowser(Slot);
            if(Saved==null){return false;}
            if(Saved.Length>44){throw new InvalidDataException("Invalid course progress size");}
            var Payload=Convert.FromBase64String(Saved);
#else
            using var Input=File.OpenRead(SavePath);
            if(Input.Length is <1 or >32){throw new InvalidDataException("Invalid course progress size");}
            var Payload=new byte[(int)Input.Length];
            Input.ReadExactly(Payload);
#endif
            var Reader=new MessagePackReader(Payload.AsMemory());
            if(Reader.ReadArrayHeader()!=3||Reader.ReadInt32()!=1){throw new InvalidDataException("Unknown course progress version");}
            int Mask=Reader.ReadInt32();
            bool Finished=Reader.ReadBoolean();
            if(!Reader.End||Mask is <0 or >3){throw new InvalidDataException("Invalid course progress");}
            Course.CollectedMask=Mask;
            Course.Finished=Finished&&Course.ExitOpen;
            return true;
        }catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
        catch(Exception Failure)when(IsStorageFailure(Failure)){Error="Load failed: "+Failure.Message;return false;}
    }
    public void Save(CheckpointCourse Course){
        var Buffer=new ArrayBufferWriter<byte>();
        var Writer=new MessagePackWriter(Buffer);
        Writer.WriteArrayHeader(3);
        Writer.Write(1);
        Writer.Write(Course.CollectedMask);
        Writer.Write(Course.Finished);
        Writer.Flush();
        try{
            Error=null;
#if CGE_PLATFORM_BROWSER
            WriteBrowser(Slot,Convert.ToBase64String(Buffer.WrittenSpan));
#else
            var Destination=SavePath;
            Directory.CreateDirectory(Path.GetDirectoryName(Destination)!);
            var Temp=Destination+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var FileOut=new FileStream(Temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    FileOut.Write(Buffer.WrittenSpan);
                    FileOut.Flush(true);
                }
                File.Move(Temp,Destination,true);
            }finally{File.Delete(Temp);}
#endif
        }catch(Exception Failure)when(IsStorageFailure(Failure)){Error="Save failed: "+Failure.Message;}
    }
    private static bool IsStorageFailure(Exception Failure)=>Failure is IOException or InvalidDataException or
        UnauthorizedAccessException or MessagePackSerializationException or FormatException or OverflowException
#if CGE_PLATFORM_BROWSER
        or System.Runtime.InteropServices.JavaScript.JSException
#endif
        ;
}
