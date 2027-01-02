using System.Numerics;
using Silk.NET.WebGPU;
using Uno.WinUI.Graphics3DWebGpu;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>3D 画面のある時点の視点と、ドラッグ中の形。</summary>
internal sealed record ViewportMoment(Vector3 Position,float Yaw,float Pitch,Matrix4x4? Moved,Vector3? DraggedLight,ScenePreviewGeometry? Geometry,ViewLens? Lens=null);

/// <summary>別に描いた 1 枚の絵（画面の色の RGBA）と、その絵を頼んだ時点。</summary>
internal sealed class ViewportPicture{
    internal byte[] Pixels=[];
    internal int Width{get;set;}
    internal int Height{get;set;}
    internal ViewportMoment? Moment{get;set;}
}

/// <summary>
/// ゲームの描画結果を下地にする部分。絵は少し遅れて届くので、輪郭とギズモも、その絵を頼んだ時点の視点で描く。
/// 奥行きと、選んだ物の範囲は、同じ視点でこの画面が描いたものを使う。
/// </summary>
internal sealed unsafe partial class CubeViewport{
    private const string PictureShader="""
        @group(0) @binding(9) var picture:texture_2d<f32>;
        // 縦の画角は絵と画面で同じなので、高さで合わせて中央にそろえる。大きさを変えた直後も、物の場所がずれない。
        fn pictured(position:vec2f) -> vec3f {
            let size=vec2f(textureDimensions(picture));
            let screen=vec2f(textureDimensions(encodedScene));
            let at=(position-screen*.5)*(size.y/screen.y)+size*.5-.5;
            let low=at+.001-fract(at+.001);
            let part=clamp(at-low,vec2f(0),vec2f(1));
            let last=vec2i(size)-1;
            let a=clamp(vec2i(low),vec2i(0),last);
            let b=clamp(vec2i(low)+1,vec2i(0),last);
            return mix(mix(textureLoad(picture,a,0).rgb,textureLoad(picture,vec2i(b.x,a.y),0).rgb,part.x),
                mix(textureLoad(picture,vec2i(a.x,b.y),0).rgb,textureLoad(picture,b,0).rgb,part.x),part.y);
        }
        fn srgbToLinear(shown:vec3f) -> vec3f {
            return select(pow((shown+.055)/1.055,vec3f(2.4)),shown/12.92,shown<=vec3f(.04045));
        }
        """;
    private Texture* PictureTexture;
    private TextureView* PictureView;
    private uint PictureWidth,PictureHeight;
    private ViewportMoment? PictureMoment;

    /// <summary>まだ出していない新しい絵を返す。なければ null。設定していない間は、この画面が描いた色を出す。</summary>
    internal Func<ViewportPicture?>? TakePicture{get;private set;}
    /// <summary>1 コマごとに、いまの視点と画面の画素数を知らせる。</summary>
    internal Action<ViewportMoment,int,int>? Drawing{get;private set;}
    /// <summary>届いた絵を下地にしている間は真。</summary>
    internal bool ShowsPicture=>this.PictureMoment!=null&&this.SceneLighting!=null;

    /// <summary>いま下地にしている絵を頼んだ時点。軽い表示の間は null。</summary>
    internal ViewportMoment? ShownMoment=>this.PictureMoment;
    /// <summary>下地の絵の物か太陽が、いまのドラッグより前の位置にある。</summary>
    internal bool PictureLags=>this.PictureMoment is {} Shown&&(Shown.Moved!=this.Moved||Shown.DraggedLight!=this.DraggedLight);

    internal void ConnectPicture(Func<ViewportPicture?>? Take,Action<ViewportMoment,int,int>? Drawing){
        (this.TakePicture,this.Drawing)=(Take,Drawing);
        this.HidePicture();
    }
    /// <summary>次の絵が届くまで、この画面が描いた色に戻す。</summary>
    internal void HidePicture(){
        this.PictureMoment=null;
        this.ShadowDirty=true;
        this.Invalidate();
    }
    internal (float Yaw,float Pitch) ViewAngles=>(this.Yaw,this.Pitch);
    private ViewportMoment Moment=>new(this.Position,this.Yaw,this.Pitch,this.Moved,this.DraggedLight,this.SceneLighting,this.Lens);
    private void Restore(ViewportMoment To){
        (this.Position,this.Yaw,this.Pitch)=(To.Position,To.Yaw,To.Pitch);
        (this.Moved,this.DraggedLight)=(To.Moved,To.DraggedLight);
        this.PictureLens=To.Lens;
        // 絵を頼んだ後に新しい形へ替わっていれば、動かした結果はもう形に入っている。
        if(To.Geometry!=this.SceneLighting){(this.Moved,this.DraggedLight)=(null,null);}
    }

    private void CreatePicture(WebGpuCanvasContext Context,uint Width,uint Height){
        var Api=Context.Api;
        this.ReleasePicture(Api);
        var Spec=new TextureDescriptor{
            Dimension=TextureDimension.Dimension2D,Format=TextureFormat.Rgba8Unorm,Size=new Extent3D(Width,Height,1),MipLevelCount=1,SampleCount=1,
            Usage=TextureUsage.TextureBinding|TextureUsage.CopyDst,
        };
        this.PictureTexture=Api.DeviceCreateTexture(Context.Device,&Spec);
        if(this.PictureTexture==null){throw new InvalidOperationException(T("ゲームの絵を置く場所を作成できません。","Cannot create a surface for the game image.","No se puede crear la superficie para la imagen del juego.","无法创建游戏画面的缓冲区。","게임 그림을 둘 공간을 만들 수 없습니다."));}
        this.PictureView=Api.TextureCreateView(this.PictureTexture,null);
        if(this.PictureView==null){throw new InvalidOperationException(T("ゲームの絵をシェーダーへ渡せません。","Cannot pass the game image to the shader.","No se puede pasar la imagen del juego al shader.","无法将游戏画面传给着色器。","게임 그림을 셰이더에 전달할 수 없습니다."));}
        (this.PictureWidth,this.PictureHeight)=(Width,Height);
        // 置き場所が替わったので、表示のシェーダーへ渡し直す。
        if(this.DisplayGroup!=null){Api.BindGroupRelease(this.DisplayGroup);this.DisplayGroup=null;}
    }
    private void UploadPicture(WebGpuCanvasContext Context){
        if(this.PictureView==null){this.CreatePicture(Context,1,1);}
        if(this.TakePicture?.Invoke() is not {Moment:{} Moment} New){return;}
        var (Width,Height)=((uint)New.Width,(uint)New.Height);
        if(Width!=this.PictureWidth||Height!=this.PictureHeight){this.CreatePicture(Context,Width,Height);}
        var Target=new ImageCopyTexture{Texture=this.PictureTexture,Aspect=TextureAspect.All};
        var Layout=new TextureDataLayout{BytesPerRow=Width*4,RowsPerImage=Height};
        var Size=new Extent3D(Width,Height,1);
        fixed(byte* Data=New.Pixels){Context.Api.QueueWriteTexture(Context.Queue,&Target,Data,(nuint)Width*Height*4,&Layout,&Size);}
        this.PictureMoment=Moment;
    }
    private void ReleasePicture(WebGPU Api){
        if(this.PictureView!=null){Api.TextureViewRelease(this.PictureView);this.PictureView=null;}
        if(this.PictureTexture!=null){Api.TextureRelease(this.PictureTexture);this.PictureTexture=null;}
        (this.PictureWidth,this.PictureHeight)=(0,0);
    }
}
