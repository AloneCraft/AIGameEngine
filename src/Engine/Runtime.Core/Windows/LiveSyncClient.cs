using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Numerics;
using System.Text;
using System.Text.Json;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;

namespace AIGameEngine.Runtime.Windows;

/// <summary>
/// Studio のシーンビューと、別プロセスで実行中のゲームウィンドウの間で
/// <see cref="Transform"/> を双方向に同期する名前付きパイプの規約。
/// </summary>
public static class LiveSyncProtocol{
    public const string PipeVariable="CGE_LIVE_SYNC_PIPE";
    public const int MaxTrackedNodes=2048;
    public const int SnapshotIntervalMs=50;
}

/// <summary>1 ノード分の Transform スナップショット（RUF 座標系・float 投影）。</summary>
public readonly record struct LiveSyncTransform(
    float PosR,float PosU,float PosF,
    float RotR,float RotU,float RotF,float RotW,
    float ScaleR,float ScaleU,float ScaleF){
    public bool IsFinite=>
        float.IsFinite(this.PosR)&&float.IsFinite(this.PosU)&&float.IsFinite(this.PosF)
        &&float.IsFinite(this.RotR)&&float.IsFinite(this.RotU)&&float.IsFinite(this.RotF)&&float.IsFinite(this.RotW)
        &&float.IsFinite(this.ScaleR)&&float.IsFinite(this.ScaleU)&&float.IsFinite(this.ScaleF)
        &&(this.RotR*this.RotR+this.RotU*this.RotU+this.RotF*this.RotF+this.RotW*this.RotW)>1e-8f;

    public bool NearlyEquals(in LiveSyncTransform Other,float Epsilon=1e-4f)=>
        MathF.Abs(this.PosR-Other.PosR)<=Epsilon
        &&MathF.Abs(this.PosU-Other.PosU)<=Epsilon
        &&MathF.Abs(this.PosF-Other.PosF)<=Epsilon
        &&MathF.Abs(this.RotR-Other.RotR)<=Epsilon
        &&MathF.Abs(this.RotU-Other.RotU)<=Epsilon
        &&MathF.Abs(this.RotF-Other.RotF)<=Epsilon
        &&MathF.Abs(this.RotW-Other.RotW)<=Epsilon
        &&MathF.Abs(this.ScaleR-Other.ScaleR)<=Epsilon
        &&MathF.Abs(this.ScaleU-Other.ScaleU)<=Epsilon
        &&MathF.Abs(this.ScaleF-Other.ScaleF)<=Epsilon;

    public static bool TryFromTransform(in Transform Value,out LiveSyncTransform Result){
        if(!Value.Position.TryToSingle(out var Pos)
            ||!Value.Rotation.TryToSingle(out var Rot)
            ||!Value.Scale.TryToSingle(out var Scale)){
            Result=default;
            return false;
        }
        Result=new(Pos.X,Pos.Y,Pos.Z,Rot.X,Rot.Y,Rot.Z,Rot.W,Scale.X,Scale.Y,Scale.Z);
        return Result.IsFinite;
    }

    public bool TryApplyTo(ref Transform Target) {
        if(!this.IsFinite){return false;}
        if(!LogicalScalar.TryFromSingle(this.PosR,out var Pr)
            ||!LogicalScalar.TryFromSingle(this.PosU,out var Pu)
            ||!LogicalScalar.TryFromSingle(this.PosF,out var Pf)
            ||!LogicalScalar.TryFromSingle(this.RotR,out var Rr)
            ||!LogicalScalar.TryFromSingle(this.RotU,out var Ru)
            ||!LogicalScalar.TryFromSingle(this.RotF,out var Rf)
            ||!LogicalScalar.TryFromSingle(this.RotW,out var Rw)
            ||!LogicalScalar.TryFromSingle(this.ScaleR,out var Sr)
            ||!LogicalScalar.TryFromSingle(this.ScaleU,out var Su)
            ||!LogicalScalar.TryFromSingle(this.ScaleF,out var Sf)){
            return false;
        }
        var Candidate=new LogicalQuaternion(Rr,Ru,Rf,Rw);
        if(!Candidate.TryNormalize(out var Normalized)){return false;}
        Target.Position=new Logical.Vector3(Pr,Pu,Pf);
        Target.Rotation=Normalized;
        Target.Scale=new Logical.Vector3(Sr,Su,Sf);
        return true;
    }
}

