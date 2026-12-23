using System.Net;
using System.Net.Sockets;
using System.Numerics;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Net;
using CSharpGameEngine.Numerics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>通信の役。</summary>
public enum NetworkRole:byte {
    Off,
    /// <summary>親機。正しい値を持ち、写しを配る。</summary>
    Host,
    /// <summary>子機。親機の値を受け取る。</summary>
    Client,
}
/// <summary>
/// 通信の口 1 つ。同じ <see cref="Session"/> の番号の <see cref="Replicated"/> を写す。1 つのプログラムの中に、親機と子機の両方を置いてもよい。
/// 既定では、この PC の中だけで通信する。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,50)]
public struct NetworkSession() {
    public int Session=1;
    public NetworkRole Role=NetworkRole.Off;
    /// <summary>子機がつなぐ先。IP アドレスで書く。</summary>
    public string Address="127.0.0.1";
    public int Port=47800;
    /// <summary>親機が、ほかの PC からも受け取る。</summary>
    public bool AcceptRemote=false;
    /// <summary>1 秒に姿を送る回数。</summary>
    public float SendRate=20f;
    /// <summary>子機が見せる姿を遅らせる時間（秒）。間を補って、動きを滑らかにする。</summary>
    public float ShowDelay=0.12f;
    /// <summary>試すための遅れ・ばらつき（秒）と、欠ける割合（0～1）。送る側で起こす。</summary>
    public float TestDelay=0f;
    public float TestJitter=0f;
    public float TestLoss=0f;
}
/// <summary>口の今の様子。</summary>
public struct NetworkSessionState:IRuntimeComponent<NetworkSession> {
    /// <summary>つながっている相手の数。</summary>
    public int Connected;
    /// <summary>口を開けなかった。番号が使われている、アドレスが読めないなど。</summary>
    public bool Failed;
    public long BytesSent;
    public long BytesReceived;
    public int Resent;
}
/// <summary>
/// 親機から子機へ、場所・向き・値を写す物。親機の側と子機の側で、同じ <see cref="Id"/> を付ける。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,51)]
public struct Replicated() {
    /// <summary>どの口で写すか。<see cref="NetworkSession.Session"/> の番号。</summary>
    public int Session=1;
    public int Id=1;
    /// <summary>一緒に写す、ゲームの値。</summary>
    public long Value=0;
}
/// <summary>写しの今の様子。</summary>
public struct ReplicatedState:IRuntimeComponent<Replicated> {
    /// <summary>子機が、1 度でも姿を受け取ったか。</summary>
    public bool Received;
    /// <summary>最後に受け取ってからの時間（秒）。</summary>
    public float Age;
    internal long Shown;
}
/// <summary>通信の入口。System の引数に <c>Network Network</c> と書く。</summary>
[EngineService]
public sealed class Network:IDisposable {
    internal readonly record struct Sample(float Time,ReplicaState State);
    internal sealed class Line {
        internal required NetworkSession Settings;
        internal NetworkLink?Link;
        internal DelayedPort?Port;
        internal bool Seen;
        internal float Clock;
        internal float Owed;
        /// <summary>送り手の時計と、こちらの時計の差。いちばん早く届いた物から求める。</summary>
        internal float?Offset;
        internal NetworkMessage[]Messages=[];
        internal readonly List<(int Id,ReplicaState State)>Outgoing=[];
        internal readonly Dictionary<int,List<Sample>>Samples=[];
    }
    private readonly Dictionary<Entity,Line>Lines=[];
    internal Line?Find(int Session)=>this.Lines.Values.FirstOrDefault(Line=>Line.Settings.Session==Session&&Line.Link is not null);
    /// <summary>口 <paramref name="Session"/> から、つながっている相手へ知らせを送る。届くまで送り直し、送った順に 1 度だけ届く。相手がいなければ何もしない。</summary>
    public void Send(int Session,int Kind,long Value)=>this.Find(Session)?.Link!.Send(Kind,Value);
    /// <summary>口 <paramref name="Session"/> に、このフレームに届いた知らせ。</summary>
    public ReadOnlySpan<NetworkMessage>Messages(int Session)=>this.Find(Session)?.Messages??[];
    internal void Update(Entity Entity,in NetworkSession Session,ref NetworkSessionState State,float Seconds){
        if(this.Lines.TryGetValue(Entity,out var Line)&&!SameLine(Line.Settings,in Session)){
            Line.Link?.Dispose();
            this.Lines.Remove(Entity);
            Line=null;
        }
        if(Session.Role==NetworkRole.Off){
            State=default;
            return;
        }
        if(Line is null){
            this.Lines.Add(Entity,Line=new(){ Settings=Session });
            Open(Line,in Session);
        }
        Line.Seen=true;
        Line.Settings=Session;
        Line.Clock+=Seconds;
        State.Failed=Line.Link is null;
        if(Line.Link is not{ } Link||Line.Port is not{ } Port){ return; }
        Port.DelaySeconds=Finite(Session.TestDelay,2f);
        Port.JitterSeconds=Finite(Session.TestJitter,2f);
        Port.Loss=Finite(Session.TestLoss,1f);
        Port.Advance(Seconds);
        Link.Update(Seconds);
        Line.Messages=Link.TakeMessages();
        State.Connected=Link.Connected;
        State.BytesSent=Link.BytesSent;
        State.BytesReceived=Link.BytesReceived;
        State.Resent=Link.Resent;
    }
    private static bool SameLine(in NetworkSession Left,in NetworkSession Right)=>Left.Role==Right.Role&&Left.Port==Right.Port&&Left.Address==Right.Address&&Left.AcceptRemote==Right.AcceptRemote;
    private static float Finite(float Value,float High)=>float.IsFinite(Value)?Math.Clamp(Value,0f,High):0f;
    private static void Open(Line Line,in NetworkSession Session){
        UdpPort?Port=null;
        try {
            IPAddress?Address=null;
            if(Session.Port is <1 or >65535||Session.Role==NetworkRole.Client&&!IPAddress.TryParse(Session.Address,out Address)){ throw new FormatException($"The address '{Session.Address}:{Session.Port}' is not valid."); }
            // つなぐ先が別の PC なら、返事を受け取れるように、外からも受け取る口にする。
            Port=Session.Role==NetworkRole.Host?new(Session.Port,Session.AcceptRemote):new(0,!IPAddress.IsLoopback(Address!));
            Line.Port=new(Port);
            Line.Link=new(Line.Port,Session.Role==NetworkRole.Host);
            if(Session.Role==NetworkRole.Client){
                Line.Link.StateArrived=(Id,Time,State)=>Receive(Line,Id,Time,State);
                Line.Link.Connect(new(Address!,Session.Port));
            }
        }
        catch(Exception Error)when(Error is SocketException or FormatException or PlatformNotSupportedException){
            Port?.Dispose();
            Line.Port=null;
            Line.Link=null;
            Console.Error.WriteLine($"CGE-NETWORK-OPEN-FAILED role={Session.Role} port={Session.Port} reason={Error.Message}");
        }
    }
    private static void Receive(Line Line,int Id,float Time,ReplicaState State){
        var Offset=Time-Line.Clock;
        // 早く届いた物に時計を合わせる。遅れて届いた物では動かさず、長い間には少しずつ戻す。
        Line.Offset=Line.Offset is{ } Known?MathF.Max(Known-0.0005f,Offset):Offset;
        if(!Line.Samples.TryGetValue(Id,out var List)){
            if(Line.Samples.Count>=65536){ return; }
            Line.Samples.Add(Id,List=[]);
        }
        if(List.Count>0&&List[^1].Time>=Time){
            // 親機が始め直した。
            if(List[^1].Time-Time<1f){ return; }
            List.Clear();
            Line.Offset=Offset;
        }
        List.Add(new(Time,State));
        if(List.Count>64){ List.RemoveAt(0); }
    }
    /// <summary>見せる時刻の前後の姿から、間を求める。</summary>
    internal static bool TryShow(List<Sample>Samples,float Time,out ReplicaState Result){
        Result=default;
        if(Samples.Count==0){ return false; }
        while(Samples.Count>2&&Samples[1].Time<=Time){ Samples.RemoveAt(0); }
        if(Samples.Count==1||Time<=Samples[0].Time){
            Result=Samples[0].State;
            return true;
        }
        var (From,To)=(Samples[0],Samples[1]);
        var Part=Math.Clamp((Time-From.Time)/(To.Time-From.Time),0f,1f);
        static long Mix(long Left,long Right,float Part)=>Left+(long)(((Int128)Right-Left)*(long)(Part*65536f)>>16);
        var Turn=Quaternion.Slerp(Quaternion.Normalize(new(From.State.Qr,From.State.Qu,From.State.Qf,From.State.Qw)),Quaternion.Normalize(new(To.State.Qr,To.State.Qu,To.State.Qf,To.State.Qw)),Part);
        Result=new(Mix(From.State.R,To.State.R,Part),Mix(From.State.U,To.State.U,Part),Mix(From.State.F,To.State.F,Part),Turn.X,Turn.Y,Turn.Z,Turn.W,Part>=1f?To.State.Value:From.State.Value);
        return true;
    }
    internal void Flush(float Seconds){
        List<Entity>?Gone=null;
        foreach(var (Entity,Line) in this.Lines){
            if(!Line.Seen){
                (Gone??=[]).Add(Entity);
                continue;
            }
            Line.Seen=false;
            if(Line.Settings.Role==NetworkRole.Host&&Line.Link is{ } Link){
                Line.Owed+=Seconds;
                var Every=1f/Math.Clamp(float.IsFinite(Line.Settings.SendRate)?Line.Settings.SendRate:20f,1f,120f);
                if(Line.Owed>=Every){
                    Line.Owed%=Every;
                    Link.SendStates(Line.Clock,System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Line.Outgoing));
                }
            }
            Line.Outgoing.Clear();
        }
        if(Gone is null){ return; }
        foreach(var Entity in Gone){
            this.Lines[Entity].Link?.Dispose();
            this.Lines.Remove(Entity);
        }
    }
    public void Dispose(){
        foreach(var Line in this.Lines.Values){ Line.Link?.Dispose(); }
        this.Lines.Clear();
    }
}
[SystemPhase(SystemPhase.FrameInput)]
internal struct NetworkSessionUpdate:ISystem {
    public void Update(Entity Entity,in NetworkSession Session,ref NetworkSessionState Result,Network Network,ref State State){
        if(State.ExecutionMode==EngineExecutionMode.Runtime){ Network.Update(Entity,in Session,ref Result,Math.Clamp(State.FrameDeltaSeconds,0f,0.25f)); }
    }
}
/// <summary>子機の側の物に、受け取った姿を写す。</summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(NetworkSessionUpdate))]
internal struct ReplicatedShow:ISystem {
    public void Update(ref Transform Transform,ref Replicated Replicated,ref ReplicatedState Result,Network Network,in State State){
        if(Network.Find(Replicated.Session) is not{ Settings.Role:NetworkRole.Client,Offset:{ } Offset } Line||!Line.Samples.TryGetValue(Replicated.Id,out var Samples)
            ||!Network.TryShow(Samples,Line.Clock+Offset-Math.Clamp(Line.Settings.ShowDelay,0f,2f),out var Shown)){
            Result.Age+=State.FrameDeltaSeconds;
            return;
        }
        Result.Received=true;
        Result.Age=MathF.Max(Line.Clock+Offset-Samples[^1].Time,0f);
        Replicated.Value=Shown.Value;
        if(LogicalScalar.TryFromScaledInt64(Shown.R,ReplicatedCollect.Fraction,out var R)&&LogicalScalar.TryFromScaledInt64(Shown.U,ReplicatedCollect.Fraction,out var U)&&LogicalScalar.TryFromScaledInt64(Shown.F,ReplicatedCollect.Fraction,out var F)){ Transform.Position=new(R,U,F); }
        var Rotation=new LogicalQuaternion(LogicalScalar.FromSingle(Shown.Qr),LogicalScalar.FromSingle(Shown.Qu),LogicalScalar.FromSingle(Shown.Qf),LogicalScalar.FromSingle(Shown.Qw));
        if(Rotation.TryNormalize(out Rotation)){ Transform.Rotation=Rotation; }
    }
}
/// <summary>親機の側の物の、今の姿を集める。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct ReplicatedCollect:ISystem {
    /// <summary>場所を送る細かさ。2^-20 m（約 1 マイクロメートル）。</summary>
    internal const int Fraction=20;
    public void Update(in Transform Transform,in Replicated Replicated,Network Network){
        if(Network.Find(Replicated.Session) is not{ Settings.Role:NetworkRole.Host } Line||!Transform.Rotation.TryToSingle(out Quaternion Turn)
            ||!Transform.Position.R.TryToScaledInt64(Fraction,out var R)||!Transform.Position.U.TryToScaledInt64(Fraction,out var U)||!Transform.Position.F.TryToScaledInt64(Fraction,out var F)){ return; }
        Line.Outgoing.Add((Replicated.Id,new(R,U,F,Turn.X,Turn.Y,Turn.Z,Turn.W,Replicated.Value)));
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(ReplicatedCollect))]
internal struct NetworkFlush:IWorldSystem {
    public void Update(Network Network,ref State State)=>Network.Flush(Math.Clamp(State.FrameDeltaSeconds,0f,0.25f));
}
