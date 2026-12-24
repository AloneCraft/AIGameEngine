using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;

/// <summary>「ゲームと同じ表示」の試験。絵が出ること、重なり、効果、ドラッグ、構成の変化、ビルドの失敗、速さ。</summary>
internal sealed partial class StudioGpuProbe {
    private const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    private bool Pictured=>(bool)this.Preview.GetType().GetProperty("ShowsPicture",Hidden)!.GetValue(this.Preview)!;
    private object? Running=>typeof(StudioPage).GetField("RunningView",Hidden)!.GetValue(this.Page);
    private int Pictures=>this.Running is { } View?(int)View.GetType().GetProperty("Pictures",Hidden)!.GetValue(View)!:0;
    /// <summary>いま下地にしている絵を頼んだ時点。新しい絵が画面に出るたびに替わる。</summary>
    private object? Shown=>this.Preview.GetType().GetField("PictureMoment",Hidden)!.GetValue(this.Preview);
    private string Notice=>this.Find<TextBlock>("GameViewNotice").Text;
    private async Task Until(Func<bool> Done,double Seconds,string Message){
        var Clock=Stopwatch.StartNew();
        while(!Done()){
            Require(Clock.Elapsed.TotalSeconds<Seconds,Message+" "+this.Notice+" "+this.Inside);
            await Task.Delay(50);
        }
    }
    /// <summary>失敗したときに出す、版を合わせる処理の状態。</summary>
    private string Inside=>string.Join(' ',new[]{"Matching","MatchAgain","ViewSwapping","ViewStale","ViewHidden","ViewBroken","ViewBuildFailed","LiveBuilding"}
        .Where(Name=>(bool)typeof(StudioPage).GetField(Name,Hidden)!.GetValue(this.Page)!).Append("絵 "+this.Pictures));
    /// <summary>間接光が落ち着き、描画が休むまで待つ。</summary>
    private async Task Rest(){
        await Task.Delay(250);
        for(var (Same,Before)=(0,this.Pictures);Same<3;){
            await Task.Delay(100);
            Same=this.Pictures==Before?Same+1:0;
            Before=this.Pictures;
        }
    }
    private void Press(string Name){
        var Button=this.Find<ToggleButton>(Name);
        if(Button is CheckBox Box){((IToggleProvider)new CheckBoxAutomationPeer(Box)).Toggle();}
        else{((IToggleProvider)new ToggleButtonAutomationPeer(Button)).Toggle();}
    }
    private async Task<SKBitmap> Settled(string Name){
        await this.Rest();
        return await this.Capture("game-"+Name);
    }
    /// <summary>2 枚の絵の、違う場所の重なり。1 なら同じ場所。</summary>
    private static double Overlap(SKBitmap A1,SKBitmap A2,SKBitmap B1,SKBitmap B2){
        static bool Apart(SKBitmap A,SKBitmap B,int X,int Y){
            var (P,Q)=(A.GetPixel(X,Y),B.GetPixel(X,Y));
            return Math.Abs(P.Red-Q.Red)+Math.Abs(P.Green-Q.Green)+Math.Abs(P.Blue-Q.Blue)>40;
        }
        var (Both,Either)=(0,0);
        for(var Y=60;Y<A1.Height-60;Y++){
            for(var X=0;X<A1.Width;X++){
                var (A,B)=(Apart(A1,A2,X,Y),Apart(B1,B2,X,Y));
                if(A&&B){Both++;}
                if(A||B){Either++;}
            }
        }
        return Both/(double)Math.Max(1,Either);
    }
    private void ShowText(JsonNode Scene,string Id)=>typeof(StudioPage).GetMethod("ShowSceneEdit",Hidden)!.Invoke(this.Page,
        [new Document("Scenes/Lvl_TopDown.json",this.Find<TextBox>("Code").Text,"試験"),Scene.ToJsonString(new(){WriteIndented=true}),Id]);
    private static string IdOf(JsonNode Scene,string Name)=>(string)Scene["root"]!["children"]!.AsArray().Single(Node=>(string?)Node!["name"]==Name)!["id"]!;

