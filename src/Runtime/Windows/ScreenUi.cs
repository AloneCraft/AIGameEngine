using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Ui;
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
using CSharpGameEngine.Graphics.D3D12;
#endif

namespace CSharpGameEngine.Runtime.Windows;

/// <summary>スクリーン上（またはボックス内）で点を配置する場所。四隅、辺の中点、中央を指定できる。UMG のアンカーと配置と同様に、要素の <c>Pivot</c> を画面の <c>Anchor</c> にオフセットを加えた位置へ置く。</summary>
public enum ScreenAnchor:byte {
    TopLeft=0,
    TopCenter=1,
    TopRight=2,
    MiddleLeft=3,
    Center=4,
    MiddleRight=5,
    BottomLeft=6,
    BottomCenter=7,
    BottomRight=8,
}

/// <summary>
/// 完成フレーム上に描画するテキスト（ADR-0078/M0104）。サイズとオフセットは、短辺が <see cref="ScreenUi.ReferenceShortestSide"/>（1080）
/// ピクセルの画面を実際の描画面に合わせて拡大縮小した座標で指定する。色はアルファ乗算前の sRGB。UMG の TextBlock をモデルとする。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,20)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/ScreenText.svg")]
public struct ScreenText {
    /// <summary>テキスト。<c>\n</c> で改行する。</summary>
    public string Text;
    /// <summary>
    /// 焼き付け済みフォント。エンジン付属の <c>Fonts/Roboto-Regular.cgefont</c> と <c>Fonts/Roboto-Light.cgefont</c>、またはゲームの
    /// Assets 内の <c>.cgefont</c> を指定する。
    /// </summary>
    public string Font;
    /// <summary>em あたりのピクセル数。</summary>
    public float Size;
    /// <summary>テキストボックス内での行の配置。</summary>
    public TextAlignment Alignment;
    /// <summary>画面上でテキストを配置する基準点。</summary>
    public ScreenAnchor Anchor;
    /// <summary>アンカーに重ねるテキストボックス側の基準点。</summary>
    public ScreenAnchor Pivot;
    /// <summary>アンカーから右への距離（ピクセル）。</summary>
    public float OffsetX;
    /// <summary>アンカーから下への距離（ピクセル）。</summary>
    public float OffsetY;
    public float ColorR;
    public float ColorG;
    public float ColorB;
    public float ColorA;
    /// <summary>高いレイヤーの要素が低いレイヤーの要素を覆う。同一レイヤー内の描画順は未定義。</summary>
    public int Layer;
    public bool Visible;
    /// <summary>ドット絵の画面の点にそろえて、ぼかさずに描く。<see cref="PixelScreen"/> と合わせて使う。</summary>
    public bool Pixelated;

    public ScreenText(){
        this.Text=string.Empty;
        this.Font=ScreenUi.RobotoRegular;
        this.Size=24f;
        this.ColorR=1f;
        this.ColorG=1f;
        this.ColorB=1f;
        this.ColorA=1f;
        this.Visible=true;
    }
}

/// <summary>完成フレーム上に描画する画像。<see cref="Image"/> が空の場合は単色の長方形を描画する（ADR-0078/M0104）。UMG の Image をモデルとする。</summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,21)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/ScreenImage.svg")]
public struct ScreenImage {
    /// <summary>ゲームの Assets 内にある <c>.png</c> または <c>.jpg</c>。空なら色だけの長方形。</summary>
    public string Image;
    /// <summary>幅（ピクセル）。0なら画像本来の幅を使う。</summary>
    public float Width;
    /// <summary>高さ（ピクセル）。0なら画像本来の高さを使う。</summary>
    public float Height;
    public ScreenAnchor Anchor;
    public ScreenAnchor Pivot;
    public float OffsetX;
    public float OffsetY;
    /// <summary>画像の色に乗算する値（アルファ乗算前の sRGB）。</summary>
    public float ColorR;
    public float ColorG;
    public float ColorB;
    public float ColorA;
    public int Layer;
    public bool Visible;
    /// <summary>画像のうち描く範囲（画像の点）。<see cref="SourceWidth"/> が 0 なら画像の全部。</summary>
    public float SourceX;
    public float SourceY;
    public float SourceWidth;
    public float SourceHeight;
    /// <summary>拡大してもぼかさず、画像の点をそのまま描く。</summary>
    public bool Pixelated;
    /// <summary>
    /// 画像の代わりに塗る材質（<c>//@canvas</c> を書いた計算を使う物）。<c>素材のパス?名前=1,0,0;絵の名前=capture:名前</c> と書くと、値を変えて塗る。
    /// 材質の光る色と濃さに、色を掛ける。<see cref="ScreenSnapshot"/> で写した画面の絵も読める。世界の中に置く画面では描かない。
    /// </summary>
    public string Material;
    /// <summary>画像の代わりに、この箱より下に描いた絵を、この標準偏差（<see cref="Width"/> と同じ単位）でぼかして塗る。0 ならしない。</summary>
    public float BackdropBlur;

