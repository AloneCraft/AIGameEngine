using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 同じ画面を、ゲーム（<c>tests/UiMenuProbe</c>）と Studio の絵を撮る道具（<c>tools/UiPreview</c>）で映し、三角形の頂点の場所と色を比べる。
/// 画面は、値を直接書いた物を使う。道具はゲームの値を持たないためである。
/// </summary>
internal static class UiStudioProbe{
    internal static JsonObject Vertices(){
        var Folder=Directory.CreateTempSubdirectory("ui-studio-").FullName;
        try{
            var FromGame=Path.Combine(Folder,"game.txt");
            var FromTool=Path.Combine(Folder,"tool.txt");
            var Run=UiGameRun.Start(new Dictionary<string,string>{["UI_BINDING"]="plain",["UI_VERTICES"]=FromGame},60);
            // 道具には、ゲームが操作を終えた時の、開いている所と選んでいる部品を渡す。
            var Words=Run.Output.Split('\n').First(static Line=>Line.StartsWith("VERTICES\t",StringComparison.Ordinal)).TrimEnd().Split('\t');
            Shoot(Folder,FromTool,Words[1],Words[2]);
            var Game=File.ReadAllLines(FromGame).Select(WithoutLayer).ToArray();
            var Tool=File.ReadAllLines(FromTool).Select(WithoutLayer).ToArray();
            var Different=Math.Abs(Game.Length-Tool.Length)+Game.Zip(Tool).Count(static Pair=>Pair.First!=Pair.Second);
            Console.WriteLine($"開いている所「{Words[1]}」、選んでいる部品「{Words[2]}」。頂点はゲーム {Game.Length}、道具 {Tool.Length}、違う行 {Different}");
            return new JsonObject{["same"]=Flag(Different==0),["enough"]=Flag(Game.Length>100)};
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    /// <summary>
    /// 字の頂点の赤は、整数の所に描き方の番号を持つ（<c>UiMesh.Coded</c>）。番号のうち、字の絵を 1 枚の中のどの色に置いたかは、読んだ順で変わるので除く。
    /// </summary>
    private static string WithoutLayer(string Line){
        var Words=Line.Split(' ');
        var Red=float.Parse(Words[2],CultureInfo.InvariantCulture);
        if(Red>=1f){
            var Way=(int)Red;
            Words[2]=(Red-(Way-1)%4).ToString("F3",CultureInfo.InvariantCulture);
        }
        return string.Join(' ',Words);
    }

    private static int Flag(bool Value){
        if(Value){return 1;}
        return 0;
    }

    private static void Shoot(string Folder,string Dump,string Path_,string Selected){
        var Bin=Path.Combine(Root(),"tools","UiPreview","bin","Debug");
        var Program=Directory.EnumerateFiles(Bin,"UiPreview.exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var Game=Directory.EnumerateFiles(Path.Combine(Root(),"tests","UiMenuProbe","bin","Debug"),"UiMenuProbe.exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var Picture=Path.Combine(Folder,"tool.png");
        var Info=new ProcessStartInfo(Program){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
        foreach(var (Name,Value) in new (string,string)[]{
            ("CGE_GRAPHICS_ADAPTER","warp"),("CGE_AUTOMATION_TICKS","1"),("CGE_AUTOMATION_FRAMES","20"),("CGE_AUTOMATION_CAPTURE",Picture),
            // ゲームの出力のフォルダーには、画面と見た目と字体がそろっている。
            ("UI_PREVIEW_ROOT",Path.GetDirectoryName(Game)!),("UI_PREVIEW_SCREEN","Assets/結び付け/直書き.cgeui"),("UI_PREVIEW_LOOK","Assets/UI/標準.cgeuitheme"),
            ("UI_PREVIEW_PATH",Path_),("UI_PREVIEW_SELECTED",Selected),("UI_PREVIEW_DUMP",Dump),
        }){Info.Environment[Name]=Value;}
        using var Child=Process.Start(Info)!;
        var Errors=Child.StandardError.ReadToEndAsync();
        var Output=Child.StandardOutput.ReadToEndAsync();
        if(!Child.WaitForExit(TimeSpan.FromSeconds(300))){
            Child.Kill(true);
            throw new TimeoutException("絵を撮る道具が終わりません。");
        }
        if(Child.ExitCode!=0||!File.Exists(Dump)){throw new InvalidOperationException($"絵を撮る道具が失敗しました。\n{Errors.Result}\n{Output.Result}");}
    }

    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。");
    }
}