    private async Task OpenGameView(){
        var Clock=Stopwatch.StartNew();
        await this.OpenLevel();
        this.SetMotion(false);
        await this.Until(()=>this.Pictured,150,"ゲームと同じ表示になりません。");
        Console.WriteLine($"開いてからゲームと同じ表示になるまで {Clock.Elapsed.TotalSeconds:0.0} 秒");
        Require(this.Notice.Length==0,"表示できた後も、準備中の知らせが残っています。");
    }
    private async Task CheckGameBuild(){
        await this.OpenGameView();
        await this.CheckStructure();
    }
    private async Task CheckGameView(){
        await this.OpenGameView();
        if(Environment.GetEnvironmentVariable("STRESS")!=null){await Task.Delay(1500);return;}
        typeof(StudioPage).GetMethod("OpenViewMenu",Hidden)!.Invoke(this.Page,[this.Page,new RoutedEventArgs()]);
        await Task.Delay(400);
        using(await this.Capture("game-menu",this.Page)){}
        typeof(StudioPage).GetMethod("CloseMenus",Hidden)!.Invoke(this.Page,null);
        // 開いたまま何も触らないときの絵が、慣れる途中の白い画面で止まらないこと。
        using(var Opened=await this.Settled("opened"))
        using(var Bright=await this.CaptureLight("opened-light")){
            var (Game,Light)=(Mean(Opened),Mean(Bright));
            Console.WriteLine($"開いた直後の明るさ ゲーム {Game:0.000}、軽い表示 {Light:0.000}");
            Require(Math.Abs(Game-Light)<.2,"開いた直後の明るさが、軽い表示と大きく違います。");
        }
        await this.CheckPicture();
        await this.Rest();
        await this.CheckMovingMarks("game");
        await this.CheckEffects();
        await this.CheckGameDrag();
        await this.CheckSpeed();
        this.Press("LightViewButton");
        await Task.Delay(300);
        Require(!this.Pictured&&this.Running==null&&this.Notice.Length==0,"軽い表示に戻りません。");
        var Saved=JsonNode.Parse(File.ReadAllText(Environment.GetEnvironmentVariable("AIGE_STUDIO_SETTINGS")!))!;
        Require(!(bool)Saved["gameView"]!&&(int)Saved["viewEffects"]! is 15,"選んだ表示が設定に残りません。 "+Saved);
        Require(!this.Find<CheckBox>("EffectFog").IsEnabled,"軽い表示で、効果を選べてしまいます。");
    }

    private static double Mean(SKBitmap Shot){
        var (Sum,Count)=(0d,0);
        for(var Y=60;Y<Shot.Height-60;Y+=3){
            for(var X=0;X<Shot.Width;X+=3){
                var At=Shot.GetPixel(X,Y);
                Sum+=(At.Red+At.Green+At.Blue)/765d;
                Count++;
            }
        }
        return Sum/Count;
    }
    private async Task<SKBitmap> CaptureLight(string Name){
        this.Press("LightViewButton");
        await Task.Delay(400);
        var Shot=await this.Capture("game-"+Name);
        this.Press("GameViewButton");
        await this.Until(()=>this.Pictured,60,"もう一度選んでも、ゲームと同じ表示になりません。");
        return Shot;
    }

    /// <summary>軽い表示と同じ場所に同じ物が見え、輪郭もずれないこと。</summary>
    private async Task CheckPicture(){
        await this.Select("SM_Cylinder");
        this.Ask<object?>("Orbit",.12f,-.05f);
        using var Chosen=await this.Settled("chosen");
        await this.Select("DirectionalLight");
        using var Other=await this.Settled("other");
        this.Press("LightViewButton");
        await Task.Delay(400);
        using var LightOther=await this.Capture("game-other-light");
        await this.Select("SM_Cylinder");
        using var LightChosen=await this.Capture("game-chosen-light");
        this.Press("GameViewButton");
        await this.Until(()=>this.Pictured,60,"もう一度選んでも、ゲームと同じ表示になりません。");
        var Match=Overlap(Chosen,Other,LightChosen,LightOther);
        var Changed=Difference(Other,LightOther);
        Console.WriteLine($"選択の光と輪郭の重なり {Match:0.000}、軽い表示との違い {Changed:0.000}");
        Require(Match>.85,"選んだ物の輪郭が、ゲームの絵とずれています。");
        Require(Changed>.01,"ゲームの描画に替わっていません。");
    }

