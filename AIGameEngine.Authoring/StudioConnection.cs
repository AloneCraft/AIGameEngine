using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace AIGameEngine.Authoring;

public sealed record StudioRequest(string Operation,string? Revision=null,SceneEditOperation[]? Edits=null);
public sealed record StudioScene(string Path,string Revision,string? SelectedEntity,SceneEntry[] Entities,JsonElement? Selection);
public sealed record StudioResponse(StudioScene? Scene,string? Error);

/// <summary>Studio の各プロジェクトを同一ユーザー専用の名前付きパイプで識別する。</summary>
public static class StudioConnection {
    private const int MessageSizeLimit=8*1024*1024;
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);

    public static async Task<StudioResponse> SendAsync(string Project,StudioRequest Request,int ConnectMilliseconds,CancellationToken Token){
        using var Pipe=new NamedPipeClientStream(".",Address(Project),PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        await Pipe.ConnectAsync(ConnectMilliseconds,Token).ConfigureAwait(false);
        await WriteAsync(Pipe,Request,Token).ConfigureAwait(false);
        return await ReadAsync<StudioResponse>(Pipe,Token).ConfigureAwait(false);
    }

    public static async Task ListenAsync(string Project,Func<StudioRequest,CancellationToken,Task<StudioResponse>> Dispatch,CancellationToken Token){
        var Name=Address(Project);
        while(!Token.IsCancellationRequested){
            using var Pipe=CreateServer(Name);
            try{
                await Pipe.WaitForConnectionAsync(Token).ConfigureAwait(false);
                using var RequestLifetime=CancellationTokenSource.CreateLinkedTokenSource(Token);
                RequestLifetime.CancelAfter(TimeSpan.FromSeconds(30));
                var Request=await ReadAsync<StudioRequest>(Pipe,RequestLifetime.Token).ConfigureAwait(false);
                var Response=await Dispatch(Request,RequestLifetime.Token).ConfigureAwait(false);
                await WriteAsync(Pipe,Response,RequestLifetime.Token).ConfigureAwait(false);
            }catch(OperationCanceledException) when(Token.IsCancellationRequested){
                return;
            }catch(OperationCanceledException){
                // A client that stalls cannot occupy the project connection indefinitely.
            }catch(Exception Error) when(Error is IOException or InvalidDataException or JsonException){
                // Client disconnects and malformed frames leave the project available for the next request.
            }
        }
    }

    public static string Revision(Document Scene){
        var Bytes=Encoding.UTF8.GetBytes(Scene.Path+"\0"+Scene.Revision+"\0"+Scene.Text);
        return Convert.ToHexString(SHA256.HashData(Bytes));
    }

    private static NamedPipeServerStream CreateServer(string Name){
        if(OperatingSystem.IsWindows()){
            using var Identity=WindowsIdentity.GetCurrent();
            var User=Identity.User??throw new UnauthorizedAccessException("Windows ユーザーを識別できません。");
            var Security=new PipeSecurity();
            Security.SetOwner(User);
            Security.SetAccessRuleProtection(true,false);
            Security.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
            Security.AddAccessRule(new(User,PipeAccessRights.FullControl,AccessControlType.Allow));
            return NamedPipeServerStreamAcl.Create(Name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,0,0,Security);
        }
        return new NamedPipeServerStream(Name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
    }

    private static string Address(string Project){
        var PathName=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Project));
        if(OperatingSystem.IsWindows()){PathName=PathName.ToUpperInvariant();}
        return "aige-studio-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(PathName)))[..32];
    }

    private static async Task<T> ReadAsync<T>(Stream Stream,CancellationToken Token){
        var Header=new byte[sizeof(int)];
        await Stream.ReadExactlyAsync(Header,Token).ConfigureAwait(false);
        var Size=BinaryPrimitives.ReadInt32LittleEndian(Header);
        if(Size is <=0 or >MessageSizeLimit){throw new InvalidDataException("無効な Studio IPC メッセージサイズです。");}
        var Body=new byte[Size];
        await Stream.ReadExactlyAsync(Body,Token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(Body,Json)??throw new InvalidDataException("Studio IPC メッセージが空です。");
    }

    private static async Task WriteAsync<T>(Stream Stream,T Message,CancellationToken Token){
        var Body=JsonSerializer.SerializeToUtf8Bytes(Message,Json);
        if(Body.Length>MessageSizeLimit){throw new InvalidDataException("Studio IPC のメッセージ上限を超えました。");}
        var Header=new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(Header,Body.Length);
        await Stream.WriteAsync(Header,Token).ConfigureAwait(false);
        await Stream.WriteAsync(Body,Token).ConfigureAwait(false);
    }
}
