using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>同じ C# の効果を、Windows 版と Web 版で動かし、粒の出ている場所と広さを比べる。動かすのは tests/EffectPortableProbe。</summary>
internal static class EffectPortableProbe{
    private const string Game="EffectPortableProbe";
    private const int Width=960,Height=540;
    /// <summary>散らばった粒が、床に落ちて止まるまで。</summary>
    private const int Frames=60,Ticks=4;

    internal static JsonObject Pictures(){
        var Folder=Directory.CreateTempSubdirectory("effect-portable-").FullName;
        try{
            var Windows=Task.Run(()=>GameRun.Start(Folder,Game,Frames,Ticks).Picture());
            var Web=WebGameRun.Take(Path.Combine(GameRun.Root(),"tests",Game,"bin","web","wwwroot"),Width,Height);
            var Result=new JsonObject();
            // 画面全体の明るさは環境で違う。同じ絵の中の床と空を物差しにして粒の画素を選び、広さと真ん中を比べる。
            Compare(Result,"beacon",Windows.Result,Web,static (Image,X,Y)=>Tinted(Image.At(X,Y).R,Math.Max(Image.At(X,Y).G,Image.At(X,Y).B),Image));
            Compare(Result,"embers",Windows.Result,Web,static (Image,X,Y)=>Tinted(Image.At(X,Y).G,Math.Max(Image.At(X,Y).R,Image.At(X,Y).B),Image));
            // 煙は、空を暗く隠す。
            Compare(Result,"veil",Windows.Result,Web,static (Image,X,Y)=>X<VeilRight&&Y<SkyBottom&&Light(Image,X,Y)<0.7*Light(Image,SkyX,SkyY));
            return Result;
        }finally{
            Directory.Delete(Folder,true);
        }
    }
    // 粒がかからない床と空の場所。煙は、画面の左の、地平線より上にある。
    private const int FloorX=300,FloorY=520,SkyX=700,SkyY=40,VeilRight=400,SkyBottom=290;
    private static int Light(PngImage Image,int X,int Y)=>Image.At(X,Y).R+Image.At(X,Y).G+Image.At(X,Y).B;
    /// <summary>色が付いていて、床より明るいか。</summary>
    private static bool Tinted(int Strong,int Weak,PngImage Image)=>Strong>1.6*Weak&&Strong>1.2*Light(Image,FloorX,FloorY)/3;
    private static void Compare(JsonObject Result,string Name,PngImage Windows,PngImage Web,Func<PngImage,int,int,bool> IsPart){
        var (Left,Right)=(Find(Windows,IsPart),Find(Web,IsPart));
        Result[Name+"WindowsPixels"]=Left.Count;
        Result[Name+"WebPixels"]=Right.Count;
        Result[Name+"WebPercentOfWindows"]=Math.Round(100.0*Right.Count/Math.Max(Left.Count,1),1);
        Result[Name+"CenterApartPixels"]=Math.Round(Math.Sqrt((Left.X-Right.X)*(Left.X-Right.X)+(Left.Y-Right.Y)*(Left.Y-Right.Y)),2);
    }
    private static (int Count,double X,double Y) Find(PngImage Image,Func<PngImage,int,int,bool> IsPart){
        var Count=0;
        var (X,Y)=(0L,0L);
        for(var Row=0;Row<Image.Height;Row++){
            for(var Column=0;Column<Image.Width;Column++){
                if(!IsPart(Image,Column,Row)){continue;}
                Count++;
                X+=Column;
                Y+=Row;
            }
        }
        return (Count,X/Math.Max(Count,1.0),Y/Math.Max(Count,1.0));
    }
}