    /// <summary>効果を切ると見え方が変わり、戻すと元に戻ること。シーンの文字は変えない。</summary>
    private async Task CheckEffects(){
        // エンジンのブルームは、明るさが 1 を超えた所にだけ弱くかかる。差が見えるように、保存しない値で明るくする。
        var Text=this.Find<TextBox>("Code").Text;
        var Scene=JsonNode.Parse(Text)!;
        var Volume=Scene["root"]!["components"]!.AsArray().Single(Part=>((string)Part!["type"]!).EndsWith(".PostProcessVolume",StringComparison.Ordinal))!["members"]!.AsObject();
        Volume["BloomIntensity"]=8;
        Volume["ExposureCompensation"]=3.5;
        Scene["root"]!["components"]!.AsArray().Single(Part=>((string)Part!["type"]!).EndsWith(".VolumetricCloud",StringComparison.Ordinal))!["members"]!["Coverage"]=.3;
        this.ShowText(Scene,IdOf(Scene,"SM_Cylinder"));
        // 雲が入るように、空を見上げる。
        this.Ask<object?>("Orbit",0f,-.45f);
        await Task.Delay(300);
        var Shown=this.Find<TextBox>("Code").Text;
        using var All=await this.Settled("effects-all");
        foreach(var (Name,Least) in new[]{("EffectIndirect",.01),("EffectFog",.01),("EffectBloom",.001),("EffectClouds",.01)}){
            this.Press(Name);
            using var Without=await this.Settled("without-"+Name);
            this.Press(Name);
            using var Back=await this.Settled("with-"+Name);
            var (Gone,Kept)=(Difference(All,Without),Difference(All,Back));
            Console.WriteLine($"{Name} 切ったときの違い {Gone:0.0000}、戻したときの違い {Kept:0.0000}");
            Require(Gone>=Least&&Kept<Gone*.2,Name+" の入り切りが効きません。");
        }
        Require(this.Find<TextBox>("Code").Text==Shown,"効果を切ると、シーンが変わります。");
        this.ShowText(JsonNode.Parse(Text)!,IdOf(Scene,"SM_Cylinder"));
        this.Ask<object?>("Orbit",0f,.45f);
        await this.Rest();
    }

