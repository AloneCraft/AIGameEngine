using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 止めた画面と、後ろの画面の写し。どちらも、できあがった絵（表示する値のまま）を写す。
/// ゲームを止める UI が開いている間は、開いた時の 3D の絵を 1 枚取っておいて敷き、3D を描き直さない。
/// </summary>
public sealed unsafe partial class StageRenderer {
    /// <summary>
    /// 絵を取っておく前に、同じ大きさで続けて描くフレームの数。間接光は前のフレームの結果を重ねて決めるので、
    /// 起動した直後と大きさが変わった直後の絵を取ると、荒れた絵のまま止まってしまう。
    /// </summary>
    private const int FramesBeforeHold=60;
    private ID3D12Resource*HeldScene;
    private ID3D12Resource*OutputCopy;
    /// <summary>取っておいた絵が、今の画面に使えるか。</summary>
    private bool IsSceneKept;
    private int FramesSinceResize;
    public bool HoldsScene { get;set; }
    /// <summary>このフレームで、3D の絵をどう扱うか。</summary>
    private StageSceneHold SceneHold{
        get{
            if(!this.HoldsScene||this.PresentationMode!=RenderPresentationMode.Lit){ return StageSceneHold.None; }
            if(this.IsSceneKept){ return StageSceneHold.Show; }
            if(this.FramesSinceResize<FramesBeforeHold){ return StageSceneHold.None; }
            return StageSceneHold.Keep;
        }
    }
    /// <summary>このフレームの扱いを記録に合わせる。描いた後に呼ぶ。</summary>
    private void SettleSceneHold(StageSceneHold Done){
        this.IsSceneKept=Done!=StageSceneHold.None;
        if(Done!=StageSceneHold.Show){ this.FramesSinceResize=Math.Min(this.FramesSinceResize+1,FramesBeforeHold); }
    }
    /// <summary>画面の大きさが変わった。次に描く絵から取り直す。</summary>
    private void ForgetHeldScene(){
        this.IsSceneKept=false;
        this.FramesSinceResize=0;
    }
    /// <summary>描き終えた 3D の絵を取っておく。画面の UI を重ねる前に呼ぶ。</summary>
    private void RecordKeepScene(){
        var Output=this.OpenOutput(out _);
        this.MatchOutput(ref this.HeldScene,Output,"creating the held scene image");
        this.CopyFromOutput(this.HeldScene,Output);
    }
    /// <summary>取っておいた 3D の絵を敷く。</summary>
    private void RecordHeldScene(){
        // 材質の画像への描き足しは、受け取ったフレームに 1 度だけ描く決まり。3D を休んでいても落とさない。
        this.RecordCanvases();
        var Output=this.OpenOutput(out var View);
        var Barriers=stackalloc D3D12_RESOURCE_BARRIER[2];
        Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(Output,D3D12_RESOURCE_STATE_PRESENT,D3D12_RESOURCE_STATE_COPY_DEST);
        Barriers[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.HeldScene,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_COPY_SOURCE);
        this.CommandList->ResourceBarrier(2,Barriers);
        this.CommandList->CopyResource(Output,this.HeldScene);
        Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(Output,D3D12_RESOURCE_STATE_COPY_DEST,D3D12_RESOURCE_STATE_RENDER_TARGET);
        Barriers[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.HeldScene,D3D12_RESOURCE_STATE_COPY_SOURCE,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        this.CommandList->ResourceBarrier(2,Barriers);
        this.CommandList->OMSetRenderTargets(1,&View,FALSE,null);
    }
    /// <summary>今までに描いた絵の写し。画素シェーダーから読める。</summary>
    private ID3D12Resource*CopyOutput(){
        var Output=this.OpenOutput(out _);
        this.MatchOutput(ref this.OutputCopy,Output,"creating the copy of the output");
        this.CopyFromOutput(this.OutputCopy,Output);
        return this.OutputCopy;
    }
    private void CopyFromOutput(ID3D12Resource*Copy,ID3D12Resource*Output){
        var Barriers=stackalloc D3D12_RESOURCE_BARRIER[2];
        Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(Output,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_COPY_SOURCE);
        Barriers[1]=D3D12_RESOURCE_BARRIER.InitTransition(Copy,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_COPY_DEST);
        this.CommandList->ResourceBarrier(2,Barriers);
        this.CommandList->CopyResource(Copy,Output);
        Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(Output,D3D12_RESOURCE_STATE_COPY_SOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
        Barriers[1]=D3D12_RESOURCE_BARRIER.InitTransition(Copy,D3D12_RESOURCE_STATE_COPY_DEST,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        this.CommandList->ResourceBarrier(2,Barriers);
    }
    /// <summary>描き出す画像と同じ大きさの画像を用意する。初めて使う時と、大きさが変わった時だけ作る。</summary>
    private void MatchOutput(ref ID3D12Resource*Copy,ID3D12Resource*Output,string Context){
        var Wanted=Output->GetDesc();
        if(Copy!=null){
            var Current=Copy->GetDesc();
            if(Current.Width==Wanted.Width&&Current.Height==Wanted.Height){ return; }
            this.Retire(Copy);
            Copy=null;
        }
        var Desc=D3D12_RESOURCE_DESC.Tex2D(Wanted.Format,Wanted.Width,Wanted.Height,mipLevels:1);
        D3D12_HEAP_PROPERTIES Heap=new(D3D12_HEAP_TYPE.D3D12_HEAP_TYPE_DEFAULT);
        ID3D12Resource*Created;
        D3D12Diagnostics.EnsureSuccess(this.Device!.Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAGS.D3D12_HEAP_FLAG_NONE,&Desc,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,null,__uuidof<ID3D12Resource>(),(void**)&Created),
            "ID3D12Device::CreateCommittedResource",Context);
        Copy=Created;
    }
    private void ReleaseSceneHold(){
        this.ForgetHeldScene();
        if(this.HeldScene!=null){ _=this.HeldScene->Release();this.HeldScene=null; }
        if(this.OutputCopy!=null){ _=this.OutputCopy->Release();this.OutputCopy=null; }
    }
}
