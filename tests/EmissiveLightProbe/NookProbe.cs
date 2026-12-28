using System.Globalization;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Lighting;
using CSharpGameEngine.Runtime.Windows;
namespace EmissiveLightProbe;
/// <summary>
/// <c>EMISSIVE_PROBE=nook-幅-深さ-強さ</c>（mm、mm、%）：一面の光る天井（20 m 四方、100 cd/m²、間接光だけで数える）の下に、反射しない箱を 2 つ並べ、床の原点を幅と深さの溝の底にする。
/// 強さは <see cref="PostProcessVolume.LumenAmbientOcclusionIntensity"/>。幅 0 なら箱を置かず、開けた床になる。
/// <c>nook</c> を <c>shine</c> に替えると、溝の底に鏡の板を敷く。
/// </summary>
internal struct NookProbeSystem:ISystem {
    private static bool Placed;
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material){}
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material,ref MeshEmissive Emissive){}
    public void Update(ref ProbeStage Stage,ref State State){
        if(Placed||ProbeMode.Name.Split('-') is not ["nook" or "shine",var Wide,var Deep,_]){ return; }
        Placed=true;
        var Black=new PrimitiveMaterial { ColorR=0f,ColorG=0f,ColorB=0f,Roughness=1f };
        var (Width,Height)=(Number(Wide),Number(Deep));
        if(Width>0){
            foreach(var Side in new[]{ -1,1 }){
                State.World.CreateDeferred(Placement(Side*(Width/2+150),Height/2,300,Height,1200),new PrimitiveMesh { Type=PrimitiveType.Box },Black);
            }
        }
        if(ProbeMode.Name.StartsWith("shine",StringComparison.Ordinal)){
            State.World.CreateDeferred(Placement(0,1,Width,2,1200),new PrimitiveMesh { Type=PrimitiveType.Box },new PrimitiveMaterial { ColorR=0.9f,ColorG=0.9f,ColorB=0.9f,Roughness=0f,Metallic=1f });
        }
        State.World.CreateDeferred(Placement(0,2000,20_000,200,20_000),new PrimitiveMesh { Type=PrimitiveType.Box },new PrimitiveMaterial { ColorR=0f,ColorG=0f,ColorB=0f,Roughness=1f,EmissiveR=100f,EmissiveG=100f,EmissiveB=100f },new MeshEmissive());
    }
    private static Transform Placement(long R,long U,long Width,long Height,long Depth)=>new(){
        Position=new(Meters(R),Meters(U),LogicalScalar.Zero),
        Rotation=LogicalQuaternion.Identity,
        Scale=new(Meters(Width),Meters(Height),Meters(Depth)),
    };
    private static long Number(string Text)=>long.Parse(Text,CultureInfo.InvariantCulture);
    private static LogicalScalar Meters(long Value)=>LogicalScalar.FromInt64(Value)/LogicalScalar.FromInt64(1000);
}
internal struct NookProbeVolumeSystem:ISystem {
    public void Update(ref PostProcessVolume Volume){
        if(ProbeMode.Name.Split('-') is not ["nook" or "shine",_,_,var Strength]){ return; }
        // 画面全体の昔の遮りは切り、近くの遮りだけを測る。
        Volume.AmbientOcclusionIntensity=0f;
        Volume.LumenAmbientOcclusionIntensity=int.Parse(Strength,CultureInfo.InvariantCulture)/100f;
    }
}