    public ScreenImage(){
        this.Image=string.Empty;
        this.Material=string.Empty;
        this.ColorR=1f;
        this.ColorG=1f;
        this.ColorB=1f;
        this.ColorA=1f;
        this.Visible=true;
    }
}

/// <summary>
/// 画面 UI を <see cref="Layer"/> まで描いた時点の絵を、名前の付いた画像へ写す。<see cref="ScreenImage.Material"/> の材質が、画像の値に <c>capture:名前</c> と書いて読む。
/// 画像は画面と同じ大きさで、値は表示用（sRGB）のまま入る。材質の中で線形に直してから計算する。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,22)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/ScreenImage.svg")]
public struct ScreenSnapshot {
    /// <summary>画像の名前。</summary>
    public string Name;
    /// <summary>ぼかしの標準偏差（<see cref="ScreenImage.Width"/> と同じ単位）。0 ならぼかさない。</summary>
    public float Blur;
    /// <summary>この層の、先に足した要素までを写す。</summary>
    public int Layer;
    public bool Visible;

    public ScreenSnapshot(){
        this.Name=string.Empty;
        this.Visible=true;
    }
}

/// <summary>
/// 完成フレーム上に描画するゲーム UI（ADR-0078/M0104）。Presentation 中に収集システムが各 <see cref="ScreenText"/> と
/// <see cref="ScreenImage"/> をこのサービスへ渡し、<see cref="ScreenUiSubmit"/> がレンダラー用の1つのレイヤーにまとめる。システムは
/// <c>ScreenUi Ui</c> のように <see cref="EngineHost"/> サービスをパラメーターとして受け取る。フォントと画像は初回使用時にゲームの隣にあるファイルから読み込む
/// 。読み込みに失敗した場合は一度だけ <see cref="Diagnostics"/> に報告し、その要素は描画しない。
/// </summary>
public sealed class ScreenUi {
    public const string RobotoRegular="Fonts/Roboto-Regular.cgefont";
    public const string RobotoLight="Fonts/Roboto-Light.cgefont";
    /// <summary>1フレームに収集できる要素数の上限。超過分は破棄し、一度だけ報告する。</summary>
    public const int MaximumElements=4096;
    private const float MinimumScale=0.1f;
    private const float MaximumScale=8f;
    private float Zoom=1f;
    private Vector2 Origin;
    /// <summary>最後に描いた時の倍率と、座標の 0 が来る場所。遊ぶ人が見ている絵の座標に直す時に使う。</summary>
    internal (float Scale,Vector2 Origin)LastPlacement=>(this.Zoom,this.Origin);
    /// <summary>ドット絵の画面の大きさ。null なら、短辺が <see cref="ReferenceShortestSide"/> の座標。毎フレーム <see cref="PixelScreen"/> が書く。</summary>
    internal (int Width,int Height)?Canvas { get;set; }
    /// <summary><see cref="Canvas"/> の下に敷き、外側を覆う色。</summary>
    internal Vector4 Backdrop { get;set; }

    private enum ElementKind:byte { Text,Image,Mesh,Behind,Snapshot }
    private readonly record struct Element(ElementKind Kind,int Layer,int Order,int Index);

