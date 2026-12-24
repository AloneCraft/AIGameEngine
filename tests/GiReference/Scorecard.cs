using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace AIGameEngine.GiReference;

/// <summary>
/// 今の 2 方式の成績表。エンジンが撮った絵と、同じ場面の基準の絵を比べる。撮るには Windows と GPU が要る。
/// </summary>
internal static class Scorecard{
    /// <summary>間接光が落ち着くまで待つコマの数。機能票 lighting.baseline と同じ。</summary>
    private const int SettledFrames=200;
    private const string Size="960x540";
    /// <summary>成績表に入れる場面。どれも検査用のゲーム tests/LightingProbe で撮れる。</summary>
    internal static readonly string[] Rooms=["room-point","room-sun","person-none","person-box","person-skin"];
    internal static readonly (string Quality,string Method)[] Methods=[("low","プローブ式"),("high","カード式"),("epic","カード式")];

    /// <summary>
    /// <paramref name="Pictures"/> にある <c>場面-品質.png</c> を採点する。場面の絵が 1 枚も無ければ、その場面は飛ばす。
    /// </summary>
    internal static JsonObject Judge(string Pictures,string Folder,int Samples){
        var Rows=new JsonArray();
        var Noise=new JsonObject();
        foreach(var Room in Rooms){
            var Found=Methods.Where(Item=>File.Exists(Path.Combine(Pictures,$"{Room}-{Item.Quality}.png"))).ToArray();
            if(Found.Length==0){continue;}
            var Scene=SceneReader.Load(Room);
            var (Width,Height)=Studio.Size(Size);
            // 半分ずつ、別の種で 2 枚作る。2 枚の差が雑音の大きさを表し、足した絵が基準になる。
            var (Picture,Rounds)=Studio.Paint(Scene,Width,Height,Samples/2);
            var Half=Seen(Picture.Image(static Item=>Item.Total),Scene.Exposure);
            var (More,MoreRounds)=Studio.Paint(Scene,Width,Height,Samples/2,2);
            var Other=Seen(More.Image(static Item=>Item.Total),Scene.Exposure);
            Picture.Merge(More);
            Studio.Save(Scene,Picture,[..Rounds,new(Picture.Samples,Studio.NoisePercent(Picture),double.NaN,Rounds[^1].Seconds+MoreRounds[^1].Seconds)],1,Folder);
            var Reference=Seen(Picture.Image(static Item=>Item.Total),Scene.Exposure);
            var Shade=ImageComparison.IndirectOnly(Picture.Image(static Item=>Item.Direct),Picture.Image(static Item=>Item.Emission),Picture.Image(static Item=>Item.Indirect));
            var Covered=PathTracer.Covered(Scene.Scene,Scene.Camera,Width,Height);
            Noise[Room]=ImageComparison.Measure(Half,Other,Shade,Covered);
            foreach(var (Quality,Method) in Found){
                var Row=ImageComparison.Measure(Reference,LinearImage.ReadPng(Path.Combine(Pictures,$"{Room}-{Quality}.png")).Map(DisplayCurve.Undo),Shade,Covered);
                Row.Insert(0,"scene",Room);
                Row.Insert(1,"quality",Quality);
                Row.Insert(2,"method",Method);
                Rows.Add(Row);
            }
        }
        // 小部屋の 2 場面では、カード式の全体の明るさは基準とほぼ同じになる。大きくずれたら、露出か場面の読み方がそろっていない。
        var Bias=Rows.Where(static Row=>(string?)Row!["method"]=="カード式"&&((string)Row["scene"]!).StartsWith("room-",StringComparison.Ordinal)).Select(static Row=>Math.Abs((double)Row!["biasStops"]!)).DefaultIfEmpty(0).Max();
        return new(){["pictures"]=Rows.Count,["methods"]=Rows.Select(static Row=>(string)Row!["method"]!).Distinct().Count(),["samples"]=Samples,["cardRoomBiasStops"]=Bias,["worstNoiseStops"]=Noise.Max(static Item=>(double?)Item.Value!["meanStops"])??0,["rows"]=Rows,["referenceNoise"]=Noise};
    }

    /// <summary>エンジンの絵と同じ条件にする。表示用の 8 ビットに丸め、線形へ戻す。</summary>
    private static LinearImage Seen(LinearImage Nits,double Exposure)=>Nits.Map(Color=>DisplayCurve.Undo(DisplayCurve.Quantize(DisplayCurve.Apply(Color*Exposure))));

