using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// tests/CameraProbe を窓を出さずに動かし、絵の点を数える。
/// 場面は、縦 11.25 m を 180 点で写すので 1 m が 16 点になる。カメラは高さ 3 m で水平に奥を向く。1 m の箱を、奥行き 2 m、6 m、40 m に置く。
/// 奥の壁（79.5 m）の手前 1.5〜2.5 m に、別の箱を置く。光は 45 度下向きなので、壁に落ちる影は縦 2 m、つまり 32 点になる。
/// </summary>
internal static class CameraProbe{
    private const int Frames=40;

    internal static JsonObject Windows(){
        var Folder=Directory.CreateTempSubdirectory("camera-probe-").FullName;
        try{
            // 壁に付けた箱の場面は、間接光に Lumen を使う場合と使わない場合の両方で撮る。画面の遮蔽は、Lumen を使わないときだけ働く。
            var Runs=new (string Mode,bool Lumen)[]{("orthographic",true),("perspective",true),("invalid",true),
                ("contact",false),("telephoto",false),("contact",true),("telephoto",true)};
            var Shots=new (PngImage Image,string[] Log)[Runs.Length];
            Parallel.For(0,Runs.Length,new ParallelOptions{MaxDegreeOfParallelism=4},Index=>Shots[Index]=Run(Folder,Runs[Index].Mode,Runs[Index].Lumen));
            var (Orthographic,Log)=Shots[0];
            var (Perspective,_)=Shots[1];
            var (Invalid,InvalidLog)=Shots[2];
            var Contact=Shots[3].Image;
            var Result=Measure(Orthographic);
            Result["contactOcclusionLevels"]=ContactOcclusion(Contact);
            Result["occlusionDifference"]=ShadowDifference(Contact,Shots[4].Image);
            Result["indirectDifference"]=ShadowDifference(Shots[5].Image,Shots[6].Image);
            // 前半は手前の箱、後半は奥の箱の中心を指す。
            Result["nearPickErrorMeters"]=PickError(Log,Frames/2-2,-4,4,5.5);
            Result["farPickErrorMeters"]=PickError(Log,Frames,4,4,39.5);
            Result["invalidReported"]=Convert.ToInt32(InvalidLog.Contains("PROBE invalid OrthographicSize"));
            Result["invalidChangedPixels"]=Changed(Orthographic,Invalid);
            var Reference=PngImage.Read(File.ReadAllBytes(Path.Combine(Root(),"features","camera.orthographic","perspective.png")));
            Result["perspectiveChangedPixels"]=Changed(Reference,Perspective);
            return Result;
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    internal static JsonObject Web()=>
        Measure(BrowserCapture.Take(Path.Combine(Root(),"tests","CameraProbe","bin","web","wwwroot"),320,180));

    private static JsonObject Measure(PngImage Image)=>new(){
        ["nearBoxLeft"]=First(Image,74,Red),
        ["nearBoxWidthPixels"]=Row(Image,74,Red),
        ["nearBoxHeightPixels"]=Column(Image,96,Red),
        ["farBoxLeft"]=First(Image,74,Blue),
        ["farBoxWidthPixels"]=Row(Image,74,Blue),
        ["edgeBoxLeft"]=First(Image,138,Purple),
        ["edgeBoxWidthPixels"]=Row(Image,138,Purple),
        ["shadowHeightPixels"]=ShadowHeight(Image),
        ["wallBrightnessSpread"]=WallSpread(Image)
    };

    // 明るい色は表示用の変換で白に寄るので、比ではなく差で見分ける。影（青みのある灰色）の差は 70 に届かない。
    private static bool Red((int R,int G,int B) Color)=>Color.R>Color.G+80&&Color.R>Color.B+80;
    private static bool Blue((int R,int G,int B) Color)=>Color.B>Color.G+80&&Color.B>Color.R+80;
    private static bool Purple((int R,int G,int B) Color)=>Color.R>Color.G+50&&Color.B>Color.G+50;
    private static int Row(PngImage Image,int Y,Func<(int,int,int),bool> Matches)=>
        Enumerable.Range(0,Image.Width).Count(X=>Matches(Image.At(X,Y)));
    private static int Column(PngImage Image,int X,Func<(int,int,int),bool> Matches)=>
        Enumerable.Range(0,Image.Height).Count(Y=>Matches(Image.At(X,Y)));
    private static int First(PngImage Image,int Y,Func<(int,int,int),bool> Matches)=>
        Enumerable.Range(0,Image.Width).Where(X=>Matches(Image.At(X,Y))).DefaultIfEmpty(-1).First();

    /// <summary>影の中央の列で、影でない壁との中間より暗い点を数える。箱（緑）は除く。</summary>
    private static int ShadowHeight(PngImage Image){
        var Lit=Image.At(130,82).G;
        var Dark=Image.At(160,82).G;
        if(Lit-Dark<10){return 0;}
        var Middle=(Lit+Dark)/2;
        // 箱の下の端（56 点目）から下だけを見る。
        return Enumerable.Range(58,Image.Height-58).Count(Y=>Image.At(160,Y).G<Middle);
    }

    /// <summary>何も無い壁の明るさの、最大と最小の差。平らな壁に平行な光が当たり、見る向きも同じなので、どこも同じ明るさになる。</summary>
    private static int WallSpread(PngImage Image){
        int Low=255,High=0;
        for(var Y=4;Y<Image.Height-4;Y++){
            for(var X=4;X<Image.Width-4;X++){
                var Near=X is >=76 and <116&&Y is >=54 and <94||X is >=204 and <244&&Y is >=54 and <94
                    ||X is >=140 and <180&&Y is >=24 and <118||X is >=20 and <60&&Y is >=118 and <158;
                if(Near){continue;}
                var Green=Image.At(X,Y).G;
                Low=Math.Min(Low,Green);
                High=Math.Max(High,Green);
            }
        }
        return High-Low;
    }

    /// <summary>壁に付けた箱のすぐ下（58〜60 点目）が、1 m 近く離れた所（69〜71 点目）よりどれだけ暗いか。どちらも箱の影の中にある。</summary>
    private static double ContactOcclusion(PngImage Image){
        double Mean(int Top)=>Enumerable.Range(Top,3).SelectMany(Y=>Enumerable.Range(154,12).Select(X=>(double)Image.At(X,Y).G)).Average();
        return Math.Round(Mean(69)-Mean(58),2);
    }

    /// <summary>壁に付けた箱の影の中で、正投影の絵と、同じ範囲を狭い画角の透視で写した絵との、行ごとの明るさの差の最大。</summary>
    private static double ShadowDifference(PngImage Orthographic,PngImage Telephoto){
        double Mean(PngImage Image,int Y,Func<(int R,int G,int B),int> Channel)=>
            Enumerable.Range(154,12).Average(X=>(double)Channel(Image.At(X,Y)));
        double Difference(int Y,Func<(int R,int G,int B),int> Channel)=>Math.Abs(Mean(Orthographic,Y,Channel)-Mean(Telephoto,Y,Channel));
        return Math.Round(Enumerable.Range(58,15).Max(Y=>Math.Max(Difference(Y,Color=>Color.R),Difference(Y,Color=>Color.G))),2);
    }

    private static int Changed(PngImage Before,PngImage After){
        if(Before.Width!=After.Width||Before.Height!=After.Height){return Math.Max(Before.Width*Before.Height,After.Width*After.Height);}
        var Count=0;
        for(var Y=0;Y<Before.Height;Y++){
            for(var X=0;X<Before.Width;X++){
                var (R,G,B)=Before.At(X,Y);
                var Next=After.At(X,Y);
                if(Math.Abs(R-Next.R)>2||Math.Abs(G-Next.G)>2||Math.Abs(B-Next.B)>2){Count++;}
            }
        }
        return Count;
    }

    /// <summary>指定した回までに、最後に指した位置と、手計算の位置との距離。</summary>
    private static double PickError(string[] Log,int Until,double R,double U,double F){
        var Last=Log.Where(Line=>Line.StartsWith("PROBE pick ",StringComparison.Ordinal)).Select(Line=>Line.Split(' '))
            .LastOrDefault(Parts=>int.Parse(Parts[2],CultureInfo.InvariantCulture)<=Until);
        if(Last is null){return 1e9;}
        var At=Last[3..].Select(Part=>double.Parse(Part,CultureInfo.InvariantCulture)).ToArray();
        return Math.Sqrt((At[0]-R)*(At[0]-R)+(At[1]-U)*(At[1]-U)+(At[2]-F)*(At[2]-F));
    }

    private static (PngImage Image,string[] Log) Run(string Folder,string Mode,bool Lumen){
        var Name=Mode+"-"+Lumen;
        var Bin=Path.Combine(Root(),"tests","CameraProbe","bin","Debug");
        var Program=Directory.EnumerateFiles(Bin,"CameraProbe.exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var Picture=Path.Combine(Folder,Name+".png");
        var Info=new ProcessStartInfo(Program){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        // GPU による違いを避けるため、ソフト描画を使う。Lumen は既定では無効になるので、使う場合は指定する。
        Info.Environment["CGE_GRAPHICS_ADAPTER"]="warp";
        var Quality="Low";
        if(Lumen){Quality="Epic";}
        Info.Environment["CGE_SCALABILITY_GI"]=Quality;
        Info.Environment["CGE_SCALABILITY_REFLECTIONS"]=Quality;
        Info.Environment["CAMERA_PROBE"]=Mode;
        Info.Environment["CGE_AUTOMATION_FRAMES"]=Frames.ToString(CultureInfo.InvariantCulture);
        Info.Environment["CGE_AUTOMATION_CURSOR"]=string.Create(CultureInfo.InvariantCulture,$"0.3,{74/180d};{Frames/2}:0.7,{74/180d}");
        Info.Environment["CGE_AUTOMATION_CAPTURE"]=Picture;
        Info.Environment["CGE_AUTOMATION_REPORT"]=Path.Combine(Folder,Name+".json");
        using var Child=Process.Start(Info)!;
        var Errors=Child.StandardError.ReadToEndAsync();
        var Output=Child.StandardOutput.ReadToEndAsync();
        if(!Child.WaitForExit(TimeSpan.FromSeconds(100))){
            Child.Kill(true);
            throw new TimeoutException($"{Mode} が終わりません。");
        }
        if(Child.ExitCode!=0||!File.Exists(Picture)){throw new InvalidOperationException($"{Mode} を実行できません。\n{Errors.Result}\n{Output.Result}");}
        var Report=JsonNode.Parse(File.ReadAllText(Path.Combine(Folder,Name+".json")))!;
        if(!(bool)Report["isWarp"]!||(bool)Report["lumenActive"]!!=Lumen||(int)Report["d3d12Errors"]!!=0){
            throw new InvalidOperationException($"{Mode} の描画の条件が違います。\n{Report["graphicsAdapter"]}");
        }
        return (PngImage.Read(File.ReadAllBytes(Picture)),Output.Result.Split('\n').Select(Line=>Line.TrimEnd('\r')).ToArray());
    }

    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。");
    }
}
