using System.Net;
using System.Net.Sockets;
using System.Text.Json;
namespace AIGameEngine.Studio;
internal static class FabSocket{
    private const int MaxPayloadBytes=1_048_576;
    internal static int?ReadLauncherPort(){
        string Folder;
        if(OperatingSystem.IsWindows()){
            Folder=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }else if(OperatingSystem.IsMacOS()){
            Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Library","Application Support","Epic");
        }else{
            return null;
        }
        if(string.IsNullOrEmpty(Folder)){return null;}
        return ReadLauncherPort(Path.Combine(Folder,"FabPlugins","settings_v1.json"));
    }
    internal static int?ReadLauncherPort(string SettingsPath){
        try{
            using var Stream=File.Open(SettingsPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            using var Document=JsonDocument.Parse(Stream);
            if(Document.RootElement.ValueKind==JsonValueKind.Object
                &&Document.RootElement.TryGetProperty("plugins",out var Plugins)&&Plugins.ValueKind==JsonValueKind.Object
                &&Plugins.TryGetProperty("socketExport",out var Socket)&&Socket.ValueKind==JsonValueKind.Object
                &&Socket.TryGetProperty("port",out var Port)&&Port.ValueKind==JsonValueKind.Number
                &&Port.TryGetInt32(out int Number)&&Number is>=1024 and<=65535){
                return Number;
            }
        }catch(IOException){
        }catch(UnauthorizedAccessException){
        }catch(JsonException){
        }
        return null;
    }
    internal static TcpListener Listen(int Port){
        var Listener=new TcpListener(IPAddress.Loopback,Port);
        Listener.Start(backlog:1);
        return Listener;
    }
    internal static async Task<string[]>ReceiveAsync(TcpListener Listener,CancellationToken Token){
        while(true){
            using var Client=await Listener.AcceptTcpClientAsync(Token).ConfigureAwait(false);
            if(await ReadExportAsync(Client,Token).ConfigureAwait(false)is{}Paths){return Paths;}
        }
    }
    private static async Task<string[]?>ReadExportAsync(TcpClient Client,CancellationToken Token){
        using var ReadTimeout=CancellationTokenSource.CreateLinkedTokenSource(Token);
        ReadTimeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var Stream=Client.GetStream();
        var Payload=new byte[8192];
        int Length=0;
        try{
            while(Length<MaxPayloadBytes){
                if(Length==Payload.Length){Array.Resize(ref Payload,Payload.Length*2);}
                int Count=await Stream.ReadAsync(Payload.AsMemory(Length),ReadTimeout.Token).ConfigureAwait(false);
                if(Count==0){break;}
                Length+=Count;
                if(Payload.AsSpan(0,Length).StartsWith("ping"u8)){
                    await Stream.WriteAsync("{'plugin_version': '1.0.0'}"u8.ToArray(),ReadTimeout.Token).ConfigureAwait(false);
                    Length-=4;
                    Buffer.BlockCopy(Payload,4,Payload,0,Length);
                    if(Length==0){continue;}
                }
                if(Payload.AsSpan(0,Length).SequenceEqual("Bye Fab"u8)){return null;}
                if("ping"u8.StartsWith(Payload.AsSpan(0,Length))||"Bye Fab"u8.StartsWith(Payload.AsSpan(0,Length))){continue;}
                if(TryReadPaths(Payload.AsSpan(0,Length),out var Paths)){return Paths;}
            }
        }catch(OperationCanceledException)when(!Token.IsCancellationRequested){
            throw new InvalidDataException("Fab のデータを制限時間内に読み取れませんでした。");
        }catch(JsonException Error){
            throw new InvalidDataException("Fab の送信データを JSON として読み取れませんでした。",Error);
        }
        if(Length==0){return null;}
        throw new InvalidDataException("Fab の送信データが空、不完全、または 1 MiB を超えています。");
    }
    internal static bool IsModel(string PathName)=>
        Path.GetExtension(PathName).ToLowerInvariant()is".blend"or".fbx"or".glb"or".gltf";
    private static bool TryReadPaths(ReadOnlySpan<byte>Payload,out string[]Paths){
        Paths=[];
        if(Payload.Length<3){return false;}
        if(Payload.StartsWith(new byte[]{0xef,0xbb,0xbf})){Payload=Payload[3..];}
        var Reader=new Utf8JsonReader(Payload,isFinalBlock:false,state:default);
        if(!Reader.Read()){return false;}
        if(Reader.TokenType is not(JsonTokenType.StartArray or JsonTokenType.StartObject)){throw new JsonException();}
        if(!JsonDocument.TryParseValue(ref Reader,out var Document)){return false;}
        using(Document){
            IEqualityComparer<string>選んだ値;
            if(OperatingSystem.IsWindows()){
                選んだ値=StringComparer.OrdinalIgnoreCase;
            }else{
                選んだ値=StringComparer.Ordinal;
            }
            var Models=new HashSet<string>(選んだ値);
            CollectModels(Document.RootElement,null,Models);
            Paths=Models.Order(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        return true;
    }
    private static void CollectModels(JsonElement Value,string?Folder,HashSet<string>Models){
        switch(Value.ValueKind){
        case JsonValueKind.Object:
            foreach(var Property in Value.EnumerateObject()){
                if(Property.Value.ValueKind!=JsonValueKind.String){continue;}
                if(!Property.Name.Equals("folder",StringComparison.OrdinalIgnoreCase)
                    &&!Property.Name.Equals("assetFolder",StringComparison.OrdinalIgnoreCase)
                    &&!Property.Name.Equals("assetFolderPath",StringComparison.OrdinalIgnoreCase)){continue;}
                var Candidate=Property.Value.GetString()!;
                if(IsLocalAbsolutePath(Candidate)){Folder=Path.GetFullPath(Candidate);}
            }
            foreach(var Property in Value.EnumerateObject()){CollectModels(Property.Value,Folder,Models);}
            break;
        case JsonValueKind.Array:
            foreach(var Item in Value.EnumerateArray()){CollectModels(Item,Folder,Models);}
            break;
        case JsonValueKind.String:
            var PathName=Value.GetString()!;
            if(!IsModel(PathName)){break;}
            if(IsLocalAbsolutePath(PathName)){
                Models.Add(Path.GetFullPath(PathName));
            }else if(Folder!=null&&!Path.IsPathRooted(PathName)&&PathName.IndexOfAny(Path.GetInvalidPathChars())<0){
                var FullName=Path.GetFullPath(PathName,Folder);
                var Relative=Path.GetRelativePath(Folder,FullName);
                if(!Path.IsPathRooted(Relative)&&Relative!=".."&&!Relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)){
                    Models.Add(FullName);
                }
            }
            break;
        }
    }
    private static bool IsLocalAbsolutePath(string PathName)=>
        Path.IsPathFullyQualified(PathName)&&PathName.IndexOfAny(Path.GetInvalidPathChars())<0
        &&!PathName.StartsWith("//",StringComparison.Ordinal)&&!PathName.StartsWith(@"\\",StringComparison.Ordinal);
}
