using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;
namespace MaterialProgramProbe;
/// <summary>MATERIAL_PROBE が screen のとき、左が黒、右が白の画面の上に、後ろをぼかす箱と、画面の写しを読む材質を並べる。位置は 1920×1080 の画面の点。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsBefore(typeof(ScreenUiSubmit))]
internal struct ScreenProbe:ISystem {
    /// <summary>黒と白の境目と、ぼかしの標準偏差。tests/EngineProbe/ScreenBackdropProbe.cs と同じ値。</summary>
    private const float Edge=960f,Blur=60f;
    private const string Show="Assets/ScreenShow.json?Picture=capture:";
    public void Update(in Camera Camera,ScreenUi Ui){
        if(ProbeLook.Mode!="screen"){ return; }
        static ScreenImage Box(float X,float Y,float Width,float Height,int Layer,float R=1f,float G=1f,float B=1f)=>
            new(){ OffsetX=X,OffsetY=Y,Width=Width,Height=Height,Layer=Layer,ColorR=R,ColorG=G,ColorB=B };
        Ui.Add(Box(0f,0f,1920f,1080f,0,0f,0f,0f));
        Ui.Add(Box(Edge,0f,Edge,1080f,0));
        // ぼかした箱の上に、ぼけない赤い箱を置く。
        Ui.Add(Box(480f,0f,960f,300f,1) with{ BackdropBlur=Blur });
        Ui.Add(Box(500f,20f,60f,60f,2,1f,0f,0f));
        // 写した後に置いた青い箱は、写しに入らない。緑の箱は入る。
        Ui.Add(Box(200f,400f,200f,200f,2,0f,1f,0f));
        Ui.Add(new ScreenSnapshot{ Name="写し",Layer=3 });
        Ui.Add(Box(600f,400f,200f,200f,3,0f,0f,1f));
        Ui.Add(Box(100f,380f,1000f,240f,4) with{ Material=Show+"写し;Invert=1" });
        // 材質の結果に、部品の色と濃さを掛ける。黒の写しを逆にするので、材質の結果は白。
        Ui.Add(Box(100f,700f,200f,100f,4,1f,0.5f,0f) with{ Material=Show+"写し;Invert=1",ColorA=0.5f });
        Ui.Add(new ScreenSnapshot{ Name="ぼけ",Blur=Blur,Layer=5 });
        Ui.Add(Box(480f,860f,960f,200f,6) with{ Material=Show+"ぼけ" });
    }
}
internal struct ScreenProbeDiagnostics:ISystem {
    private int Shown;
    public void Update(in Camera Camera,ScreenUi Ui){
        for(;this.Shown<Ui.Diagnostics.Count;this.Shown++){ Console.WriteLine("PROBE "+Ui.Diagnostics[this.Shown]); }
    }
}
