using System.Diagnostics;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>tests/UiMenuProbe を、窓を出さずに 1 回動かした結果。</summary>
/// <param name="Frames">フレームの番号ごとの絵。番号を頼んでいなければ、最後の 1 枚だけ。</param>
internal sealed record UiGameRun(IReadOnlyList<PngImage> Frames,string Output){
    internal PngImage Image=>this.Frames[^1];

    /// <summary>「先頭の語 …」の行を、空白で分けた語。</summary>
    internal string[] Words(string Start)=>this.Output.Split('\n').FirstOrDefault(Line=>Line.StartsWith(Start,StringComparison.Ordinal))?.Trim().Split(' ')??throw new InvalidOperationException($"「{Start}」の行がありません。\n{this.Output}");

    /// <param name="Captures">絵を残すフレーム。小さい順に並べる。何枚でも、動かすのは 1 回だけ。</param>
    internal static UiGameRun Start(IReadOnlyDictionary<string,string> Settings,params int[] Captures){
        var Folder=Directory.CreateTempSubdirectory("ui-game-").FullName;
        try{
            if(Captures.Length==0){Captures=[24];}
            var Frames=new List<PngImage>();
            // 1 枚だけなら、最後のフレームだけを絵にする。
            var Name="{frame}.png";
            if(Captures.Length==1){Name="last.png";}
            var Output=Once(Folder,Path.Combine(Folder,Name),Captures[^1],Settings);
            foreach(var Frame in Captures){
                var Image=PngImage.Read(File.ReadAllBytes(Path.Combine(Folder,Name.Replace("{frame}",Frame.ToString("D4",System.Globalization.CultureInfo.InvariantCulture)))));
                if(Image.Width!=1920||Image.Height!=1080){throw new InvalidOperationException($"絵の大きさが違います。{Image.Width}×{Image.Height}");}
                Frames.Add(Image);
            }
            if(!Output.Contains("PROBE problems 0",StringComparison.Ordinal)){throw new InvalidOperationException("読めないファイルがあります。\n"+Output);}
            return new(Frames,Output);
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    private static string Once(string Folder,string Picture,int Frame,IReadOnlyDictionary<string,string> Settings){
        var Bin=Path.Combine(Root(),"tests","UiMenuProbe","bin","Debug");
        var Program=Directory.EnumerateFiles(Bin,"UiMenuProbe.exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var Report=Path.Combine(Folder,Frame+".json");
        var Info=new ProcessStartInfo(Program){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=System.Text.Encoding.UTF8};
        // GPU による違いを避けるため、ソフト描画を使う。
        Info.Environment["CGE_GRAPHICS_ADAPTER"]="warp";
        Info.Environment["CGE_SCALABILITY_GI"]="Low";
        Info.Environment["CGE_SCALABILITY_REFLECTIONS"]="Low";
        Info.Environment["CGE_AUTOMATION_TICKS"]="1";
        Info.Environment["CGE_AUTOMATION_FRAMES"]=Frame.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Info.Environment["CGE_AUTOMATION_CAPTURE"]=Picture;
        Info.Environment["CGE_AUTOMATION_REPORT"]=Report;
        foreach(var (Name,Value) in Settings){Info.Environment[Name]=Value;}
        using var Child=Process.Start(Info)!;
        var Errors=Child.StandardError.ReadToEndAsync();
        var Output=Child.StandardOutput.ReadToEndAsync();
        // ソフト描画の 3D は、CPU 1 コアで 1 フレームに 2 秒あまりかかる。
        if(!Child.WaitForExit(TimeSpan.FromSeconds(Math.Max(200,Frame*5)))){
            Child.Kill(true);
            throw new TimeoutException("ゲームが終わりません。");
        }
        if(Child.ExitCode!=0){throw new InvalidOperationException($"ゲームを実行できません。\n{Errors.Result}\n{Output.Result}");}
        var Read=JsonNode.Parse(File.ReadAllText(Report))!;
        if(!(bool)Read["isWarp"]!||(int)Read["d3d12Errors"]!!=0){throw new InvalidOperationException($"描画の条件が違います。\n{Read["graphicsAdapter"]}");}
        return Output.Result;
    }

    internal static bool Near((int R,int G,int B) Color,(int R,int G,int B) Other,int Most=2)=>Math.Abs(Color.R-Other.R)<=Most&&Math.Abs(Color.G-Other.G)<=Most&&Math.Abs(Color.B-Other.B)<=Most;

    internal static int Changed(PngImage Before,PngImage After){
        var Count=0;
        for(var Y=0;Y<Before.Height;Y++){
            for(var X=0;X<Before.Width;X++){
                if(!Near(Before.At(X,Y),After.At(X,Y))){Count++;}
            }
        }
        return Count;
    }

    internal static int CountOf(PngImage Image,(int R,int G,int B) Color)=>Enumerable.Range(0,Image.Height).Sum(Y=>Enumerable.Range(0,Image.Width).Count(X=>Near(Image.At(X,Y),Color)));

    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。");
    }
}
