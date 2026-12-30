using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 画面ファイルのメニューを、tests/UiMenuProbe を窓を出さずに動かした絵の点から調べる。
/// 見る場所は、見本（標準.cgeuitheme）の値から手で計算した。帯は高さ 40、一覧は縁 4、行は高さ 40、字は 22。
/// </summary>
internal static class UiMenuProbe{
    private static readonly (int,int,int) Paper=(0xF9,0xF9,0xF9),Chosen=(0xCC,0xE4,0xF7),Line=(0x5A,0x5A,0x5A);

    internal static JsonObject Windows(){
        // 場面から指せるように、見本の写しをゲームに置いている。手計算は見本の物なので、違っていたら調べない。
        foreach(var Name in new[]{"メニュー.cgeui","標準.cgeuitheme"}){
            var Sample=File.ReadAllText(Path.Combine(Root(),"tests","Engine.Tests","Ui","見本","Assets","UI",Name));
            if(File.ReadAllText(Path.Combine(Root(),"tests","UiMenuProbe","Assets","UI",Name))!=Sample){throw new InvalidOperationException($"{Name} が見本と違います。");}
        }
        var Folder=Directory.CreateTempSubdirectory("ui-menu-probe-").FullName;
        try{
            var Before=Read(Run(Folder,"never").Picture);
            var (Picture,Output)=Run(Folder,"open");
            var After=Read(Run(Folder,"closed").Picture);
            var Image=Read(Picture);
            if(Image.Width!=1920||Image.Height!=1080){throw new InvalidOperationException($"絵の大きさが違います。{Image.Width}×{Image.Height}");}
            if(!Output.Contains("PROBE problems 0",StringComparison.Ordinal)){throw new InvalidOperationException("読めないファイルがあります。\n"+Output);}
            var Top=FirstAt(1080,Y=>Y>0&&!Near(Image.At(2,Y),Chosen));
            var Lines=Enumerable.Range(Top+2,300).Where(Y=>Near(Image.At(10,Y),Line)).ToArray();
            return new(){
                ["barWidthPixels"]=Enumerable.Range(0,1920).TakeWhile(X=>Near(Image.At(X,2),Paper)||Near(Image.At(X,2),Chosen)).Count(),
                ["barHeightPixels"]=Enumerable.Range(0,1080).TakeWhile(Y=>Near(Image.At(1500,Y),Paper)).Count(),
                ["submenuTopPixels"]=Top,
                ["submenuLeftPixels"]=FirstAt(1920,X=>Image.At(X,60)!=Before.At(X,60)),
                // 「残す」のまとまりの上と下の線の間は、ちょうど 1 行になる。一覧の下の縁は数えない。
                ["rowPitchPixels"]=Lines.Length<2?0:Lines[1]-Lines[0],
                ["missingGlyphs"]=Missing(Image),
                ["selectionReached"]=Output.Contains("PROBE at ファイル|別の窓で開く",StringComparison.Ordinal)&&Near(Image.At(6,86),Chosen)&&Near(Image.At(6,46),Paper)?1:0,
                ["changedPixelsAfterClose"]=Changed(Before,After)
            };
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    internal static JsonObject Cost(){
        var Folder=Directory.CreateTempSubdirectory("ui-menu-probe-").FullName;
        try{
            var Output=Run(Folder,"cost").Output;
            var Words=Output.Split('\n').First(Line=>Line.StartsWith("PROBE cost ",StringComparison.Ordinal)).Trim().Split(' ');
            return new(){
                ["buildAndLayoutMilliseconds"]=double.Parse(Words[2],CultureInfo.InvariantCulture),
                ["drawnParts"]=int.Parse(Words[3],CultureInfo.InvariantCulture),
                ["visibleRows"]=int.Parse(Words[4],CultureInfo.InvariantCulture)
            };
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    /// <summary>条件に合う最初の点。無ければ -1 にして、「違う場所」という結果にする。</summary>
    private static int FirstAt(int Count,Func<int,bool> Is)=>Enumerable.Range(0,Count).Where(Is).DefaultIfEmpty(-1).First();

    /// <summary>字のある升目のうち、地の色しか無い数。全角の 1 字は 22 点の幅になる。</summary>
    private static int Missing(PngImage Image){
        // 左上の角、字の数。印が付くのは「上書き保存」だけなので、その行だけ字が 22 点右へずれる。
        (int X,int Y,int Count)[] Labels=[(12,0,4),(16,44,4),(16,84,6),(38,124,5),(16,164,4)];
        var Count=0;
        foreach(var (X,Y,Letters) in Labels){
            for(var Index=0;Index<Letters;Index++){
                var Ink=0;
                for(var Row=Y+4;Row<Y+36;Row++){
                    for(var Column=X+Index*22;Column<X+(Index+1)*22;Column++){
                        if(Image.At(Column,Row).Item1<150){Ink++;}
                    }
                }
                if(Ink<15){Count++;}
            }
        }
        return Count;
    }

    private static bool Near((int R,int G,int B) Color,(int R,int G,int B) Other)=>Math.Abs(Color.R-Other.R)<=2&&Math.Abs(Color.G-Other.G)<=2&&Math.Abs(Color.B-Other.B)<=2;

    private static int Changed(PngImage Before,PngImage After){
        if(Before.Width!=After.Width||Before.Height!=After.Height){return Math.Max(Before.Width*Before.Height,After.Width*After.Height);}
        var Count=0;
        for(var Y=0;Y<Before.Height;Y++){
            for(var X=0;X<Before.Width;X++){
                if(!Near(Before.At(X,Y),After.At(X,Y))){Count++;}
            }
        }
        return Count;
    }

    private static PngImage Read(string Picture)=>PngImage.Read(File.ReadAllBytes(Picture));

    private static (string Picture,string Output) Run(string Folder,string Mode){
        var Bin=Path.Combine(Root(),"tests","UiMenuProbe","bin","Debug");
        var Program=Directory.EnumerateFiles(Bin,"UiMenuProbe.exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var Picture=Path.Combine(Folder,Mode+".png");
        var Info=new ProcessStartInfo(Program){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=System.Text.Encoding.UTF8};
        // GPU による違いを避けるため、ソフト描画を使う。
        Info.Environment["CGE_GRAPHICS_ADAPTER"]="warp";
        Info.Environment["CGE_SCALABILITY_GI"]="Low";
        Info.Environment["CGE_SCALABILITY_REFLECTIONS"]="Low";
        Info.Environment["UI_PROBE"]=Mode;
        Info.Environment["CGE_AUTOMATION_TICKS"]="1";
        Info.Environment["CGE_AUTOMATION_FRAMES"]="24";
        Info.Environment["CGE_AUTOMATION_CAPTURE"]=Picture;
        Info.Environment["CGE_AUTOMATION_REPORT"]=Path.Combine(Folder,Mode+".json");
        using var Child=Process.Start(Info)!;
        var Errors=Child.StandardError.ReadToEndAsync();
        var Output=Child.StandardOutput.ReadToEndAsync();
        if(!Child.WaitForExit(TimeSpan.FromSeconds(70))){
            Child.Kill(true);
            throw new TimeoutException($"{Mode} が終わりません。");
        }
        if(Child.ExitCode!=0){throw new InvalidOperationException($"{Mode} を実行できません。\n{Errors.Result}\n{Output.Result}");}
        var Report=JsonNode.Parse(File.ReadAllText(Path.Combine(Folder,Mode+".json")))!;
        if(!(bool)Report["isWarp"]!||(int)Report["d3d12Errors"]!!=0){
            throw new InvalidOperationException($"{Mode} の描画の条件が違います。\n{Report["graphicsAdapter"]}");
        }
        return (Picture,Output.Result);
    }

    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。");
    }
}
