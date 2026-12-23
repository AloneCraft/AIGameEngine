using System.Numerics;
namespace CSharpGameEngine.Rendering;
/// <summary>呼び出し側が値を所有するメインビュー入力。解決時に検証し、置き換えた描画面のアスペクト比を適用できる。</summary>
public readonly record struct RenderViewSource {
    private enum SourceKind:byte { Empty,Fixed,Perspective,PerspectiveMatrix,Orthographic }
    private readonly SourceKind Kind;
    private readonly RenderView FixedView;
    private readonly Matrix4x4 Transform;
    private readonly Vector3 CameraPosition;
    private readonly RadialViewParameters Parameters;
    private readonly float OrthographicSize;
    private readonly float ExposureEv100;
    private readonly float AspectRatioOverride;
    private RenderViewSource(SourceKind Kind,RenderView FixedView,Matrix4x4 Transform,Vector3 CameraPosition,
        RadialViewParameters Parameters,float ExposureEv100,float AspectRatioOverride,float OrthographicSize=0f){
        this.Kind=Kind;
        this.FixedView=FixedView;
        this.Transform=Transform;
        this.CameraPosition=CameraPosition;
        this.Parameters=Parameters;
        this.ExposureEv100=ExposureEv100;
        this.AspectRatioOverride=AspectRatioOverride;
        this.OrthographicSize=OrthographicSize;
    }
    /// <summary>粗く描く指定。使うときは、縦横比を出力ではなく粗い画面から決める。</summary>
    public PixelLookSettings PixelLook { get;init; }
    public bool HasValue=>this.Kind!=SourceKind.Empty;
    internal static Matrix4x4 BuildCameraView(Vector3 Eye,Vector3 Target,Vector3 Up){
        var View=Matrix4x4.CreateLookAt(Eye,Target,Up);
        // 投影が要求する −Z 前方を保ち、画面 X のみを RUF の右方向に合わせる。
        View.M11=-View.M11;
        View.M21=-View.M21;
        View.M31=-View.M31;
        View.M41=-View.M41;
        return View;
    }
    public static RenderViewSource Fixed(in RenderView View){
        if(!View.IsValid){ throw new ArgumentException("A fixed view must be validated.",nameof(View)); }
        return new(SourceKind.Fixed,View,default,default,default,0f,0f);
    }
    /// <summary>物理的なワールド・ビュー行列を保持する。正の上書き値があればアスペクト比を固定し、なければ描画面のアスペクト比を使う。</summary>
    public static RenderViewSource Perspective(in Matrix4x4 WorldToView,Vector3 CameraPosition,in RadialViewParameters Parameters,
        float ExposureEv100=0f,float AspectRatioOverride=0f)=>
        new(SourceKind.Perspective,default,WorldToView,CameraPosition,Parameters,ExposureEv100,AspectRatioOverride);
    /// <summary>呼び出し側の VP 行列を変更せずに保ち、現在の描画面に合わせて物理深度メタデータを解決する。</summary>
    public static RenderViewSource PerspectiveMatrix(in Matrix4x4 ViewProjection,Vector3 CameraPosition,in RadialViewParameters Parameters)=>
        new(SourceKind.PerspectiveMatrix,default,ViewProjection,CameraPosition,Parameters,0f,0f);
    /// <summary>正投影で画面の縦に入れられる長さ（メートル）の範囲。これを外れると、行列が単精度に収まらない。</summary>
    public const float MinimumOrthographicSize=1e-4f,MaximumOrthographicSize=1e7f;
    /// <summary>遠近の無いビュー。<paramref name="OrthographicSize"/> は画面の縦に入る長さ（メートル）で、横はアスペクト比を掛ける。</summary>
    public static RenderViewSource Orthographic(in Matrix4x4 WorldToView,Vector3 CameraPosition,float OrthographicSize,float NearZ,float FarZ,
        float ExposureEv100=0f,float AspectRatioOverride=0f)=>
        new(SourceKind.Orthographic,default,WorldToView,CameraPosition,new(0f,NearZ,FarZ),ExposureEv100,AspectRatioOverride,OrthographicSize);
    public RenderView Resolve(int Width,int Height){
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Height);
        if(this.PixelLook.IsEnabled){ return this.Resolve((float)this.PixelLook.Width/this.PixelLook.Height); }
        return this.Resolve((float)Width/Height);
    }
    public RenderView Resolve(float SurfaceAspectRatio){
        if(!this.HasValue){ throw new ArgumentException("A view source must be initialized."); }
        if(!float.IsFinite(SurfaceAspectRatio)||SurfaceAspectRatio<=0f){ throw new ArgumentException("A view needs a positive finite aspect ratio."); }
        if(this.Kind==SourceKind.Fixed){ return this.FixedView; }
        var AspectRatio=this.AspectRatioOverride>0f?this.AspectRatioOverride:SurfaceAspectRatio;
        if(this.Kind==SourceKind.Orthographic){
            if(!(this.OrthographicSize>=MinimumOrthographicSize&&this.OrthographicSize<=MaximumOrthographicSize)
                ||!float.IsFinite(this.Parameters.NearZ)||this.Parameters.NearZ<=0f||!float.IsFinite(this.Parameters.FarZ)||this.Parameters.FarZ<=this.Parameters.NearZ){
                throw new ArgumentException("An orthographic view needs a usable vertical size and a positive finite clip range.");
            }
            var ViewProjection=this.Transform*Matrix4x4.CreateOrthographic(this.OrthographicSize*AspectRatio,this.OrthographicSize,this.Parameters.NearZ,this.Parameters.FarZ);
            return RenderView.Create(ViewProjection,ViewProjection,this.CameraPosition,this.ExposureEv100,RenderViewDepth.ForOrthographic(ViewProjection));
        }
        if(!RadialDepthCurve.TryCreate(this.Parameters.TransitionMeters,out var Curve)
            ||!RadialDepthProjection.TryCreate(Curve,this.Parameters.NearZ,this.Parameters.FarZ,this.Parameters.FovYRadians,AspectRatio,out var Projection)){
            throw new ArgumentException("A logarithmic perspective view needs a positive finite curve, valid clip range and field of view.");
        }
        if(this.Kind==SourceKind.PerspectiveMatrix){
            return RenderView.Create(this.Transform,Projection.CreateAuxiliaryViewProjection(this.Transform),this.CameraPosition,0f,RenderViewDepth.ForPerspective(Projection));
        }
        var View=this.Transform;
        var Basis=RenderViewBasis.Create(new Vector3(View.M11,View.M21,View.M31),new Vector3(View.M12,View.M22,View.M32),
            -new Vector3(View.M13,View.M23,View.M33),MathF.Tan(this.Parameters.FovYRadians*0.5f),AspectRatio);
        return RenderView.Create(View*Matrix4x4.CreatePerspectiveFieldOfView(this.Parameters.FovYRadians,AspectRatio,this.Parameters.NearZ,this.Parameters.FarZ),
            View*Projection.CreateAuxiliaryProjection(this.Parameters.FovYRadians,AspectRatio),this.CameraPosition,this.ExposureEv100,RenderViewDepth.ForPerspective(Projection),Basis);
    }
}
