using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 材質の計算（<c>//@canvas</c> を書いた <c>.cgesurface</c>）の光る色を、名前の付いた画像へ描く。画像は 1 成分が 16 ビット小数で、値はそのまま入る。
/// 頼んだ順に、次に表示するフレームで 1 度だけ描く。前の絵は残るので、描き足していける。
/// 描いた絵は、<see cref="SurfaceMaterial"/> や <see cref="MeshMaterials"/> の画像の値に <c>capture:名前</c> と書くと読める。名前は <see cref="SceneCapture"/> と分け合う。
/// 材質は、自分が描いている画像を読めない。前の絵から次の絵を作るときは、画像を 2 枚以上使って入れ替える。
/// </summary>
public sealed class SurfaceCanvases {
    private readonly record struct Asked(string Name,int Width,int Height,Vector4?Clear,string?Material,CanvasArea Area,Half[]?Pixels=null);
    private readonly EngineHost Host;
    private readonly List<Asked>Queue=[];
    private readonly List<RenderCanvasDraw>Draws=[];
    internal SurfaceCanvases(EngineHost Host){ this.Host=Host; }
    /// <summary>画像の全体を、1 つの色で塗る。</summary>
    /// <param name="Width">画像の幅（画素、1～4096）。前と違う大きさなら、画像を作り直す。</param>
    /// <param name="Height">画像の高さ（画素、1～4096）。</param>
    public void Clear(string Name,int Width,int Height,Vector4 Color)=>this.Ask(Name,Width,Height,Color,null,new());
    /// <summary>画像の全体へ、材質を描く。</summary>
    /// <param name="Material">材質の素材のパス。<c>素材のパス?名前=1,0,0;絵の名前=capture:前の絵</c> と書くと、値を変えて描く。</param>
    public void Draw(string Name,int Width,int Height,string Material)=>this.Draw(Name,Width,Height,Material,new());
    /// <summary>画像の一部へ、材質を描く。</summary>
    public void Draw(string Name,int Width,int Height,string Material,CanvasArea Area){
        ArgumentException.ThrowIfNullOrEmpty(Material);
        this.Ask(Name,Width,Height,null,Material,Area);
    }
    /// <summary>画像の全体を、CPU で計算した画素に置き換える。</summary>
    /// <param name="Pixels">左上から右へ、上から下への並び。長さは幅×高さ。1 成分は 16 ビット小数に丸める。</param>
    public void Write(string Name,int Width,int Height,ReadOnlySpan<Vector4>Pixels){
        ArgumentException.ThrowIfNullOrEmpty(Name);
        if(Width is<1 or>4096||Height is<1 or>4096||Pixels.Length!=Width*Height){ throw new ArgumentException("The pixels do not match the size of the canvas.",nameof(Pixels)); }
        var Halves=new Half[Pixels.Length*4];
        var Floats=MemoryMarshal.Cast<Vector4,float>(Pixels);
        for(var Index=0;Index<Halves.Length;Index++){ Halves[Index]=(Half)Floats[Index]; }
        this.Queue.Add(new(Name,Width,Height,null,null,new(),Halves));
    }
    private void Ask(string Name,int Width,int Height,Vector4?Clear,string?Material,CanvasArea Area){
        ArgumentException.ThrowIfNullOrEmpty(Name);
        this.Queue.Add(new(Name,Math.Clamp(Width,1,4096),Math.Clamp(Height,1,4096),Clear,Material,Area));
    }
    /// <summary>頼まれた分を、レンダラーへ渡す。</summary>
    internal void Submit(SurfaceTextures Textures){
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
        // 描く先が無いので、ためずに捨てる。
        this.Queue.Clear();
#else
        if(this.Queue.Count==0||this.Host.Renderer is not{ }Renderer){ return; }
        foreach(var Asked in this.Queue){
            var Target=Textures.CanvasTarget(Asked.Name,Asked.Width,Asked.Height);
            if(Asked.Pixels is{ }Pixels){
                this.Draws.Add(new(Target,Pixels));
                continue;
            }
            StageMaterialProgramInputs?Inputs=null;
            if(Asked.Material is{ }Material){
                Inputs=this.Inputs(Material,Asked.Name,Target,Textures);
                if(Inputs is null){ continue; }
            }
            var Area=Asked.Area;
            this.Draws.Add(new(Target,Inputs,Asked.Clear){ Origin=Area.Origin,Right=Area.Right,Down=Area.Down,Uv=Area.Uv,UvSize=Area.UvSize });
        }
        this.Queue.Clear();
        Renderer.DrawCanvases(CollectionsMarshal.AsSpan(this.Draws));
        this.Draws.Clear();
#endif
    }
    private StageMaterialProgramInputs?Inputs(string Material,string Name,RenderTextureResource Target,SurfaceTextures Textures){
        if(Textures.Slot(Material) is not{ }Surface){ return null; }
        if(Textures.ProgramInputs(in Surface) is not{ }Inputs||!Inputs.Program.Document.DrawsToCanvas){
            Textures.Report($"The material '{Surface.Program}' cannot draw to a canvas; it needs a material program with a '//@canvas' line.");
            return null;
        }
        if(Inputs.Textures.Contains(Target)){
            Textures.Report($"The material '{Surface.Program}' reads the canvas '{Name}' that it draws to; use a second canvas.");
            return null;
        }
        return Inputs;
    }
}
/// <summary>画像の中の四角形。画像の左上が (0,0)、右下が (1,1)。既定は全体。</summary>
public readonly struct CanvasArea() {
    /// <summary>四角形の左上の角。</summary>
    public Vector2 Origin { get; init; }
    /// <summary>左上の角から右上の角までの差。</summary>
    public Vector2 Right { get; init; }=Vector2.UnitX;
    /// <summary>左上の角から左下の角までの差。</summary>
    public Vector2 Down { get; init; }=Vector2.UnitY;
    /// <summary>左上の角の貼り位置と、右下の角までの差。</summary>
    public Vector2 Uv { get; init; }
    public Vector2 UvSize { get; init; }=Vector2.One;
}
/// <summary>材質が画像を引き直す前に、頼まれた GPU の計算と描画を渡す。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(TransformSync))]
[RunsBefore(typeof(SurfaceMaterialSync))]
[RunsBefore(typeof(Present))]
internal struct SurfaceCanvasSubmit:ISystem {
    public void Update(ref LevelRuntime Runtime,SurfaceTextures Textures,EngineHost Host,ref State State){
        Host.Compute.Submit(Textures);
        Host.Canvases.Submit(Textures);
    }
}
