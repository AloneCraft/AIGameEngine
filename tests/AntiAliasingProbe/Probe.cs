using AIGameEngine.Entities;
using AIGameEngine.Runtime.Lighting;
using AIGameEngine.Runtime.Windows;
namespace AntiAliasingProbe;
/// <summary>
/// 暗い壁の前に、光る細い棒を、向きと太さを変えて並べる。光と影の計算を混ぜず、輪郭だけを測る。
/// 環境変数 <c>AA_PROBE</c> が <c>fxaa</c> か <c>temporal</c> なら、その方式で輪郭をならし、ほかの値ならならさない。<c>AA_PROBE_SIZE</c>（<c>幅x高さ</c>）で窓の大きさを変える。
/// </summary>
internal static class ProbeMode{
    internal static readonly AntiAliasingMethod Method=Read();
    private static AntiAliasingMethod Read(){
        switch(Environment.GetEnvironmentVariable("AA_PROBE")){
            case "fxaa":return AntiAliasingMethod.Fxaa;
            case "temporal":return AntiAliasingMethod.Temporal;
            default:return AntiAliasingMethod.None;
        }
    }
}
/// <summary>棒を置く場所。</summary>
public struct ProbeStage{
    public bool Placed;
}
public struct ProbeCamera{
}
internal struct ProbeStageSystem:ISystem{
    private const int Bars=14;
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material){}
    public void Update(ref ProbeStage Stage,ref State State){
        if(Stage.Placed){return;}
        Stage.Placed=true;
        Box(0,0,6000,40_000,40_000,100,0,new PrimitiveMaterial{ColorR=0f,ColorG=0f,ColorB=0f,Roughness=1f},ref State);
        for(var Index=0;Index<Bars;Index++){
            // 水平と垂直に近い向きほど階段が長くなるので、浅い傾きを混ぜる。
            var Level=20f+Index*4f;
            var Bright=new PrimitiveMaterial{ColorR=0f,ColorG=0f,ColorB=0f,Roughness=1f,EmissiveR=Level,EmissiveG=Level,EmissiveB=Level};
            Box(-1500+Index*230,0,3000,8+Index*4,2400,8,Index*13+2,Bright,ref State);
            Box(0,-900+Index*130,3200,3600,6+Index%4*6,6,Index*3-20,Bright,ref State);
        }
    }
    /// <summary>中心と大きさを mm、傾きを度で渡す。</summary>
    private static void Box(long R,long U,long F,long Width,long Height,long Depth,long Degrees,in PrimitiveMaterial Material,ref State State)=>
        State.World.CreateDeferred(new Transform{
            Position=Millimeters(R,U,F),
            Rotation=LogicalQuaternion.FromEulerRuf(Logical.Vector3.UnitF*(LogicalScalar.FromInt64(Degrees*314159)/LogicalScalar.FromInt64(18_000_000))),
            Scale=Millimeters(Width,Height,Depth),
        },new PrimitiveMesh{Type=PrimitiveType.Box},Material);
    private static Logical.Vector3 Millimeters(long R,long U,long F)=>new(Meters(R),Meters(U),Meters(F));
    private static LogicalScalar Meters(long Value)=>LogicalScalar.FromInt64(Value)/LogicalScalar.FromInt64(1000);
}
internal struct ProbeSettingsSystem:ISystem{
    public void Update(ref PostProcessVolume Post,in ProbeCamera Camera){
        Post.AntiAliasing=ProbeMode.Method;
    }
}
/// <summary>窓を作る前に、<c>AA_PROBE_SIZE</c> の大きさにする。</summary>
internal struct ProbeWindowSystem:ISystem{
    private static readonly string[]Size=(Environment.GetEnvironmentVariable("AA_PROBE_SIZE")??string.Empty).Split('x');
    public void Update(ref AppHost App){
        if(Size is [var Width,var Height]){App.Width=int.Parse(Width);App.Height=int.Parse(Height);}
    }
}
