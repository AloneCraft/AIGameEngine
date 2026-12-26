using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>流れる水の見た目。形は tests/WaterBodyProbe の中で測り、画面は tests/WaterLookProbe を窓を出さずに動かした絵の点から調べる。</summary>
internal static class LookProbe{
    internal static JsonObject Shape()=>GameProcess.Play("WaterBodyProbe","look",1);

    /// <summary>
    /// 半分だけ光を通す水の、3 cm 下に 2 倍の明るさの板、3 cm 上と水の外に 1 倍の板を置き、真上から写す。
    /// 奥行きの前後と、明るさの足し合わせが両方正しいときだけ、3 枚が同じ明るさに見える。
    /// </summary>
    internal static JsonObject Panel(){
        var Result=new JsonObject();
        foreach(var Mode in (ReadOnlySpan<string>)["near","far"]){
            var Image=Run(Mode,30,1);
            // 画面の縦が 9 m。板の中心は、中央から左右に 1.2 m、上に 3 m。
            var Metre=Image.Height/9.0;
            var Below=Brightness(Image,-1.2*Metre,0,Metre);
            var Above=Brightness(Image,1.2*Metre,0,Metre);
            var Air=Brightness(Image,0,-3*Metre,Metre);
            Result[Mode+"Air"]=Air;
            Result[Mode+"Below"]=Below;
            Result[Mode+"Above"]=Above;
            Result[Mode+"WorstDifference"]=Math.Max(Math.Abs(Below-Air),Math.Abs(Above-Air));
        }
        return Result;
    }

    /// <summary>
    /// 門は 300 ティック目から開く。開く前と、開いて水が段を落ちている間を写し、滝と滝つぼのある所で、白い点（泡）の割合を数える。
    /// 石や木は、日が当たっても、赤・緑・青のどれかが 180 に届かない。
    /// </summary>
    internal static JsonObject Image(){
        var (Closed,Open)=(Run("",60,4),Run("",200,4));
        return new(){
            ["fallWhiteBefore"]=White(Closed,90,230,430,175),
            ["fallWhiteAfter"]=White(Open,90,230,430,175),
            ["poolWhiteAfter"]=White(Open,520,330,680,250),
        };
    }

    /// <summary>四角の中で、泡のように白い点の割合（%）。場所は 1280×720 の画面で決めた値。</summary>
    private static double White(PngImage Image,int Left,int Top,int Width,int Height){
        if(Image.Width!=1280||Image.Height!=720){throw new InvalidOperationException($"画面が 1280×720 ではありません: {Image.Width}×{Image.Height}");}
        var Count=0;
        for(var Y=Top;Y<Top+Height;Y++){
            for(var X=Left;X<Left+Width;X++){
                var (R,G,B)=Image.At(X,Y);
                if(Math.Min(R,Math.Min(G,B))>=180){Count++;}
            }
        }
        return Math.Round(100.0*Count/(Width*Height),3);
    }

    /// <summary>板の中央の、半分の大きさの四角の明るさの平均（0～255）。</summary>
    private static double Brightness(PngImage Image,double Right,double Down,double Metre){
        var (Middle,Line,Half)=((int)(Image.Width/2.0+Right),(int)(Image.Height/2.0+Down),(int)(Metre/4));
        double Sum=0;
        var Count=0;
        for(var Y=Line-Half;Y<=Line+Half;Y++){
            for(var X=Middle-Half;X<=Middle+Half;X++){
                var (R,G,B)=Image.At(X,Y);
                Sum+=(R+G+B)/3.0;
                Count++;
            }
        }
        return Math.Round(Sum/Count,3);
    }

    private static PngImage Run(string Mode,int Frames,int Ticks){
        var Folder=Directory.CreateTempSubdirectory("water-look-").FullName;
        try{
            var Picture=Path.Combine(Folder,"look.png");
            var Written=Path.Combine(Folder,"look.json");
            var Bin=Path.Combine(Root(),"tests","WaterLookProbe","bin");
            var Program=Directory.EnumerateFiles(Bin,"WaterLookProbe.exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
            var Info=new ProcessStartInfo(Program){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            Info.Environment["CGE_SCALABILITY_GI"]="Low";
            Info.Environment["CGE_SCALABILITY_REFLECTIONS"]="Low";
            Info.Environment["WATER_PROBE"]=Mode;
            Info.Environment["CGE_AUTOMATION_FRAMES"]=Frames.ToString(CultureInfo.InvariantCulture);
            Info.Environment["CGE_AUTOMATION_TICKS"]=Ticks.ToString(CultureInfo.InvariantCulture);
            Info.Environment["CGE_AUTOMATION_CAPTURE"]=Picture;
            Info.Environment["CGE_AUTOMATION_REPORT"]=Written;
            using var Child=Process.Start(Info)!;
            var Errors=Child.StandardError.ReadToEndAsync();
            var Output=Child.StandardOutput.ReadToEndAsync();
            if(!Child.WaitForExit(TimeSpan.FromSeconds(240))){
                Child.Kill(true);
                throw new TimeoutException($"{Mode} が終わりません。");
            }
            if(Child.ExitCode!=0||Output.Result.Contains("PROBE ",StringComparison.Ordinal)){throw new InvalidOperationException($"{Mode} を正しく描けません。\n{Errors.Result}\n{Output.Result}");}
            var Report=JsonNode.Parse(File.ReadAllText(Written))!;
            if((int)Report["d3d12Errors"]!!=0){throw new InvalidOperationException($"{Mode} の描画に誤りがあります。\n{Output.Result}");}
            return PngImage.Read(File.ReadAllBytes(Picture));
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("リポジトリの場所が分かりません。");
    }
}
