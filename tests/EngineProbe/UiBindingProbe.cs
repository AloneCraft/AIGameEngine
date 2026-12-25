using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AIGameEngine.EngineProbe;

/// <summary>値と知らせを結び付けた画面を、実際のゲームと実際のビルドで調べる。</summary>
internal static partial class UiBindingProbe{
    /// <summary>
    /// 値を途中で変え、道具を 1 つ使った後の絵が、同じ字を直接書いた画面の絵と 1 点も違わないか。
    /// 同じ絵でも、両方とも何も映っていなければ意味が無いので、開く前の絵との違いも数える。
    /// </summary>
    internal static JsonObject Windows(){
        var Folder=Directory.CreateTempSubdirectory("ui-binding-probe-").FullName;
        try{
            var (Bound,Output)=Run(Folder,"bound","");
            var (Plain,_)=Run(Folder,"plain","");
            var (Closed,_)=Run(Folder,"closed","never");
            return new(){
                ["pixelsUnlikePlain"]=Changed(Bound,Plain),
                ["isDrawn"]=Changed(Bound,Closed)>20000?1:0,
                ["selectedTheUsedTool"]=Output.Contains("BINDING at 道具|道具の行|1 problems 0",StringComparison.Ordinal)?1:0
            };
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    internal static JsonObject Cost(){
        var Folder=Directory.CreateTempSubdirectory("ui-binding-probe-").FullName;
        try{
            var Words=Run(Folder,"cost","never").Output.Split('\n').First(Line=>Line.StartsWith("BINDING cost ",StringComparison.Ordinal)).Trim().Split(' ');
            return new(){["refreshAndLayoutMilliseconds"]=double.Parse(Words[2],CultureInfo.InvariantCulture),["visibleRows"]=int.Parse(Words[4],CultureInfo.InvariantCulture)};
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    /// <summary>
    /// 小さなゲームのフォルダーを作り、本物のビルドを動かす。間違いがあれば、その行の誤りとして止まる。直せば、ゲームの全部が組み立つ。もう一度と、画面ファイルを全部消した後は、画面を調べる段だけを動かす。
    /// </summary>
    internal static JsonObject Build(){
        var Folder=Directory.CreateTempSubdirectory("ui-binding-build-").FullName;
        try{
            Directory.CreateDirectory(Path.Combine(Folder,"Assets","UI"));
            Directory.CreateDirectory(Path.Combine(Folder,"Scenes"));
            // エンジンのソースを使うゲームとして組み立てる。
            File.WriteAllText(Path.Combine(Folder,"Directory.Build.props"),$"""<Project><Import Project="{Path.Combine(Root(),"Directory.Build.props")}" /></Project>""");
            File.WriteAllText(Path.Combine(Folder,"Directory.Build.targets"),$"""<Project><Import Project="{Path.Combine(Root(),"Directory.Build.targets")}" /></Project>""");
            File.WriteAllText(Path.Combine(Folder,"Game.csproj"),$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <Import Project="{Path.Combine(Root(),"build","CSharpGameEngine.Game.props")}" />
                </Project>
                """);
            File.WriteAllText(Path.Combine(Folder,"LogicalPrecision.cs"),"global using global::CSharpGameEngine.Numerics;\n");
            File.WriteAllText(Path.Combine(Folder,"Events.cs"),"""
                using CSharpGameEngine.Entities;
                namespace Game;
                internal readonly record struct 買う:IEvent;
                internal struct 店員:ISystem { public void Update(in 買う 知らせ){} }
                """);
            File.WriteAllText(Path.Combine(Folder,"Scenes","Main.json"),"""{"schemaVersion":3,"className":"Main","root":{"name":"Level","components":[{"type":"CSharpGameEngine.Runtime.Windows.UiScreen","members":{"Screen":"Assets/UI/店.cgeui","Look":"Assets/UI/店.cgeuitheme"}}]}}""");
            File.WriteAllText(Path.Combine(Folder,"Assets","UI","店.cgeuitheme"),"""{"schema":"cge-ui-theme/2","rules":{"menu":{},"item":{} }}""");
            var Screen=Path.Combine(Folder,"Assets","UI","店.cgeui");
            const string Right="""
                {"schema":"cge-ui/1","kind":"screen","name":"店","children":[{"kind":"menu","name":"外","children":[
                  {"kind":"item","name":"買う","text":"Buy","action":"買う"}
                ]}]}
                """;
            File.WriteAllText(Screen,Right.Replace("\"text\"","\"textt\"",StringComparison.Ordinal));
            var Wrong=Check(Folder,"Build");
            File.WriteAllText(Screen,Right);
            var Fixed=Check(Folder,"Build");
            var Again=Check(Folder,"CgeCheckUi");
            Directory.Delete(Path.Combine(Folder,"Assets"),true);
            File.WriteAllText(Path.Combine(Folder,"Scenes","Main.json"),"""{"schemaVersion":3,"className":"Main","root":{"name":"Level","components":[]}}""");
            var Without=Check(Folder,"CgeCheckUi");
            // 画面ファイルの無いゲームでは、調べる道具も組み立てない。
            static bool HasTool(string Output)=>Output.Contains("Cge.dll",StringComparison.Ordinal);
            var Errors=ErrorLine().Matches(Wrong.Output).Select(static Match=>Match.Value).Distinct().ToArray();
            return new(){
                ["stopsOnMistake"]=Wrong.Exit!=0?1:0,
                ["pointsAtTheLine"]=Errors.Length>0&&Errors.All(static Line=>Line.Contains("店.cgeui(2,",StringComparison.Ordinal))?1:0,
                ["passesAfterFix"]=Fixed.Exit==0&&Again.Exit==0?1:0,
                ["passesWithoutScreens"]=Without.Exit==0&&!HasTool(Without.Output)&&HasTool(Again.Output)?1:0
            };
        }finally{
            Directory.Delete(Folder,true);
        }
    }
    [GeneratedRegex(@"\S+\(\d+,\d+\): error CGEUI001: .+")]
    private static partial Regex ErrorLine();
    private static (int Exit,string Output)Check(string Folder,string Target)=>Start(new("dotnet"){ArgumentList={"build",Path.Combine(Folder,"Game.csproj"),"-restore","-t:"+Target,"-m:1","--nologo"},WorkingDirectory=Folder},600);

    private static int Changed(PngImage Left,PngImage Right){
        if(Left.Width!=Right.Width||Left.Height!=Right.Height){return Math.Max(Left.Width*Left.Height,Right.Width*Right.Height);}
        var Count=0;
        for(var Y=0;Y<Left.Height;Y++){
            for(var X=0;X<Left.Width;X++){
                var (A,B)=(Left.At(X,Y),Right.At(X,Y));
                if(Math.Abs(A.Item1-B.Item1)>2||Math.Abs(A.Item2-B.Item2)>2||Math.Abs(A.Item3-B.Item3)>2){Count++;}
            }
        }
        return Count;
    }

    private static (PngImage Picture,string Output)Run(string Folder,string Binding,string Menu){
        var Bin=Path.Combine(Root(),"tests","UiMenuProbe","bin","Debug");
        var Program=Directory.EnumerateFiles(Bin,"UiMenuProbe.exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var Picture=Path.Combine(Folder,Binding+".png");
        var Report=Path.Combine(Folder,Binding+".json");
        var Info=new ProcessStartInfo(Program){WorkingDirectory=Path.GetDirectoryName(Program)};
        // GPU による違いを避けるため、ソフト描画を使う。
        Info.Environment["CGE_GRAPHICS_ADAPTER"]="warp";
        Info.Environment["CGE_SCALABILITY_GI"]="Low";
        Info.Environment["CGE_SCALABILITY_REFLECTIONS"]="Low";
        Info.Environment["UI_PROBE"]=Menu;
        Info.Environment["UI_BINDING"]=Binding;
        Info.Environment["CGE_AUTOMATION_TICKS"]="1";
        Info.Environment["CGE_AUTOMATION_FRAMES"]="24";
        Info.Environment["CGE_AUTOMATION_CAPTURE"]=Picture;
        Info.Environment["CGE_AUTOMATION_REPORT"]=Report;
        var (Exit,Output)=Start(Info,70);
        if(Exit!=0){throw new InvalidOperationException($"{Binding} を実行できません。\n{Output}");}
        var Result=JsonNode.Parse(File.ReadAllText(Report))!;
        if(!(bool)Result["isWarp"]!||(int)Result["d3d12Errors"]!!=0){throw new InvalidOperationException($"{Binding} の描画の条件が違います。\n{Result["graphicsAdapter"]}");}
        return (PngImage.Read(File.ReadAllBytes(Picture)),Output);
    }
    private static (int Exit,string Output)Start(ProcessStartInfo Info,int Seconds){
        Info.UseShellExecute=false;
        Info.CreateNoWindow=true;
        Info.RedirectStandardOutput=true;
        Info.RedirectStandardError=true;
        Info.StandardOutputEncoding=System.Text.Encoding.UTF8;
        using var Child=Process.Start(Info)!;
        var Errors=Child.StandardError.ReadToEndAsync();
        var Output=Child.StandardOutput.ReadToEndAsync();
        if(!Child.WaitForExit(TimeSpan.FromSeconds(Seconds))){
            Child.Kill(true);
            throw new TimeoutException($"{Info.FileName} が終わりません。");
        }
        return (Child.ExitCode,Output.Result+"\n"+Errors.Result);
    }

    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。");
    }
}
