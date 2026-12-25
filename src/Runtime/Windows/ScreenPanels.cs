using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 世界の中に置く画面。看板や操作盤のように、画面 UI の文字と画像を、物の表面に出す。
/// <see cref="Open"/> で得た描画面に、画面 UI と同じように <see cref="ScreenText"/> と <see cref="ScreenImage"/> を足す。
/// <see cref="SurfaceMaterial"/> の画像の欄に <c>capture:名前</c> と書くと、その絵が材質に出る。名前は <see cref="SceneCapture"/> と分け合う。
/// 絵の何も無い所は透明で、色には濃さ（アルファ）を掛けた値が入る。
/// </summary>
public sealed class ScreenPanels {
    private sealed class Panel(ScreenUi Ui){
        internal readonly ScreenUi Ui=Ui;
        internal int Width,Height;
        internal RenderScreenPanel?Drawn;
    }
    private readonly EngineHost Host;
    private readonly Dictionary<string,Panel>Opened=new(StringComparer.Ordinal);
    private readonly HashSet<string>Asked=new(StringComparer.Ordinal);
    private readonly List<RenderScreenPanel>Submitted=[];
    private bool AnySubmitted;
    internal ScreenPanels(EngineHost Host){ this.Host=Host; }
    /// <summary>
    /// 名前の付いた画面を開く。座標の 1 は画像の 1 画素で、原点は左上。出す間は、毎フレーム開いて、中身を足し直す。
    /// 開かなかったフレームは、前の絵のまま残る。
    /// </summary>
    /// <param name="Width">画像の幅（画素、16～2048）。</param>
    /// <param name="Height">画像の高さ（画素、16～2048）。</param>
    public ScreenUi Open(string Name,int Width,int Height){
        ArgumentException.ThrowIfNullOrEmpty(Name);
        if(!this.Opened.TryGetValue(Name,out var Found)){ this.Opened.Add(Name,Found=new Panel(this.Host.Ui.CreateSharing())); }
        (Found.Width,Found.Height)=(Math.Clamp(Width,16,2048),Math.Clamp(Height,16,2048));
        Found.Ui.ReferenceShortestSide=Math.Min(Found.Width,Found.Height);
        this.Asked.Add(Name);
        return Found.Ui;
    }
    /// <summary>このフレームに開いた画面を、レンダラーへ渡す。中身が同じ画面は、前と同じ物を渡すので、描き直されない。</summary>
    internal void Submit(SurfaceTextures Textures){
        foreach(var Name in this.Asked){
            var Found=this.Opened[Name];
            var Target=Textures.CaptureTarget(Name,Found.Width,Found.Height);
            Found.Ui.Build(Found.Width,Found.Height,out var Vertices,out var Batches);
            if(Found.Drawn is{ }Last&&ReferenceEquals(Last.Target,Target)&&MemoryMarshal.AsBytes<RenderScreenVertex>(Last.Vertices).SequenceEqual(MemoryMarshal.AsBytes(Vertices))&&Last.Batches.AsSpan().SequenceEqual(Batches)){ continue; }
            Found.Drawn=new RenderScreenPanel(Target,Vertices,Batches);
        }
        this.Asked.Clear();
        if(this.Host.Renderer is not{ }Renderer){ return; }
        this.Submitted.Clear();
        foreach(var Found in this.Opened.Values){
            if(Found.Drawn is{ }Drawn){ this.Submitted.Add(Drawn); }
        }
        if(this.Submitted.Count==0&&!this.AnySubmitted){ return; }
        this.AnySubmitted=this.Submitted.Count>0;
        Renderer.SetScreenPanels(CollectionsMarshal.AsSpan(this.Submitted));
    }
}
/// <summary>フレームの表示直前に、世界の中の画面を集めて渡す。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(ScreenUiSubmit))]
[RunsBefore(typeof(Present))]
internal struct ScreenPanelSubmit:ISystem {
    public void Update(ref LevelRuntime Runtime,SurfaceTextures Textures,EngineHost Host,ref State State){
        Host.Panels.Submit(Textures);
    }
}
