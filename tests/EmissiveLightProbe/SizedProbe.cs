using System.Globalization;
using AIGameEngine.Entities;
using AIGameEngine.Runtime.Lighting;
using AIGameEngine.Runtime.Windows;
namespace EmissiveLightProbe;
/// <summary>
/// <c>EMISSIVE_PROBE=sized-幅-高さ-厚さ[-点の持ち上げ[-点の間隔]]</c>（mm）：間接光だけで数える光る箱（1000 cd/m²）を 1 つ、下面をその高さに置く。箱は明るさを途中で変えられるので、長方形の明かりにならない。
/// 点の持ち上げを書くと、プローブの範囲をその分だけ上げる（書かなければ、一番下の点は床の 1 cm 下）。点の間隔を書かなければ、場面の値を使う。
/// <c>EMISSIVE_PROBE=shaft-幅-高さ</c>：縦に長い、反射しない筒（内側が 1 m 四方）の上に、光る板でふたをする。光線が筒の壁をかすめて長く進む。
/// <c>EMISSIVE_PROBE=sealed-厚さ</c>：明るい外から、光る物の無い閉じた部屋（壁の厚さは指定した mm）を隔てる。床に光が届けば、壁の光漏れ。
/// </summary>
internal struct SizedProbeSystem:ISystem{
    private static bool Placed;
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material){}
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material,ref MeshEmissive Emissive){}
    public void Update(ref ProbeStage Stage,ref State State){
        if(Placed||ProbeMode.Name.Split('-') is not [var Kind,..var Numbers]||Kind is not("sized" or "shaft" or "sealed")){return;}
        Placed=true;
        var Size=Array.ConvertAll(Numbers,static Item=>long.Parse(Item,CultureInfo.InvariantCulture));
        var Black=new PrimitiveMaterial{ColorR=0f,ColorG=0f,ColorB=0f,Roughness=1f};
        switch(Kind){
            case "sized":
                Light(0,Size[1]+Size[2]/2,0,Size[0],Size[2],Size[0],ref State);
                break;
            case "shaft":
                foreach(var Side in new[]{-1,1}){
                    Box(Side*(Size[0]+500)/2,Size[1]/2,0,500,Size[1],Size[0]+1000,Black,ref State);
                    Box(0,Size[1]/2,Side*(Size[0]+500)/2,Size[0],Size[1],500,Black,ref State);
                }
                Light(0,Size[1]+100,0,Size[0]+1000,200,Size[0]+1000,ref State);
                break;
            case "sealed":
                var (Half,Wall)=(2000+Size[0]/2,Size[0]);
                foreach(var Side in new[]{-1,1}){
                    Box(Side*Half,1500,0,Wall,3000,4000+2*Wall,Black,ref State);
                    Box(0,1500,Side*Half,4000,3000,Wall,Black,ref State);
                    Light(Side*(2500+Wall),1500,0,200,3000,4000,ref State);
                    Light(0,1500,Side*(2500+Wall),4000,3000,200,ref State);
                }
                Box(0,3000+Wall/2,0,4000+2*Wall,Wall,4000+2*Wall,Black,ref State);
                Light(0,3500+Wall,0,4000,200,4000,ref State);
                break;
        }
    }
    private static void Light(long R,long U,long F,long Width,long Height,long Depth,ref State State)=>
        State.World.CreateDeferred(Placement(R,U,F,Width,Height,Depth),new PrimitiveMesh{Type=PrimitiveType.Box},new PrimitiveMaterial{ColorR=0f,ColorG=0f,ColorB=0f,Roughness=1f,EmissiveR=1000f,EmissiveG=1000f,EmissiveB=1000f},new MeshEmissive());
    private static void Box(long R,long U,long F,long Width,long Height,long Depth,in PrimitiveMaterial Material,ref State State)=>
        State.World.CreateDeferred(Placement(R,U,F,Width,Height,Depth),new PrimitiveMesh{Type=PrimitiveType.Box},Material);
    private static Transform Placement(long R,long U,long F,long Width,long Height,long Depth)=>new(){
        Position=Millimeters(R,U,F),
        Rotation=LogicalQuaternion.Identity,
        Scale=Millimeters(Width,Height,Depth),
    };
    private static Logical.Vector3 Millimeters(long R,long U,long F)=>new(Meters(R),Meters(U),Meters(F));
    private static LogicalScalar Meters(long Value)=>LogicalScalar.FromInt64(Value)/LogicalScalar.FromInt64(1000);
}
internal struct SizedProbeVolumeSystem:ISystem{
    private static bool Moved;
    public void Update(ref Transform Transform,ref GlobalIlluminationVolume Volume){
        if(Moved||ProbeMode.Name.Split('-') is not ["sized",_,_,_,var Up,..var Rest]){return;}
        Moved=true;
        Transform.Position+=Logical.Vector3.UnitU*(LogicalScalar.FromInt64(long.Parse(Up,CultureInfo.InvariantCulture))/LogicalScalar.FromInt64(1000));
        if(Rest is [var Spacing]){
            Volume.ProbeSpacingMeters=int.Parse(Spacing,CultureInfo.InvariantCulture)/1000f;
            Volume.ProbesPerFrame=64;
        }
    }
}
internal struct SizedProbeCameraSystem:ISystem{
    /// <summary>筒の中では、床の原点を真上から見下ろす。</summary>
    public void Update(ref Transform Transform,in ProbeCamera Camera){
        if(!ProbeMode.Name.StartsWith("shaft-",StringComparison.Ordinal)){return;}
        Transform.Position=new Logical.Vector3(LogicalScalar.Zero,LogicalScalar.FromInt64(15)/LogicalScalar.FromInt64(10),LogicalScalar.Zero);
        Transform.Rotation=LogicalQuaternion.FromEulerRuf(Logical.Vector3.UnitR*(LogicalScalar.FromInt64(15_708)/LogicalScalar.FromInt64(10_000)));
    }
}
internal struct SizedProbeVolumeSettingsSystem:ISystem{
    /// <summary>EMISSIVE_PROBE_STOPS：露出を上げる段数。暗い床は、表示用の 256 段階では 1 段階が 10% を超えるので、明るく写して細かく読む。</summary>
    private static readonly float Stops=float.Parse(Environment.GetEnvironmentVariable("EMISSIVE_PROBE_STOPS")??"0",CultureInfo.InvariantCulture);
    /// <summary>筒の中では、角の暗がりを切る。光線が届いた量だけを測るため。</summary>
    public void Update(ref PostProcessVolume Volume){
        Volume.ExposureCompensation=Stops;
        if(ProbeMode.Name.StartsWith("shaft-",StringComparison.Ordinal)){Volume.AmbientOcclusionIntensity=0f;}
    }
}
