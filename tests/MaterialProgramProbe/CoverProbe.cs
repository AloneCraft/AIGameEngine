using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Lighting;
using CSharpGameEngine.Runtime.Windows;
namespace MaterialProgramProbe;
/// <summary>
/// MATERIAL_PROBE が cover か cover-focus のとき、画面全体に掛ける材質を 2 つの後処理の箱に書く。
/// 優先度の高い箱に、焦点のぼけの前に掛ける材質を書くので、箱の順ではなく、掛ける時の順になることも分かる。
/// near のときは、近くの面までの距離を読む材質を掛ける。
/// </summary>
internal struct CoverProbe:ISystem {
    private bool Placed;
    public void Spawn(ref Transform Transform,ref PostProcessVolume Volume){}
    public void Spawn(ref GlobalDistanceField Field){}
    public void Update(in Camera Camera,ref State State){
        if(this.Placed){ return; }
        if(ProbeLook.Mode=="near"){
            this.Placed=true;
            State.World.CreateDeferred(new GlobalDistanceField());
            State.World.CreateDeferred(new Transform(),new PostProcessVolume{ Priority=1f,Materials="Assets/Near.json" });
            return;
        }
        if(!ProbeLook.Mode.StartsWith("cover",StringComparison.Ordinal)){ return; }
        this.Placed=true;
        var Focus=0f;
        if(ProbeLook.Mode=="cover-focus"){ Focus=5f; }
        // 既定の 1 と 5 を半分ずつ混ぜるので、3 になる。
        State.World.CreateDeferred(new Transform(),new PostProcessVolume{ Priority=1f,FocusDistanceMeters=Focus,Materials="Assets/Check.json?Want=3" });
        State.World.CreateDeferred(new Transform(),new PostProcessVolume{ Priority=2f,FocusDistanceMeters=Focus,BlendWeight=0.5f,Materials="Assets/Fill.json?Level=5" });
    }
}