/// <summary>ゲーム側 → Studio 側の差分ノード 1 件。</summary>
public readonly record struct LiveSyncNodeUpdate(int Index,LiveSyncTransform Transform);

/// <summary>Studio からゲームへ届く 1 件の編集指令。</summary>
internal readonly record struct LiveSyncCommand(string Scene,int Index,LiveSyncTransform Transform);

/// <summary>
/// 実行中ゲームウィンドウ側で動作する双方向リアルタイム同期クライアント。
/// 環境変数 <see cref="LiveSyncProtocol.PipeVariable"/> が設定されているときだけ接続し、
/// 未設定の通常実行・配布ビルドでは一切の負荷をかけない。
/// </summary>
internal sealed class LiveSyncClient:IDisposable{
    private const long SuppressDurationMs=300;
    private readonly string PipeName;
    private readonly CancellationTokenSource Stop=new();
    private readonly ConcurrentQueue<LiveSyncCommand> Incoming=new();
    private readonly AutoResetEvent OutgoingWake=new(false);
    private readonly Thread Worker;
    private readonly Dictionary<string,Dictionary<int,LiveSyncTransform>> LastSent=new(StringComparer.Ordinal);
    private readonly Dictionary<(string Scene,int Index),long> SuppressUntil=new();
    private readonly HashSet<string> AliveScenesNow=new(StringComparer.Ordinal);
    private readonly List<string> RemovedScenes=[];
    private readonly List<(string Scene,List<LiveSyncNodeUpdate> Nodes)> ChangedBuffer=[];
    private string? PendingOutgoing;
    private long NextSnapshotAt;
    private volatile bool Connected;
    private bool Disposed;

    private LiveSyncClient(string PipeName){
        this.PipeName=PipeName;
        this.Worker=new Thread(this.RunPipe){IsBackground=true,Name="LiveSyncClient"};
        this.Worker.Start();
    }

    internal static LiveSyncClient? TryStart(){
        var Pipe=Environment.GetEnvironmentVariable(LiveSyncProtocol.PipeVariable);
        return string.IsNullOrWhiteSpace(Pipe)?null:new LiveSyncClient(Pipe);
    }

    internal static LiveSyncClient Start(string PipeName){
        ArgumentException.ThrowIfNullOrWhiteSpace(PipeName);
        return new LiveSyncClient(PipeName);
    }

    internal bool IsConnected=>this.Connected;

    /// <summary>ゲームメインスレッド上で毎フレーム呼ぶ。受信した編集を反映し、一定間隔で差分スナップショットを送る。</summary>
    internal void Step(AIGameEngine.Entities.World World){
        if(this.Disposed){return;}
        this.ApplyIncoming(World);
        var Now=Environment.TickCount64;
        if(!this.Connected||Now<this.NextSnapshotAt){return;}
        this.NextSnapshotAt=Now+LiveSyncProtocol.SnapshotIntervalMs;
        this.CaptureAndQueueSnapshot(World,Now);
    }

    private void ApplyIncoming(AIGameEngine.Entities.World World){
        while(this.Incoming.TryDequeue(out var Command)){
            var Now=Environment.TickCount64;
            World.SceneInstances.ForEachAlive(Slot=>{
                if(!string.Equals(Slot.Definition,Command.Scene,StringComparison.Ordinal)){return;}
                if((uint)Command.Index>=(uint)Slot.Entities.Count){return;}
                var Entity=Slot.Entities.GetRefUnchecked(Command.Index);
                if(!World.IsAlive(Entity)||!World.TryGetComponent<Transform>(Entity,out var Current)){return;}
                var Updated=Current;
                if(!Command.Transform.TryApplyTo(ref Updated)){return;}
                if(!World.TrySetComponent(Entity,in Updated)){return;}
                this.SuppressUntil[(Command.Scene,Command.Index)]=Now+SuppressDurationMs;
                if(!this.LastSent.TryGetValue(Command.Scene,out var Nodes)){
                    this.LastSent[Command.Scene]=Nodes=new();
                }
                Nodes[Command.Index]=Command.Transform;
            });
        }
    }

