using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Backend;
using AIGameEngine.ShaderArtifacts;
namespace AIGameEngine.Graphics.D3D12;
internal sealed class ShaderArtifactPackage:IStageShaderArtifact{
    private readonly IReadOnlyDictionary<string,ShaderArtifactEntry>Entries;
    public ShaderArtifactPackage(ShaderArtifactDocument Document,ReadOnlyMemory<byte>SerializedBytes){
        this.Document=Document;
        this.Entries=Document.Entries.ToDictionary(Entry=>Entry.LogicalName,StringComparer.Ordinal);
        this.Serialized=SerializedBytes;
    }
    public ShaderArtifactPackage(ShaderArtifactDocument Document){
        this.Document=Document;
        this.Entries=Document.Entries.ToDictionary(Entry=>Entry.LogicalName,StringComparer.Ordinal);
        using var Stream=new MemoryStream();
        ShaderArtifactSerializer.Write(Stream,Document,out var Error);
        if(!string.IsNullOrEmpty(Error)){throw new InvalidDataException(Error);}
        this.Serialized=Stream.ToArray();
    }
    public ShaderArtifactDocument Document{get;}
    public ReadOnlyMemory<byte>Serialized{get;}
    public byte[]GetBytecode(string LogicalName){
        if(!this.Entries.TryGetValue(LogicalName,out var Entry)){
            throw new InvalidDataException($"Shader artifact entry '{LogicalName}' is missing.");
        }
        return Entry.Dxil;
    }
}
internal static class ShaderArtifactRuntime{
    public static bool TryLoad(string ShaderArtifactPath,ShaderArtifactTargetKind ExpectedTarget,out ShaderArtifactPackage? Package,out string Error){
        Package=null;
        Error=string.Empty;
        try{
            byte[]RawBytes;
            using(var FileStream=new FileStream(ShaderArtifactPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                RawBytes=new byte[checked((int)FileStream.Length)];
                FileStream.ReadExactly(RawBytes);
            }
            using var Memory=new MemoryStream(RawBytes,writable:false);
            if(!ShaderArtifactSerializer.TryRead(Memory,ExpectedTarget,ShaderArtifactAbi.GetHash(ExpectedTarget),out var Document,out Error)||Document is null){
                return false;
            }
            // 計算シェーダーは、入口の数と名前をファイルごとに決められる。使う側が GetBytecode で名前を確かめる。
            if(ExpectedTarget==ShaderArtifactTargetKind.Compute){
                if(Document.Entries.Count==0||Document.Entries.Any(static Entry=>Entry.Stage!=ShaderArtifactEntryStage.Compute||Entry.Dxil.Length==0||Entry.Reflection.Length==0)){
                    Error="Compute shader artifact needs one or more complete compute entries.";
                    return false;
                }
                Package=new ShaderArtifactPackage(Document,RawBytes);
                return true;
            }
            var Contracts=ShaderArtifactAbi.GetEntries(ExpectedTarget);
            if(Document.Entries.Count!=Contracts.Count){
                Error=$"Shader artifact has {Document.Entries.Count} entries; ABI requires {Contracts.Count}.";
                return false;
            }
            foreach(var Contract in Contracts){
                var Matches=Document.Entries.Where(Entry=>string.Equals(Entry.LogicalName,Contract.LogicalName,StringComparison.Ordinal)&&string.Equals(Entry.Profile,Contract.Profile,StringComparison.Ordinal)&&Entry.Stage==Contract.Stage).ToArray();
                if(Matches.Length!=1||Matches[0].Dxil.Length==0||Matches[0].Reflection.Length==0){
                    Error=$"Shader artifact entry '{Contract.LogicalName}' does not match its fixed ABI contract.";
                    return false;
                }
            }
            Package=new ShaderArtifactPackage(Document,RawBytes);
            return true;
        }catch(Exception Exception) when(Exception is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException){
            Error=Exception.Message;
            return false;
        }
    }

    public static bool TryLoadWithRetry(string ShaderArtifactPath,ShaderArtifactTargetKind ExpectedTarget,int MaxAttempts,int DelayMilliseconds,out ShaderArtifactPackage? Package,out string Error){
        Package=null;
        Error=string.Empty;
        var Attempts=Math.Max(1,MaxAttempts);
        for(var Attempt=0;Attempt<Attempts;Attempt++){
            if(TryLoad(ShaderArtifactPath,ExpectedTarget,out Package,out Error)){
                return true;
            }
            if(Attempt+1<Attempts&&DelayMilliseconds>0){
                Thread.Sleep(DelayMilliseconds);
            }
        }
        return false;
    }
}
internal sealed class ShaderArtifactMonitor:IDisposable{
#if DEBUG
    private readonly List<FileSystemWatcher>Watchers=[];
    private readonly Lock ChangedGate=new();
    private readonly HashSet<string>ChangedPaths=new(OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal);
    private int ReloadPending;
#endif
    internal static bool IsEnabled=>StageRuntimeCapabilities.ShaderHotReloadEnabled;
    public ShaderArtifactMonitor(string ShaderArtifactPath):this([ShaderArtifactPath]){
    }
    public ShaderArtifactMonitor(IEnumerable<string>ArtifactPaths){
#if DEBUG
        var Groups=ArtifactPaths
            .Where(static PathValue=>!string.IsNullOrWhiteSpace(PathValue))
            .Select(Path.GetFullPath)
            .Distinct(OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal)
            .GroupBy(static FullPath=>Path.GetDirectoryName(FullPath)!,OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal);
        foreach(var Group in Groups) {
            if(!Directory.Exists(Group.Key)) { continue; }
            var Files=Group.ToArray();
            var Filter=Files.Length==1?Path.GetFileName(Files[0]):"*.cgeshaderartifact";
            var Watcher=new FileSystemWatcher(Group.Key,Filter) {
                NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.CreationTime|NotifyFilters.Size,
            };
            Watcher.Changed+=this.OnChanged;
            Watcher.Created+=this.OnChanged;
            Watcher.Deleted+=this.OnChanged;
            Watcher.Renamed+=this.OnRenamed;
            Watcher.EnableRaisingEvents=true;
            this.Watchers.Add(Watcher);
        }
#endif
    }
    public bool ConsumeReloadRequest(){
#if DEBUG
        return Interlocked.Exchange(ref this.ReloadPending,0)!=0;
#else
        return false;
#endif
    }
    public IReadOnlyList<string>ConsumeChangedPaths(){
#if DEBUG
        _=Interlocked.Exchange(ref this.ReloadPending,0);
        lock(this.ChangedGate) {
            if(this.ChangedPaths.Count==0) { return []; }
            var Snapshot=this.ChangedPaths.ToArray();
            this.ChangedPaths.Clear();
            return Snapshot;
        }
#else
        return [];
#endif
    }
#if DEBUG
    private void RecordChange(string?FullPath) {
        if(!string.IsNullOrWhiteSpace(FullPath)) {
            lock(this.ChangedGate) { this.ChangedPaths.Add(FullPath); }
        }
        _=Interlocked.Exchange(ref this.ReloadPending,1);
    }
    private void OnChanged(object Sender,FileSystemEventArgs Arguments)=>this.RecordChange(Arguments.FullPath);
    private void OnRenamed(object Sender,RenamedEventArgs Arguments)=>this.RecordChange(Arguments.FullPath);
#endif
    public void Dispose(){
#if DEBUG
        foreach(var Watcher in this.Watchers) {
            Watcher.EnableRaisingEvents=false;
            Watcher.Changed-=this.OnChanged;
            Watcher.Created-=this.OnChanged;
            Watcher.Deleted-=this.OnChanged;
            Watcher.Renamed-=this.OnRenamed;
            Watcher.Dispose();
        }
        this.Watchers.Clear();
#endif
    }
}