    private readonly List<Element>Elements=[];
    private readonly List<ScreenText>Texts=[];
    private readonly List<ScreenImage>Images=[];
    private readonly List<UiMeshPart>Meshes=[];
    private readonly List<UiBackdrop>Stains=[];
    private UiMesh?MeshStorage;
    /// <summary>画面ファイルの部品を三角形にする物。</summary>
    internal UiMesh Mesh=>this.MeshStorage??=new(this.LoadFont,this.LoadImage,this.ReportOnce);
    private readonly List<ScreenSnapshot>Snapshots=[];
    /// <summary>材質と、画面を写す画像の置き場。無ければ、どちらも描かない。</summary>
    internal SurfaceTextures?Surfaces { get;set; }
    private readonly List<RenderScreenVertex>VertexBuffer=[];
    private readonly List<RenderScreenBatch>BatchBuffer=[];
    private readonly Dictionary<string,FontAtlas?>Fonts;
    private readonly Dictionary<string,RenderTextureResource?>ImageTextures;
    private readonly List<string>DiagnosticList=[];
    private readonly HashSet<string>Reported=new(StringComparer.Ordinal);
    private readonly Func<string,byte[]?>ReadFile;

    internal ScreenUi(EngineHost Host):this(GameFiles.Read){
        ArgumentNullException.ThrowIfNull(Host);
    }

    /// <summary>テストとツール用。ファイルの読み込み元に <paramref name="ReadFile"/> を使う UI（ファイルがない場合は null）。</summary>
    public ScreenUi(Func<string,byte[]?>ReadFile){
        ArgumentNullException.ThrowIfNull(ReadFile);
        this.ReadFile=ReadFile;
        this.Fonts=new(StringComparer.Ordinal);
        this.ImageTextures=new(StringComparer.Ordinal);
    }
    private ScreenUi(ScreenUi Shared){ (this.ReadFile,this.Fonts,this.ImageTextures)=(Shared.ReadFile,Shared.Fonts,Shared.ImageTextures); }
    /// <summary>読み込んだ字体と画像を分け合う、別の描画面を作る。</summary>
    internal ScreenUi CreateSharing()=>new(this);

    /// <summary>サイズとオフセットの基準となる画面の短辺の長さ。実際の描画面はこの値に合わせて拡大縮小する。</summary>
    public float ReferenceShortestSide { get;set; }=1080f;

    /// <summary>基準の座標の 1 が、この大きさの画面で何ピクセルになるか。</summary>
    internal static float ScaleOf(int SurfaceWidth,int SurfaceHeight,float ReferenceShortestSide)=>Math.Clamp(Math.Min(SurfaceWidth,SurfaceHeight)/Math.Max(1f,ReferenceShortestSide),MinimumScale,MaximumScale);

    /// <summary>フォントまたは画像の読み込みで発生した問題。一種類につき一度だけ記録する。</summary>
    public IReadOnlyList<string>Diagnostics=>this.DiagnosticList;

    /// <summary><paramref name="Size"/> の大きさで出したときの幅と高さ（<see cref="ScreenText"/> と同じ座標）。フォントが読めなければ 0。</summary>
    public Vector2 MeasureText(string Font,string Text,float Size)=>this.LoadFont(Font) is{ }Loaded?ScreenTextLayout.Measure(Loaded,Text,Size):Vector2.Zero;
    /// <summary>画像の画素の大きさ。読めなければ 0。</summary>
    internal Vector2 MeasureImage(string Path)=>this.LoadImage(Path) is{ }Loaded?new(Loaded.Width,Loaded.Height):Vector2.Zero;
    /// <summary>座標の 1 が何ピクセルになるかと、座標の 0 が来る場所。</summary>
    internal static (float Scale,Vector2 Origin)Placement(int SurfaceWidth,int SurfaceHeight,float ReferenceShortestSide,(int Width,int Height)?Canvas){
        if(Canvas is not{ }Dots){ return (ScaleOf(SurfaceWidth,SurfaceHeight,ReferenceShortestSide),Vector2.Zero); }
        var Scale=PixelScale(SurfaceWidth,SurfaceHeight,Dots.Width,Dots.Height);
        return (Scale,new(MathF.Floor((SurfaceWidth-(int)MathF.Round(Dots.Width*Scale))*0.5f),MathF.Floor((SurfaceHeight-(int)MathF.Round(Dots.Height*Scale))*0.5f)));
    }

    public void Add(in ScreenText Text){
        if(!Text.Visible||string.IsNullOrEmpty(Text.Text)){ return; }
        if(this.Elements.Count>=MaximumElements){ this.ReportOnce("The screen UI has more than "+MaximumElements+" elements; the rest are not drawn."); return; }
        this.Elements.Add(new Element(ElementKind.Text,Text.Layer,this.Elements.Count,this.Texts.Count));
        this.Texts.Add(Text);
    }

