using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>動かし続けて、絵を撮り、押せるゲーム。</summary>
internal interface IPortableGame:IDisposable{
    string Name{get;}
    /// <summary>ゲームが今までに書き出した行。止まっていれば例外を出す。</summary>
    IReadOnlyList<string> Lines{get;}
    byte[] Shot();
    /// <summary>描くフレームが進むまで待つ。</summary>
    void Rest();
    void Touch(int X,int Y);
    void Click(int X,int Y);
}
/// <summary>
/// tests/UiPortableProbe を Windows（CPU の描画）と、ブラウザーか Android で動かし、同じ場面の頂点、乱数、絵、指の操作を比べる。
/// 環境変数 <c>AIGE_UI_PICTURES</c> にフォルダーを書くと、撮った絵を残す。
/// </summary>
internal static class UiPortableProbe{
    private const string Game="UiPortableProbe",Mark="UIPROBE ";
    private const int Width=1920,Height=1080;
    /// <summary>電話の画面に近い細かさ。1 インチに 480 画素。</summary>
    private const int Density=480;
    /// <summary>Windows 版が、最後の場面を撮り終えるまで。</summary>
    private const int WindowsFrames=216;
    /// <summary>絵と三角形を比べる場面。</summary>
    private static readonly string[] Compared=["standard","cut","motion","early","scene","turning","touch"];
    /// <summary>「標準」の見た目で、開いた一覧が塗る広さ。</summary>
    private const int MenuWidth=190,MenuHeight=205;

    internal static JsonObject Web()=>Measure(static ()=>new WebGamePage(Path.Combine(GameRun.Root(),"tests",Game,"bin","web","wwwroot"),Width,Height,Density/160.0),true);
    internal static JsonObject Android()=>Measure(static ()=>new AndroidGameApp(Path.Combine(GameRun.Root(),"tests",Game,"bin","Android"),Width,Height,Density),false);

    /// <summary>
    /// 続けて撮った 3 枚の、隣どうしの違いの大きい方。箱は左右を往復するので、2 枚だけだと、折り返しの前と後で同じ場所に来て、止まって見えることがある。
    /// </summary>
    private static int Motion(IPortableGame Game,string Scene,PngImage Shot){
        var Most=0;
        for(var Index=0;Index<2;Index++){
            Game.Rest();
            var Next=Take(Game,Scene);
            Most=Math.Max(Most,UiGameRun.Changed(Shot,Next));
            Shot=Next;
        }
        return Most;
    }
    private static JsonObject Measure(Func<IPortableGame> Open,bool ChecksMouse){
        var Windows=WindowsRun();
        using var Other=Open();
        var Shots=new Dictionary<string,PngImage>();
        var Moving=0;
        var Held=0;
        var Unsettled=0;
        foreach(var Scene in Windows.Shots.Keys.ToArray()){
            Until(Other,"problems "+Scene+" ");
            var Shot=Take(Other,Scene);
            if(Scene=="moving"){
                // 3D を止めた画面と見分けるために、止まっていない時の動きも測る。
                Moving=Motion(Other,Scene,Shot);
            }else{
                Shot=Still(Other,Scene,Shot,ref Unsettled);
            }
            if(Scene=="held"){
                Held=Motion(Other,Scene,Shot);
            }
            Shots[Scene]=Shot;
            if(Scene!="touch"){Other.Click(1700,900);}
        }
        var Said=Told(Other.Lines);
        var (Apart,Count,Worst)=(0,0,new UiPictureGap(0,0,0));
        foreach(var Scene in Compared.Append("held")){
            var Mine=One(Said,"mesh "+Scene+" ");
            var Theirs=One(Windows.Said,"mesh "+Scene+" ");
            Count+=int.Parse(Theirs.Split(' ')[2],CultureInfo.InvariantCulture);
            if(Mine!=Theirs){
                Apart++;
                Console.WriteLine($"{Other.Name} の頂点が違います。\n Windows {Theirs}\n {Other.Name} {Mine}");
            }
        }
        foreach(var Scene in Compared){
            var Gap=UiPictureGap.Between(Windows.Shots[Scene],Shots[Scene]);
            Console.WriteLine($"{Scene} {Gap}");
            Worst=new(Math.Max(Worst.Mean,Gap.Mean),Math.Max(Worst.SeenPercent,Gap.SeenPercent),Math.Max(Worst.LoudPercent,Gap.LoudPercent));
        }
        var HeldMenu=UiPictureGap.Between(Windows.Shots["held"],Shots["held"],MenuWidth,MenuHeight);
        var Dice=One(Said,"dice ").Split(' ');
        var Result=new JsonObject{
            ["scenes"]=Compared.Length,["vertices"]=Count,["scenesWithOtherVertices"]=Apart,
            ["diceAnswers"]=int.Parse(Dice[1],CultureInfo.InvariantCulture),["diceTilts"]=int.Parse(Dice[6],CultureInfo.InvariantCulture),
            ["diceBroken"]=Dice[3..6].Sum(static Word=>int.Parse(Word,CultureInfo.InvariantCulture)),
            ["diceUnlikeWindows"]=Convert.ToInt32(One(Said,"dice ")!=One(Windows.Said,"dice ")),
            ["unreadFiles"]=Said.Concat(Windows.Said).Where(static Line=>Line.StartsWith("problems ",StringComparison.Ordinal)).Sum(static Line=>int.Parse(Line.Split(' ')[2],CultureInfo.InvariantCulture)),
            ["worstMeanGap"]=Worst.Mean,["worstSeenPercent"]=Worst.SeenPercent,["worstLoudPercent"]=Worst.LoudPercent,
            ["unsettledScenes"]=Unsettled,["movingChangedPixels"]=Moving,["heldChangedPixels"]=Held,["heldMenuSeenPercent"]=HeldMenu.SeenPercent
        };
        Fingers(Result,Other,ChecksMouse);
        if(Other is AndroidGameApp App){
            var Whole=Still(App,"whole",Take(App,"whole"),ref Unsettled);
            App.LoseSurface();
            Until(App,"lost 1");
            App.Rest();
            Result["afterLossChangedPixels"]=UiGameRun.Changed(Whole,Still(App,"after-loss",Take(App,"after-loss"),ref Unsettled));
            App.Home();
            App.Resume();
            Until(App,"problems standard ");
            Result["afterReturnChangedPixels"]=UiGameRun.Changed(Shots["standard"],Still(App,"standard-again",Take(App,"standard-again"),ref Unsettled));
            Result["unsettledScenes"]=Unsettled;
        }
        return Result;
    }

