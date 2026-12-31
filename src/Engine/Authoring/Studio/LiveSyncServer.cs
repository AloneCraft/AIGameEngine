using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Authoring;

/// <summary>実行中ゲームプロセスから届く Transform 差分 1 回分。</summary>
public sealed record LiveSyncSnapshot(
    IReadOnlyList<(string Scene,IReadOnlyList<LiveSyncNodeUpdate> Nodes)> Changed,
    IReadOnlyList<string> Unloaded);

/// <summary>
/// Studio 側の双方向リアルタイム同期サーバー。
/// <see cref="PreparedGame"/> の起動前に名前付きパイプを作り、
/// <see cref="LiveSyncProtocol.PipeVariable"/> でゲーム側へ渡す。
/// </summary>
public sealed class LiveSyncServer:IDisposable{
    public string PipeName{get;}
    public event Action<LiveSyncSnapshot>? SnapshotReceived;
    public bool IsConnected=>this.Connected;

    private readonly NamedPipeServerStream Pipe;
    private readonly CancellationTokenSource Stop=new();
    private readonly object OutSync=new();
    private readonly Dictionary<(string Scene,int Index),LiveSyncTransform> Pending=new();
    private readonly AutoResetEvent OutWake=new(false);
    private readonly Thread Worker;
    private volatile bool Connected;
    private bool Disposed;

    public LiveSyncServer(string? PipeName=null){
        this.PipeName=PipeName??("aige-livesync-"+Guid.NewGuid().ToString("N"));
        this.Pipe=new NamedPipeServerStream(
            this.PipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);
        this.Worker=new Thread(this.Run){IsBackground=true,Name="LiveSyncServer"};
        this.Worker.Start();
    }

    /// <summary>Studio の編集を実行中ゲームへ送信する。同一ノードは最新値で合体する。</summary>
    public void SendTransform(string Scene,int NodeIndex,LiveSyncTransform Transform){
        if(this.Disposed||string.IsNullOrEmpty(Scene)||NodeIndex<0||!Transform.IsFinite){return;}
        lock(this.OutSync){
            this.Pending[(Scene,NodeIndex)]=Transform;
        }
        this.OutWake.Set();
    }

    private void Run(){
        try{
            this.Pipe.WaitForConnectionAsync(this.Stop.Token).GetAwaiter().GetResult();
            this.Connected=true;
            using var Reader=new StreamReader(this.Pipe,new UTF8Encoding(false),detectEncodingFromByteOrderMarks:false,bufferSize:8192,leaveOpen:true);
            using var Writer=new StreamWriter(this.Pipe,new UTF8Encoding(false),bufferSize:4096,leaveOpen:true){AutoFlush=true};
            var ReadTask=Task.Run(()=>{
                try{
                    while(!this.Stop.IsCancellationRequested){
                        var Line=Reader.ReadLine();
                        if(Line is null){break;}
                        if(TryParseSnapshot(Line,out var Snapshot)){
                            this.SnapshotReceived?.Invoke(Snapshot);
                        }
                    }
                }catch(Exception Error)when(Error is IOException or ObjectDisposedException or OperationCanceledException){}
                finally{
                    this.Connected=false;
                    this.OutWake.Set();
                }
            });
            List<(string Scene,int Index,LiveSyncTransform Transform)> Batch=[];
            while(!this.Stop.IsCancellationRequested&&this.Connected){
                Batch.Clear();
                lock(this.OutSync){
                    foreach(var (Key,Value) in this.Pending){Batch.Add((Key.Scene,Key.Index,Value));}
                    this.Pending.Clear();
                }
                if(Batch.Count>0){
                    foreach(var Item in Batch){Writer.WriteLine(EncodeCommand(Item.Scene,Item.Index,Item.Transform));}
                    continue;
                }
                this.OutWake.WaitOne(100);
            }
            this.Connected=false;
            ReadTask.Wait(200);
        }catch(Exception Error)when(Error is IOException or ObjectDisposedException or OperationCanceledException){
            this.Connected=false;
        }
    }

    private static string EncodeCommand(string Scene,int Index,LiveSyncTransform T){
        using var Buffer=new MemoryStream();
        using(var Writer=new Utf8JsonWriter(Buffer)){
            Writer.WriteStartObject();
            Writer.WriteString("t","set");
            Writer.WriteString("sc",Scene);
            Writer.WriteNumber("i",Index);
            Writer.WriteStartArray("p");Writer.WriteNumberValue(T.PosR);Writer.WriteNumberValue(T.PosU);Writer.WriteNumberValue(T.PosF);Writer.WriteEndArray();
            Writer.WriteStartArray("r");Writer.WriteNumberValue(T.RotR);Writer.WriteNumberValue(T.RotU);Writer.WriteNumberValue(T.RotF);Writer.WriteNumberValue(T.RotW);Writer.WriteEndArray();
            Writer.WriteStartArray("s");Writer.WriteNumberValue(T.ScaleR);Writer.WriteNumberValue(T.ScaleU);Writer.WriteNumberValue(T.ScaleF);Writer.WriteEndArray();
            Writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(Buffer.GetBuffer(),0,(int)Buffer.Length);
    }

    private static bool TryParseSnapshot(string Line,out LiveSyncSnapshot Snapshot){
        Snapshot=new([],[]);
        try{
            using var Doc=JsonDocument.Parse(Line);
            var Root=Doc.RootElement;
            if(!Root.TryGetProperty("t",out var TypeEl)||TypeEl.GetString()!="snap"){return false;}
            List<(string,IReadOnlyList<LiveSyncNodeUpdate>)> Changed=[];
            if(Root.TryGetProperty("sc",out var ScenesEl)&&ScenesEl.ValueKind==JsonValueKind.Array){
                foreach(var SceneEl in ScenesEl.EnumerateArray()){
                    var Name=SceneEl.GetProperty("n").GetString();
                    if(string.IsNullOrEmpty(Name)){continue;}
                    List<LiveSyncNodeUpdate> Nodes=[];
                    if(SceneEl.TryGetProperty("v",out var ValuesEl)&&ValuesEl.ValueKind==JsonValueKind.Array){
                        foreach(var NodeEl in ValuesEl.EnumerateArray()){
                            var Index=NodeEl.GetProperty("i").GetInt32();
                            var P=NodeEl.GetProperty("p");
                            var R=NodeEl.GetProperty("r");
                            var S=NodeEl.GetProperty("s");
                            var T=new LiveSyncTransform(
                                P[0].GetSingle(),P[1].GetSingle(),P[2].GetSingle(),
                                R[0].GetSingle(),R[1].GetSingle(),R[2].GetSingle(),R[3].GetSingle(),
                                S[0].GetSingle(),S[1].GetSingle(),S[2].GetSingle());
                            if(Index>=0&&T.IsFinite){Nodes.Add(new(Index,T));}
                        }
                    }
                    if(Nodes.Count>0){Changed.Add((Name,Nodes));}
                }
            }
            List<string> Unloaded=[];
            if(Root.TryGetProperty("u",out var UnloadedEl)&&UnloadedEl.ValueKind==JsonValueKind.Array){
                foreach(var NameEl in UnloadedEl.EnumerateArray()){
                    if(NameEl.GetString() is {Length:>0} Name){Unloaded.Add(Name);}
                }
            }
            if(Changed.Count==0&&Unloaded.Count==0){return false;}
            Snapshot=new(Changed,Unloaded);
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
        this.OutWake.Set();
        try{this.Pipe.Dispose();}catch(IOException){}
        this.Worker.Join(300);
        this.Stop.Dispose();
        this.OutWake.Dispose();
    }
}
