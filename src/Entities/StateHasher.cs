using System.Buffers.Binary;
using System.Security.Cryptography;

namespace CSharpGameEngine.Entities;

/// <summary><c>World</c> の状態の要約値を作る。値は決まった順に、長さの決まった形で足す。</summary>
public sealed class StateHasher:IDisposable {
    private readonly IncrementalHash Hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly byte[]Buffer=new byte[4096];
    private int Used;

    public void Add(ulong Value){
        if(this.Used+sizeof(ulong)>this.Buffer.Length){ this.Flush(); }
        BinaryPrimitives.WriteUInt64LittleEndian(this.Buffer.AsSpan(this.Used),Value);
        this.Used+=sizeof(ulong);
    }

    public void Add(long Value)=>this.Add(unchecked((ulong)Value));

    public void Add(bool Value)=>this.Add(Value?1UL:0UL);

    public void Add(ReadOnlySpan<byte>Value){
        this.Add((ulong)Value.Length);
        this.Flush();
        this.Hash.AppendData(Value);
    }

    public void Add(string Value)=>this.Add(System.Text.Encoding.UTF8.GetBytes(Value));

    public string Finish(){
        this.Flush();
        return Convert.ToHexString(this.Hash.GetHashAndReset());
    }

    private void Flush(){
        this.Hash.AppendData(this.Buffer,0,this.Used);
        this.Used=0;
    }

    public void Dispose()=>this.Hash.Dispose();
}
