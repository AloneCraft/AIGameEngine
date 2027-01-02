using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Editor;

/// <summary>
/// 作者の API キー。Windows の資格情報マネージャーに置き、設定のファイルやゲームには書かない。
/// 保存していなければ、環境変数を使う。
/// </summary>
internal static partial class AiKeyStore{
    private const int Generic=1,KeepOnThisMachine=2,NotFound=1168;

    [StructLayout(LayoutKind.Sequential)]
    private struct Credential{
        internal int Flags,Type;
        internal nint TargetName,Comment;
        internal long LastWritten;
        internal int BlobSize;
        internal nint Blob;
        internal int Persist,AttributeCount;
        internal nint Attributes,TargetAlias,UserName;
    }

    [LibraryImport("advapi32.dll",EntryPoint="CredReadW",SetLastError=true,StringMarshalling=StringMarshalling.Utf16)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredRead(string Target,int Type,int Flags,out nint Found);
    [LibraryImport("advapi32.dll",EntryPoint="CredWriteW",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredWrite(in Credential Item,int Flags);
    [LibraryImport("advapi32.dll",EntryPoint="CredDeleteW",SetLastError=true,StringMarshalling=StringMarshalling.Utf16)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredDelete(string Target,int Type,int Flags);
    [LibraryImport("advapi32.dll")]
    private static partial void CredFree(nint Found);

    private static string TargetOf(string Service)=>"AIGameEngine Studio/"+Service;

    internal static string? Read(AiService Service)=>ReadSaved(Service.Id)
        ??(Service.KeyVariable is {} Name&&Environment.GetEnvironmentVariable(Name) is {Length:>0} Given?Given:null);

    internal static string? ReadSaved(string Service){
        if(!OperatingSystem.IsWindows()){return null;}
        if(!CredRead(TargetOf(Service),Generic,0,out var Found)){
            var Error=Marshal.GetLastPInvokeError();
            return Error==NotFound?null:throw new Win32Exception(Error);
        }
        try{
            var Item=Marshal.PtrToStructure<Credential>(Found);
            var Bytes=new byte[Item.BlobSize];
            Marshal.Copy(Item.Blob,Bytes,0,Bytes.Length);
            return Encoding.UTF8.GetString(Bytes);
        }finally{CredFree(Found);}
    }

    internal static void Save(string Service,string Key){
        if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException(T("キーの保存は Windows だけで使えます。環境変数で渡してください。","Saving keys is available only on Windows. Pass it with an environment variable.","Guardar claves solo funciona en Windows. Pásela como variable de entorno.","保存密钥仅支持 Windows。请通过环境变量传入。","키 저장은 Windows에서만 쓸 수 있습니다. 환경 변수로 전달하세요."));}
        var Bytes=Encoding.UTF8.GetBytes(Key);
        var (Target,User,Blob)=(Marshal.StringToCoTaskMemUni(TargetOf(Service)),Marshal.StringToCoTaskMemUni("api-key"),Marshal.AllocCoTaskMem(Bytes.Length));
        try{
            Marshal.Copy(Bytes,0,Blob,Bytes.Length);
            var Item=new Credential{Type=Generic,TargetName=Target,UserName=User,Blob=Blob,BlobSize=Bytes.Length,Persist=KeepOnThisMachine};
            if(!CredWrite(Item,0)){throw new Win32Exception(Marshal.GetLastPInvokeError());}
        }finally{
            Marshal.FreeCoTaskMem(Target);
            Marshal.FreeCoTaskMem(User);
            Marshal.FreeCoTaskMem(Blob);
        }
    }

    internal static void Delete(string Service){
        if(!OperatingSystem.IsWindows()||CredDelete(TargetOf(Service),Generic,0)){return;}
        var Error=Marshal.GetLastPInvokeError();
        if(Error!=NotFound){throw new Win32Exception(Error);}
    }
}
