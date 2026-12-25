using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>
/// CPU が場面から集めた語の列。段は番号で読む。GPU では置き場の中の場所だけを持つので、大きな列でも、値として渡してよい。
/// </summary>
public readonly struct EffectTable(uint[]Words,uint At=0u) {
    private readonly uint[]?Words=Words;
    private readonly uint At=At;
    public bool IsEmpty()=>this.Words is null or { Length:0 };
    public uint Word(uint Index)=>this.Words![this.At+Index];
    public float Number(uint Index)=>BitConverter.UInt32BitsToSingle(this.Word(Index));
    /// <summary>続く 3 語。</summary>
    public Vector3 Vector(uint Index)=>new(this.Number(Index),this.Number(Index+1u),this.Number(Index+2u));
}
