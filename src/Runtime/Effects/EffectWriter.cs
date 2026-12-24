using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CSharpGameEngine.Effects;

/// <summary>GPU に渡す語を、前から順に書く。生成したコードだけが使う。</summary>
public ref struct EffectWriter(Span<uint>Words,EffectTables?Tables=null) {
    private readonly Span<uint>Words=Words;
    private readonly EffectTables?Tables=Tables;
    private int At;

    public void Write(uint Value)=>this.Words[this.At++]=Value;
    public void Write(int Value)=>this.Write(unchecked((uint)Value));
    public void Write(float Value)=>this.Write(BitConverter.SingleToUInt32Bits(Value));
    public void Write(bool Value)=>this.Write(Convert.ToUInt32(Value));
    public void Write(Vector3 Value)=>this.Copy(in Value);
    /// <summary>曲線は、表を別に置き、その場所だけを書く。</summary>
    public void Write(OverLife Value)=>this.Write(this.Tables!.Place(CurveTable.Of(Value.Keys,Value.High,1)));
    public void Write(OverLife3 Value)=>this.Write(this.Tables!.Place(CurveTable.Of(Value.Keys,Value.High,3)));
    /// <summary>場面から集めた語も、表を別に置く。</summary>
    public void Write(uint[]Table)=>this.Write(this.Tables!.Place(Table));
    /// <summary>4 バイトの値だけでできた struct を、そのまま写す。</summary>
    public void Copy<T>(in T Value) where T:unmanaged {
        var Source=MemoryMarshal.Cast<T,uint>(MemoryMarshal.CreateReadOnlySpan(in Value,1));
        Source.CopyTo(this.Words[this.At..]);
        this.At+=Unsafe.SizeOf<T>()/sizeof(uint);
    }
}
