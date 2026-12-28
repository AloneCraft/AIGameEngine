using StbImageSharp;

namespace CSharpGameEngine.Runtime.Windows;

/// <summary>画面用の png と jpg を、赤、緑、青、濃さの 8 ビットの並びへほどく。Windows では OS の部品（WIC）を使う。</summary>
internal readonly record struct PortableImage(int Width,int Height,byte[]Rgba8) {
    /// <summary>1 辺の画素の数の上限。Windows の描く側と、WebGPU がどの機材でも作れる大きさに合わせる。</summary>
    private const int LongestSide=8192;
    /// <exception cref="InvalidDataException">壊れているか、大きすぎる。</exception>
    internal static PortableImage Decode(byte[]Bytes){
        ArgumentNullException.ThrowIfNull(Bytes);
        using var Data=new MemoryStream(Bytes,false);
        // 大きさを先に見る。偽の大きさが書いてあるだけで、大きな場所を取らないようにする。
        if(ImageInfo.FromStream(Data) is not { }Info){ throw new InvalidDataException("The image is neither png nor jpg."); }
        if(Info.Width is <1 or >LongestSide||Info.Height is <1 or >LongestSide){ throw new InvalidDataException($"The image is {Info.Width}x{Info.Height}. The longest side allowed is {LongestSide}."); }
        Data.Position=0;
        try{
            var Read=ImageResult.FromStream(Data,ColorComponents.RedGreenBlueAlpha);
            return new(Read.Width,Read.Height,Read.Data);
        }catch(Exception Error) when(Error is not OutOfMemoryException){
            // 読む部品は、壊れ方によって違う種類の例外を出す。
            throw new InvalidDataException("The image is broken. "+Error.Message,Error);
        }
    }
}