    /// <summary>ドラッグ中の物と太陽が、ゲームの絵でも動き、離した後と一致すること。やめると戻ること。</summary>
    private async Task CheckGameDrag(){
        await this.Select("SM_Cylinder");
        using var Before=await this.Settled("drag-0");
        var Start=this.Grab(0);
        await this.MoveMouse(Start);
        this.Mouse(Windows.UI.Input.Preview.Injection.InjectedInputMouseOptions.LeftDown);
        await this.MoveMouse(new(Start.X+30,Start.Y+4));
        await this.MoveMouse(new(Start.X+70,Start.Y+10));
        using var Early=await this.Capture("game-drag-1-early");
        using var During=await this.Settled("drag-2-during");
        this.Mouse(Windows.UI.Input.Preview.Injection.InjectedInputMouseOptions.LeftUp);
        await this.MoveMouse(new(8,this.Preview.ActualHeight*.5));
        using var After=await this.Settled("drag-3-after");
        var (Moved,Kept)=(Difference(Before,After),Difference(During,After));
        Console.WriteLine($"ドラッグ 動いた割合 {Moved:0.0000}、離した前後の差 {Kept:0.0000}、動かした直後の差 {Difference(Early,After):0.0000}");
        Require(Moved>.004&&Kept<Moved*.6,"ドラッグ中のゲームの絵と、離した後の絵が合いません。");
        Start=this.Grab(0);
        await this.MoveMouse(Start);
        this.Mouse(Windows.UI.Input.Preview.Injection.InjectedInputMouseOptions.LeftDown);
        await this.MoveMouse(new(Start.X-60,Start.Y));
        await Task.Delay(200);
        typeof(StudioPage).GetMethod("CancelGizmoDrag",Hidden)!.Invoke(this.Page,null);
        this.Mouse(Windows.UI.Input.Preview.Injection.InjectedInputMouseOptions.LeftUp);
        await this.MoveMouse(new(8,this.Preview.ActualHeight*.5));
        using var Back=await this.Settled("drag-4-cancel");
        Require(Difference(Back,After)<.004,$"途中でやめても、ゲームの絵が元に戻りません。 {Difference(Back,After):0.0000}");
        await this.Select("DirectionalLight");
        using var SunBefore=await this.Settled("sun-0");
        var (Center,_)=((Vector2,float))typeof(StudioPage).GetMethod("SunPlace",Hidden)!.Invoke(this.Page,null)!;
        await this.MoveMouse(new(Center.X,Center.Y));
        this.Mouse(Windows.UI.Input.Preview.Injection.InjectedInputMouseOptions.LeftDown);
        await this.MoveMouse(new(Center.X-60,Center.Y+50));
        using var SunDuring=await this.Settled("sun-1-during");
        this.Mouse(Windows.UI.Input.Preview.Injection.InjectedInputMouseOptions.LeftUp);
        await this.MoveMouse(new(8,this.Preview.ActualHeight*.5));
        using var SunAfter=await this.Settled("sun-2-after");
        (Moved,Kept)=(Difference(SunBefore,SunAfter),Difference(SunDuring,SunAfter));
        Console.WriteLine($"太陽 変わった割合 {Moved:0.0000}、離した前後の差 {Kept:0.0000}");
        Require(Moved>.05&&Kept<Moved*.1,"太陽を動かしている間のゲームの絵と、離した後の絵が合いません。");
        await this.Select("SM_Cylinder");
    }

    /// <summary>今の窓と、描く画素数が上限に届く広い窓で、速さを測る。</summary>
    private async Task CheckSpeed(){
        await this.CheckSpeedNow();
        var Window=this.Window!.AppWindow;
        var Before=Window.Size;
        Window.Resize(new Windows.Graphics.SizeInt32{Width=3400,Height=1400});
        await this.Rest();
        await this.CheckSpeedNow();
        Window.Resize(Before);
        await this.Rest();
    }
    /// <summary>視点を動かしている間に、新しい絵が届く間隔と、画面の 1 コマの長さ。止まっている間は描かないこと。</summary>
    private async Task CheckSpeedNow(){
        var (Arrivals,Frames)=(new List<double>(),new List<double>());
        var Clock=Stopwatch.StartNew();
        var (Last,LastFrame,Seen)=(0d,0d,this.Shown);
        void Drawn(object? Sender,object Args){
            var Now=Clock.Elapsed.TotalMilliseconds;
            Frames.Add(Now-LastFrame);
            LastFrame=Now;
            if(this.Shown!=Seen){
                Seen=this.Shown;
                Arrivals.Add(Now-Last);
                Last=Now;
            }
            this.Ask<object?>("Orbit",.004f,0f);
        }
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering+=Drawn;
        var (Began,First)=(Clock.Elapsed,this.Pictures);
        await Task.Delay(2500);
        var Rate=(this.Pictures-First)/(Clock.Elapsed-Began).TotalSeconds;
        using(await this.Capture("game-moving")){}
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering-=Drawn;
        Arrivals.Sort();
        Frames.Sort();
        Console.WriteLine($"視点を動かす間（{this.Preview.ActualWidth:0}×{this.Preview.ActualHeight:0}） 描いた絵 毎秒 {Rate:0} 枚、画面に出た絵の間隔 中央 {Arrivals[Arrivals.Count/2]:0.0}ms・遅い5% {Arrivals[Arrivals.Count*95/100]:0.0}ms、画面 中央 {Frames[Frames.Count/2]:0.0}ms・遅い5% {Frames[Frames.Count*95/100]:0.0}ms");
        Require(Arrivals[Arrivals.Count/2]<45,"ゲームと同じ表示が、視点の動きに追いつきません。");
        await this.Rest();
        var Idle=this.Pictures;
        await Task.Delay(600);
        Require(this.Pictures==Idle,"変化がないのに、描き続けています。");
    }