    public void Add(in ScreenImage Image){
        if(!Image.Visible){ return; }
        if(this.Elements.Count>=MaximumElements){ this.ReportOnce("The screen UI has more than "+MaximumElements+" elements; the rest are not drawn."); return; }
        this.Elements.Add(new Element(ElementKind.Image,Image.Layer,this.Elements.Count,this.Images.Count));
        this.Images.Add(Image);
    }

    /// <summary><see cref="Mesh"/> で作った画面 1 枚を、ほかの要素と同じ層の順に並べる。</summary>
    internal void Add(UiMeshPart Part,int Layer){
        if(Part.VertexCount==0){ return; }
        this.Elements.Add(new Element(ElementKind.Mesh,Layer,this.Elements.Count,this.Meshes.Count));
        this.Meshes.Add(Part);
    }
    /// <summary>この層より奥にある絵を、全部染める。3D の画面だけでなく、奥の層の UI も入る。</summary>
    internal void Add(in UiBackdrop Backdrop,int Layer){
        this.Elements.Add(new Element(ElementKind.Behind,Layer,this.Elements.Count,this.Stains.Count));
        this.Stains.Add(Backdrop);
    }
    private void AppendStain(in UiBackdrop Stain,Vector2 Size){
        if(this.VertexBuffer.Count+6>RenderScreenLayer.MaximumVertices||this.BatchBuffer.Count>=RenderScreenLayer.MaximumBatches){ return; }
        var First=this.VertexBuffer.Count;
        this.AppendRectangle(Vector2.Zero,Size,Stain.Tint with { W=Math.Clamp(Stain.Opacity,0f,1f) });
        this.BatchBuffer.Add(new RenderScreenBatch(RenderMaterialDefaults.White,RenderScreenShading.Behind,First,this.VertexBuffer.Count-First,Stain.Saturation));
    }
    /// <summary>もう三角形になっている画面を、そのまま足す。上限を超えるなら足さない。</summary>
    private void AppendMesh(UiMeshPart Part){
        if(this.VertexBuffer.Count+Part.VertexCount>RenderScreenLayer.MaximumVertices||this.BatchBuffer.Count+Part.BatchCount>RenderScreenLayer.MaximumBatches){
            this.ReportOnce("画面ファイルの部品と、ほかの字と絵を合わせると、描画の上限を超える。画面ファイルの部品を出さない。");
            return;
        }
        var Shift=this.VertexBuffer.Count-Part.FirstVertex;
        for(var Index=0;Index<Part.VertexCount;Index++){ this.VertexBuffer.Add(this.Mesh.Vertices[Part.FirstVertex+Index]); }
        for(var Index=0;Index<Part.BatchCount;Index++){
            var Batch=this.Mesh.Batches[Part.FirstBatch+Index];
            this.BatchBuffer.Add(Batch with { FirstVertex=Batch.FirstVertex+Shift });
        }
    }
    public void Add(in ScreenSnapshot Snapshot){
        if(!Snapshot.Visible||string.IsNullOrEmpty(Snapshot.Name)){ return; }
        if(this.Elements.Count>=MaximumElements){ this.ReportOnce("The screen UI has more than "+MaximumElements+" elements; the rest are not drawn."); return; }
        this.Elements.Add(new Element(ElementKind.Snapshot,Snapshot.Layer,this.Elements.Count,this.Snapshots.Count));
        this.Snapshots.Add(Snapshot);
    }

