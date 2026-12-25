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
/// <summary>材質の計算で描いた画像を見せる物。MATERIAL_PROBE が canvas のときだけ見せる。</summary>
public struct OnCanvas;
/// <summary>2 枚の画像を入れ替えながら、前の画像に足した物を次の画像へ描く。材質も、毎回新しいほうへ替える。</summary>
internal struct ProbeCanvas:ISystem {
    private const int Size=32;
    private int Steps;
    public void Update(in OnCanvas Tag,ref MeshVisibility Visibility,ref SurfaceMaterial Surface,EngineHost Host){
        if(ProbeLook.Mode!="canvas"){
            Visibility.VisibleToCamera=Visibility.CastsShadow=false;
            return;
        }
        if(this.Steps==0){
            Host.Canvases.Clear("one",Size,Size,default);
            Host.Canvases.Clear("two",Size,Size,default);
        }
        this.Steps++;
        var (Before,Now)=this.Steps%2==0?("one","two"):("two","one");
        Host.Canvases.Draw(Now,Size,Size,"Assets/CanvasStep.json?Before=capture:"+Before);
        Host.Canvases.Draw(Now,Size,Size,"Assets/CanvasDot.json?Strength=0.25",new CanvasArea{ Right=new(0.5f,0f),Down=new(0f,0.5f) });
        Surface.ProgramValues=$"Picture=capture:{Now};Steps={this.Steps}";
    }
}
/// <summary>読めなかった素材を、試験の側へ知らせる。</summary>
internal struct ProbeDiagnostics:ISystem {
    private int Shown;
    public void Update(in Camera Camera,SurfaceTextures Textures){
        for(;this.Shown<Textures.Diagnostics.Count;this.Shown++){ Console.WriteLine("PROBE "+Textures.Diagnostics[this.Shown]); }
    }
}
