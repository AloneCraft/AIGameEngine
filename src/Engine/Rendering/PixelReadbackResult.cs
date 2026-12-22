namespace CSharpGameEngine.Rendering;
/// <summary>
/// 描き終えた 1 コマの画素（RGBA 8 ビット）を受け取る。<paramref name="Pixels"/> は呼び出しの間だけ有効。
/// GPU を待たせないように前のコマが届くので、<paramref name="FramesAgo"/> で何回前に描いたコマかを示す。
/// </summary>
public delegate void FramePixelReader(ReadOnlySpan<byte>Pixels,int Width,int Height,int RowPitch,int FramesAgo);
/// <summary>GPU の読み戻しバッファから取得した、描画済みフレーム1つ分の CPU コピー。</summary>
public sealed class PixelReadbackResult {
    public required int Width { get; init;}
    public required int Height { get; init;}
    /// <summary><see cref="Pixels"/> の1行あたりのバイト数。GPU の行ピッチ調整により、<c>Width * BytesPerPixel</c> より大きい場合がある。</summary>
    public required uint RowPitch { get; init;}
    public required RenderPixelFormat Format { get; init;}
    public required byte[]Pixels { get; init;}
}