    /// <summary>指定サイズの描画面に対し、前回の呼び出し以降に収集した要素をレイヤーにまとめ、要素を消去する。描画対象がなければ false を返す。戻り値の範囲は次の呼び出しまで有効。</summary>
    public bool Build(int SurfaceWidth,int SurfaceHeight,out ReadOnlySpan<RenderScreenVertex>Vertices,out ReadOnlySpan<RenderScreenBatch>Batches){
        this.VertexBuffer.Clear();
        this.BatchBuffer.Clear();
        try {
            if(this.Elements.Count==0&&this.Canvas is null||SurfaceWidth<=0||SurfaceHeight<=0){
                Vertices=default;
                Batches=default;
                return false;
            }
            (var Scale,this.Origin)=Placement(SurfaceWidth,SurfaceHeight,this.ReferenceShortestSide,this.Canvas);
            var AreaWidth=SurfaceWidth;
            var AreaHeight=SurfaceHeight;
            if(this.Canvas is{ }Dots){
                AreaWidth=(int)MathF.Round(Dots.Width*Scale);
                AreaHeight=(int)MathF.Round(Dots.Height*Scale);
            }
            this.Zoom=Scale;
            this.Elements.Sort(static(Left,Right)=>Left.Layer!=Right.Layer?Left.Layer.CompareTo(Right.Layer):Left.Order.CompareTo(Right.Order));
            // 今まとめている範囲。頂点の数は、閉じるときに決める。
            RenderScreenBatch?Open=null;
            if(this.Canvas is not null){
                this.AppendRectangle(Vector2.Zero,new(SurfaceWidth,SurfaceHeight),this.Backdrop);
                Open=new(RenderMaterialDefaults.White,RenderScreenShading.Image,0,0,this.Zoom,this.Origin);
            }
            foreach(Element Element in this.Elements){
                int Before=this.VertexBuffer.Count;
                if(Element.Kind is ElementKind.Mesh or ElementKind.Behind){
                    if(Open is{ }Under){ this.BatchBuffer.Add(Under with{ VertexCount=Before-Under.FirstVertex }); }
                    Open=null;
                    if(Element.Kind==ElementKind.Mesh){ this.AppendMesh(this.Meshes[Element.Index]); }
                    else { this.AppendStain(this.Stains[Element.Index],new(SurfaceWidth,SurfaceHeight)); }
                    continue;
                }
                RenderScreenBatch Next;
                RenderTextureResource?Texture;
                RenderScreenShading Shading;
                if(Element.Kind==ElementKind.Snapshot){
                    var Snapshot=this.Snapshots[Element.Index];
                    if(this.Surfaces is not{ }Surfaces){ this.ReportOnce("A screen snapshot works only on the screen itself."); continue; }
                    if(Open is{ }Below){ this.BatchBuffer.Add(Below with{ VertexCount=Before-Below.FirstVertex }); }
                    Open=null;
                    if(this.BatchBuffer.Count>=RenderScreenLayer.MaximumBatches){ this.ReportOnce(TooManyBatches); break; }
                    this.BatchBuffer.Add(new(Surfaces.CanvasTarget(Snapshot.Name,SurfaceWidth,SurfaceHeight),RenderScreenShading.Snapshot,Before,0){ Blur=BlurOf(Snapshot.Blur,Scale) });
                    continue;
                }
                if(Element.Kind==ElementKind.Text){
                    ScreenText Text=this.Texts[Element.Index];
                    Texture=this.AppendText(in Text,AreaWidth,AreaHeight,Scale);
                    Shading=Text.Pixelated?RenderScreenShading.PixelDistanceField:RenderScreenShading.DistanceField;
                    Next=new(Texture!,Shading,Before,0,this.Zoom,this.Origin);
                } else {
                    ScreenImage Image=this.Images[Element.Index];
                    var Material=default(StageMaterialProgramInputs);
                    if(!string.IsNullOrEmpty(Image.Material)){
                        Material=this.MaterialOf(Image.Material);
                        if(Material is null){ continue; }
                    }
                    if(Material is not null||Image.BackdropBlur>0f){ Image.Image=string.Empty; }
                    Texture=this.AppendImage(in Image,AreaWidth,AreaHeight,Scale);
                    Shading=Image.Pixelated?RenderScreenShading.PixelImage:RenderScreenShading.Image;
                    if(Material is not null){
                        Shading=RenderScreenShading.Material;
                    } else if(Image.BackdropBlur>0f){
                        Shading=RenderScreenShading.Backdrop;
                    }
                    Next=new(Texture!,Shading,Before,0,this.Zoom,this.Origin){ Material=Material,Blur=BlurOf(Image.BackdropBlur,Scale) };
                }
                if(Texture is null||this.VertexBuffer.Count==Before){
                    this.VertexBuffer.RemoveRange(Before,this.VertexBuffer.Count-Before);
                    continue;
                }
                if(this.VertexBuffer.Count>RenderScreenLayer.MaximumVertices){
                    this.VertexBuffer.RemoveRange(Before,this.VertexBuffer.Count-Before);
                    this.ReportOnce("The screen UI needs more than "+RenderScreenLayer.MaximumVertices+" vertices; the rest are not drawn.");
                    break;
                }
                // 材質と、画面の絵を読む物は、1 つずつ分ける。
                if(Open is{ }Same&&Shading<RenderScreenShading.Material&&Same.Shading==Shading&&ReferenceEquals(Same.Texture,Texture)){ continue; }
                if(Open is{ }Last){ this.BatchBuffer.Add(Last with{ VertexCount=Before-Last.FirstVertex }); }
                Open=null;
                if(this.BatchBuffer.Count>=RenderScreenLayer.MaximumBatches){
                    this.VertexBuffer.RemoveRange(Before,this.VertexBuffer.Count-Before);
                    this.ReportOnce(TooManyBatches);
                    break;
                }
                Open=Next;
            }
            if(Open is{ }Rest){ this.BatchBuffer.Add(Rest with{ VertexCount=this.VertexBuffer.Count-Rest.FirstVertex }); }
            // 画面の外へはみ出した絵を、上下左右の帯で隠す。
            if(this.Canvas is not null&&this.Origin!=Vector2.Zero&&this.BatchBuffer.Count<RenderScreenLayer.MaximumBatches&&this.VertexBuffer.Count+24<=RenderScreenLayer.MaximumVertices){
                var First=this.VertexBuffer.Count;
                var Far=this.Origin+new Vector2(AreaWidth,AreaHeight);
                var Cover=this.Backdrop with { W=1f };
                this.AppendRectangle(Vector2.Zero,new(SurfaceWidth,this.Origin.Y),Cover);
                this.AppendRectangle(new(0f,Far.Y),new(SurfaceWidth,SurfaceHeight),Cover);
                this.AppendRectangle(new(0f,this.Origin.Y),new(this.Origin.X,Far.Y),Cover);
                this.AppendRectangle(new(Far.X,this.Origin.Y),new(SurfaceWidth,Far.Y),Cover);
                this.BatchBuffer.Add(new RenderScreenBatch(RenderMaterialDefaults.White,RenderScreenShading.Image,First,this.VertexBuffer.Count-First));
            }
            if(this.BatchBuffer.Count==0){
                Vertices=default;
                Batches=default;
                return false;
            }
            Vertices=CollectionsMarshal.AsSpan(this.VertexBuffer);
            Batches=CollectionsMarshal.AsSpan(this.BatchBuffer);
            return true;
        } finally {
            this.Elements.Clear();
            this.Texts.Clear();
            this.Images.Clear();
            this.Meshes.Clear();
            this.Stains.Clear();
            this.Snapshots.Clear();
            this.Canvas=null;
        }
    }
    private static readonly string TooManyBatches="The screen UI uses more than "+RenderScreenLayer.MaximumBatches+" fonts and images in one frame; the rest are not drawn.";
    private static float BlurOf(float Blur,float Scale){
        if(!float.IsFinite(Blur)){ return 0f; }
        return Math.Clamp(Blur*Scale,0f,RenderScreenLayer.MaximumBlur);
    }
    /// <summary>画面に塗る材質の計算。使えなければ、理由を 1 度だけ知らせて null。</summary>
    private StageMaterialProgramInputs?MaterialOf(string Text){
        if(this.Surfaces is not{ }Surfaces){
            this.ReportOnce("A material in the screen UI works only on the screen itself.");
            return null;
        }
        if(Surfaces.Slot(Text) is{ }Surface&&Surfaces.ProgramInputs(in Surface) is{ Program.Document.DrawsToCanvas:true }Inputs){ return Inputs; }
        this.ReportOnce($"The material '{Text}' cannot be drawn in the screen UI; it needs a material program with a '//@canvas' line.");
        return null;
    }

