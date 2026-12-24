using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CSharpGameEngine.Effects;

/// <summary>置いた物 1 つの、立体の格子の箱。いつも世界の軸にそろえるので、置いた物が回っても回らない。</summary>
/// <param name="Center">箱の中心。粒の場所と同じ測り方をする。</param>
/// <param name="Meters">目 1 つの大きさ（m）。</param>
/// <param name="Moved">この刻みに、箱が動いた分。</param>
public readonly record struct EffectBox(int CountR,int CountU,int CountF,Vector3 Center,Vector3 Meters,Vector3 Moved=default) {
    /// <summary>行に書く語の数。</summary>
    internal const int Words=16;
    /// <summary>いちばん短い辺の目の数。</summary>
    private const int Fewest=4;
    public int Count=>this.CountR*this.CountU*this.CountF;
    public Vector3 Counts=>new(this.CountR,this.CountU,this.CountF);
    public Vector3 Size=>this.Counts*this.Meters;

    /// <summary>大きさのない箱なら null。</summary>
    /// <param name="Most">目の数の上限。</param>
    public static EffectBox?Of(Vector3 Center,Vector3 Size,int Resolution,int Most){
        if(!(Size.X>0f)||!(Size.Y>0f)||!(Size.Z>0f)||!float.IsFinite(Size.X+Size.Y+Size.Z)){ return null; }
        var Longest=MathF.Max(Size.X,MathF.Max(Size.Y,Size.Z));
        var Cell=Longest/Math.Clamp(Resolution,Fewest,1024);
        // 割り切れる長さが、割り算の誤差で 1 目少なくなるのを防ぐ。
        int Along(float Length)=>Math.Max((int)(Length/Cell*1.0001f),Fewest);
        for(var Turn=0;Turn<64;Turn++){
            var Count=(long)Along(Size.X)*Along(Size.Y)*Along(Size.Z);
            if(Count<=Most){ break; }
            // 端数の切り捨てと、短い辺の最小の数があるので、1 度では収まらないことがある。
            Cell*=MathF.Max(MathF.Cbrt(Count/(float)Most),1.001f);
        }
        var (R,U,F)=(Along(Size.X),Along(Size.Y),Along(Size.Z));
        if((long)R*U*F>Most){ return null; }
        return new(R,U,F,Center,new(Size.X/R,Size.Y/U,Size.Z/F));
    }
    /// <summary>目の番号での場所。目の中心が整数になる。</summary>
    internal Vector3 SpotOf(Vector3 Place)=>(Place-this.Center)/this.Meters+this.Counts*0.5f-new Vector3(0.5f);
    public EffectCell Cell(int R,int U,int F,int Turn=0){
        var Place=this.Center+(new Vector3(R,U,F)+new Vector3(0.5f)-this.Counts*0.5f)*this.Meters;
        return new(){ R=R,U=U,F=F,CountR=this.CountR,CountU=this.CountU,CountF=this.CountF,Turn=Turn,Place=Place,Past=Place+this.Moved,Meters=this.Meters };
    }
    internal void Write(Span<uint>Row,int Slot){
        var Writer=new EffectWriter(Row);
        Writer.Write(Slot+1);
        Writer.Write(this.CountR);
        Writer.Write(this.CountU);
        Writer.Write(this.CountF);
        Writer.Write(this.Center);
        Writer.Write(this.Meters);
        Writer.Write(this.Moved);
    }
}