    // 「標準」の見た目の、横に並んだ「ファイル」「道具」「設定」。高さは 42 画素で、480 dpi では 2.2 mm しかない。
    private const int BagX=172,RowY=20,UnderRowY=70,FarX=1500,FarY=700;
    /// <summary>指で「道具」を押す、その少し下を押す、遠くを押す。</summary>
    private static void Fingers(JsonObject Result,IPortableGame Other,bool ChecksMouse){
        // 「道具」が開いている時の、道の書き出し。
        bool IsOpen()=>Told(Other.Lines).Last(static Line=>Line.StartsWith("at ",StringComparison.Ordinal)).StartsWith("at "+Uri.EscapeDataString("道具")+"|",StringComparison.Ordinal);
        Other.Touch(BagX,RowY);
        Result["fingerOpens"]=Convert.ToInt32(IsOpen());
        Keep(Other.Name+"-finger",Other.Shot());
        Other.Touch(FarX,FarY);
        Result["farFingerCloses"]=Convert.ToInt32(!IsOpen());
        Other.Touch(BagX,UnderRowY);
        Result["nearFingerOpens"]=Convert.ToInt32(IsOpen());
        Other.Touch(FarX,FarY);
        if(!ChecksMouse){return;}
        Other.Click(BagX,UnderRowY);
        Result["nearMouseOpens"]=Convert.ToInt32(IsOpen());
        Other.Click(BagX,RowY);
        Result["mouseOpens"]=Convert.ToInt32(IsOpen());
    }