    /// <summary>ドット絵の画面を何倍で描くか。入るなら整数倍。画面のほうが小さいときは、収まる倍率。</summary>
    internal static float PixelScale(int SurfaceWidth,int SurfaceHeight,int Width,int Height){
        var Fit=Math.Min((float)SurfaceWidth/Width,(float)SurfaceHeight/Height);
        return Fit>=1f?MathF.Floor(Fit):Fit;
    }

    private void AppendRectangle(Vector2 From,Vector2 To,Vector4 Color){
        RenderScreenVertex A=new(From,Vector2.Zero,Color);
        RenderScreenVertex B=new(new(To.X,From.Y),Vector2.UnitX,Color);
        RenderScreenVertex C=new(new(From.X,To.Y),Vector2.UnitY,Color);
        RenderScreenVertex D=new(To,Vector2.One,Color);
        this.VertexBuffer.AddRange([A,B,C,B,D,C]);
    }

    private RenderTextureResource?AppendText(in ScreenText Text,int SurfaceWidth,int SurfaceHeight,float Scale){
        if(!(Text.Size>0f)||!IsFinite(Text.OffsetX,Text.OffsetY,Text.ColorR,Text.ColorG,Text.ColorB,Text.ColorA)){ return null; }
        FontAtlas?Font=this.LoadFont(Text.Font);
        if(Font is null){ return null; }
        float Pixels=Text.Size*Scale;
        Vector2 Box=ScreenTextLayout.Measure(Font,Text.Text,Pixels);
        Vector2 TopLeft=ScreenUiPlacement.TopLeft(Text.Anchor,Text.Pivot,new Vector2(Text.OffsetX*Scale,Text.OffsetY*Scale),Box,SurfaceWidth,SurfaceHeight)+this.Origin;
        ScreenTextLayout.Append(this.VertexBuffer,Font,Text.Text,Pixels,Text.Alignment,TopLeft,ColorOf(Text.ColorR,Text.ColorG,Text.ColorB,Text.ColorA));
        return Font.Texture;
    }

