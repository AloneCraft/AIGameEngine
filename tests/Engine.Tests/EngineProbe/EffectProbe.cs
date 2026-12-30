using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>C# で書いた効果の絵と GPU の時間を、同じ動きの <c>GpuParticles</c> と比べる。動かすのは tests/EffectProbe。</summary>
internal static class EffectProbe{
    /// <summary>寿命が 2 秒なので、これだけ動かせば、粒の数が一定になっている。</summary>
    private const int PictureFrames=36,PictureTicks=4;
    private const int CostFrames=125,TimedFrames=40;
    /// <summary>粒 1 個ずつの場所は乱数で違うので、この大きさのますの平均で比べる。</summary>
    private const int Block=20;
    /// <summary>手前の壁の内側。粒は、この奥を通る。</summary>
    private static readonly (int Left,int Top,int Right,int Bottom) Wall=(596,254,726,468);

    internal static JsonObject Pictures()=>InFolder(Folder=>{
        var Names=new[]{
            "none","old glow calm","old glow calm:2","glow calm","old smoke calm","old smoke calm:2","smoke calm","glow smoke","glow smoke far","old glow smoke many","glow smoke many"
        };
        // 窓の画面を持つので、全部を 1 度には動かさない。
        var Pictures=Names.AsParallel().WithDegreeOfParallelism(Math.Clamp(Environment.ProcessorCount/2,1,4)).Select(Name=>{
            var Parts=Name.Split(':');
            var Seed="1";
            if(Parts.Length>1){Seed=Parts[1];}
            return (Name,Picture:GameRun.Start(Folder,"EffectProbe",PictureFrames,PictureTicks,("EFFECT_PROBE",Parts[0]),("EFFECT_PROBE_SEED",Seed)).Picture());
        }).ToDictionary(static Item=>Item.Name,static Item=>Item.Picture);
        var None=Pictures["none"];
        // 今の粒を、種だけ変えて 2 回描いた差を 100 とする。同じ動きなら、新しい粒との差もそのくらいになる。
        double Apart(string Look)=>100*BlockDifference(Pictures[$"old {Look} calm"],Pictures[$"{Look} calm"])/BlockDifference(Pictures[$"old {Look} calm"],Pictures[$"old {Look} calm:2"]);
        // 背景からの明るさの変わり方の合計。色と輝度の測り方が同じなら 100 になる。
        double Strength(string New,string Old)=>100*Change(Pictures[New],None)/Change(Pictures[Old],None);
        return new(){
            ["glowApartPercentOfSeeds"]=Round(Apart("glow")),
            ["smokeApartPercentOfSeeds"]=Round(Apart("smoke")),
            ["glowStrengthPercent"]=Round(Strength("glow calm","old glow calm")),
            ["smokeStrengthPercent"]=Round(Strength("smoke calm","old smoke calm")),
            ["manyStrengthPercent"]=Round(Strength("glow smoke many","old glow smoke many")),
            ["glowChangedPixels"]=Changed(Pictures["glow calm"],None,(0,0,None.Width,None.Height)),
            ["glowOverWallPixels"]=Changed(Pictures["glow calm"],None,Wall),
            ["smokeOverWallPixels"]=Changed(Pictures["smoke calm"],None,Wall),
            ["farChangedPixels"]=Changed(Pictures["glow smoke far"],Pictures["glow smoke"],(0,0,None.Width,None.Height))
        };
    });

    /// <summary>同じ数の粒を出したときの、粒にかかる GPU の時間。粒のない場面の時間を引く。順番の影響が出ないように、交互に 3 回ずつ測り、ほかの仕事に邪魔されなかった、いちばん短い時間を使う。</summary>
    internal static JsonObject Cost()=>InFolder(Folder=>{
        var Times=new Dictionary<string,List<double>>();
        var Adapter=string.Empty;
        foreach(var Mode in new[]{"none","old glow smoke","glow smoke","glow smoke","old glow smoke","none","none","glow smoke","old glow smoke"}){
            var Run=GameRun.Start(Folder,"EffectProbe",CostFrames,1,("EFFECT_PROBE",Mode),("EFFECT_PROBE_RATE","4"));
            Adapter=(string)Run.Report["graphicsAdapter"]!;
            if(!Times.TryGetValue(Mode,out var Kept)){Times[Mode]=Kept=[];}
            Kept.Add(Run.GpuMilliseconds(TimedFrames));
        }
        var Empty=Times["none"].Min();
        var (Old,New)=(Times["old glow smoke"].Min()-Empty,Times["glow smoke"].Min()-Empty);
        return new(){
            ["graphicsAdapter"]=Adapter,
            ["emptyGpuMilliseconds"]=Round(Empty),
            ["oldGpuMilliseconds"]=Round(Old),
            ["newGpuMilliseconds"]=Round(New),
            ["newPercentOfOld"]=Round(100*New/Old)
        };
    });

    private static double Round(double Value)=>Math.Round(Value,3);

    private static double[] Blocks(PngImage Image){
        var Across=Image.Width/Block;
        var Sums=new double[Across*(Image.Height/Block)*3];
        for(var Y=0;Y<Image.Height/Block*Block;Y++){
            for(var X=0;X<Across*Block;X++){
                var (R,G,B)=Image.At(X,Y);
                var At=(Y/Block*Across+X/Block)*3;
                Sums[At]+=R;
                Sums[At+1]+=G;
                Sums[At+2]+=B;
            }
        }
        return [..Sums.Select(static Sum=>Sum/(Block*Block))];
    }
    private static double BlockDifference(PngImage A,PngImage B)=>Blocks(A).Zip(Blocks(B),static (X,Y)=>Math.Abs(X-Y)).Average();
    private static double Change(PngImage Image,PngImage Empty)=>BlockDifference(Image,Empty);

    private static int Changed(PngImage A,PngImage B,(int Left,int Top,int Right,int Bottom) Area){
        var Count=0;
        for(var Y=Area.Top;Y<Area.Bottom;Y++){
            for(var X=Area.Left;X<Area.Right;X++){
                if(A.At(X,Y)!=B.At(X,Y)){Count++;}
            }
        }
        return Count;
    }

    private static JsonObject InFolder(Func<string,JsonObject> Work){
        var Folder=Directory.CreateTempSubdirectory("effect-probe-").FullName;
        try{
            return Work(Folder);
        }finally{
            Directory.Delete(Folder,true);
        }
    }
}
