using System.Numerics;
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
/// <summary>材質の計算で描いた画像を見せる物。MATERIAL_PROBE が canvas か selfread か pixels か compute のときだけ見せる。</summary>
public struct OnCanvas;
/// <summary>
/// 2 枚の画像を入れ替えながら、前の画像に足した物を次の画像へ描く。材質も、毎回新しいほうへ替える。
/// 3 枚目は 1 度も塗らずに足し続ける。頼んだ描画をもう 1 度描くと、値が合わなくなる。
/// </summary>
internal struct ProbeCanvas:ISystem {
    private const int Size=32;
    private int Steps;
    /// <summary>CPU で計算した画素を、大きさの違う 2 枚へ毎フレーム書き、2 枚目を見せる。</summary>
    private void Write(ref SurfaceMaterial Surface,EngineHost Host){
        const int Width=13,Height=7;
        this.Steps++;
        Host.Canvases.Write("other",40,3,new Vector4[120]);
        var Pixels=new Vector4[Width*Height];
        for(var Index=0;Index<Pixels.Length;Index++){ Pixels[Index]=new(Index%Width,Index/Width,-0.5f*Index,this.Steps); }
        Host.Canvases.Write("pixels",Width,Height,Pixels);
        Surface.ProgramValues=$"Picture=capture:pixels;Steps={this.Steps};Written=1";
    }
    public void Update(in OnCanvas Tag,ref MeshVisibility Visibility,ref SurfaceMaterial Surface,EngineHost Host){
        if(ProbeLook.Mode=="pixels"){
            this.Write(ref Surface,Host);
            return;
        }
        if(ProbeLook.Mode=="compute"){ return; }
        if(ProbeLook.Mode is not("canvas" or "selfread")){
            Visibility.VisibleToCamera=Visibility.CastsShadow=false;
            return;
        }
        if(this.Steps==0){
            Host.Canvases.Clear("one",Size,Size,new(0f,0f,3f,0f));
            Host.Canvases.Clear("two",Size,Size,new(0f,0f,3f,0f));
        }
        this.Steps++;
        var (Before,Now)=this.Steps%2==0?("one","two"):("two","one");
        Host.Canvases.Draw(Now,Size,Size,"Assets/CanvasStep.json?Before=capture:"+Before);
        Host.Canvases.Draw(Now,Size,Size,"Assets/CanvasDot.json?Strength=0.25",new CanvasArea{ Right=new(0.5f,0f),Down=new(0f,0.5f) });
        Host.Canvases.Draw("sum",Size,Size,"Assets/CanvasDot.json?Strength=0.25");
        // 自分が描く画像を読む材質は断られるので、頼んでも絵は変わらない。
        if(ProbeLook.Mode=="selfread"){ Host.Canvases.Draw(Now,Size,Size,"Assets/CanvasStep.json?Before=capture:"+Now); }
        Surface.ProgramValues=$"Picture=capture:{Now};Sum=capture:sum;Steps={this.Steps}";
    }
}
/// <summary>読めなかった素材を、試験の側へ知らせる。MATERIAL_PROBE_LOG にファイルを書くと、そこへも残す。</summary>
internal struct ProbeDiagnostics:ISystem {
    private static readonly string?LogPath=Environment.GetEnvironmentVariable("MATERIAL_PROBE_LOG");
    private int Shown;
    public void Update(in Camera Camera,SurfaceTextures Textures){
        for(;this.Shown<Textures.Diagnostics.Count;this.Shown++){
            Console.WriteLine("PROBE "+Textures.Diagnostics[this.Shown]);
            if(LogPath is not null){ File.AppendAllText(LogPath,Textures.Diagnostics[this.Shown]+"\n"); }
        }
    }
}
