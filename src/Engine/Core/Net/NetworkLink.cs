using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
namespace CSharpGameEngine.Net;
/// <summary>小さな荷物をやり取りする口。届かないこと、順番が入れ替わること、重なることがある。</summary>
public interface INetworkPort:IDisposable {
    /// <summary>届いた荷物を 1 つ取り出す。無ければ false。</summary>
    bool TryReceive(Span<byte>Buffer,out int Length,out IPEndPoint From);
    void Send(ReadOnlySpan<byte>Data,IPEndPoint To);
}
/// <summary>UDP の口。既定では、この PC の中（127.0.0.1）だけで受け取る。</summary>
public sealed class UdpPort:INetworkPort {
    private readonly Socket Socket;
    /// <summary>受け取っている番号。0 で開くと、空いている番号になる。</summary>
    public int Port=>((IPEndPoint)this.Socket.LocalEndPoint!).Port;
    public UdpPort(int Port,bool AcceptRemote){
        this.Socket=new(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp){ Blocking=false,ReceiveBufferSize=1<<20,SendBufferSize=1<<20 };
        try { this.Socket.Bind(new IPEndPoint(AcceptRemote?IPAddress.Any:IPAddress.Loopback,Port)); }
        catch {
            this.Socket.Dispose();
            throw;
        }
    }
    public bool TryReceive(Span<byte>Buffer,out int Length,out IPEndPoint From){
        // 相手がいないときの知らせ（ConnectionReset）は、次の荷物まで読み飛ばす。
        for(var Try=0;Try<64;Try++){
            EndPoint Source=new IPEndPoint(IPAddress.Any,0);
            try {
                if(this.Socket.Available==0){ break; }
                Length=this.Socket.ReceiveFrom(Buffer,ref Source);
                From=(IPEndPoint)Source;
                return true;
            }
            catch(SocketException Error)when(Error.SocketErrorCode is SocketError.ConnectionReset or SocketError.MessageSize){ }
            catch(SocketException Error)when(Error.SocketErrorCode==SocketError.WouldBlock){ break; }
        }
        Length=0;
        From=new(IPAddress.None,0);
        return false;
    }
    public void Send(ReadOnlySpan<byte>Data,IPEndPoint To){
        try { this.Socket.SendTo(Data,To); }
        catch(SocketException Error)when(Error.SocketErrorCode is SocketError.WouldBlock or SocketError.ConnectionReset or SocketError.HostUnreachable or SocketError.NetworkUnreachable or SocketError.NoBufferSpaceAvailable){ }
    }
    public void Dispose()=>this.Socket.Dispose();
}
/// <summary>試すための、遅れと欠け。送る前の荷物を、決めた時間だけ手元に置く。</summary>
public sealed class DelayedPort(INetworkPort Inner):INetworkPort {
    private readonly PriorityQueue<(byte[]Data,IPEndPoint To),float>Waiting=new();
    private uint Random=0x9E3779B9;
    private float Now;
    public float DelaySeconds { get;set; }
    /// <summary>遅れのばらつき（秒）。</summary>
    public float JitterSeconds { get;set; }
    /// <summary>届かない割合（0～1）。</summary>
    public float Loss { get;set; }
    public void Advance(float Seconds){
        this.Now+=Seconds;
        while(this.Waiting.TryPeek(out var Item,out var When)&&When<=this.Now){
            this.Waiting.Dequeue();
            Inner.Send(Item.Data,Item.To);
        }
    }
    public bool TryReceive(Span<byte>Buffer,out int Length,out IPEndPoint From)=>Inner.TryReceive(Buffer,out Length,out From);
    public void Send(ReadOnlySpan<byte>Data,IPEndPoint To){
        if(this.Loss>0f&&this.Chance()<this.Loss){ return; }
        if(this.DelaySeconds<=0f&&this.JitterSeconds<=0f){
            Inner.Send(Data,To);
            return;
        }
        this.Waiting.Enqueue((Data.ToArray(),To),this.Now+MathF.Max(this.DelaySeconds,0f)+MathF.Max(this.JitterSeconds,0f)*this.Chance());
    }
    private float Chance(){
        this.Random^=this.Random<<13;
        this.Random^=this.Random>>17;
        this.Random^=this.Random<<5;
        return (this.Random>>8)*(1f/16777216f);
    }
    public void Dispose()=>Inner.Dispose();
}
/// <summary>届いた知らせ。<see cref="From"/> は相手の番号（受け手側では 0 が親機）。</summary>
public readonly record struct NetworkMessage(int From,int Kind,long Value);
/// <summary>写す物 1 つの、ある時点の姿。場所は m を 2^20 倍した整数、向きは長さ 1 の 4 つの数。</summary>
public readonly record struct ReplicaState(long R,long U,long F,float Qr,float Qu,float Qf,float Qw,long Value);
/// <summary>
/// 1 台の親機と、そこにつなぐ子機の間のやり取り。姿は最新だけを送り（欠けてもよい）、知らせは届くまで送り直して順番どおりに 1 度だけ渡す。
/// 時計は外から進めるので、試験では時間を好きに進められる。
/// </summary>
public sealed class NetworkLink(INetworkPort Port,bool Host):IDisposable {
    private const uint Magic=0x43474E31;
    private const int Header=4+1+4+4;
    public const int MaximumPacket=1200;
    private const int StateSize=4+8*3+4*4+8;
    private const int MessageSize=4+4+8;
    private const int StatesPerPacket=(MaximumPacket-Header-8-2)/StateSize;
    private const int MessagesPerPacket=32;
    /// <summary>つなげる子機の数の上限と、返事が無くなってから切るまでの秒数。</summary>
    public const int MaximumPeers=32;
    public const float Timeout=5f;
    private enum Kind:byte { Hello,Welcome,States,Messages,Ack,Goodbye }
    private sealed class Peer {
        internal int Id;
        internal required IPEndPoint Address;
        internal uint Token;
        internal float Heard;
        internal uint NextOut=1;
        internal uint NextIn=1;
        internal float Resend;
        /// <summary>この番号より前は、もう 1 度は送った。</summary>
        internal uint Tried=1;
        internal uint StatesSent;
        internal uint StatesSeen;
        internal readonly List<(uint Number,int Kind,long Value)>Unacked=[];
    }
    private readonly List<Peer>Peers=[];
    private readonly List<NetworkMessage>Inbox=[];
    private readonly byte[]Buffer=new byte[2048];
    private readonly uint Token=(uint)System.Security.Cryptography.RandomNumberGenerator.GetInt32(int.MaxValue)+1u;
    private IPEndPoint?Server;
    private float Now;
    private float HelloAt;
    private int NextPeer=1;
    /// <summary>つながっている相手の数。</summary>
    public int Connected=>this.Peers.Count;
    /// <summary>送った量と受け取った量（バイト）。</summary>
    public long BytesSent { get;private set; }
    public long BytesReceived { get;private set; }
    /// <summary>届かずに送り直した知らせの数。</summary>
    public int Resent { get;private set; }
    /// <summary>新しい姿が届いたときに呼ぶ。(番号, 送り手の時刻(秒), 姿)</summary>
    public Action<int,float,ReplicaState>?StateArrived { get;set; }
    /// <summary>子機が、親機の場所を決める。返事が来るまで、つなぎに行き続ける。</summary>
    public void Connect(IPEndPoint Server){
        if(Host){ throw new InvalidOperationException("The host does not connect to a server."); }
        this.Server=Server;
        this.HelloAt=0f;
    }
    /// <summary>これまでに届いた知らせを取り出す。</summary>
    public NetworkMessage[]TakeMessages(){
        var Result=this.Inbox.ToArray();
        this.Inbox.Clear();
        return Result;
    }
    /// <summary>つながっている全員へ、知らせを送る。子機では親機へ送る。</summary>
    public void Send(int Kind,long Value){
        foreach(var Peer in this.Peers){
            Peer.Unacked.Add((Peer.NextOut++,Kind,Value));
            Peer.Resend=0f;
        }
    }
    public void Update(float Seconds){
        this.Now+=Seconds;
        // 1 回に読む数を限り、大量に送りつけられても止まらない。
        for(var Count=0;Count<512&&Port.TryReceive(this.Buffer,out var Length,out var From);Count++){
            this.BytesReceived+=Length;
            this.Read(this.Buffer.AsSpan(0,Length),From);
        }
        for(var Index=this.Peers.Count-1;Index>=0;Index--){
            var Peer=this.Peers[Index];
            if(this.Now-Peer.Heard>Timeout){
                this.Peers.RemoveAt(Index);
                continue;
            }
            Peer.Resend-=Seconds;
            if(Peer.Unacked.Count>0&&Peer.Resend<=0f){
                this.SendMessages(Peer);
                Peer.Resend=0.15f;
            }
        }
        this.HelloAt-=Seconds;
        if(this.HelloAt<=0f){
            this.HelloAt=0.5f;
            // つながった後も、生きている合図として送る。
            if(!Host&&this.Server is{ } Server){ this.Send(Server,Kind.Hello,this.Peers.Count>0?this.Peers[0].Token:0u,[]); }
        }
    }
    /// <summary>親機が、写す物の今の姿を全員へ送る。</summary>
    public void SendStates(float Time,ReadOnlySpan<(int Id,ReplicaState State)>States){
        if(!Host||this.Peers.Count==0){ return; }
        Span<byte>Body=stackalloc byte[8+2+StatesPerPacket*StateSize];
        foreach(var Peer in this.Peers){ Peer.StatesSent++; }
        for(var Start=0;Start<States.Length;Start+=StatesPerPacket){
            var Part=States[Start..Math.Min(Start+StatesPerPacket,States.Length)];
            BinaryPrimitives.WriteSingleLittleEndian(Body[4..],Time);
            BinaryPrimitives.WriteUInt16LittleEndian(Body[8..],(ushort)Part.Length);
            var At=10;
            foreach(var (Id,State) in Part){
                BinaryPrimitives.WriteInt32LittleEndian(Body[At..],Id);
                BinaryPrimitives.WriteInt64LittleEndian(Body[(At+4)..],State.R);
                BinaryPrimitives.WriteInt64LittleEndian(Body[(At+12)..],State.U);
                BinaryPrimitives.WriteInt64LittleEndian(Body[(At+20)..],State.F);
                BinaryPrimitives.WriteSingleLittleEndian(Body[(At+28)..],State.Qr);
                BinaryPrimitives.WriteSingleLittleEndian(Body[(At+32)..],State.Qu);
                BinaryPrimitives.WriteSingleLittleEndian(Body[(At+36)..],State.Qf);
                BinaryPrimitives.WriteSingleLittleEndian(Body[(At+40)..],State.Qw);
                BinaryPrimitives.WriteInt64LittleEndian(Body[(At+44)..],State.Value);
                At+=StateSize;
            }
            foreach(var Peer in this.Peers){
                BinaryPrimitives.WriteUInt32LittleEndian(Body,Peer.StatesSent);
                this.Send(Peer.Address,Kind.States,Peer.Token,Body[..At]);
            }
        }
    }
    private void SendMessages(Peer Peer){
        var Count=Math.Min(Peer.Unacked.Count,MessagesPerPacket);
        Span<byte>Body=stackalloc byte[1+MessagesPerPacket*MessageSize];
        Body[0]=(byte)Count;
        for(var Index=0;Index<Count;Index++){
            var (Number,Kind,Value)=Peer.Unacked[Index];
            var At=1+Index*MessageSize;
            if(Number<Peer.Tried){ this.Resent++; } else { Peer.Tried=Number+1; }
            BinaryPrimitives.WriteUInt32LittleEndian(Body[At..],Number);
            BinaryPrimitives.WriteInt32LittleEndian(Body[(At+4)..],Kind);
            BinaryPrimitives.WriteInt64LittleEndian(Body[(At+8)..],Value);
        }
        this.Send(Peer.Address,NetworkLink.Kind.Messages,Peer.Token,Body[..(1+Count*MessageSize)]);
    }
    private void Send(IPEndPoint To,Kind Kind,uint PeerToken,ReadOnlySpan<byte>Body){
        Span<byte>Packet=stackalloc byte[MaximumPacket];
        BinaryPrimitives.WriteUInt32LittleEndian(Packet,Magic);
        Packet[4]=(byte)Kind;
        BinaryPrimitives.WriteUInt32LittleEndian(Packet[5..],this.Token);
        BinaryPrimitives.WriteUInt32LittleEndian(Packet[9..],PeerToken);
        Body.CopyTo(Packet[Header..]);
        this.BytesSent+=Header+Body.Length;
        Port.Send(Packet[..(Header+Body.Length)],To);
    }
    private void Read(ReadOnlySpan<byte>Data,IPEndPoint From){
        if(Data.Length<Header||BinaryPrimitives.ReadUInt32LittleEndian(Data)!=Magic){ return; }
        var Kind=(Kind)Data[4];
        var Theirs=BinaryPrimitives.ReadUInt32LittleEndian(Data[5..]);
        var Mine=BinaryPrimitives.ReadUInt32LittleEndian(Data[9..]);
        var Body=Data[Header..];
        var Peer=this.Peers.Find(Found=>Found.Token==Theirs&&Found.Address.Equals(From));
        if(Kind==NetworkLink.Kind.Hello&&Host){
            if(Peer is null){
                if(this.Peers.Count>=MaximumPeers){ return; }
                this.Peers.Add(Peer=new(){ Id=this.NextPeer++,Address=From,Token=Theirs });
            }
            Peer.Heard=this.Now;
            this.Send(From,NetworkLink.Kind.Welcome,Theirs,[]);
            return;
        }
        // 合言葉が合わない荷物は読まない。よそから紛れた物や、前の回の残りを受け取らない。
        if(Mine!=this.Token){ return; }
        if(Kind==NetworkLink.Kind.Welcome&&!Host&&From.Equals(this.Server)){
            if(Peer is null){
                this.Peers.Clear();
                this.Peers.Add(Peer=new(){ Id=0,Address=From,Token=Theirs });
            }
            Peer.Heard=this.Now;
            return;
        }
        if(Peer is null){ return; }
        Peer.Heard=this.Now;
        switch(Kind){
            case NetworkLink.Kind.States when !Host:this.ReadStates(Peer,Body);break;
            case NetworkLink.Kind.Messages:this.ReadMessages(Peer,Body);break;
            case NetworkLink.Kind.Ack when Body.Length>=4:{
                var Done=BinaryPrimitives.ReadUInt32LittleEndian(Body);
                Peer.Unacked.RemoveAll(Item=>Item.Number<Done);
                break;
            }
            case NetworkLink.Kind.Goodbye:this.Peers.Remove(Peer);break;
        }
    }
    private void ReadStates(Peer Peer,ReadOnlySpan<byte>Body){
        if(Body.Length<10){ return; }
        var Number=BinaryPrimitives.ReadUInt32LittleEndian(Body);
        var Time=BinaryPrimitives.ReadSingleLittleEndian(Body[4..]);
        var Count=BinaryPrimitives.ReadUInt16LittleEndian(Body[8..]);
        // 追い越された古い姿は使わない。同じ回の分割された続きは使う。
        if(Number<Peer.StatesSeen||Body.Length<10+Count*StateSize||!float.IsFinite(Time)){ return; }
        Peer.StatesSeen=Number;
        for(var Index=0;Index<Count;Index++){
            var Item=Body.Slice(10+Index*StateSize,StateSize);
            var State=new ReplicaState(
                BinaryPrimitives.ReadInt64LittleEndian(Item[4..]),BinaryPrimitives.ReadInt64LittleEndian(Item[12..]),BinaryPrimitives.ReadInt64LittleEndian(Item[20..]),
                BinaryPrimitives.ReadSingleLittleEndian(Item[28..]),BinaryPrimitives.ReadSingleLittleEndian(Item[32..]),BinaryPrimitives.ReadSingleLittleEndian(Item[36..]),BinaryPrimitives.ReadSingleLittleEndian(Item[40..]),
                BinaryPrimitives.ReadInt64LittleEndian(Item[44..]));
            var Length=State.Qr*State.Qr+State.Qu*State.Qu+State.Qf*State.Qf+State.Qw*State.Qw;
            if(Length>0.5f&&Length<2f){ this.StateArrived?.Invoke(BinaryPrimitives.ReadInt32LittleEndian(Item),Time,State); }
        }
    }
    private void ReadMessages(Peer Peer,ReadOnlySpan<byte>Body){
        if(Body.Length<1||Body.Length<1+Body[0]*MessageSize){ return; }
        for(var Index=0;Index<Body[0];Index++){
            var Item=Body.Slice(1+Index*MessageSize,MessageSize);
            if(BinaryPrimitives.ReadUInt32LittleEndian(Item)!=Peer.NextIn){ continue; }
            Peer.NextIn++;
            this.Inbox.Add(new(Peer.Id,BinaryPrimitives.ReadInt32LittleEndian(Item[4..]),BinaryPrimitives.ReadInt64LittleEndian(Item[8..])));
        }
        Span<byte>Reply=stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(Reply,Peer.NextIn);
        this.Send(Peer.Address,Kind.Ack,Peer.Token,Reply);
    }
    public void Dispose(){
        foreach(var Peer in this.Peers){ this.Send(Peer.Address,Kind.Goodbye,Peer.Token,[]); }
        this.Peers.Clear();
        Port.Dispose();
    }
}
