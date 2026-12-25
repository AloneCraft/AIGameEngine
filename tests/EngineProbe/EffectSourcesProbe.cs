using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>場面の形、風、物の表面、水を読む効果と、帯と形の絵を測る。動かすのは tests/EffectSourcesProbe。</summary>
internal static class EffectSourcesProbe{
    private const string Game="EffectSourcesProbe";
    private const int Width=960,Height=540;
    /// <summary>落ちた破片が、はね終わって止まるまで。</summary>
    private const int Frames=60,Ticks=4;
    // カメラは (0,1.8,-7) から +Z を、縦 45 度で見る。粒は、どれも Z=0 の近くにある。
    private const double EyeHeight=1.8,EyeBack=7.0;
    private static readonly double MetersPerPixel=2.0*EyeBack*Math.Tan(Math.PI/8.0)/Height;
    /// <summary>粒の立方体と、普通の立方体の、内側だけの四角。</summary>
    private static readonly (int Left,int Top,int Right,int Bottom) CubeFront=(530,365,590,408);

    internal static JsonObject Pictures(){
        var Folder=Directory.CreateTempSubdirectory("effect-sources-").FullName;
        try{
            var Names=new[]{ "none","chips shelf aside","chips shelf aside away","chips","rail","block","box","pollen","pollen wind","spray","spray stream","chips shelf rail block","chips shelf rail block far" };
            // 窓の画面を持つので、全部を 1 度には動かさない。
            var Pictures=Names.AsParallel().WithDegreeOfParallelism(Math.Clamp(Environment.ProcessorCount/2,1,4))
                .Select(Name=>(Name,Picture:GameRun.Start(Folder,Game,Frames,Ticks,("EFFECT_SOURCES",Name)).Picture())).ToDictionary(static Item=>Item.Name,static Item=>Item.Picture);
            var Web=WebGameRun.Take(Path.Combine(GameRun.Root(),"tests",Game,"bin","web","wwwroot"),Width,Height);
            var None=Pictures["none"];
            var (All,Shelf,Floor,Rail)=(Pictures["chips shelf rail block"],Find(Pictures["chips shelf aside"],IsChip),Find(Pictures["chips"],IsChip),Find(Pictures["rail"],IsRail));
            var (Calm,Windy)=(Find(Pictures["pollen"],IsPollen),Find(Pictures["pollen wind"],IsPollen));
            var Splash=Changed(Pictures["spray stream"],None);
            var Result=new JsonObject{
                ["shelfChipPixels"]=Shelf.Count,
                ["shelfRestMeters"]=Round(HeightOf(Shelf.Y)),
                ["floorRestMeters"]=Round(HeightOf(Floor.Y)),
                ["awayChangedPixels"]=Changed(Pictures["chips shelf aside away"],Pictures["chips shelf aside"]).Count,
                ["pollenPixels"]=Calm.Count,
                ["windShiftMeters"]=Round((Windy.X-Calm.X)*MetersPerPixel),
                ["dryPixels"]=Changed(Pictures["spray"],None).Count,
                ["splashPixels"]=Splash.Count,
                ["splashCenterMeters"]=Round((Splash.X+0.5-Width/2.0)*MetersPerPixel),
                ["railPixels"]=Rail.Count,
                ["railCenterMeters"]=Round(HeightOf(Rail.Y)),
                ["cubeColorApart"]=Round(Apart(Pictures["block"],Pictures["box"],CubeFront)),
                ["cubeAreaApartPixels"]=Math.Abs(Find(Pictures["block"],IsBlock).Count-Find(Pictures["box"],IsBlock).Count),
                ["cubePixels"]=Find(Pictures["box"],IsBlock).Count,
                ["farChangedPixels"]=Changed(Pictures["chips shelf rail block far"],All).Count
            };
            Compare(Result,"chips",All,Web,IsChip);
            Compare(Result,"rail",All,Web,IsRail);
            Compare(Result,"block",All,Web,IsBlock);
            return Result;
        }finally{
            Directory.Delete(Folder,true);
        }
    }
    private static double Round(double Value)=>Math.Round(Value,3);
    private static double HeightOf(double Row)=>EyeHeight-(Row+0.5-Height/2.0)*MetersPerPixel;

    // 粒の色は、場面のほかの物にない色にしてある。Web 版は全体が暗く、色もうすいので、明るさではなく色の割合で見分ける。
    private static bool IsChip((int R,int G,int B) Color)=>Color.R>20&&Color.R>1.6*Color.G&&Color.R>1.6*Color.B;
    private static bool IsRail((int R,int G,int B) Color)=>Color.G>60&&Color.G>1.25*Color.R&&Color.G>0.82*Color.B;
    private static bool IsBlock((int R,int G,int B) Color)=>Color.B>18&&Color.B>1.4*Color.G&&Color.B<130&&Color.B>2*Color.R;
    private static bool IsPollen((int R,int G,int B) Color)=>Color.R>100&&Color.G>100&&Color.R>1.15*Color.B;

    private static (int Count,double X,double Y) Find(PngImage Image,Func<(int R,int G,int B),bool> IsPart)=>Count(Image,(X,Y)=>IsPart(Image.At(X,Y)));
    private static (int Count,double X,double Y) Changed(PngImage A,PngImage B)=>Count(A,(X,Y)=>A.At(X,Y)!=B.At(X,Y));
    private static (int Count,double X,double Y) Count(PngImage Image,Func<int,int,bool> IsPart){
        var Count=0;
        var (X,Y)=(0L,0L);
        for(var Row=0;Row<Image.Height;Row++){
            for(var Column=0;Column<Image.Width;Column++){
                if(!IsPart(Column,Row)){continue;}
                Count++;
                X+=Column;
                Y+=Row;
            }
        }
        return (Count,X/Math.Max(Count,1.0),Y/Math.Max(Count,1.0));
    }
    private static double Apart(PngImage A,PngImage B,(int Left,int Top,int Right,int Bottom) Area){
        var Sum=0;
        for(var Y=Area.Top;Y<Area.Bottom;Y++){
            for(var X=Area.Left;X<Area.Right;X++){
                var (One,Two)=(A.At(X,Y),B.At(X,Y));
                Sum+=Math.Abs(One.R-Two.R)+Math.Abs(One.G-Two.G)+Math.Abs(One.B-Two.B);
            }
        }
        return Sum/(3.0*(Area.Right-Area.Left)*(Area.Bottom-Area.Top));
    }
    private static void Compare(JsonObject Result,string Name,PngImage Windows,PngImage Web,Func<(int R,int G,int B),bool> IsPart){
        var (Left,Right)=(Find(Windows,IsPart),Find(Web,IsPart));
        Result[Name+"WindowsPixels"]=Left.Count;
        Result[Name+"WebPercentOfWindows"]=Math.Round(100.0*Right.Count/Math.Max(Left.Count,1),1);
        Result[Name+"CenterApartPixels"]=Math.Round(Math.Sqrt((Left.X-Right.X)*(Left.X-Right.X)+(Left.Y-Right.Y)*(Left.Y-Right.Y)),2);
    }
}
