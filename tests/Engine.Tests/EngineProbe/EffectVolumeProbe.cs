using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>立体の格子で計算する煙の絵と GPU の時間を、同じ設定の <c>GasVolume</c> と比べる。動かすのは tests/EffectVolumeProbe。</summary>
internal static class EffectVolumeProbe{
    private const string Game="EffectVolumeProbe";
    private const int Width=960,Height=540;
    /// <summary>GasVolume は 1 フレームに 1 回進むので、新しい煙も 1 フレームに 1 刻みにそろえる。</summary>
    private const int Frames=100,Ticks=1;
    private const int CostFrames=40,TimedFrames=20;

    internal static JsonObject Pictures()=>InFolder(static Folder=>{
        var Names=new[]{"none","old","old weak","smoke","smoke far","smoke shelf","smoke wind","smoke embers","smoke embers stop"};
        // 窓の画面を持つので、全部を 1 度には動かさない。
        var Pictures=Names.AsParallel().WithDegreeOfParallelism(Math.Clamp(Environment.ProcessorCount/2,1,4))
            .Select(Name=>(Name,Picture:GameRun.Start(Folder,Game,Frames,Ticks,("EFFECT_VOLUME",Name)).Picture())).ToDictionary(static Item=>Item.Name,static Item=>Item.Picture);
        var Web=WebGameRun.Take(Path.Combine(GameRun.Root(),"tests",Game,"bin","web","wwwroot"),Width,Height);
        var (None,Old,New)=(Pictures["none"],Pictures["old"],Pictures["smoke"]);
        var (Calm,Windy)=(Middle(New,None),Middle(Pictures["smoke wind"],None));
        var Result=new JsonObject{
            ["smokePixels"]=Middle(New,None).Count,
            // 火の勢いを 1 割弱めた GasVolume との差を 100 とする。
            ["apartPercentOfWeakFire"]=Round(100*Apart(New,Old)/Apart(Pictures["old weak"],Old)),
            ["strengthPercentOfOld"]=Round(100*Apart(New,None)/Apart(Old,None)),
            ["farChangedPixels"]=Changed(Pictures["smoke far"],New),
            ["windShiftPixels"]=Round(Windy.X-Calm.X),
            ["shelfRisePixels"]=Round(Middle(Pictures["smoke shelf"],None).Y-Calm.Y),
            ["emberChangedPixels"]=Changed(Pictures["smoke embers"],New)
        };
        var (Left,Right)=(Flame(Pictures["smoke embers stop"]),Flame(Web));
        Result["flameWindowsPixels"]=Left.Count;
        Result["flameWebPercentOfWindows"]=Round(100.0*Right.Count/Math.Max(Left.Count,1));
        Result["flameCenterApartPixels"]=Round(Math.Sqrt((Left.X-Right.X)*(Left.X-Right.X)+(Left.Y-Right.Y)*(Left.Y-Right.Y)));
        return Result;
    });

    /// <summary>同じ箱を動かして描いたときの、GPU の時間。煙のない場面の時間を引く。順番の影響が出ないように交互に 3 回ずつ測り、いちばん短い時間を使う。</summary>
    internal static JsonObject Cost()=>InFolder(static Folder=>{
        var Times=new Dictionary<string,List<double>>();
        var Adapter=string.Empty;
        foreach(var Mode in new[]{"none","old","smoke","smoke","old","none","none","smoke","old"}){
            var Run=GameRun.Start(Folder,Game,CostFrames,1,("EFFECT_VOLUME",Mode),("EFFECT_VOLUME_CELLS","48"));
            Adapter=(string)Run.Report["graphicsAdapter"]!;
            if(!Times.TryGetValue(Mode,out var Kept)){Times[Mode]=Kept=[];}
            Kept.Add(Run.GpuMilliseconds(TimedFrames));
        }
        var Empty=Times["none"].Min();
        var (Old,New)=(Times["old"].Min()-Empty,Times["smoke"].Min()-Empty);
        return new(){
            ["graphicsAdapter"]=Adapter,
            ["emptyGpuMilliseconds"]=Round(Empty),
            ["oldGpuMilliseconds"]=Round(Old),
            ["newGpuMilliseconds"]=Round(New),
            ["newPercentOfOld"]=Round(100*New/Old)
        };
    });

    internal static double Round(double Value)=>Math.Round(Value,3);
    /// <summary>1 画素の、色の差の平均。</summary>
    private static double Apart(PngImage A,PngImage B){
        var Sum=0L;
        for(var Y=0;Y<A.Height;Y++){
            for(var X=0;X<A.Width;X++){Sum+=Difference(A.At(X,Y),B.At(X,Y));}
        }
        return Sum/(3.0*A.Width*A.Height);
    }
    private static int Difference((int R,int G,int B) One,(int R,int G,int B) Two)=>Math.Abs(One.R-Two.R)+Math.Abs(One.G-Two.G)+Math.Abs(One.B-Two.B);
    internal static int Changed(PngImage A,PngImage B)=>Weigh(A,(X,Y)=>Convert.ToInt32(A.At(X,Y)!=B.At(X,Y))).Count;
    /// <summary>煙のない絵との差の重心。</summary>
    private static (int Count,double X,double Y) Middle(PngImage Image,PngImage None)=>Weigh(Image,(X,Y)=>Difference(Image.At(X,Y),None.At(X,Y)));
    // Web 版は全体が暗いので、明るさではなく、色の割合で炎を見分ける。下限は、暗すぎて割合が決まらない画素を除くためのもの。
    private static (int Count,double X,double Y) Flame(PngImage Image)=>Weigh(Image,(X,Y)=>{
        var (R,G,B)=Image.At(X,Y);
        return Convert.ToInt32(R>15&&R>1.5*B&&R>1.1*G);
    });
    internal static (int Count,double X,double Y) Weigh(PngImage Image,Func<int,int,int> WeightOf){
        var Count=0;
        var (Sum,X,Y)=(0L,0L,0L);
        for(var Row=0;Row<Image.Height;Row++){
            for(var Column=0;Column<Image.Width;Column++){
                var Weight=WeightOf(Column,Row);
                if(Weight==0){continue;}
                Count++;
                Sum+=Weight;
                X+=(long)Weight*Column;
                Y+=(long)Weight*Row;
            }
        }
        return (Count,X/Math.Max(Sum,1.0),Y/Math.Max(Sum,1.0));
    }
    internal static JsonObject InFolder(Func<string,JsonObject> Work){
        var Folder=Directory.CreateTempSubdirectory("effect-").FullName;
        try{
            return Work(Folder);
        }finally{
            Directory.Delete(Folder,true);
        }
    }
}
