using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;
namespace MaterialProgramProbe;
/// <summary>同じ見た目を、部品の値だけでも作れる物。環境変数 MATERIAL_PROBE が plain なら、計算を外して部品の値で描く。</summary>
public struct Compared;
/// <summary>計算でしか作れない物。MATERIAL_PROBE が all のときだけ見せる。</summary>
public struct OnlyWithPrograms;
internal struct ProbeLook:ISystem {
    internal static readonly string Mode=Environment.GetEnvironmentVariable("MATERIAL_PROBE")??"all";
    public void Update(in Compared Tag,ref SurfaceMaterial Surface){
        if(Mode=="plain"){ Surface.Program=""; }
    }
    public void Update(in OnlyWithPrograms Tag,ref MeshVisibility Visibility){
        if(Mode!="all"){ Visibility.VisibleToCamera=Visibility.CastsShadow=false; }
    }
}
/// <summary>読めなかった素材を、試験の側へ知らせる。</summary>
internal struct ProbeDiagnostics:ISystem {
    private int Shown;
    public void Update(in Camera Camera,SurfaceTextures Textures){
        for(;this.Shown<Textures.Diagnostics.Count;this.Shown++){ Console.WriteLine("PROBE "+Textures.Diagnostics[this.Shown]); }
    }
}
