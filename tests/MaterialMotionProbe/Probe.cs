using System.Globalization;
using AIGameEngine.Entities;
using AIGameEngine.Runtime.Lighting;
using AIGameEngine.Runtime.Windows;
namespace MaterialMotionProbe;
/// <summary>
/// 暗い壁の前に、光る縞の球を 1 つ置く。光と影の計算を混ぜず、動く輪郭だけを測る。
/// 環境変数 <c>MOTION_PROBE</c> が <c>material</c> なら材質の計算で、<c>object</c> なら物の位置で、同じ速さで右へ動かす。<c>wave</c> なら材質の計算で波打たせ、ほかの値なら動かさない。
/// <c>MOTION_PROBE_BLEND</c> が 0 なら続くコマを重ねない。<c>MOTION_PROBE_SIZE</c>（<c>幅x高さ</c>）で窓の大きさを変える。
/// </summary>
internal static class ProbeMode{
    internal static readonly string Name=Environment.GetEnvironmentVariable("MOTION_PROBE")??"still";
    internal static readonly bool Blends=Environment.GetEnvironmentVariable("MOTION_PROBE_BLEND")!="0";
    /// <summary>1 秒に動く長さ（mm）。</summary>
    internal const int Speed=1200;
    internal static string Values=>Name switch{
        "material"=>FormattableString.Invariant($"Mode=1;Speed={Speed/1000f}"),
        "wave"=>FormattableString.Invariant($"Mode=2;Speed={Speed/1000f}"),
        _=>"Mode=0"
    };
}
public struct ProbeStage{
    public bool Placed;
}
public struct ProbeBall{
    public int Ticks;
}
public struct ProbeCamera{
}
internal struct ProbeStageSystem:ISystem{
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material){}
    public void Update(ref ProbeStage Stage,ref State State){
        if(Stage.Placed){return;}
        Stage.Placed=true;
        State.World.CreateDeferred(new Transform{Position=Millimeters(0,0,9000),Scale=Millimeters(40_000,40_000,100)},new PrimitiveMesh{Type=PrimitiveType.Box},
            new PrimitiveMaterial{ColorR=0f,ColorG=0f,ColorB=0f,Roughness=1f,EmissiveR=2f,EmissiveG=2f,EmissiveB=2f});
    }
    public void Update(ref ProbeBall Ball,ref Transform Transform,ref SurfaceMaterial Surface){
        if(Ball.Ticks++==0){Surface.ProgramValues=ProbeMode.Values;}
        if(ProbeMode.Name=="object"){Transform.Position=Millimeters((Ball.Ticks-60)*ProbeMode.Speed/60,0,5000);}
    }
    private static Logical.Vector3 Millimeters(long R,long U,long F)=>new(Meters(R),Meters(U),Meters(F));
    private static LogicalScalar Meters(long Value)=>LogicalScalar.FromInt64(Value)/LogicalScalar.FromInt64(1000);
}
internal struct ProbeSettingsSystem:ISystem{
    public void Update(ref PostProcessVolume Post,in ProbeCamera Camera){
        Post.AntiAliasing=ProbeMode.Blends?AntiAliasingMethod.Temporal:AntiAliasingMethod.None;
    }
}
/// <summary>窓を作る前に、<c>MOTION_PROBE_SIZE</c> の大きさにする。</summary>
internal struct ProbeWindowSystem:ISystem{
    private static readonly string[]Size=(Environment.GetEnvironmentVariable("MOTION_PROBE_SIZE")??string.Empty).Split('x');
    public void Update(ref AppHost App){
        if(Size is [var Width,var Height]){App.Width=int.Parse(Width,CultureInfo.InvariantCulture);App.Height=int.Parse(Height,CultureInfo.InvariantCulture);}
    }
}
/// <summary>読めなかった素材を知らせ、絵を測らせない。</summary>
internal struct ProbeDiagnostics:ISystem{
    public void Update(in Camera Camera,SurfaceTextures Textures){
        if(Textures.Diagnostics.Count>0){throw new InvalidOperationException(string.Join("\n",Textures.Diagnostics));}
    }
}