/// <summary>
/// 効果が持つ立体の格子。目の型には <c>[EffectVolume]</c> を付ける。段の引数が <c>in</c> なら読み、<c>ref</c> なら整数の値を足す。
/// 格子の段（<c>ref 目</c> を受ける段）が読むのは、その段が書く前の値である。粒の段は、最後に書いた値を読む。
/// </summary>
public readonly struct EffectVolume<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields|DynamicallyAccessedMemberTypes.NonPublicFields)]T> where T:unmanaged {
    private readonly T[]Values;
    private readonly EffectBox Box;

    /// <summary>CPU で段を動かすための格子。GPU では、置き場の中の箱を直接読む。</summary>
    public EffectVolume(EffectBox Box,T[]Values){
        if(Values.Length<Box.Count){ throw new ArgumentException("The box needs more cells.",nameof(Values)); }
        this.Values=Values;
        this.Box=Box;
    }

    /// <summary>目 1 つの値。箱の外は、いちばん近い端の目を読む。</summary>
    public T this[int R,int U,int F]=>this.Values[Math.Clamp(R,0,this.Box.CountR-1)+this.Box.CountR*(Math.Clamp(U,0,this.Box.CountU-1)+this.Box.CountU*Math.Clamp(F,0,this.Box.CountF-1))];
    /// <summary>場所の値。周りの 8 つの目の間を補う。箱の外は、いちばん近い端の値になる。補えない整数の値は 0 になる。</summary>
    public T At(Vector3 Place){
        var Spot=Vector3.Clamp(this.Box.SpotOf(Place),Vector3.Zero,this.Box.Counts-Vector3.One);
        var (R,U,F)=((int)Spot.X,(int)Spot.Y,(int)Spot.Z);
        var Part=Spot-new Vector3(R,U,F);
        T Result=default;
        var Sums=MemoryMarshal.Cast<T,float>(MemoryMarshal.CreateSpan(ref Result,1));
        for(var Corner=0;Corner<8;Corner++){
            var (SideR,SideU,SideF)=(Corner&1,Corner>>1&1,Corner>>2);
            var Weight=Side(SideR,Part.X)*Side(SideU,Part.Y)*Side(SideF,Part.Z);
            var Value=this[R+SideR,U+SideU,F+SideF];
            var Parts=MemoryMarshal.Cast<T,float>(MemoryMarshal.CreateReadOnlySpan(ref Value,1));
            for(var Word=0;Word<Sums.Length;Word++){
                if(Layout.IsReal[Word]){ Sums[Word]+=Parts[Word]*Weight; }
            }
        }
        return Result;
    }
    private static float Side(int Side,float Part){
        if(Side==0){ return 1f-Part; }
        return Part;
    }
    /// <summary>場所が箱の中か。</summary>
    public bool Contains(Vector3 Place){
        var Spot=this.Box.SpotOf(Place)+new Vector3(0.5f);
        var Counts=this.Box.Counts;
        return Spot.X>=0f&&Spot.Y>=0f&&Spot.Z>=0f&&Spot.X<Counts.X&&Spot.Y<Counts.Y&&Spot.Z<Counts.Z;
    }
    /// <summary>場所を含む目。箱の外なら、いちばん近い端の目。</summary>
    public EffectCell CellAt(Vector3 Place){
        var Spot=Vector3.Clamp(this.Box.SpotOf(Place)+new Vector3(0.5f),Vector3.Zero,this.Box.Counts-new Vector3(0.5f));
        return this.Box.Cell((int)Spot.X,(int)Spot.Y,(int)Spot.Z);
    }
    /// <summary>整数の値の 1 つずつを足す。箱の外へ足した値は捨てる。複数のスレッドから同時に呼べる。</summary>
    public void Add(int R,int U,int F,T Value){
        if((uint)R>=(uint)this.Box.CountR||(uint)U>=(uint)this.Box.CountU||(uint)F>=(uint)this.Box.CountF){ return; }
        var Sums=MemoryMarshal.Cast<T,int>(this.Values.AsSpan(R+this.Box.CountR*(U+this.Box.CountU*F),1));
        var Parts=MemoryMarshal.Cast<T,int>(MemoryMarshal.CreateReadOnlySpan(ref Value,1));
        for(var Word=0;Word<Parts.Length;Word++){
            if(!Layout.IsReal[Word]){ Interlocked.Add(ref Sums[Word],Parts[Word]); }
        }
    }

    /// <summary>目の語ごとに、小数か整数か。</summary>
    private static class Layout {
        internal static readonly bool[]IsReal=Read();
        private static bool[]Read(){
            var Fields=typeof(T).GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
            var Result=new bool[Unsafe.SizeOf<T>()/sizeof(int)];
            var Word=0;
            foreach(var Field in Fields){
                var Words=1;
                if(Field.FieldType==typeof(Vector2)){ Words=2; }else if(Field.FieldType==typeof(Vector3)){ Words=3; }else if(Field.FieldType==typeof(Vector4)){ Words=4; }
                Result.AsSpan(Word,Words).Fill(Field.FieldType!=typeof(int)&&Field.FieldType!=typeof(uint));
                Word+=Words;
            }
            return Result;
        }
    }
}