    /// <summary>何に時間がかかったかを、時刻と一緒に出す。</summary>
    private sealed class TimedLog:TraceListener {
        public override void Write(string? Message)=>Console.Write(Message);
        public override void WriteLine(string? Message)=>Console.WriteLine($"  {DateTime.Now:ss.fff} {Message}");
    }
    private string SceneFile=>Path.Combine(Options.Games,"Walk","Scenes","Lvl_TopDown.json");
    private string Broken=>Path.Combine(Options.Games,"Walk","StudioProbeBroken.cs");
    private void RestoreGame(){
        File.Delete(this.Broken);
        if(File.Exists(this.SceneFile+".probe")){File.Move(this.SceneFile+".probe",this.SceneFile,overwrite:true);}
    }
    private int? ViewProcess=>typeof(StudioPage).GetField("RunningView",Hidden)!.GetValue(this.Page) is { } View
        ?(int?)View.GetType().GetField("Client",Hidden)!.GetValue(View)?.GetType().GetProperty("ProcessId",Hidden)!.GetValue(View.GetType().GetField("Client",Hidden)!.GetValue(View)):null;
    private bool Stale=>(bool)typeof(StudioPage).GetField("ViewStale",Hidden)!.GetValue(this.Page)!;
    private object? Source=>typeof(StudioPage).GetField("ViewSource",Hidden)!.GetValue(this.Page);