    private void CaptureAndQueueSnapshot(AIGameEngine.Entities.World World,long Now){
        this.AliveScenesNow.Clear();
        this.ChangedBuffer.Clear();
        this.RemovedScenes.Clear();
        var Seen=0;
        World.SceneInstances.ForEachAlive(Slot=>{
            if(string.IsNullOrEmpty(Slot.Definition)||Seen>=LiveSyncProtocol.MaxTrackedNodes){return;}
            var Scene=Slot.Definition;
            this.AliveScenesNow.Add(Scene);
            var IsNewScene=!this.LastSent.TryGetValue(Scene,out var Known);
            if(IsNewScene){this.LastSent[Scene]=Known=new();}
            List<LiveSyncNodeUpdate>? Changed=null;
            var Count=Math.Min(Slot.Entities.Count,LiveSyncProtocol.MaxTrackedNodes-Seen);
            for(var Index=0;Index<Count;Index++){
                var Entity=Slot.Entities.GetRefUnchecked(Index);
                if(!World.IsAlive(Entity)||!World.TryGetComponent<Transform>(Entity,out var Value)){continue;}
                if(!LiveSyncTransform.TryFromTransform(in Value,out var Packed)){continue;}
                Seen++;
                var Had=Known!.TryGetValue(Index,out var Previous);
                if(!Had){
                    // 初回観測はベースラインとして記憶し、静止物の大量送信を避ける。
                    Known[Index]=Packed;
                    continue;
                }
                if(Previous.NearlyEquals(in Packed)){continue;}
                if(this.SuppressUntil.TryGetValue((Scene,Index),out var Until)){
                    if(Now<Until){continue;}
                    this.SuppressUntil.Remove((Scene,Index));
                }
                Known[Index]=Packed;
                (Changed??=[]).Add(new(Index,Packed));
            }
            if(Changed is {Count:>0}){this.ChangedBuffer.Add((Scene,Changed));}
        });
        foreach(var KnownScene in this.LastSent.Keys){
            if(!this.AliveScenesNow.Contains(KnownScene)){this.RemovedScenes.Add(KnownScene);}
        }
        foreach(var Gone in this.RemovedScenes){this.LastSent.Remove(Gone);}
        if(this.ChangedBuffer.Count==0&&this.RemovedScenes.Count==0){return;}

        var Line=EncodeSnapshot(this.ChangedBuffer,this.RemovedScenes);
        Volatile.Write(ref this.PendingOutgoing,Line);
        this.OutgoingWake.Set();
    }