    /// <summary>人が読む表。</summary>
    internal static string Table(JsonObject Card){
        var Text=new StringBuilder("| 場面 | 品質と方式 | 明るさの差（段、平均） | 悪い方から 5 % | 明るさの偏り | 影の中の差（段、平均） | 影の中の偏り | FLIP（平均） |\n| --- | --- | --- | --- | --- | --- | --- | --- |\n");
        string Cell(JsonNode Row,string Name){
            if(Row[Name]is not { } Value){return "―";}
            return ((double)Value).ToString("F3",CultureInfo.InvariantCulture);
        }
        void Add(string Scene,string Method,JsonNode Row)=>Text.Append(CultureInfo.InvariantCulture,$"| {Scene} | {Method} | {Cell(Row,"meanStops")} | {Cell(Row,"worst5Stops")} | {Cell(Row,"biasStops")} | {Cell(Row,"indirectMeanStops")} | {Cell(Row,"indirectBiasStops")} | {Cell(Row,"flipMean")} |\n");
        foreach(var Row in Card["rows"]!.AsArray()){Add((string)Row!["scene"]!,$"`{Row["quality"]}`、{Row["method"]}",Row);}
        foreach(var (Scene,Row) in Card["referenceNoise"]!.AsObject()){Add(Scene,"基準の絵の半分どうし（雑音）",Row!);}
        return Text.ToString();
    }

    /// <summary>検査用のゲームを組み立て、窓を出さずに動かして撮る。別の機材や方式に切り替わった絵は使わない。</summary>
    internal static void Capture(string Folder){
        if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException("エンジンの絵を撮るには、Windows と GPU が要ります。");}
        Directory.CreateDirectory(Folder);
        using(var Build=Process.Start(new ProcessStartInfo("dotnet",["build",Path.Combine(Repository.Root,"tests","LightingProbe","LightingProbe.csproj"),"--nologo"]){UseShellExecute=false})!){
            Build.WaitForExit();
            if(Build.ExitCode!=0){throw new InvalidOperationException("検査用のゲーム tests/LightingProbe を組み立てられません。");}
        }
        var Bin=Path.Combine(Repository.Root,"tests","LightingProbe","bin","Debug");
        var Game=Directory.EnumerateFiles(Bin,"LightingProbe.exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()??throw new FileNotFoundException("組み立てた LightingProbe.exe が見つかりません。");
        foreach(var Room in Rooms){
            foreach(var (Quality,_) in Methods){
                Console.Error.WriteLine($"撮影: {Room} {Quality}");
                CaptureOne(Game,Room,Quality,Path.Combine(Folder,$"{Room}-{Quality}"));
            }
        }
    }

    private static void CaptureOne(string Game,string Room,string Quality,string Name){
        var Info=new ProcessStartInfo(Game){WorkingDirectory=Path.GetDirectoryName(Game),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var Variable in Info.Environment.Keys.Where(static Key=>Key.StartsWith("CGE_",StringComparison.OrdinalIgnoreCase)).ToArray()){Info.Environment.Remove(Variable);}
        Info.Environment["CGE_SCALABILITY_GI"]=Quality;
        Info.Environment["CGE_SCALABILITY_REFLECTIONS"]=Quality;
        Info.Environment["LIGHTING_PROBE"]=Room;
        Info.Environment["LIGHTING_PROBE_SIZE"]=Size;
        Info.Environment["CGE_AUTOMATION_TICKS"]="1";
        Info.Environment["CGE_AUTOMATION_FRAMES"]=SettledFrames.ToString(CultureInfo.InvariantCulture);
        Info.Environment["CGE_AUTOMATION_CAPTURE"]=Name+".png";
        Info.Environment["CGE_AUTOMATION_REPORT"]=Name+".json";
        using var Child=Process.Start(Info)!;
        var Errors=Child.StandardError.ReadToEndAsync();
        var Output=Child.StandardOutput.ReadToEndAsync();
        if(!Child.WaitForExit(TimeSpan.FromSeconds(100))){
            Child.Kill(true);
            throw new TimeoutException($"{Room} {Quality} が終わりません。");
        }
        if(Child.ExitCode!=0){throw new InvalidOperationException($"{Room} {Quality} を実行できません。\n{Errors.Result}\n{Output.Result}");}
        var Report=JsonNode.Parse(File.ReadAllText(Name+".json"))!;
        if((bool)Report["isWarp"]!||(int)Report["d3d12Errors"]!!=0||(bool)Report["lumenActive"]!!=(Quality!="low")||$"{Report["surfaceWidth"]}x{Report["surfaceHeight"]}"!=Size){
            File.Delete(Name+".png");
            throw new InvalidOperationException($"{Room} {Quality} の描画の条件が違うので、採点に使えません。{Report.ToJsonString(Program.Readable)}");
        }
    }
}