    private RenderTextureResource?AppendImage(in ScreenImage Image,int SurfaceWidth,int SurfaceHeight,float Scale){
        if(!IsFinite(Image.Width,Image.Height,Image.OffsetX,Image.OffsetY,Image.ColorR,Image.ColorG,Image.ColorB,Image.ColorA)||Image.Width<0f||Image.Height<0f){ return null; }
        RenderTextureResource Texture;
        float Width=Image.Width*Scale;
        float Height=Image.Height*Scale;
        if(string.IsNullOrEmpty(Image.Image)){
            Texture=RenderMaterialDefaults.White;
        } else {
            RenderTextureResource?Loaded=this.LoadImage(Image.Image);
            if(Loaded is null){ return null; }
            Texture=Loaded;
            if(Image.Width==0f){ Width=(Image.SourceWidth>0f?Image.SourceWidth:Texture.Width)*Scale; }
            if(Image.Height==0f){ Height=(Image.SourceHeight>0f?Image.SourceHeight:Texture.Height)*Scale; }
        }
        if(!(Width>0f)||!(Height>0f)){ return null; }
        Vector2 TopLeft=ScreenUiPlacement.TopLeft(Image.Anchor,Image.Pivot,new Vector2(Image.OffsetX*Scale,Image.OffsetY*Scale),new Vector2(Width,Height),SurfaceWidth,SurfaceHeight)+this.Origin;
        var From=Vector2.Zero;
        var To=Vector2.One;
        if(Image.SourceWidth>0f&&Image.SourceHeight>0f&&!string.IsNullOrEmpty(Image.Image)){
            From=new(Image.SourceX/Texture.Width,Image.SourceY/Texture.Height);
            To=From+new Vector2(Image.SourceWidth/Texture.Width,Image.SourceHeight/Texture.Height);
        }
        Vector4 Color=ColorOf(Image.ColorR,Image.ColorG,Image.ColorB,Image.ColorA);
        float Right=TopLeft.X+Width;
        float Bottom=TopLeft.Y+Height;
        RenderScreenVertex A=new(TopLeft,From,Color);
        RenderScreenVertex B=new(new Vector2(Right,TopLeft.Y),new Vector2(To.X,From.Y),Color);
        RenderScreenVertex C=new(new Vector2(TopLeft.X,Bottom),new Vector2(From.X,To.Y),Color);
        RenderScreenVertex D=new(new Vector2(Right,Bottom),To,Color);
        this.VertexBuffer.Add(A);
        this.VertexBuffer.Add(B);
        this.VertexBuffer.Add(C);
        this.VertexBuffer.Add(B);
        this.VertexBuffer.Add(D);
        this.VertexBuffer.Add(C);
        return Texture;
    }

