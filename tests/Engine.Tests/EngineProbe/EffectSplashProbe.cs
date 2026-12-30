using System.Text.Json.Nodes;
using static AIGameEngine.EngineProbe.EffectVolumeProbe;

namespace AIGameEngine.EngineProbe;

/// <summary>粒と格子で計算する水の絵を、Windows 版と Web 版で比べる。GPU の時間も測る。動かすのは tests/EffectSplashProbe。</summary>
internal static class EffectSplashProbe{
    private const string Game="EffectSplashProbe";
    private const int Width=960,Height=540;
    private const int Frames=100,Ticks=1;
    private const int CostFrames=40,TimedFrames=20;

    internal static JsonObject Pictures()=>InFolder(static Folder=>{
        var Names=new[]{"none","pool stop","pool pour stop","pool pour stop far"};
        var Pictures=Names.AsParallel().WithDegreeOfParallelism(Math.Clamp(Environment.ProcessorCount/2,1,4))
            .Select(Name=>(Name,Picture:GameRun.Start(Folder,Game,Frames,Ticks,("EFFECT_SPLASH",Name)).Picture())).ToDictionary(static Item=>Item.Name,static Item=>Item.Picture);
        var Web=WebGameRun.Take(Path.Combine(GameRun.Root(),"tests",Game,"bin","web","wwwroot"),Width,Height);
        var Poured=Pictures["pool pour stop"];
        var (Left,Right)=(Water(Poured),Water(Web));
        return new(){
            ["emptyPixels"]=Water(Pictures["none"]).Count,
            ["waterPixels"]=Left.Count,
            ["pourPixels"]=Weigh(Poured,(X,Y)=>Convert.ToInt32(IsWater(Poured,X,Y)&&!IsWater(Pictures["pool stop"],X,Y))).Count,
            ["farChangedPixels"]=Changed(Pictures["pool pour stop far"],Poured),
            ["webPercentOfWindows"]=Round(100.0*Right.Count/Math.Max(Left.Count,1)),
            // どちらか片方だけが水の画素。
            ["webApartPercent"]=Round(100.0*Weigh(Poured,(X,Y)=>Convert.ToInt32(IsWater(Poured,X,Y)!=IsWater(Web,X,Y))).Count/Math.Max(Left.Count,1))
        };
    });

    /// <summary>水のない場面との、GPU の時間の差。順番の影響が出ないように交互に 3 回ずつ測り、いちばん短い時間を使う。</summary>
    internal static JsonObject Cost()=>InFolder(static Folder=>{
        var Times=new Dictionary<string,List<double>>();
        var Adapter=string.Empty;
        foreach(var Mode in new[]{"none","pool pour","pool pour","none","none","pool pour"}){
            var Run=GameRun.Start(Folder,Game,CostFrames,1,("EFFECT_SPLASH",Mode));
            Adapter=(string)Run.Report["graphicsAdapter"]!;
            if(!Times.TryGetValue(Mode,out var Kept)){Times[Mode]=Kept=[];}
            Kept.Add(Run.GpuMilliseconds(TimedFrames));
        }
        return new(){
            ["graphicsAdapter"]=Adapter,
            ["emptyGpuMilliseconds"]=Round(Times["none"].Min()),
            ["waterGpuMilliseconds"]=Round(Times["pool pour"].Min()-Times["none"].Min())
        };
    });

    // 床は赤みが強く、水だけが青い。Web 版は全体が暗いので、明るさでは見分けない。
    private static bool IsWater(PngImage Image,int X,int Y){
        var (R,_,B)=Image.At(X,Y);
        return B>R;
    }
    private static (int Count,double X,double Y) Water(PngImage Image)=>Weigh(Image,(X,Y)=>Convert.ToInt32(IsWater(Image,X,Y)));
}