    private static string[] Told(IEnumerable<string> Lines)=>Lines.Where(static Line=>Line.StartsWith(Mark,StringComparison.Ordinal)).Select(static Line=>Line[Mark.Length..].Trim()).ToArray();
    private static string One(string[] Said,string Start)=>Said.FirstOrDefault(Line=>Line.StartsWith(Start,StringComparison.Ordinal))??throw new InvalidOperationException($"「{Start}」の行がありません。\n{string.Join('\n',Said)}");
    private static void Until(IPortableGame Other,string Start){
        var Wait=Stopwatch.StartNew();
        while(!Told(Other.Lines).Any(Line=>Line.StartsWith(Start,StringComparison.Ordinal))){
            if(Wait.Elapsed>TimeSpan.FromMinutes(3)){throw new TimeoutException($"{Other.Name} で「{Start}」が出ません。\n{string.Join('\n',Other.Lines.TakeLast(30))}");}
            Thread.Sleep(500);
        }
    }
    private static PngImage Take(IPortableGame Other,string Scene){
        var Data=Other.Shot();
        Keep(Other.Name+"-"+Scene,Data);
        return Sized(Other.Name,Data);
    }
    private static PngImage Sized(string Name,byte[] Data){
        var Image=PngImage.Read(Data);
        if(Image.Width!=Width||Image.Height!=Height){throw new InvalidOperationException($"{Name} の絵の大きさが違います。{Image.Width}×{Image.Height}");}
        return Image;
    }
    /// <summary>
    /// 続けて撮った 2 枚が同じになるまで待つ。止まった場面でも、最後の 1 フレームが画面へ出るまでは時間がかかる。
    /// 止まらなければ、最後の絵を返して数える。画面の UI が出ていないと、奥で動く 3D が見えて止まらない。
    /// </summary>
    private static PngImage Still(IPortableGame Other,string Scene,PngImage Before,ref int Unsettled){
        for(var Try=0;Try<8;Try++){
            Other.Rest();
            var Now=Take(Other,Scene);
            if(UiGameRun.Changed(Before,Now)==0){return Now;}
            Before=Now;
        }
        Console.WriteLine($"{Other.Name} の「{Scene}」の絵が止まりません。");
        Unsettled++;
        return Before;
    }
    private static void Keep(string Name,byte[] Data){
        if(Environment.GetEnvironmentVariable("AIGE_UI_PICTURES") is not {Length:>0} Folder){return;}
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path.Combine(Folder,Name+".png"),Data);
    }

    /// <summary>Windows 版を、窓を出さずに動かす。機材による違いが出ないように、CPU で描く。</summary>
    private static (Dictionary<string,PngImage> Shots,string[] Said) WindowsRun(){
        var Folder=Directory.CreateTempSubdirectory("ui-portable-").FullName;
        try{
            var Program=Directory.EnumerateFiles(Path.Combine(GameRun.Root(),"tests",Game,"bin","Debug"),Game+".exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
            var Info=new ProcessStartInfo(Program){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=System.Text.Encoding.UTF8};
            foreach(var Variable in Info.Environment.Keys.Where(static Key=>Key.StartsWith("CGE_",StringComparison.OrdinalIgnoreCase)).ToArray()){Info.Environment.Remove(Variable);}
            var Report=Path.Combine(Folder,"report.json");
            foreach(var (Key,Value) in new[]{("CGE_GRAPHICS_ADAPTER","warp"),("CGE_SCALABILITY_GI","Low"),("CGE_SCALABILITY_REFLECTIONS","Low"),("CGE_AUTOMATION_TICKS","1"),("CGE_AUTOMATION_FRAMES",WindowsFrames.ToString(CultureInfo.InvariantCulture)),("CGE_AUTOMATION_CAPTURE",Path.Combine(Folder,"{frame}.png")),("CGE_AUTOMATION_REPORT",Report)}){Info.Environment[Key]=Value;}
            using var Child=Process.Start(Info)!;
            var Errors=Child.StandardError.ReadToEndAsync();
            var Output=Child.StandardOutput.ReadToEndAsync();
            if(!Child.WaitForExit(TimeSpan.FromMinutes(6))){
                Child.Kill(true);
                throw new TimeoutException("Windows 版が終わりません。");
            }
            if(Child.ExitCode!=0){throw new InvalidOperationException($"Windows 版を実行できません。\n{Errors.Result}\n{Output.Result}");}
            var Read=JsonNode.Parse(File.ReadAllText(Report))!;
            if(!(bool)Read["isWarp"]!||(int)Read["d3d12Errors"]!!=0){throw new InvalidOperationException($"描画の条件が違います。{Read["graphicsAdapter"]}");}
            var Said=Told(Output.Result.Split('\n'));
            var Shots=new Dictionary<string,PngImage>();
            foreach(var Words in Said.Where(static Line=>Line.StartsWith("ready ",StringComparison.Ordinal)).Select(static Line=>Line.Split(' '))){
                var Data=File.ReadAllBytes(Path.Combine(Folder,(int.Parse(Words[2],CultureInfo.InvariantCulture)+1).ToString("D4",CultureInfo.InvariantCulture)+".png"));
                Keep("Windows-"+Words[1],Data);
                Shots[Words[1]]=Sized("Windows",Data);
            }
            return (Shots,Said);
        }finally{
            Directory.Delete(Folder,true);
        }
    }
}
