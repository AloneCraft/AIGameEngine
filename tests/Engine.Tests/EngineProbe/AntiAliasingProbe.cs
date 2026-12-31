using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 輪郭のならしの絵と時間を、tests/AntiAliasingProbe を実際の GPU で動かして測る。
/// 正解の絵は、縦横 4 倍（1 画素に 16 点）で描いた絵を、線形の明るさで平均して縮めたもの。違いは PSNR（dB、大きいほど正解に近い）で表す。
/// </summary>
internal static class AntiAliasingProbe{
    private const int Width=480,Height=270,Scale=4,Frames=360,TimedFrames=240;

    internal static JsonObject Pictures(){
        var Folder=Directory.CreateTempSubdirectory("aa-probe-").FullName;
        try{
            var None=Take(Folder,"none",Width,Height,out _);
            var Smoothed=Take(Folder,"fxaa",Width,Height,out _);
            var Blended=Take(Folder,"temporal",Width,Height,out _);
            var Reference=Shrink(Take(Folder,"none",Width*Scale,Height*Scale,out _));
            var Result=new JsonObject{
                ["edgePsnrNone"]=Math.Round(Psnr(Reference,Grey(None),true),2),
                ["edgePsnrFxaa"]=Math.Round(Psnr(Reference,Grey(Smoothed),true),2),
                ["edgePsnrTemporal"]=Math.Round(Psnr(Reference,Grey(Blended),true),2),
                ["psnrNone"]=Math.Round(Psnr(Reference,Grey(None),false),2),
                ["psnrFxaa"]=Math.Round(Psnr(Reference,Grey(Smoothed),false),2),
                ["psnrTemporal"]=Math.Round(Psnr(Reference,Grey(Blended),false),2),
                ["edgePixels"]=Edges(Reference).Count(static Edge=>Edge)
            };
            // 軽い描画では GPU の動く速さが揺れるので、方式を交互に 3 回ずつ測り、各回の中央の値を残す。
            foreach(var (Label,Wide,High) in new[]{("720p",1280,720),("1080p",1920,1080)}){
                var (Off,On,Many)=(new JsonArray(),new JsonArray(),new JsonArray());
                for(var Turn=0;Turn<3;Turn++){
                    _=Take(Folder,"none",Wide,High,out var Without);
                    _=Take(Folder,"fxaa",Wide,High,out var With);
                    _=Take(Folder,"temporal",Wide,High,out var Over);
                    Off.Add(Math.Round(Without,4));
                    On.Add(Math.Round(With,4));
                    Many.Add(Math.Round(Over,4));
                }
                Result[$"postProcessMsNone{Label}"]=Off;
                Result[$"postProcessMsFxaa{Label}"]=On;
                Result[$"postProcessMsTemporal{Label}"]=Many;
            }
            var Keep=Environment.GetEnvironmentVariable("AA_PROBE_PICTURES");
            if(!string.IsNullOrEmpty(Keep)){
                Directory.CreateDirectory(Keep);
                foreach(var Name in new[]{"none","fxaa","temporal"}){File.Copy(Start(Folder,Name,Width,Height).PicturePath,Path.Combine(Keep,Name+".png"),true);}
            }
            return Result;
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    private static GameRun Start(string Folder,string Method,int Wide,int High){
        var Run=GameRun.Start(Folder,"AntiAliasingProbe",Frames,1,("AA_PROBE",Method),("AA_PROBE_SIZE",$"{Wide}x{High}"));
        if((int)Run.Report["surfaceWidth"]!!=Wide||(int)Run.Report["surfaceHeight"]!!=High){
            throw new InvalidOperationException($"窓の大きさが違います。{Run.Report["surfaceWidth"]}x{Run.Report["surfaceHeight"]}（頼んだのは {Wide}x{High}）");
        }
        return Run;
    }

    /// <summary>1 回動かして絵を読む。<paramref name="PostProcess"/> は、後ろのコマの、画面の効果（TAA を含む）と後処理の段を足した GPU の時間（ms）の中央の値。</summary>
    private static PngImage Take(string Folder,string Method,int Wide,int High,out double PostProcess){
        var Run=Start(Folder,Method,Wide,High);
        var Lines=File.ReadAllLines(Path.ChangeExtension(Run.PicturePath,".txt"));
        var Times=Stage(Lines,"PostProcess").Zip(Stage(Lines,"ScreenEffects"),static (Last,Effects)=>Last+Effects).TakeLast(TimedFrames).Order().ToArray();
        if(Times.Length<TimedFrames){throw new InvalidDataException($"後処理の段の時間が {Times.Length} コマ分しかありません。");}
        PostProcess=Times[Times.Length/2];
        return Run.Picture();
    }

    private static IEnumerable<double>Stage(string[]Lines,string Name)=>Lines.Where(Line=>Line.StartsWith(Name+"\t",StringComparison.Ordinal))
        .Select(static Line=>double.Parse(Line.Split('\t')[1],CultureInfo.InvariantCulture));

    private static double[,]Grey(PngImage Image){
        var Result=new double[Width,Height];
        for(var Y=0;Y<Height;Y++){
            for(var X=0;X<Width;X++){Result[X,Y]=Image.At(X,Y).G;}
        }
        return Result;
    }

    /// <summary>大きい絵を、線形の明るさで平均して縮め、表示用の値に戻す。</summary>
    private static double[,]Shrink(PngImage Image){
        var Result=new double[Width,Height];
        for(var Y=0;Y<Height;Y++){
            for(var X=0;X<Width;X++){
                var Total=0d;
                for(var V=0;V<Scale;V++){
                    for(var U=0;U<Scale;U++){Total+=Linear(Image.At(X*Scale+U,Y*Scale+V).G/255d);}
                }
                Result[X,Y]=Encode(Total/(Scale*Scale))*255d;
            }
        }
        return Result;
    }
    private static double Linear(double Value){
        if(Value<=0.04045){return Value/12.92;}
        return Math.Pow((Value+0.055)/1.055,2.4);
    }
    private static double Encode(double Value){
        if(Value<=0.0031308){return Value*12.92;}
        return 1.055*Math.Pow(Value,1/2.4)-0.055;
    }

    /// <summary>正解の絵で、周り 3×3 の明るさの差が大きい画素。</summary>
    private static IEnumerable<bool>Edges(double[,]Reference){
        for(var Y=1;Y<Height-1;Y++){
            for(var X=1;X<Width-1;X++){yield return IsEdge(Reference,X,Y);}
        }
    }
    private static bool IsEdge(double[,]Reference,int X,int Y){
        var (Low,High)=(255d,0d);
        for(var V=-1;V<=1;V++){
            for(var U=-1;U<=1;U++){
                Low=Math.Min(Low,Reference[X+U,Y+V]);
                High=Math.Max(High,Reference[X+U,Y+V]);
            }
        }
        return High-Low>12d;
    }

    private static double Psnr(double[,]Reference,double[,]Image,bool EdgesOnly){
        var (Total,Count)=(0d,0);
        for(var Y=1;Y<Height-1;Y++){
            for(var X=1;X<Width-1;X++){
                if(EdgesOnly&&!IsEdge(Reference,X,Y)){continue;}
                var Difference=Reference[X,Y]-Image[X,Y];
                Total+=Difference*Difference;
                Count++;
            }
        }
        if(Count==0){throw new InvalidDataException("輪郭の画素がありません。場面が描けていません。");}
        return 10*Math.Log10(255d*255d/Math.Max(Total/Count,1e-9));
    }
}
