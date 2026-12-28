using System.Numerics;
namespace CSharpGameEngine.Rendering;
/// <summary>
/// 材質の計算（<c>//@canvas</c> を書いた物）の光る色を、画像へ 1 回描く。描いた絵は、同じフレームの後の描画と、材質から読める。
/// 渡した順に、そのフレームに 1 度だけ描く。前の中身は残るので、描き重ねていける。材質の代わりに、CPU で計算した画素（<see cref="Pixels"/>）を全体へ写すこともできる。
/// </summary>
public sealed class RenderCanvasDraw {
    /// <summary>描く先（<see cref="RenderTextureResource.CreateCanvas"/>）。</summary>
    public RenderTextureResource Target { get; }
    /// <summary>描く前に全体を塗る色。null なら、前の中身を残す。</summary>
    public Vector4?Clear { get; }
    /// <summary>描く材質。null なら、塗るだけ。</summary>
    public StageMaterialProgramInputs?Material { get; }
    /// <summary>画像の全体へ写す画素。左上から右へ、上から下へ、1 画素が RGBA の 4 個。</summary>
    public Half[]?Pixels { get; }
    /// <summary>四角形の左上。画像の左上が (0,0)、右下が (1,1)。</summary>
    public Vector2 Origin { get; init; }
    /// <summary>四角形の上の辺。画像の幅と高さを 1 とする。</summary>
    public Vector2 Right { get; init; }=Vector2.UnitX;
    /// <summary>四角形の左の辺。</summary>
    public Vector2 Down { get; init; }=Vector2.UnitY;
    /// <summary>四角形の左上の貼り位置と、右下までの差。</summary>
    public Vector2 Uv { get; init; }
    public Vector2 UvSize { get; init; }=Vector2.One;
    public RenderCanvasDraw(RenderTextureResource Target,Half[]Pixels):this(Target,null,null){
        ArgumentNullException.ThrowIfNull(Pixels);
        if(Pixels.Length!=Target.Width*Target.Height*4){ throw new ArgumentException($"The canvas needs {Target.Width*Target.Height*4} numbers.",nameof(Pixels)); }
        this.Pixels=Pixels;
    }
    public RenderCanvasDraw(RenderTextureResource Target,StageMaterialProgramInputs?Material,Vector4?Clear=null){
        ArgumentNullException.ThrowIfNull(Target);
        if(!Target.IsRenderTarget||!Target.IsHalf){ throw new ArgumentException("A canvas draw needs a canvas texture.",nameof(Target)); }
        if(Material is not null){
            var Document=Material.Program.Document;
            if(!Document.DrawsToCanvas){ throw new ArgumentException("The material program has no '//@canvas' line.",nameof(Material)); }
            if(Material.Values.Length!=Document.Values.Count||Material.Textures.Length!=Document.Textures.Count){
                throw new ArgumentException($"The material program needs {Document.Values.Count} values and {Document.Textures.Count} textures.",nameof(Material));
            }
            // GPU は、描いている画像を同時に読めない。
            if(Material.Textures.Contains(Target)){ throw new ArgumentException("A material cannot read the canvas it draws to.",nameof(Material)); }
        }
        (this.Target,this.Material,this.Clear)=(Target,Material,Clear);
    }
}
