using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Lighting;
using CSharpGameEngine.Runtime.Windows;
namespace EmissiveLightProbe;
/// <summary>
/// 環境変数 <c>EMISSIVE_PROBE</c> で場面を選ぶ。無ければ <c>panel</c>。どの場面も、画面の中央が床の原点になる。
/// <list type="bullet">
/// <item><c>panel</c>：40 m 四方の床の上に、下面が高さ 1.9 m の 1×0.2×1 m の光る箱（1000 cd/m²）。<c>panel-seen</c> は、箱も画面に入れる。</item>
/// <item><c>panel-direct</c>：同じ箱で、プローブの範囲を遠くへ外す。品質が low なら、間接光が無くなる。</item>
/// <item><c>lamp</c>：箱の代わりに、床の原点で同じ 253.7 lx になる点光源。</item>
/// <item><c>animated</c>：明るさを途中で変えられる箱（<see cref="MeshEmissive"/>）。長方形の明かりを作らない。</item>
/// <item><c>cluster</c>：10 cm 四方の光る板を 20 cm おきに 100 枚。画面の区画ごとの上限を超える。</item>
/// <item><c>far</c>：下面が高さ 25 m の 4×0.2×4 m の光る箱（1 万 cd/m²）。長方形の明かりが届く 20 m より遠い。</item>
/// <item><c>wall</c>：床に立つ 1×1×0.2 m の光る箱。手前の面が原点の 0.5 m 先にあり、画面に映る。<c>wall-direct</c> は、プローブの範囲を外した版。</item>
/// <item><c>room</c>：内側が 4 m 四方で、反射率 0.5 の閉じた部屋に、<c>panel</c> と同じ箱。</item>
/// <item><c>mirror</c>：鏡の床に、暗い光る箱（50 cd/m²）を映す。</item>
/// <item><c>dark</c>：光る物を置かず、点光源だけの部屋。</item>
/// </list>
/// </summary>
internal static class ProbeMode {
    internal static readonly string Name=Environment.GetEnvironmentVariable("EMISSIVE_PROBE")??"panel";
    internal static bool Room=>Name is "room" or "dark";
}
/// <summary>床と光る物を置く場所。</summary>
public struct ProbeStage {
    public bool Placed;
}
public struct ProbeLamp {
}
public struct ProbeVolume {
    public bool Placed;
}
public struct ProbeCamera {
}
internal struct ProbeStageSystem:ISystem {
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material){}
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material,ref MeshEmissive Emissive){}
    public void Update(ref ProbeStage Stage,ref State State){
        if(Stage.Placed){ return; }
        Stage.Placed=true;
        var Gray=new PrimitiveMaterial { ColorR=0.5f,ColorG=0.5f,ColorB=0.5f,Roughness=1f };
        var Floor=Gray;
        if(ProbeMode.Name=="mirror"){ Floor=new PrimitiveMaterial { ColorR=0.9f,ColorG=0.9f,ColorB=0.9f,Roughness=0f,Metallic=1f }; }
        if(ProbeMode.Room){
            Box(0,-250,0,5000,500,5000,Floor,ref State);
            Box(0,4250,0,5000,500,5000,Gray,ref State);
            Box(-2250,2000,0,500,4000,5000,Gray,ref State);
            Box(2250,2000,0,500,4000,5000,Gray,ref State);
            Box(0,2000,-2250,4000,4000,500,Gray,ref State);
            Box(0,2000,2250,4000,4000,500,Gray,ref State);
        } else {
            Box(0,-250,0,40_000,500,40_000,Floor,ref State);
        }
        switch(ProbeMode.Name){
            case "panel" or "panel-seen" or "panel-direct" or "room":
                Box(0,2000,0,1000,200,1000,Glowing(1000f),ref State);
                break;
            case "animated":
                State.World.CreateDeferred(Placement(0,2000,0,1000,200,1000),new PrimitiveMesh { Type=PrimitiveType.Box },Glowing(1000f),new MeshEmissive());
                break;
            case "cluster":
                for(var Index=0;Index<100;Index++){ Box(Index%10*200-900,1910,Index/10*200-900,100,20,100,Glowing(1000f),ref State); }
                break;
            case "far":
                Box(0,25_100,0,4000,200,4000,Glowing(10_000f),ref State);
                break;
            case "wall" or "wall-direct":
                Box(0,500,600,1000,1000,200,Glowing(1000f),ref State);
                break;
            case "mirror":
                Box(0,2000,2000,1000,200,1000,Glowing(50f),ref State);
                break;
        }
    }
    private static PrimitiveMaterial Glowing(float Nits)=>new(){ ColorR=0f,ColorG=0f,ColorB=0f,Roughness=1f,EmissiveR=Nits,EmissiveG=Nits,EmissiveB=Nits };
    /// <summary>中心と大きさを mm で渡す。</summary>
    private static void Box(long R,long U,long F,long Width,long Height,long Depth,in PrimitiveMaterial Material,ref State State)=>
        State.World.CreateDeferred(Placement(R,U,F,Width,Height,Depth),new PrimitiveMesh { Type=PrimitiveType.Box },Material);
    private static Transform Placement(long R,long U,long F,long Width,long Height,long Depth)=>new(){
        Position=Millimeters(R,U,F),
        Rotation=LogicalQuaternion.Identity,
        Scale=Millimeters(Width,Height,Depth),
    };
    private static Logical.Vector3 Millimeters(long R,long U,long F)=>new(Meters(R),Meters(U),Meters(F));
    private static LogicalScalar Meters(long Value)=>LogicalScalar.FromInt64(Value)/LogicalScalar.FromInt64(1000);
}
internal struct ProbeLampSystem:ISystem {
    public void Update(ref LightVisibility Visibility,in ProbeLamp Lamp)=>Visibility.Visible=ProbeMode.Name is "lamp" or "dark";
}
internal struct ProbeVolumeSystem:ISystem {
    public void Update(ref Transform Transform,ref ProbeVolume Volume){
        if(!Volume.Placed&&ProbeMode.Name is "panel-direct" or "wall-direct"){ Transform.Position+=Logical.Vector3.UnitR*LogicalScalar.FromInt64(1000); }
        Volume.Placed=true;
    }
}
internal struct ProbeCameraSystem:ISystem {
    /// <summary>箱も画面に入れるときは、4 m 手前、高さ 1.2 m から、床の原点を見る（下へ 16.7 度）。</summary>
    public void Update(ref Transform Transform,in ProbeCamera Camera){
        if(ProbeMode.Name!="panel-seen"){ return; }
        Transform.Position=new Logical.Vector3(LogicalScalar.Zero,LogicalScalar.FromInt64(12)/LogicalScalar.FromInt64(10),LogicalScalar.FromInt64(-4));
        Transform.Rotation=LogicalQuaternion.FromEulerRuf(Logical.Vector3.UnitR*(LogicalScalar.FromInt64(2915)/LogicalScalar.FromInt64(10_000)));
    }
}
