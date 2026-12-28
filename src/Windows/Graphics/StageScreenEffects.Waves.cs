using System.Numerics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Rendering;
using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 画像の形で広げるにじみ（<see cref="BloomKernel"/>）。絵と形をどちらも波の重ね合わせに分け（FFT）、掛け算して絵に戻す。
/// 絵は画面の半分の大きさで扱う。1 辺を 2 回に分けて変えるので、形は 5 回、絵は 11 回の計算になる。形の分は、形か大きさが変わったときだけ計算する。
/// </summary>
internal sealed unsafe partial class StageScreenEffects {
    private const DXGI_FORMAT WaveFormat=DXGI_FORMAT_R32G32B32A32_FLOAT;
    /// <summary>計算の途中の絵。2 枚を交互に使う。</summary>
    private readonly ID3D12Resource*[]Waves=new ID3D12Resource*[2];
    /// <summary>波に分けた形。</summary>
    private ID3D12Resource*KernelWaves;
    private (int Kernel,int Columns,int Rows) WavePlan;
    /// <summary><see cref="KernelWaves"/> の元にした画像。まだ計算していなければ null。</summary>
    private Hash256?WavesOf;
    private BloomKernelShape KernelShape;
    /// <summary>波の計算に使う絵を用意する。フレームを記録する前に呼ぶ。</summary>
    internal void EnsureWaves(in BloomKernel Kernel,Action WaitForGpuIdle){
        var Plan=Kernel.Plan(this.FogWidth,this.FogHeight);
        if(this.KernelWaves!=null&&this.WavePlan==Plan){ return; }
        if(this.KernelWaves!=null){ WaitForGpuIdle(); }
        this.ReleaseWaves();
        this.WavePlan=Plan;
        for(var Index=0;Index<this.Waves.Length;Index++){ this.Waves[Index]=this.CreateTexture(Plan.Columns,Plan.Rows,false,WaveFormat); }
        this.KernelWaves=this.CreateTexture(Plan.Columns,Plan.Rows,false,WaveFormat);
    }
    private void ReleaseWaves(){
        for(var Index=0;Index<this.Waves.Length;Index++){ Release(ref this.Waves[Index]); }
        Release(ref this.KernelWaves);
        this.WavesOf=null;
    }
    /// <summary>絵 <paramref name="Scene"/> を形で広げ、<paramref name="Target"/> に書く。返す値は、元の絵に掛ける色。</summary>
    private Vector3 RunWaves(ID3D12GraphicsCommandList*List,ID3D12Resource*Scene,ID3D12Resource*KernelImage,in BloomKernel Kernel,float Intensity,ID3D12Resource*Target,in Constants Shared){
        var Plan=this.WavePlan;
        if(this.WavesOf!=Kernel.Image.ContentHash){
            var Image=Kernel.Image;
            this.KernelShape=BloomKernelShape.Measure(Image,Image.Width/(this.Width*Kernel.Size));
            var Values=Shared;
            Values.A=new(this.KernelShape.CenterX,this.KernelShape.CenterY,(float)Image.Width/Plan.Kernel,this.KernelShape.Limit);
            Values.B=new(Vector3.One/Vector3.Max(this.KernelShape.Scattered,new(1e-20f)),0f);
            Borrow(List,KernelImage,true);
            this.RunPass(List,this.Slot++,Kind.WaveKernel,KernelImage,PictureFormat(KernelImage,true),null,null,null,this.Waves[0],Values);
            Borrow(List,KernelImage,false);
            this.Transform(List,this.Waves[0],this.Waves[1],this.KernelWaves,1f,Shared);
            this.WavesOf=Image.ContentHash;
        }
        var (SceneShare,GlowShare)=this.KernelShape.Shares(Kernel.Scatter*Intensity);
        var Loading=Shared;
        Loading.A=new(Kernel.BoostFrom,Kernel.BoostLimit,Kernel.Boost,0f);
        this.RunPass(List,this.Slot++,Kind.WaveLoad,Scene,TargetFormat,null,null,null,this.Waves[0],Loading);
        this.Transform(List,this.Waves[0],this.Waves[1],this.Waves[0],1f,Shared);
        this.RunPass(List,this.Slot++,Kind.WaveMultiply,this.Waves[0],WaveFormat,null,this.KernelWaves,null,this.Waves[1],Shared,WaveFormat);
        this.Transform(List,this.Waves[1],this.Waves[0],this.Waves[1],-1f,Shared);
        var Storing=Shared;
        Storing.B=new(GlowShare/((float)Plan.Columns*Plan.Rows),0f);
        this.RunPass(List,this.Slot++,Kind.WaveStore,this.Waves[1],WaveFormat,null,null,null,Target,Storing);
        return SceneShare;
    }
    /// <summary>絵 <paramref name="From"/> を、横と縦の両方で波に分ける（<paramref name="Direction"/> が -1 なら絵に戻す）。結果は <paramref name="To"/> に入る。</summary>
    private void Transform(ID3D12GraphicsCommandList*List,ID3D12Resource*From,ID3D12Resource*Between,ID3D12Resource*To,float Direction,in Constants Shared){
        // From、Between、From、Between、To の順に移す。To が From と同じ絵でもよい。
        var Source=From;
        for(var Step=0;Step<4;Step++){
            var Length=this.WavePlan.Columns;
            if(Step>=2){ Length=this.WavePlan.Rows; }
            // 一辺を、近い大きさの 2 つの数の積に分ける。
            var First=1<<(BitOperations.Log2((uint)Length)/2);
            var Values=Shared;
            Values.A=new(Step/2,1f,First,Direction);
            if(Step%2==1){ (Values.A.Y,Values.A.Z)=(First,Length/First); }
            var Target=Between;
            if(Step%2==1){ Target=From; }
            if(Step==3){ Target=To; }
            this.RunPass(List,this.Slot++,Kind.Wave,Source,WaveFormat,null,null,null,Target,Values);
            Source=Target;
        }
    }
}
