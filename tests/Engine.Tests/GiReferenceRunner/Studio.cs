using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.GiReference;

/// <summary>計算の量を倍に増やした 1 回分の記録。<c>ChangePercent</c> は、半分の量の絵との差。</summary>
internal readonly record struct Round(int Samples,double NoisePercent,double ChangePercent,double Seconds);

/// <summary>場面を選び、計算の量を倍に増やしながら基準の絵を作る。</summary>
internal static class Studio{
    private const int FirstBatches=8;

    /// <summary>
    /// <paramref name="Samples"/> は 1 画素の光線の数の上限。<paramref name="StopPercent"/> があれば、量を倍にしたときの差がそれ以下になった所で終える。
    /// </summary>
    internal static (Picture Picture,Round[] Rounds) Paint(LoadedScene Scene,int Width,int Height,int Samples,ulong Seed=1,double StopPercent=0,int Threads=0,Action<Round>?Report=null){
        // 組の中の数を 2 の累乗にすると、かたよりの少ない並びが一番よく効く。組は 8 から始め、倍に増やす。
        var PerBatch=16;
        while(PerBatch>1&&FirstBatches*PerBatch*8>Samples){PerBatch/=2;}
        if(Samples<FirstBatches||!int.IsPow2(Samples)){throw new ArgumentException($"光線の数は {FirstBatches} 以上の 2 の累乗にしてください: {Samples}");}
        var Clock=Stopwatch.StartNew();
        var Rounds=new List<Round>();
        var Picture=PathTracer.Render(Scene.Scene,Scene.Camera,Width,Height,new(Seed,FirstBatches,PerBatch,0,Threads));
        var Before=Picture.Image(static Item=>Item.Total);
        void Note(double Change){
            Rounds.Add(new(Picture.Samples,NoisePercent(Picture),Change,Clock.Elapsed.TotalSeconds));
            Report?.Invoke(Rounds[^1]);
        }
        Note(double.NaN);
        while(Picture.Samples<Samples){
            Picture.Merge(PathTracer.Render(Scene.Scene,Scene.Camera,Width,Height,new(Seed,Picture.Batches,PerBatch,Picture.Batches,Threads)));
            var Now=Picture.Image(static Item=>Item.Total);
            Note(ImageComparison.MeanPercent(Now,Before));
            Before=Now;
            if(Rounds[^1].ChangePercent<=StopPercent){break;}
        }
        return (Picture,[..Rounds]);
    }

    /// <summary>画素ごとの標準誤差の平均が、絵の明るさの平均の何 % か。真っ暗な絵では 0。</summary>
    internal static double NoisePercent(Picture Picture){
        double Noise=0,Light=0;
        for(var I=0;I<Picture.Width*Picture.Height;I++){
            Noise+=Picture.ErrorAt(I).Total;
            Light+=Picture.At(I).Total.Luminance;
        }
        if(Light==0){return 0;}
        return 100*Noise/Light;
    }

    /// <summary>層ごとの線形の絵（PFM）、見るための絵（PNG）、計算の記録（JSON）を書く。</summary>
    internal static JsonObject Save(LoadedScene Scene,Picture Picture,Round[] Rounds,ulong Seed,string Folder){
        Directory.CreateDirectory(Folder);
        var Name=Path.Combine(Folder,Scene.Name);
        var Total=Picture.Image(static Item=>Item.Total);
        Total.WritePfm(Name+".total.pfm");
        Picture.Image(static Item=>Item.Emission).WritePfm(Name+".emission.pfm");
        Picture.Image(static Item=>Item.Direct).WritePfm(Name+".direct.pfm");
        Picture.Image(static Item=>Item.Diffuse).WritePfm(Name+".diffuse.pfm");
        Picture.Image(static Item=>Item.Specular).WritePfm(Name+".specular.pfm");
        Picture.Image(static Item=>Item.Irradiance).WritePfm(Name+".irradiance.pfm");
        Total.Map(Color=>DisplayCurve.Apply(Color*Scene.Exposure)).WritePng(Name+".png");
        var Record=new JsonObject{
            ["scene"]=Scene.Name,["purpose"]=Scene.Purpose,["width"]=Picture.Width,["height"]=Picture.Height,["seed"]=Seed,["samples"]=Picture.Samples,
            ["noisePercent"]=Math.Round(Rounds[^1].NoisePercent,3),["seconds"]=Math.Round(Rounds[^1].Seconds,1),["processors"]=Environment.ProcessorCount,["exposure"]=Scene.Exposure,["sha256"]=Total.Hash(),
            ["rounds"]=new JsonArray([..Rounds.Select(static Item=>(JsonNode)Json(Item))])
        };
        File.WriteAllText(Name+".json",Record.ToJsonString(Program.Readable)+"\n");
        return Record;
    }

    private static JsonObject Json(Round Item){
        var Result=new JsonObject{["samples"]=Item.Samples,["noisePercent"]=Math.Round(Item.NoisePercent,3),["seconds"]=Math.Round(Item.Seconds,1)};
        if(double.IsFinite(Item.ChangePercent)){Result["changePercent"]=Math.Round(Item.ChangePercent,3);}
        return Result;
    }

    internal static (int Width,int Height) Size(string Text){
        if(Text.Split('x')is not [var Width,var Height]){throw new ArgumentException("大きさは 480x270 のように書いてください: "+Text);}
        return (int.Parse(Width,CultureInfo.InvariantCulture),int.Parse(Height,CultureInfo.InvariantCulture));
    }
}