    private static string EncodeSnapshot(List<(string Scene,List<LiveSyncNodeUpdate> Nodes)> Changed,List<string> Unloaded){
        using var Buffer=new MemoryStream();
        using(var Writer=new Utf8JsonWriter(Buffer)){
            Writer.WriteStartObject();
            Writer.WriteString("t","snap");
            if(Changed.Count>0){
                Writer.WriteStartArray("sc");
                foreach(var (Scene,Nodes) in Changed){
                    Writer.WriteStartObject();
                    Writer.WriteString("n",Scene);
                    Writer.WriteStartArray("v");
                    foreach(var Node in Nodes){
                        var T=Node.Transform;
                        Writer.WriteStartObject();
                        Writer.WriteNumber("i",Node.Index);
                        WriteArray(Writer,"p",T.PosR,T.PosU,T.PosF);
                        WriteArray(Writer,"r",T.RotR,T.RotU,T.RotF,T.RotW);
                        WriteArray(Writer,"s",T.ScaleR,T.ScaleU,T.ScaleF);
                        Writer.WriteEndObject();
                    }
                    Writer.WriteEndArray();
                    Writer.WriteEndObject();
                }
                Writer.WriteEndArray();
            }
            if(Unloaded.Count>0){
                Writer.WriteStartArray("u");
                foreach(var Scene in Unloaded){Writer.WriteStringValue(Scene);}
                Writer.WriteEndArray();
            }
            Writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(Buffer.GetBuffer(),0,(int)Buffer.Length);
    }

    private static void WriteArray(Utf8JsonWriter Writer,string Name,float A,float B,float C){
        Writer.WriteStartArray(Name);
        Writer.WriteNumberValue(A);
        Writer.WriteNumberValue(B);
        Writer.WriteNumberValue(C);
        Writer.WriteEndArray();
    }
    private static void WriteArray(Utf8JsonWriter Writer,string Name,float A,float B,float C,float D){
        Writer.WriteStartArray(Name);
        Writer.WriteNumberValue(A);
        Writer.WriteNumberValue(B);
        Writer.WriteNumberValue(C);
        Writer.WriteNumberValue(D);
        Writer.WriteEndArray();
    }

    private void RunPipe(){
        try{
            using var Pipe=new NamedPipeClientStream(".",this.PipeName,PipeDirection.InOut,PipeOptions.Asynchronous);
            Pipe.Connect(timeout:5000);
            this.Connected=true;
            using var Reader=new StreamReader(Pipe,new UTF8Encoding(false),detectEncodingFromByteOrderMarks:false,bufferSize:4096,leaveOpen:true);
            using var Writer=new StreamWriter(Pipe,new UTF8Encoding(false),bufferSize:4096,leaveOpen:true){AutoFlush=true};
            var ReadLoop=Task.Run(()=>{
                try{
                    while(!this.Stop.IsCancellationRequested){
                        var Line=Reader.ReadLine();
                        if(Line is null){break;}
                        if(TryParseCommand(Line,out var Command)){this.Incoming.Enqueue(Command);}
                    }
                }catch(Exception Error)when(Error is IOException or ObjectDisposedException or OperationCanceledException){}
                finally{
                    this.Connected=false;
                    this.OutgoingWake.Set();
                }
            });
            while(!this.Stop.IsCancellationRequested&&this.Connected){
                if(Interlocked.Exchange(ref this.PendingOutgoing,null) is {} Line){
                    Writer.WriteLine(Line);
                    continue;
                }
                this.OutgoingWake.WaitOne(100);
            }
            this.Connected=false;
            try{Pipe.Dispose();}catch(IOException){}
            ReadLoop.Wait(200);
        }catch(Exception Error)when(Error is IOException or TimeoutException or ObjectDisposedException or OperationCanceledException or UnauthorizedAccessException){
            this.Connected=false;
        }
    }

    private static bool TryParseCommand(string Line,out LiveSyncCommand Command){
        Command=default;
        try{
            using var Doc=JsonDocument.Parse(Line);
            var Root=Doc.RootElement;
            if(!Root.TryGetProperty("t",out var TypeEl)||TypeEl.GetString()!="set"){return false;}
            var Scene=Root.GetProperty("sc").GetString();
            if(string.IsNullOrEmpty(Scene)){return false;}
            var Index=Root.GetProperty("i").GetInt32();
            if(Index<0){return false;}
            var P=Root.GetProperty("p");
            var R=Root.GetProperty("r");
            var S=Root.GetProperty("s");
            var Transform=new LiveSyncTransform(
                P[0].GetSingle(),P[1].GetSingle(),P[2].GetSingle(),
                R[0].GetSingle(),R[1].GetSingle(),R[2].GetSingle(),R[3].GetSingle(),
                S[0].GetSingle(),S[1].GetSingle(),S[2].GetSingle());
            if(!Transform.IsFinite){return false;}
            Command=new(Scene,Index,Transform);
            return true;
        }catch(Exception Error)when(Error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException){
            return false;
        }
    }

    public void Dispose(){
        if(this.Disposed){return;}
        this.Disposed=true;
        this.Connected=false;
        this.Stop.Cancel();
        this.OutgoingWake.Set();
        this.Worker.Join(300);
        this.Stop.Dispose();
        this.OutgoingWake.Dispose();
    }
}
