using System.Net;
using CSharpGameEngine.Net;

public sealed class NetworkLink{
    //2 つの口をメモリの中でつなぐ
    private sealed class MemoryPort:INetworkPort{
        private readonly Queue<(byte[]Data,IPEndPoint From)>Inbox=new();
        public IPEndPoint Address;
        public MemoryPort? Other;
        public MemoryPort(int Port){ this.Address=new(IPAddress.Loopback,Port); }
        public bool TryReceive(Span<byte>Buffer,out int Length,out IPEndPoint From){
            if(!this.Inbox.TryDequeue(out var Item)){
                Length=0;
                From=this.Address;
                return false;
            }
            Item.Data.CopyTo(Buffer);
            Length=Item.Data.Length;
            From=Item.From;
            return true;
        }
        public void Send(ReadOnlySpan<byte>Data,IPEndPoint To)=>this.Other!.Inbox.Enqueue((Data.ToArray(),this.Address));
        public void Dispose(){}
    }
    [Fact,Trait("Category","Unit")]public void Update(){
        var HostPort=new MemoryPort(1);
        var ClientPort=new MemoryPort(2);
        HostPort.Other=ClientPort;
        ClientPort.Other=HostPort;
        var HostLoss=new DelayedPort(HostPort);
        var ClientLoss=new DelayedPort(ClientPort);
        using var Host=new CSharpGameEngine.Net.NetworkLink(HostLoss,true);
        using var Client=new CSharpGameEngine.Net.NetworkLink(ClientLoss,false);
        Client.Connect(HostPort.Address);
        void Run(int Steps){
            for(var Step=0;Step<Steps;Step++){
                HostLoss.Advance(.02f);
                ClientLoss.Advance(.02f);
                Client.Update(.02f);
                Host.Update(.02f);
            }
        }
        {
            //つながる
            Run(10);
            Assert.Equal(1,Host.Connected);
            Assert.Equal(1,Client.Connected);
        }
        {
            //半分欠けても、遅れがばらついても、知らせは順番どおりに 1 度ずつ届く
            HostLoss.Loss=.5f;
            ClientLoss.Loss=.5f;
            HostLoss.JitterSeconds=.1f;
            ClientLoss.JitterSeconds=.1f;
            for(var Value=0;Value<100;Value++){
                Client.Send(7,Value);
            }
            var Received=new List<long>();
            for(var Step=0;Step<2000&&Received.Count<100;Step++){
                Run(1);
                Received.AddRange(Host.TakeMessages().Select(static Message=>Message.Value));
            }
            Assert.Equal(Enumerable.Range(0,100).Select(static Value=>(long)Value),Received);
            Assert.True(Client.Resent>0);
        }
        {
            //姿は追い越された古い物を使わない
            HostLoss.Loss=0f;
            ClientLoss.Loss=0f;
            var Times=new List<float>();
            Client.StateArrived=(_,Time,_)=>Times.Add(Time);
            for(var Index=1;Index<=40;Index++){
                Host.SendStates(Index,[(1,new ReplicaState(Index,0,0,0,0,0,1,0))]);
                Run(1);
            }
            Run(10);
            Assert.NotEmpty(Times);
            Assert.Equal(Times.Order(),Times);
        }
    }
}
