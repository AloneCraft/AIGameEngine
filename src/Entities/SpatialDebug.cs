using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
namespace AIGameEngine.Entities;
/// <summary>Scene View診断チャネルで使う、固定小数点に依存しない単一のワイヤーノード。</summary>
public readonly record struct SpatialDebugWireNode(
    float MinX,float MinY,float MinZ,float MaxX,float MaxY,float MaxZ,
    int Depth,int EntryCount,bool IsRoot);
/// <summary>オプトインしたScene View診断クライアントが公開する、不変のグローバル空間スナップショット。</summary>
public sealed class SpatialDebugSnapshot {
    public Guid WorldId { get; }
    public long Sequence { get; }
    public bool Truncated { get; }
    public IReadOnlyList<SpatialDebugWireNode> Nodes { get; }
    public SpatialDebugSnapshot(Guid WorldId,long Sequence,bool Truncated,SpatialDebugWireNode[] Nodes){
        this.WorldId=WorldId;
        this.Sequence=Sequence;
        this.Truncated=Truncated;
        this.Nodes=Nodes;
    }
}
public static partial class SpatialDebugHub {
    [JsonSerializable(typeof(SpatialDebugRequest))]
    [JsonSerializable(typeof(SpatialDebugResponse))]
    private sealed partial class SpatialDebugJsonContext:JsonSerializerContext;
    public const int ProtocolVersion=1;
    public const int MaxWireNodes=8192;
    private static readonly ConcurrentDictionary<Guid,SpatialDebugSnapshot>Snapshots=[];
    private static readonly ConcurrentDictionary<Guid,EntityLooseOctree>Indexes=[];
    private static readonly object StartGate=new();
    private static long LastRequestTicks;
    private static int Started;
    private static long Sequence;
    /// <summary>
    /// 1つのプロセスで複数のWorldが公開されている場合、World IDのない要求に割り当てるWorld（M0096：Scene Viewの
    /// Render ServerにはビューのWorldとエディターのWorldがあり、オーバーレイにはエディターのWorldが表示される）。
    /// </summary>
    private static Guid PreferredWorldId;
    public static string PipeName=>$"AIGameEngine.SpatialDebug.{Environment.ProcessId}";
    public static void Prefer(Guid WorldId)=>PreferredWorldId=WorldId;
    public static void Publish(Guid WorldId,EntityLooseOctree Index){
        EnsureStarted();
        Indexes[WorldId]=Index;
        if(IsRequested()){
            Capture(WorldId,Index);
        }
    }
    private static void Capture(Guid WorldId,EntityLooseOctree Index){
        List<SpatialDebugNode>Nodes=[];
        Index.CollectDebugNodes(Nodes);
        bool Truncated=Nodes.Count>MaxWireNodes;
        int Count=Math.Min(Nodes.Count,MaxWireNodes);
        List<SpatialDebugWireNode>WireNodes=new(Count);
        for(int IndexValue=0;IndexValue<Count;IndexValue++){
            SpatialAabb Bounds=Nodes[IndexValue].Bounds;
            if(!Bounds.Min.TryToSingle(out var Min)||!Bounds.Max.TryToSingle(out var Max)){
                Truncated=true;
                continue;
            }
            WireNodes.Add(new SpatialDebugWireNode(
                Min.X,Min.Y,Min.Z,Max.X,Max.Y,Max.Z,
                Nodes[IndexValue].Depth,Nodes[IndexValue].EntryCount,Nodes[IndexValue].IsRoot));
        }
        long CurrentSequence=Interlocked.Increment(ref Sequence);
        Snapshots[WorldId]=new SpatialDebugSnapshot(WorldId,CurrentSequence,Truncated,[.. WireNodes]);
    }
    private static void CaptureRequestedSnapshots(string?WorldId){
        if(Guid.TryParse(WorldId,out Guid Parsed)&&Indexes.TryGetValue(Parsed,out EntityLooseOctree?Selected)){
            Capture(Parsed,Selected);
            return;
        }
        if(WorldId is null&&Indexes.TryGetValue(PreferredWorldId,out EntityLooseOctree?Preferred)){
            Capture(PreferredWorldId,Preferred);
            return;
        }
        foreach(KeyValuePair<Guid,EntityLooseOctree>Pair in Indexes){
            Capture(Pair.Key,Pair.Value);
        }
    }
    private static bool IsRequested()=>DateTime.UtcNow.Ticks-Interlocked.Read(ref LastRequestTicks)<TimeSpan.FromSeconds(2).Ticks;
    public static void EnsureStarted(){
        if(OperatingSystem.IsBrowser()){return;}
        if(Interlocked.CompareExchange(ref Started,1,0)!=0){
            return;
        }
        lock(StartGate){
            if(Started!=1){
                return;
            }
            _=Task.Run(ServeAsync);
        }
    }
    private static async Task ServeAsync(){
        if(OperatingSystem.IsBrowser()){return;}
        var Ending=GameLifetime.Ending;
        while(!Ending.IsCancellationRequested){
            NamedPipeServerStream Pipe=new(PipeName,PipeDirection.InOut,NamedPipeServerStream.MaxAllowedServerInstances,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            try {
                await Pipe.WaitForConnectionAsync(Ending).ConfigureAwait(false);
                _=HandleAsync(Pipe);
            } catch(global::System.Exception CaughtFailure)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(CaughtFailure)) {
                Pipe.Dispose();
                if(Ending.IsCancellationRequested){ return; }
                await Task.Delay(250).ConfigureAwait(false);
            }
        }
    }
    private static async Task HandleAsync(NamedPipeServerStream Pipe){
        await using(Pipe){
            try {
                byte[]LengthBytes=await ReadExactlyAsync(Pipe,4).ConfigureAwait(false);
                int Length=BitConverter.ToInt32(LengthBytes,0);
                if(Length<=0||Length>1024*1024){
                    return;
                }
                byte[]Payload=await ReadExactlyAsync(Pipe,Length).ConfigureAwait(false);
                SpatialDebugRequest?Request=JsonSerializer.Deserialize(Payload,SpatialDebugJsonContext.Default.SpatialDebugRequest);
                if(Request is null||!string.Equals(Request.Command,"snapshot",StringComparison.Ordinal)){
                    return;
                }
                Interlocked.Exchange(ref LastRequestTicks,DateTime.UtcNow.Ticks);
                CaptureRequestedSnapshots(Request.WorldId);
                SpatialDebugSnapshot?Snapshot=ResolveSnapshot(Request.WorldId);
                SpatialDebugResponse Response=Snapshot is null
                    ?new SpatialDebugResponse { Protocol=ProtocolVersion,Status="unavailable",WorldId=Guid.Empty,Sequence=0,Truncated=false,Nodes=[] }
                    :new SpatialDebugResponse { Protocol=ProtocolVersion,Status="ok",WorldId=Snapshot.WorldId,Sequence=Snapshot.Sequence,Truncated=Snapshot.Truncated,Nodes=[.. Snapshot.Nodes] };
                byte[]ResponsePayload=JsonSerializer.SerializeToUtf8Bytes(Response,SpatialDebugJsonContext.Default.SpatialDebugResponse);
                await Pipe.WriteAsync(BitConverter.GetBytes(ResponsePayload.Length),0,4).ConfigureAwait(false);
                await Pipe.WriteAsync(ResponsePayload,0,ResponsePayload.Length).ConfigureAwait(false);
                await Pipe.FlushAsync().ConfigureAwait(false);
            } catch(global::System.Exception CaughtFailure)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(CaughtFailure)) {
            }
        }
    }
    private static SpatialDebugSnapshot?ResolveSnapshot(string?WorldId){
        if(Guid.TryParse(WorldId,out Guid Parsed)&&Snapshots.TryGetValue(Parsed,out SpatialDebugSnapshot?Selected)){
            return Selected;
        }
        if(WorldId is null&&Snapshots.TryGetValue(PreferredWorldId,out SpatialDebugSnapshot?Preferred)){
            return Preferred;
        }
        SpatialDebugSnapshot?Latest=null;
        foreach(SpatialDebugSnapshot Candidate in Snapshots.Values){
            if(Latest is null||Candidate.Sequence>Latest.Sequence){
                Latest=Candidate;
            }
        }
        return Latest;
    }
    private static async Task<byte[]>ReadExactlyAsync(Stream Stream,int Count){
        byte[]Buffer=new byte[Count];
        int Offset=0;
        while(Offset<Count){
            int Read=await Stream.ReadAsync(Buffer,Offset,Count-Offset).ConfigureAwait(false);
            if(Read==0){
                throw new EndOfStreamException();
            }
            Offset+=Read;
        }
        return Buffer;
    }
    private sealed class SpatialDebugRequest {
        public string Command { get; set; }="";
        public string? WorldId { get; set; }
    }
    private sealed class SpatialDebugResponse {
        public int Protocol { get; set; }
        public string Status { get; set; }="";
        public Guid WorldId { get; set; }
        public long Sequence { get; set; }
        public bool Truncated { get; set; }
        public SpatialDebugWireNode[] Nodes { get; set; }=[];
    }
}