    /// <summary>
    /// 物を足す、C# を直す、誤りを書く、のどれでも、保存とプロセスの作り直しを待たずに 3D 画面が合うこと。
    /// 誤りがある間は、前の版を描き続けて理由を出すこと。
    /// </summary>
    private async Task CheckStructure(){
        File.Copy(this.SceneFile,this.SceneFile+".probe",overwrite:true);
        Trace.Listeners.Add(new TimedLog());
        try{
            // 最初のコンパイルを裏で済ませる時間。
            await Task.Delay(25000);
            var Text=this.Find<TextBox>("Code").Text;
            var Before=File.ReadAllText(this.SceneFile);
            var Process=this.ViewProcess;
            using var Plain=await this.Settled("structure-0");
            var Scene=JsonNode.Parse(Text)!;
            var Copy=Scene["root"]!["children"]!.AsArray().Single(Node=>(string?)Node!["name"]=="SM_Cylinder")!.DeepClone();
            Copy["id"]=Guid.NewGuid().ToString();
            Copy["name"]="SM_CylinderCopy";
            var Place=Copy["components"]!.AsArray().Single(Part=>((string)Part!["type"]!).EndsWith(".Transform",StringComparison.Ordinal))!["members"]!["Position"]!;
            Place["U"]=(double)Place["U"]!+2;
            Scene["root"]!["children"]!.AsArray().Add(Copy);
            var Clock=Stopwatch.StartNew();
            this.ShowText(Scene,(string)Copy["id"]!);
            await this.Until(()=>this.Stale,5,"構成が変わったことに気づきません。");
            var Lost=false;
            await this.Until(()=>{Lost|=!this.Pictured;return !this.Stale&&this.Pictured&&this.Notice.Length==0;},40,"保存しないと、足した物がゲームの絵に出ません。");
            Console.WriteLine($"物を足してから、ゲームの絵に出るまで {Clock.Elapsed.TotalSeconds:0.0} 秒、途中で軽い表示に{(Lost?"なった":"ならない")}");
            Require(File.ReadAllText(this.SceneFile)==Before,"保存していないのに、シーンのファイルが変わりました。");
            Require(this.ViewProcess==Process,"物を足しただけで、描画のプロセスを作り直しました。");
            using(var Added=await this.Settled("structure-added")){Require(Difference(Plain,Added)>.001,"足した物が、ゲームの絵にありません。");}
            Clock.Restart();
            this.ShowText(JsonNode.Parse(Text)!,IdOf(JsonNode.Parse(Text)!,"SM_Cylinder"));
            await this.Until(()=>this.Stale,5,"構成を戻したことに気づきません。");
            await this.Until(()=>!this.Stale&&this.Pictured&&this.Notice.Length==0,40,"構成を元に戻しても、ゲームの絵に戻りません。");
            Console.WriteLine($"物を消してから、ゲームの絵が合うまで {Clock.Elapsed.TotalSeconds:0.0} 秒");
            // Studio の外で保存した誤り。
            Clock.Restart();
            File.WriteAllText(this.Broken,"this is not C#");
            await this.Until(()=>this.Notice.Contains("ビルドに失敗",StringComparison.Ordinal),40,"C# の誤りを知らせません。");
            Console.WriteLine($"C# に誤りを保存してから、知らせるまで {Clock.Elapsed.TotalSeconds:0.0} 秒");
            Require(this.Pictured&&this.Running!=null,"C# の誤りだけで、前の版の絵が消えました。");
            Require(this.Find<TextBox>("Inspector").Text.StartsWith("エラー",StringComparison.Ordinal),"ビルドに失敗した理由がログにありません。");
            await Task.Delay(300);
            using(await this.Capture("game-failed",this.Page)){}
            var Old=this.Source;
            Clock.Restart();
            File.WriteAllText(this.Broken,"namespace Walk;\npublic struct StudioProbePart{public int Amount=7;public StudioProbePart(){}}\n");
            await this.Until(()=>this.Source!=Old&&this.Notice.Length==0&&this.Pictured,40,"C# の誤りを直しても、新しい版になりません。");
            Console.WriteLine($"C# を直して保存してから、新しい版になるまで {Clock.Elapsed.TotalSeconds:0.0} 秒");
            Require(this.ViewProcess==Process,"C# を直しただけで、描画のプロセスを作り直しました。");
            await this.CheckBusyEdits(Text,Process);
            // 「実行」はシーンを保存する。
            await this.CheckRun();
        }finally{this.RestoreGame();}
    }
    private string Folder=>Path.Combine(Options.Games,"Walk");
    private async Task Calm(string Message){
        // 保存に気づくまでの間は、まだ前の版で落ち着いている。
        await Task.Delay(500);
        await this.Until(()=>!(bool)typeof(StudioPage).GetField("Matching",Hidden)!.GetValue(this.Page)!&&!(bool)typeof(StudioPage).GetField("ViewSwapping",Hidden)!.GetValue(this.Page)!
            &&!this.Stale&&this.Pictured&&this.Notice.Length==0,60,Message);
    }
    /// <summary>待たずに続けて編集しても、最後の状態に合い、プロセスも古い版も増えないこと。</summary>
    private async Task CheckBusyEdits(string Text,int? Process){
        // 作っている途中に、次々と保存する。最後だけ正しい。
        for(var Index=0;Index<12;Index++){
            File.WriteAllText(this.Broken,Index%3==1?"broken "+Index:$"namespace Walk;\npublic struct StudioProbePart{{public int Amount={Index};public StudioProbePart(){{}}}}\n");
            await Task.Delay(Index%4*170);
        }
        File.WriteAllText(this.Broken,"namespace Walk;\npublic struct StudioProbePart{public int Amount=99;public StudioProbePart(){}}\n");
        await this.Calm("続けて保存した後、最後の版に合いません。");
        // 物を足して、作り終わる前に消す。
        for(var Index=0;Index<4;Index++){
            var Scene=JsonNode.Parse(Text)!;
            var Copy=Scene["root"]!["children"]!.AsArray().Single(Node=>(string?)Node!["name"]=="SM_Cylinder")!.DeepClone();
            Copy["id"]=Guid.NewGuid().ToString();
            Scene["root"]!["children"]!.AsArray().Add(Copy);
            this.ShowText(Scene,(string)Copy["id"]!);
            await Task.Delay(120+Index*500);
            this.ShowText(JsonNode.Parse(Text)!,IdOf(JsonNode.Parse(Text)!,"SM_Cylinder"));
            await Task.Delay(200);
        }
        await this.Calm("足してすぐ消すのを繰り返した後、絵が合いません。");
        // 日本語と空白の名前のファイルを足し、名前を変え、消す。
        var (First,Second)=(Path.Combine(this.Folder,"Gameplay","試し 用.cs"),Path.Combine(this.Folder,"Gameplay","名前を 変えた.cs"));
        try{
            File.WriteAllText(First,"namespace Walk;\ninternal static class StudioProbeExtra{}\n");
            await this.Calm("ファイルを足した後、合いません。");
            File.Move(First,Second);
            await this.Calm("ファイルの名前を変えた後、合いません。");
        }finally{File.Delete(First);File.Delete(Second);}
        await this.Calm("ファイルを消した後、合いません。");
        // コンパイラーが落ちても、次の編集で起動し直す。
        var Live=typeof(StudioPage).GetField("Live",Hidden)!.GetValue(this.Page)!;
        var Game=(LiveGame)Live.GetType().GetField("Item1")!.GetValue(Live)!;
        using(var Child=System.Diagnostics.Process.GetProcessById((int)typeof(LiveGame).GetProperty("CompilerProcessId",Hidden)!.GetValue(Game)!)){Child.Kill();}
        var Before=this.Source;
        File.WriteAllText(this.Broken,"namespace Walk;\npublic struct StudioProbePart{public int Amount=7;public StudioProbePart(){}}\n");
        await this.Until(()=>this.Source!=Before,60,"コンパイラーが落ちた後、新しい版を作れません。");
        await this.Calm("コンパイラーが落ちた後、合いません。");
        Require(this.ViewProcess==Process,"続けて編集しただけで、描画のプロセスを作り直しました。");
        Console.WriteLine($"続けた編集の後に残っている古い版 {typeof(StudioPage).Assembly.GetType("AIGameEngine.Studio.GameView")!.GetProperty("Unreleased",Hidden)!.GetValue(this.Running)}");
        // 描画のプロセスが落ちたら、理由を出す。C# を保存すれば、元に戻る。
        using(var Child=System.Diagnostics.Process.GetProcessById(Process!.Value)){Child.Kill();}
        await this.Until(()=>this.Notice.Contains("軽い表示",StringComparison.Ordinal),20,"描画のプロセスが落ちたことを知らせません。");
        File.WriteAllText(this.Broken,"namespace Walk;\npublic struct StudioProbePart{public int Amount=8;public StudioProbePart(){}}\n");
        await this.Calm("描画のプロセスが落ちた後、保存しても戻りません。");
    }
    /// <summary>「実行」がビルドなしで始まり、押している間も編集できること。</summary>
    private async Task CheckRun(){
        await Task.Delay(1500);
        var Picture=Path.Combine(Output,"run.png");
        Environment.SetEnvironmentVariable("CGE_AUTOMATION_FRAMES","2");
        Environment.SetEnvironmentVariable("CGE_AUTOMATION_CAPTURE",Picture);
        try{
            foreach(var Prepared in new[]{false,true}){
                File.Delete(Picture);
                typeof(StudioPage).GetMethod("DropPrepared",Hidden)!.Invoke(this.Page,null);
                if(Prepared){
                    typeof(StudioPage).GetMethod("PrepareRun",Hidden)!.Invoke(this.Page,[this.Source!.GetType().GetProperty("Version")!.GetValue(this.Source)]);
                    await Task.Delay(15000);
                }
                var Clock=Stopwatch.StartNew();
                new ButtonAutomationPeer(this.Find<Button>("RunGameButton")).Invoke();
                Require(this.Find<ContentControl>("WorkArea").IsEnabled,"「実行」の間、画面を操作できません。");
                await this.Until(()=>File.Exists(Picture)&&new FileInfo(Picture).Length>0,60,"実行しても、絵が出ません。 "+this.Find<TextBlock>("Status").Text);
                Console.WriteLine($"「実行」から 2 コマ目の絵を保存するまで {Clock.Elapsed.TotalSeconds:0.0} 秒（先に用意{(Prepared?"した":"していない")}）");
                await Task.Delay(1500);
            }
        }finally{
            Environment.SetEnvironmentVariable("CGE_AUTOMATION_FRAMES",null);
            Environment.SetEnvironmentVariable("CGE_AUTOMATION_CAPTURE",null);
        }
    }
}
