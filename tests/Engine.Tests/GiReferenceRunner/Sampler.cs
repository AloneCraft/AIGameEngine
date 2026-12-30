using System.Buffers.Binary;

namespace AIGameEngine.GiReference;

/// <summary>
/// 種から決まる乱数の列。かたよりの少ない並び（Sobol）を、組ごとに混ぜ直して使う（Burley 2020 の方法）。
/// 画素、組、標本の番号だけから決まるので、スレッドの数や計算の順番では変わらない。
/// </summary>
internal struct Sampler{
    private const double Unit=1d/4294967296;
    private static readonly uint[] Second=BuildSecond();
    private readonly ulong Key;
    private readonly uint Index;
    private uint Dimension;

    /// <summary><paramref name="Index"/> は、同じ組の中での標本の番号。2 の累乗の数だけ使うと、一番かたよりが少ない。</summary>
    internal Sampler(ulong Seed,int Pixel,int Batch,int Index){
        this.Key=Mix(Mix(Mix(Seed)+(uint)Pixel)+(uint)Batch);
        this.Index=BinaryReverse((uint)Index);
    }

    internal double Next()=>this.Next2().A;

    internal (double A,double B) Next2(){
        var Seeds=Mix(this.Key+this.Dimension++);
        var More=Mix(Seeds);
        // 標本の順番を混ぜ、組の間の関係を切る。
        var Shuffled=BinaryReverse(Permute(this.Index,(uint)Seeds));
        // 1 つ目の並びは順番のビットを逆にしたもの。混ぜる処理もビットを逆にして行うので、2 回の逆転が消える。
        var A=BinaryReverse(Permute(Shuffled,(uint)(Seeds>>32)));
        var B=BinaryReverse(Permute(BinaryReverse(SobolSecond(Shuffled)),(uint)More));
        return ((A+0.5)*Unit,(B+0.5)*Unit);
    }

    /// <summary>ビットの下から順に、下のビットだけを見て反転する（Laine と Karras 2011、係数は Burley 2020）。</summary>
    private static uint Permute(uint Value,uint Seed){
        Value+=Seed;
        Value^=Value*0x6c50b47cu;
        Value^=Value*0xb82f1e52u;
        Value^=Value*0xc7afe638u;
        Value^=Value*0x8d22f6e6u;
        return Value;
    }

    private static uint SobolSecond(uint Index)=>Second[Index&255]^Second[256+((Index>>8)&255)]^Second[512+((Index>>16)&255)]^Second[768+(Index>>24)];

    private static uint[] BuildSecond(){
        var Result=new uint[1024];
        var Directions=new uint[32];
        Directions[0]=0x80000000u;
        for(var I=1;I<32;I++){Directions[I]=Directions[I-1]^(Directions[I-1]>>1);}
        for(var Byte=0;Byte<4;Byte++){
            for(var Value=0;Value<256;Value++){
                for(var Bit=0;Bit<8;Bit++){
                    if((Value>>Bit&1)!=0){Result[Byte*256+Value]^=Directions[Byte*8+Bit];}
                }
            }
        }
        return Result;
    }

    private static uint BinaryReverse(uint Value){
        Value=BinaryPrimitives.ReverseEndianness(Value);
        Value=(Value>>4&0x0f0f0f0fu)|((Value&0x0f0f0f0fu)<<4);
        Value=(Value>>2&0x33333333u)|((Value&0x33333333u)<<2);
        return (Value>>1&0x55555555u)|((Value&0x55555555u)<<1);
    }

    /// <summary>1 ビットの違いを全体へ広げる（SplitMix64）。</summary>
    private static ulong Mix(ulong Value){
        Value+=0x9e3779b97f4a7c15ul;
        Value=(Value^(Value>>30))*0xbf58476d1ce4e5b9ul;
        Value=(Value^(Value>>27))*0x94d049bb133111ebul;
        return Value^(Value>>31);
    }
}
