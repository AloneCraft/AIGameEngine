using System.Numerics;
namespace CSharpGameEngine.Rendering;
/// <summary>
/// 周りの景色の画像から、どの面にも一様に足す光。影にはならない。Lumen の間接光と反射に足す。
/// 画像は、横に経度、縦に緯度（上の端が真上）を取った 1 枚の絵。まん中が +X、右から 1/4 の所が -Z の向き。
/// </summary>
/// <param name="Image">景色の画像。小数の画像なら、その値を輝度（cd/m²）とみなす。</param>
/// <param name="Color">画像に掛ける色と強さ。</param>
/// <param name="AfterExposure">画像の値を、輝度ではなく、露出を掛けた後の明るさとみなす。露出が変わっても、画面での明るさが変わらない。</param>
public readonly record struct AmbientImage(RenderTextureResource Image,Vector3 Color,bool AfterExposure=false){
    /// <summary><see cref="IrradianceOf"/> の係数の数。</summary>
    public const int CoefficientCount=9;
    public bool IsValid=>LensDirt.IsStrength(this.Color);
    /// <summary>
    /// 面の向きから照度を求める球面調和の係数。向きの式（Lumen.hlsl の ShBasis）に掛けて足すと、画像の景色が全部見えている面の照度になる。
    /// </summary>
    public static Vector3[]IrradianceOf(RenderTextureResource Image){
        const int Columns=64,Rows=32;
        var Result=new Vector3[CoefficientCount];
        Span<float>Basis=stackalloc float[CoefficientCount];
        var Total=0f;
        for(var Row=0;Row<Rows;Row++){
            var Polar=(Row+0.5f)/Rows*MathF.PI;
            var Area=MathF.Sin(Polar);
            for(var Column=0;Column<Columns;Column++){
                var Direction=DirectionAt((Column+0.5f)/Columns,(Row+0.5f)/Rows);
                WriteBasis(Direction,Basis);
                var Light=Average(Image,Column,Row,Columns,Rows)*Area;
                Total+=Area;
                for(var Index=0;Index<CoefficientCount;Index++){ Result[Index]+=Light*Basis[Index]; }
            }
        }
        for(var Index=0;Index<CoefficientCount;Index++){
            // 余弦の重みで集めた後に残る、次数ごとの割合。
            var Band=MathF.PI;
            if(Index>0){ Band=2f*MathF.PI/3f; }
            if(Index>3){ Band=MathF.PI/4f; }
            Result[Index]*=4f*MathF.PI/Total*Band;
        }
        return Result;
    }
    /// <summary>画像の中の場所が表す向き。Lumen.hlsl の AmbientImageUv の逆。</summary>
    public static Vector3 DirectionAt(float U,float V){
        var (Around,Polar)=((U-0.5f)*2f*MathF.PI,V*MathF.PI);
        var Flat=MathF.Sin(Polar);
        return new(MathF.Cos(Around)*Flat,MathF.Cos(Polar),-MathF.Sin(Around)*Flat);
    }
    private static void WriteBasis(Vector3 D,Span<float>Basis){
        Basis[0]=0.282095f;
        Basis[1]=0.488603f*D.Y;
        Basis[2]=0.488603f*D.Z;
        Basis[3]=0.488603f*D.X;
        Basis[4]=1.092548f*D.X*D.Y;
        Basis[5]=1.092548f*D.Y*D.Z;
        Basis[6]=0.315392f*(3f*D.Z*D.Z-1f);
        Basis[7]=1.092548f*D.X*D.Z;
        Basis[8]=0.546274f*(D.X*D.X-D.Y*D.Y);
    }
    /// <summary>画像を Columns×Rows に区切った 1 つの、4×4 点の平均（線形の値）。</summary>
    private static Vector3 Average(RenderTextureResource Image,int Column,int Row,int Columns,int Rows){
        const int Side=4;
        var Sum=Vector3.Zero;
        for(var Y=0;Y<Side;Y++){
            for(var X=0;X<Side;X++){
                var Texel=Image.Sample((Column+(X+0.5f)/Side)/Columns,(Row+(Y+0.5f)/Side)/Rows);
                if(Image.IsHalf){ Sum+=new Vector3(Texel.X,Texel.Y,Texel.Z); } else { Sum+=new Vector3(Linear(Texel.X),Linear(Texel.Y),Linear(Texel.Z)); }
            }
        }
        return Sum/(Side*Side);
    }
    private static float Linear(float Code)=>RenderTextureMipChain.DecodeSrgb((byte)(Code*255f+0.5f))/65535f;
}
