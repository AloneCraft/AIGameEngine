using System.Text.Json.Nodes;
using static AIGameEngine.EngineProbe.EffectVolumeProbe;

namespace AIGameEngine.EngineProbe;

/// <summary>シーケンサーで流した効果を、途中で戻して流し直した絵と、続けて流した絵を比べる。動かすのは tests/EffectSequenceProbe。</summary>
internal static class EffectSequenceProbe{
    private const string Game="EffectSequenceProbe";
    private const int Width=960,Height=540;
    /// <summary>いちばん長い流し方が終わり、絵が落ち着くまで。</summary>
    private const int Frames=170,Ticks=1;

    internal static JsonObject Pictures()=>InFolder(static Folder=>{
        var Names=new[]{"","+30","+60","+90 =30","+90 =30 +60"};
        var Pictures=Names.AsParallel().WithDegreeOfParallelism(Math.Clamp(Environment.ProcessorCount/2,1,4))
            .Select(Name=>(Name,Picture:GameRun.Start(Folder,Game,Frames,Ticks,("EFFECT_SEQUENCE",Name)).Picture())).ToDictionary(static Item=>Item.Name,static Item=>Item.Picture);
        var Web=WebGameRun.Take(Path.Combine(GameRun.Root(),"tests",Game,"bin","web","wwwroot"),Width,Height);
        var Straight=Pictures["+60"];
        var (Left,Right)=(Sparks(Straight),Sparks(Web));
        return new(){
            ["effectPixels"]=Changed(Straight,Pictures[""]),
            ["movedPixels"]=Changed(Straight,Pictures["+30"]),
            ["backChangedPixels"]=Changed(Pictures["+90 =30"],Pictures["+30"]),
            ["againChangedPixels"]=Changed(Pictures["+90 =30 +60"],Straight),
            ["sparkPixels"]=Left.Count,
            ["webPercentOfWindows"]=Round(100.0*Right.Count/Math.Max(Left.Count,1)),
            ["webCenterApartPixels"]=Round(Math.Sqrt(Math.Pow(Left.X-Right.X,2)+Math.Pow(Left.Y-Right.Y,2)))
        };
    });

    // 床と煙は灰色、空は青、炎はだいだいで、火花だけが緑になる。
    private static (int Count,double X,double Y) Sparks(PngImage Image)=>Weigh(Image,(X,Y)=>{
        var (R,G,B)=Image.At(X,Y);
        // 画面全体の明るさは Windows 版と Web 版で違うので、色の割合で見分ける。
        return Convert.ToInt32(G>30&&G>R*1.4&&G>B*1.4);
    });
}
