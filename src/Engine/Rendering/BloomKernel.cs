using System.Buffers.Binary;
using System.Numerics;
namespace CSharpGameEngine.Rendering;
/// <summary>
/// 明るい点が広がる形を、画像で決めるにじみ（Unreal の Convolution と同じ計算）。画面の絵の 1 点ずつを、画像の形に置き換えて重ねる。
/// 広がった分だけ元の点を暗くするので、光の合計は変わらない。
/// </summary>
/// <param name="Image">1 点の光が広がる形。いちばん明るい画素が、元の点の場所になる。</param>
/// <param name="Size">画像の一辺の長さ（画面の長い方の辺に対する割合）。</param>
/// <param name="Scatter">広がる光の割合に掛ける倍率。にじみの強さも掛かる。</param>
/// <param name="BoostFrom">この明るさより明るい所を、にじみの中だけで強める。</param>
/// <param name="BoostLimit">強めた後の明るさの上限。</param>
/// <param name="Boost"><paramref name="BoostFrom"/> を超えた分に掛ける倍率。</param>
public readonly record struct BloomKernel(RenderTextureResource Image,float Size=1f,float Scatter=1f,float BoostFrom=7f,float BoostLimit=15000f,float Boost=15f){
    /// <summary>周波数の計算に使う絵の、一辺の上限。</summary>
    public const int MaximumWaves=4096;
    /// <summary>画面の外から反対の端へ回り込まないよう、絵の外に足す黒い余白（画面の幅に対する、形の大きさの割合）の上限。</summary>
    private const float LargestMargin=0.133f;
    public bool IsValid=>Within(this.Size,1e-3f,1f)&&Within(this.Scatter,0f,1000f)&&Within(this.BoostFrom,0f,1e6f)&&Within(this.BoostLimit,0f,1e6f)&&Within(this.Boost,0f,1e4f);
    private static bool Within(float Value,float Minimum,float Maximum)=>Value>=Minimum&&Value<=Maximum;
    /// <summary>
    /// 幅 <paramref name="Width"/>、高さ <paramref name="Height"/> の絵に掛けるときの、形の一辺の長さ（画素）と、周波数の計算をする絵の大きさ（2 の累乗）。
    /// </summary>
    public (int Kernel,int Columns,int Rows) Plan(int Width,int Height){
        var Kernel=Math.Max((int)MathF.Ceiling(this.Size*Math.Max(Width,Height)),1);
        var Margin=(int)MathF.Ceiling(0.5f*Math.Min(this.Size,LargestMargin)*Width);
        int Side(int Length)=>Math.Min((int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(Length+Margin,Kernel)),MaximumWaves);
        return (Kernel,Side(Width),Side(Height));
    }
}
/// <summary>
/// 形の画像を、元の場所に残る光（中心）と、周りへ広がる光に分けた結果。中心の点はとても明るいので、すぐ外側の明るさまでを広がる光とみなす。
/// </summary>
/// <param name="CenterX">いちばん明るい画素の場所。</param>
/// <param name="CenterY">いちばん明るい画素の場所。</param>
/// <param name="Limit">広がる光の、1 画素の上限。</param>
/// <param name="Center">元の場所に残る光の合計。</param>
/// <param name="Scattered">広がる光の合計。</param>
public readonly record struct BloomKernelShape(int CenterX,int CenterY,float Limit,Vector3 Center,Vector3 Scattered){
    /// <param name="TexelsPerPixel">画面の 1 画素が、形の画像の何画素ぶんか。</param>
    public static BloomKernelShape Measure(RenderTextureResource Image,float TexelsPerPixel){
        ArgumentNullException.ThrowIfNull(Image);
        var (Width,Height,IsHalf)=(Image.Width,Image.Height,Image.IsHalf);
        var Pixels=Image.Pixels;
        var (CenterX,CenterY,Brightest)=(0,0,0f);
        for(var Y=0;Y<Height;Y++){
            for(var X=0;X<Width;X++){
                var Light=Vector3.Dot(Read(Pixels,IsHalf,Y*Width+X),new(0.2126f,0.7152f,0.0722f));
                if(Light>Brightest){ (CenterX,CenterY,Brightest)=(X,Y,Light); }
            }
        }
        var Radius=Math.Max(TexelsPerPixel,1f)*0.5f;
        var Around=(int)MathF.Ceiling(2f*Radius)+4;
        var Limit=0f;
        for(var Y=-Around;Y<=Around;Y++){
            for(var X=-Around;X<=Around;X++){
                var Away=Math.Max(Math.Abs(X),Math.Abs(Y));
                var Ring=(1f-Math.Clamp(2f*Radius+1f-Away,0f,1f))*Math.Clamp(2f*Radius+4f-Away,0f,1f);
                if(Ring<=0f){ continue; }
                var Color=At(Pixels,X,Y);
                Limit=Math.Max(Limit,Math.Max(Color.X,Math.Max(Color.Y,Color.Z))*Ring);
            }
        }
        var Center=Vector3.Zero;
        for(var Y=-Around;Y<=Around;Y++){
            for(var X=-Around;X<=Around;X++){
                Center+=Vector3.Max(At(Pixels,X,Y)-new Vector3(Limit),Vector3.Zero)*Math.Clamp(Radius+0.5f-Math.Max(Math.Abs(X),Math.Abs(Y)),0f,1f);
            }
        }
        var Scattered=Vector3.Zero;
        for(var Y=0;Y<Height;Y++){
            // 桁落ちを避けるため、1 行ごとに合計してから足す。
            var Row=Vector3.Zero;
            for(var X=0;X<Width;X++){ Row+=Vector3.Clamp(Read(Pixels,IsHalf,Y*Width+X),Vector3.Zero,new(Limit)); }
            Scattered+=Row;
        }
        Image.ReleasePixels();
        return new(CenterX,CenterY,Limit,Center,Scattered);
        Vector3 At(ReadOnlySpan<byte>From,int X,int Y){
            var (Column,Row)=(CenterX+X,CenterY+Y);
            if(Column<0||Row<0||Column>=Width||Row>=Height){ return Vector3.Zero; }
            return Read(From,IsHalf,Row*Width+Column);
        }
    }
    private static Vector3 Read(ReadOnlySpan<byte>Pixels,bool IsHalf,int Index){
        if(IsHalf){
            var Pixel=Pixels[(Index*8)..];
            return Vector3.Max(new((float)BinaryPrimitives.ReadHalfLittleEndian(Pixel),(float)BinaryPrimitives.ReadHalfLittleEndian(Pixel[2..]),(float)BinaryPrimitives.ReadHalfLittleEndian(Pixel[4..])),Vector3.Zero);
        }
        return new(Linear(Pixels[Index*4]),Linear(Pixels[Index*4+1]),Linear(Pixels[Index*4+2]));
    }
    private static float Linear(byte Stored)=>RenderTextureMipChain.DecodeSrgb(Stored)/65535f;
    /// <summary>広がる光に倍率 <paramref name="Scatter"/> を掛けたときに、元の絵（<c>Scene</c>）と、形で広げた絵（<c>Glow</c>）に掛ける色。形に色が付いていれば、合計にもその色が付く。</summary>
    public (Vector3 Scene,Vector3 Glow) Shares(float Scatter){
        var Total=this.Center+this.Scattered;
        var Most=Math.Max(Total.X,Math.Max(Total.Y,Total.Z));
        if(!(Most>0f)){ return (Vector3.One,Vector3.Zero); }
        var Share=Vector3.Clamp(this.Scattered*Scatter/Vector3.Max(Total,new(1e-20f)),Vector3.Zero,Vector3.One);
        var Tint=Total/Most;
        return (Tint*(Vector3.One-Share),Tint*Share);
    }
}
