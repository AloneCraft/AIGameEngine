using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>粗い画面の拡大を、tests/PixelLookProbe を窓を出さずに動かした絵の点から調べる。期待値は機能票にある。</summary>
internal static class PixelLookProbe{
    private const int StillFrames=20,ScrollFrames=130;

    internal static JsonObject Windows(){
        var Folder=Directory.CreateTempSubdirectory("pixel-probe-").FullName;
        try{
            var On=Run(Folder,"on",StillFrames);
            var Off=Run(Folder,"off",StillFrames);
            var Letterbox=Run(Folder,"letterbox",StillFrames);
            var Reference=PngImage.Read(File.ReadAllBytes(Path.Combine(Root(),"features","rendering.pixel-look","off.png")));
            var Result=Measure(On);
            Result["changedPixelsWhenOff"]=Changed(Reference,Off);
            // 1366×768 は 4 倍の 1280×720 を中央に置く。余白は 43 点と 24 点。
            Result["letterboxViolations"]=Margin(Letterbox,43,24,1280,720)+Uneven(Letterbox,43,24,1280,720,4);
            return Result;
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    internal static JsonObject Web()=>
        Measure(BrowserCapture.Take(Path.Combine(Root(),"tests","PixelLookProbe","bin","web","wwwroot"),1920,1080));

    /// <summary>
    /// カメラを右へ動かしながら毎コマ撮る。動かない物の絵は、前のコマと同じか、左へ点の幅（2 画素）の整数倍だけ移ったものになる。
    /// そのどちらでもないコマを数える。
    /// </summary>
    internal static JsonObject Scroll(){
        var Folder=Directory.CreateTempSubdirectory("pixel-probe-").FullName;
        try{
            Start(Folder,"scroll",ScrollFrames,Path.Combine(Folder,"scroll-{frame}.png"));
            var Files=Directory.GetFiles(Folder,"scroll-*.png").Order(StringComparer.Ordinal).ToArray();
            // 最初の数コマは、読み込みで絵が落ち着いていない。
            var Images=Files.Skip(5).Select(File=>PngImage.Read(System.IO.File.ReadAllBytes(File))).ToArray();
            int Shimmering=0,Total=0;
            for(var I=1;I<Images.Length;I++){
                var Shift=Enumerable.Range(0,3).Select(Step=>Step*2).Where(Step=>Matches(Images[I-1],Images[I],Step)).DefaultIfEmpty(-1).First();
                if(Shift<0){Shimmering++;}else{Total+=Shift;}
            }
            return new(){
                ["frames"]=Images.Length,
                ["shimmeringFrames"]=Shimmering,
                ["totalShiftPixels"]=Total
            };
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    private static JsonObject Measure(PngImage Image){
        var Scale=DetectScale(Image);
        var Colors=new HashSet<(int,int,int)>();
        for(var Y=0;Y<Image.Height;Y++){
            for(var X=0;X<Image.Width;X++){Colors.Add(Image.At(X,Y));}
        }
        return new(){
            ["scale"]=Scale,
            ["unevenBlocks"]=Uneven(Image,0,0,Image.Width,Image.Height,6),
            ["distinctColors"]=Colors.Count,
            // 4 段階なら、赤・緑・青はそれぞれ 0、85、170、255 のどれかになる。余白の黒も含む。
            ["offLevelColors"]=Colors.Count(Color=>OffLevel(Color.Item1)||OffLevel(Color.Item2)||OffLevel(Color.Item3))
        };
    }

    private static bool OffLevel(int Value)=>Math.Min(Value%85,85-Value%85)>1;

    /// <summary>色が変わる位置の、最大公約数。同じ色の四角の一辺になる。</summary>
    private static int DetectScale(PngImage Image){
        var Result=0;
        for(var Y=0;Y<Image.Height;Y++){
            for(var X=1;X<Image.Width;X++){
                if(Image.At(X,Y)!=Image.At(X-1,Y)){Result=Divisor(Result,X);}
            }
        }
        for(var Y=1;Y<Image.Height;Y++){
            for(var X=0;X<Image.Width;X++){
                if(Image.At(X,Y)!=Image.At(X,Y-1)){Result=Divisor(Result,Y);}
            }
        }
        return Result;
    }
    private static int Divisor(int A,int B){
        while(B!=0){(A,B)=(B,A%B);}
        return A;
    }

    private static int Uneven(PngImage Image,int Left,int Top,int Width,int Height,int Size){
        var Count=0;
        for(var Y=Top;Y+Size<=Math.Min(Top+Height,Image.Height);Y+=Size){
            for(var X=Left;X+Size<=Math.Min(Left+Width,Image.Width);X+=Size){
                var First=Image.At(X,Y);
                if(Enumerable.Range(0,Size*Size).Any(I=>Image.At(X+I%Size,Y+I/Size)!=First)){Count++;}
            }
        }
        return Count;
    }

    private static int Margin(PngImage Image,int Left,int Top,int Width,int Height){
        var Count=0;
        for(var Y=0;Y<Image.Height;Y++){
            for(var X=0;X<Image.Width;X++){
                if(X>=Left&&X<Left+Width&&Y>=Top&&Y<Top+Height){continue;}
                var (R,G,B)=Image.At(X,Y);
                if(R>2||G>2||B>2){Count++;}
            }
        }
        return Count;
    }

    private static bool Matches(PngImage Before,PngImage After,int Shift){
        for(var Y=0;Y<After.Height;Y++){
            for(var X=0;X<After.Width-Shift;X++){
                if(After.At(X,Y)!=Before.At(X+Shift,Y)){return false;}
            }
        }
        return true;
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

    private static PngImage Run(string Folder,string Mode,int Frames){
        var Picture=Path.Combine(Folder,Mode+".png");
        Start(Folder,Mode,Frames,Picture);
        return PngImage.Read(File.ReadAllBytes(Picture));
    }

    private static void Start(string Folder,string Mode,int Frames,string Picture){
        var Bin=Path.Combine(Root(),"tests","PixelLookProbe","bin","Debug");
        var Program=Directory.EnumerateFiles(Bin,"PixelLookProbe.exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var Info=new ProcessStartInfo(Program){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        // GPU による違いを避けるため、ソフト描画を使う。
        Info.Environment["CGE_GRAPHICS_ADAPTER"]="warp";
        Info.Environment["CGE_SCALABILITY_GI"]="Low";
        Info.Environment["CGE_SCALABILITY_REFLECTIONS"]="Low";
        Info.Environment["PIXEL_PROBE"]=Mode;
        Info.Environment["CGE_AUTOMATION_TICKS"]="1";
        Info.Environment["CGE_AUTOMATION_FRAMES"]=Frames.ToString(CultureInfo.InvariantCulture);
        Info.Environment["CGE_AUTOMATION_CAPTURE"]=Picture;
        Info.Environment["CGE_AUTOMATION_REPORT"]=Path.Combine(Folder,Mode+".json");
        using var Child=Process.Start(Info)!;
        var Errors=Child.StandardError.ReadToEndAsync();
        var Output=Child.StandardOutput.ReadToEndAsync();
        if(!Child.WaitForExit(TimeSpan.FromSeconds(100))){
            Child.Kill(true);
            throw new TimeoutException($"{Mode} が終わりません。");
        }
        if(Child.ExitCode!=0){throw new InvalidOperationException($"{Mode} を実行できません。\n{Errors.Result}\n{Output.Result}");}
        var Report=JsonNode.Parse(File.ReadAllText(Path.Combine(Folder,Mode+".json")))!;
        if(!(bool)Report["isWarp"]!||(int)Report["d3d12Errors"]!!=0){
            throw new InvalidOperationException($"{Mode} の描画の条件が違います。\n{Report["graphicsAdapter"]}");
        }
    }

    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。");
    }
}