    private FontAtlas?LoadFont(string Path){
        if(this.Fonts.TryGetValue(Path,out FontAtlas?Cached)){ return Cached; }
        FontAtlas?Font=null;
        try {
            byte[]?Bytes=this.ReadFile(Path);
            if(Bytes is null){ this.ReportOnce($"The font '{Path}' was not found."); }
            else { Font=FontAtlas.Parse(Bytes); }
        } catch(Exception Error) when(Error is FormatException or IOException or UnauthorizedAccessException){
            this.ReportOnce($"The font '{Path}' could not be read: {Error.Message}");
        }
        this.Fonts[Path]=Font;
        return Font;
    }

    private RenderTextureResource?LoadImage(string Path){
        if(this.ImageTextures.TryGetValue(Path,out RenderTextureResource?Cached)){ return Cached; }
        RenderTextureResource?Texture=null;
        try {
            byte[]?Bytes=this.ReadFile(Path);
            if(Bytes is null){ this.ReportOnce($"The image '{Path}' was not found."); }
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
            // 画像をほどく OS の部品（WIC）は Windows にしか無い。
            else {
                var Decoded=PortableImage.Decode(Bytes);
                Texture=RenderArtifactCodec.CreateProceduralTexture(Decoded.Width,Decoded.Height,Decoded.Rgba8);
            }
#else
            else { Texture=RenderTextureArtifactAdapter.DecodeOptional(Bytes); }
#endif
        } catch(Exception Error) when(Error is InvalidDataException or IOException or UnauthorizedAccessException){
            this.ReportOnce($"The image '{Path}' could not be read: {Error.Message}");
        }
        this.ImageTextures[Path]=Texture;
        return Texture;
    }

    private void ReportOnce(string Message){
        if(!this.Reported.Add(Message)){ return; }
        this.DiagnosticList.Add(Message);
        Console.Error.WriteLine("CGE-SCREEN-UI "+Message);
    }

    /// <summary>頂点バイト列の64ビット FNV-1a ハッシュ。描画結果が異なる2つのレイヤーは、ほぼ確実に異なるハッシュを持つ。同じレイヤーならハッシュも同じ。</summary>
    public static ulong Fingerprint(ReadOnlySpan<RenderScreenVertex>Vertices){
        ulong Hash=14695981039346656037UL;
        foreach(byte Value in MemoryMarshal.AsBytes(Vertices)){
            Hash^=Value;
            Hash*=1099511628211UL;
        }
        return Hash;
    }

    /// <summary><see cref="GameFiles.Read"/> と同じ。ゲームのコードが、この名前で呼んでいる。</summary>
    internal static byte[]?ReadBesideTheGame(string Path)=>GameFiles.Read(Path);

    private static bool IsFinite(params ReadOnlySpan<float>Values){
        foreach(float Value in Values){
            if(!float.IsFinite(Value)){ return false; }
        }
        return true;
    }

    private static Vector4 ColorOf(float R,float G,float B,float A)=>new(Math.Clamp(R,0f,1f),Math.Clamp(G,0f,1f),Math.Clamp(B,0f,1f),Math.Clamp(A,0f,1f));
}

/// <summary>画面上のアンカー、要素自身のボックス内のピボット、オフセットを使って配置する。</summary>
public static class ScreenUiPlacement {
    /// <summary>
    /// 画面の <paramref name="Anchor"/> を <paramref name="Offset"/>（右方向と下方向）へ移動した位置に <paramref name="Pivot"/>
    /// を置く、サイズ <paramref name="Size"/> のボックスの左上角（整数ピクセル）。
    /// </summary>
    public static Vector2 TopLeft(ScreenAnchor Anchor,ScreenAnchor Pivot,Vector2 Offset,Vector2 Size,float SurfaceWidth,float SurfaceHeight){
        float X=(FractionX(Anchor)*SurfaceWidth)+Offset.X-(FractionX(Pivot)*Size.X);
        float Y=(FractionY(Anchor)*SurfaceHeight)+Offset.Y-(FractionY(Pivot)*Size.Y);
        return new Vector2(MathF.Round(X),MathF.Round(Y));
    }

    public static float FractionX(ScreenAnchor Anchor)=>((int)Anchor%3) switch{ 0=>0f,1=>0.5f,_=>1f };

    public static float FractionY(ScreenAnchor Anchor)=>((int)Anchor/3) switch{ 0=>0f,1=>0.5f,_=>1f };
}
