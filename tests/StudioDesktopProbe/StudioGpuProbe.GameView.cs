using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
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
            Require(Clock.Elapsed.TotalSeconds<Seconds,Message+" "+this.Notice+" "+this.Inside+" "+this.Typing);
            await Task.Delay(50);
        }
    }
    /// <summary>
    /// 裏で行う、冷えたコンパイラーの最初の 1 回が終わるまで待つ。コアの数で大きく変わるので、決まった秒数では待たない。
    /// 期限を超えたら失敗にし、かかった時間は記録に出す。
    /// </summary>
    /// <param name="Field"><see cref="StudioPage"/> が持つ、版を作る部品の名前。</param>
    private async Task Warmed(string Field){
        var Clock=Stopwatch.StartNew();
        await this.Until(()=>{
            var Live=typeof(StudioPage).GetField(Field,Hidden)!.GetValue(this.Page);
            // デスクトップ側は、名前などとの組で持つ。
            if(Live is ITuple Parts){Live=Parts[0];}
            var Compiler=Live?.GetType().GetField("Compiler",Hidden)!.GetValue(Live);
            return Compiler!=null&&(bool)Compiler.GetType().GetField("Whole",Hidden)!.GetValue(Compiler)!;
        },240,"最初のコンパイルが、裏で終わりません。");
        Console.WriteLine($"最初のコンパイルが裏で終わるまで、さらに {Clock.Elapsed.TotalSeconds:0.0} 秒");
    }
    /// <summary>失敗したときに出す、版を合わせる処理の状態。</summary>
    private string Inside=>string.Join(' ',new[]{"Matching","MatchAgain","ViewSwapping","ViewStale","ViewHidden","BuildFailed","ViewFailed","LiveBuilding"}
        .Where(this.Is).Append("絵 "+this.Pictures));
    /// <summary>詳細の欄の作り直しを待たせている理由。入力の位置と、開いている小窓。</summary>
    private string Typing{
        get{
            var Focused=Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(this.Page.XamlRoot!);
            var Open=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(this.Page.XamlRoot!).Select(static Item=>Item.Child?.GetType().Name);
            var Path="";
            for(var At=Focused as DependencyObject;At!=null&&Path.Length<200;At=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(At)){Path+="<"+At.GetType().Name+(At as FrameworkElement)?.Name;}
            var Box=Focused as TextBox;
            return $"待ち {this.Is("DetailWaiting")}、名前の入力中 {typeof(StudioPage).GetField("EndRename",Hidden)!.GetValue(this.Page)!=null}、入力の位置 {Path}「{Box?.Text}」読むだけ {Box?.IsReadOnly}、小窓 {string.Join(',',Open)}";
        }
    }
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
        // 光の動きで絵が変わらないように、比べる絵を写す間だけ「動き」を切る。ふだんは入れておき、止まる不具合を見逃さない。
        var On=this.Find<CheckBox>("Motion").IsChecked==true;
        this.SetMotion(false);
        await this.Rest();
        try{return await this.Capture("game-"+Name);}
        finally{this.SetMotion(On);}
    }
    /// <summary>選んだ物の輪郭とギズモが、差し替えや「実行」の後も動き続けること。</summary>
    private async Task KeepsMoving(string When){
        await this.Select("SM_Cylinder");
        this.SetMotion(true);
        await Task.Delay(700);
        using var First=await this.Capture("moving-1");
        await Task.Delay(370);
        using var Second=await this.Capture("moving-2");
        var Changed=Difference(First,Second);
        Console.WriteLine($"{When}、選んだ物の光の動き {Changed:0.0000}（{this.Inside}）");
        Require(Changed>.0005,When+"、選んだ物の光とギズモが止まっています。");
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
        await this.Until(()=>this.Pictured,150,"ゲームと同じ表示になりません。");
        Console.WriteLine($"開いてからゲームと同じ表示になるまで {Clock.Elapsed.TotalSeconds:0.0} 秒");
        Require(this.Notice.Length==0,"表示できた後も、準備中の知らせが残っています。");
    }
    private async Task CheckGameBuild(){
        await this.OpenGameView();
        await this.KeepsMoving("開いた後");
        await this.CheckStructure();
    }
    private async Task CheckGameRun(){
        await this.OpenGameView();
        File.Copy(this.SceneFile,this.SceneFile+".probe",overwrite:true);
        Trace.Listeners.Add(new TimedLog());
        try{
            await this.KeepsMoving("開いた後");
            await this.CheckRunNow();
            await this.CheckRun();
        }finally{this.RestoreGame();}
    }
    /// <summary>C# を保存してすぐ「実行」を押しても、古い版ではなく、保存した C# が動くこと。</summary>
    private async Task CheckRunNow(){
        var Picture=Path.Combine(Output,"now.png");
        // 3D 画面の版は、この環境変数を持たないので書かない。
        void Save(int Value)=>File.WriteAllText(this.Broken,"namespace Walk;\nusing CSharpGameEngine.Entities;\n[SystemPhase(SystemPhase.Presentation)]\ninternal struct StudioProbeMarks:ISystem{private static int Count;public void Update(ref Transform Place){"
            +"if(System.Environment.GetEnvironmentVariable(\"STUDIO_PROBE_MARK\") is { } Mark&&System.Threading.Interlocked.Increment(ref Count)==1){System.IO.File.WriteAllText(Mark,\""+Value+"\");}}}\n");
        Save(0);
        // 冷えたコンパイラーの最初の 1 回は、コアが少ないと 1 分を超える。ここで確かめるのは、その後の速さ。
        await this.Calm("C# を足しても、新しい版になりません。",240);
        Environment.SetEnvironmentVariable("CGE_AUTOMATION_FRAMES","2");
        Environment.SetEnvironmentVariable("CGE_AUTOMATION_CAPTURE",Picture);
        Environment.SetEnvironmentVariable("STUDIO_PROBE_MARK",Picture+".txt");
        try{
            typeof(StudioPage).GetMethod("DropPrepared",Hidden)!.Invoke(this.Page,null);
            // 前の 4 回は続けて押す。後の 4 回は、次のプロセスの用意が済むだけの間を空ける。普段の使い方は、後のほうに近い。
            for(var Value=1;Value<=8;Value++){
                var Rested=Value>4;
                if(Rested){await Task.Delay(20000);}
                File.Delete(Picture);
                File.Delete(Picture+".txt");
                Save(Value);
                using var Used=new CpuShares();
                var Clock=Stopwatch.StartNew();
                new ButtonAutomationPeer(this.Find<Button>("RunGameButton")).Invoke();
                await this.Until(()=>File.Exists(Picture)&&new FileInfo(Picture).Length>0,60,"実行しても、絵が出ません。 "+this.Find<TextBlock>("Status").Text);
                Console.WriteLine($"C# を保存してすぐの「実行」 {Value}{(Rested?"（間を空けた）":"")}: 2 コマ目まで {Clock.Elapsed.TotalSeconds:0.0} 秒");
                Console.WriteLine("  その間の CPU 時間: "+Used.Take());
                Require(File.Exists(Picture+".txt")&&File.ReadAllText(Picture+".txt")==Value.ToString(),"保存した C# ではなく、前の版が動きました。");
                await Task.Delay(1500);
            }
        }finally{
            foreach(var Name in new[]{"CGE_AUTOMATION_FRAMES","CGE_AUTOMATION_CAPTURE","STUDIO_PROBE_MARK"}){Environment.SetEnvironmentVariable(Name,null);}
        }
        File.Delete(this.Broken);
        await this.Calm("足した C# を消しても、落ち着きません。");
    }
    private async Task CheckGameView(){
        await this.OpenGameView();
        this.SetMotion(false);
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
        await this.CheckTurnedDrag();
        await this.CheckStaleDrag();
        await this.CheckSwapDrag();
        await this.CheckSpeed();
        await this.CheckResizing();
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

    /// <summary>ドラッグの試験だけを行う。</summary>
    private async Task CheckDragOnly(){
        await this.OpenGameView();
        this.SetMotion(false);
        // 1 つが不合格でも、残りの条件を確かめる。
        var Failures=new List<string>();
        foreach(var Part in new[]{this.CheckGameDrag,this.CheckTurnedDrag,this.CheckStaleDrag,this.CheckSwapDrag}){
            try{await Part();}
            catch(InvalidDataException Error){
                Failures.Add(Error.Message);
                await this.ReleaseAxis();
                await this.Until(()=>!this.Stale&&this.Pictured,60,"試験の後、ゲームの絵に戻りません。");
            }
        }
        Require(Failures.Count==0,string.Join(Environment.NewLine,Failures));
    }
    private async Task HoldAxis(float Right,float Down,int Axis=0){
        // 前の試験が、回転や拡縮を選んだままにしていることがある。
        this.Press("MoveTool");
        await Task.Delay(50);
        var Start=this.Grab(Axis);
        await this.MoveMouse(Start);
        this.Mouse(Windows.UI.Input.Preview.Injection.InjectedInputMouseOptions.LeftDown);
        await this.MoveMouse(new(Start.X+Right*.4,Start.Y+Down*.4));
        await this.MoveMouse(new(Start.X+Right,Start.Y+Down));
    }
    private async Task ReleaseAxis(){
        this.Mouse(Windows.UI.Input.Preview.Injection.InjectedInputMouseOptions.LeftUp);
        await this.MoveMouse(new(8,this.Preview.ActualHeight*.5));
    }
    /// <summary>180° 回した物は、向きの値に指数表記の端数が出る。それでも、離す前に動くこと。</summary>
    private async Task CheckTurnedDrag(){
        // 奥の壁を持ち上げる。広いので、動いたかどうかがはっきり分かる。
        await this.Select("SM_Cube5");
        using var Before=await this.Settled("turned-0");
        await this.HoldAxis(0,-60,Axis:1);
        using var During=await this.Settled("turned-1-during");
        await this.ReleaseAxis();
        using var After=await this.Settled("turned-2-after");
        var (Moved,Kept)=(Difference(Before,After),Difference(During,After));
        Console.WriteLine($"180° 回した物のドラッグ 動いた割合 {Moved:0.0000}、離した前後の差 {Kept:0.0000}");
        Require(Moved>.02&&Kept<Moved*.3,"180° 回した物が、離すまで動きません。");
    }
    /// <summary>物を足した直後で、ゲームの描画とまだ合わない間も、離す前に動くこと。合えばゲームの絵に戻ること。</summary>
    private async Task CheckStaleDrag(){
        var Text=this.Find<TextBox>("Code").Text;
        var Scene=JsonNode.Parse(Text)!;
        var Copy=Scene["root"]!["children"]!.AsArray().Single(Node=>(string?)Node!["name"]=="SM_Cylinder")!.DeepClone();
        Copy["id"]=Guid.NewGuid().ToString();
        Copy["name"]="SM_CylinderCopy";
        Scene["root"]!["children"]!.AsArray().Add(Copy);
        this.ShowText(Scene,IdOf(Scene,"SM_Cylinder"));
        await this.Until(()=>this.Stale,5,"構成が変わったことに気づきません。");
        await this.HoldAxis(70,10);
        await Task.Delay(100);
        var (Stale,Pictured)=(this.Stale,this.Pictured);
        using(await this.Capture("stale-drag")){}
        Console.WriteLine($"構成を合わせている間のドラッグ 合わせている途中 {Stale}、前のゲームの絵のまま {Pictured}");
        Require(Stale,"ドラッグの前に構成が合ったので、確かめられません。");
        Require(!Pictured,"構成を合わせている間、ドラッグしても前の絵のままで、物が動きません。");
        await this.Until(()=>!this.Stale&&this.Pictured,60,"ドラッグの間に構成が合っても、ゲームの絵に戻りません。");
        using var During=await this.Settled("stale-1-during");
        await this.ReleaseAxis();
        await this.Until(()=>!this.Stale&&this.Pictured,60,"離した後、ゲームの絵に戻りません。");
        using var After=await this.Settled("stale-2-after");
        Console.WriteLine($"構成が合った後、離した前後の差 {Difference(During,After):0.0000}");
        this.ShowText(JsonNode.Parse(Text)!,IdOf(JsonNode.Parse(Text)!,"SM_Cylinder"));
        await this.Until(()=>!this.Stale&&this.Pictured&&this.Notice.Length==0,60,"構成を元に戻しても、ゲームの絵に戻りません。");
    }

    /// <summary>C# を保存して、描画のプロセスが新しい版を読み込んでいる間も、ドラッグに絵が付いてくること。</summary>
    private async Task CheckSwapDrag(){
        await this.Select("SM_Cylinder");
        await this.Rest();
        var Old=this.Source;
        try{
            File.WriteAllText(this.Broken,"namespace Walk;\npublic struct StudioProbePart{public int Amount=5;public StudioProbePart(){}}\n");
            await this.Until(()=>this.Source!=Old,60,"C# を保存しても、新しい版になりません。");
            var Start=this.Grab(0);
            await this.HoldAxis(20,0);
            var Moved=this.Preview.GetType().GetField("Moved",Hidden)!;
            var (Clock,Since,Longest,Light,Seen)=(Stopwatch.StartNew(),TimeSpan.Zero,TimeSpan.Zero,false,this.Shown);
            for(var Step=0;Clock.Elapsed.TotalSeconds<5;Step++){
                await this.MoveMouse(new(Start.X+20+Step%2*30,Start.Y));
                Light|=!this.Pictured;
                var Now=this.Shown;
                // 軽い表示は、いつもその場で動く。ゲームの絵は、新しい絵が届いたときだけ動く。
                if(!this.Pictured||!ReferenceEquals(Now,Seen)){(Seen,Since)=(Now,Clock.Elapsed);}
                if(Clock.Elapsed-Since>Longest){Longest=Clock.Elapsed-Since;}
            }
            Console.WriteLine($"版を替えている間のドラッグ 絵が止まった最長 {Longest.TotalMilliseconds:0} ms、軽い表示に{(Light?"なった":"ならない")}");
            Require(Moved.GetValue(this.Preview)!=null,"ドラッグが続いていません。");
            Require(Longest.TotalMilliseconds<600,$"版を替えている間、ドラッグしても {Longest.TotalMilliseconds:0} ms の間、物が動きません。");
            await this.ReleaseAxis();
            await this.Until(()=>this.Pictured&&this.Notice.Length==0,60,"離した後、ゲームの絵に戻りません。");
        }finally{File.Delete(this.Broken);}
        await this.Until(()=>this.Source==Old||(!this.Stale&&this.Pictured),60,"C# を元に戻しても、ゲームの絵に戻りません。");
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
    /// <summary>
    /// 窓の大きさを何度変えても、新しい絵が届き続けること。描画先を作り直すと、新しい画像が解放した画像と同じアドレスになることがある。
    /// そのとき古い画像を指したまま描くと、GPU が止まる。
    /// </summary>
    private async Task CheckResizing(){
        var Window=this.Window!.AppWindow;
        var Before=Window.Size;
        for(var Round=0;Round<12;Round++){
            Window.Resize(Round%2==0?new Windows.Graphics.SizeInt32{Width=3400,Height=1400}:Before);
            await this.Rest();
            var Old=this.Pictures;
            this.Ask<object?>("Orbit",Round%2==0?.02f:-.02f,0f);
            await this.Until(()=>this.Pictures>Old,10,$"大きさを {Round+1} 回変えた後、新しい絵が届きません。");
            await this.Rest();
        }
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
    private bool Is(string Name)=>(bool)typeof(StudioPage).GetField(Name,Hidden)!.GetValue(this.Page)!;
    private bool Stale=>this.Is("ViewStale");
    private object? Source=>typeof(StudioPage).GetField("ViewSource",Hidden)!.GetValue(this.Page);

    /// <summary>
    /// 物を足す、C# を直す、誤りを書く、のどれでも、保存とプロセスの作り直しを待たずに 3D 画面が合うこと。
    /// 誤りがある間は、前の版を描き続けて理由を出すこと。
    /// </summary>
    private async Task CheckStructure(){
        File.Copy(this.SceneFile,this.SceneFile+".probe",overwrite:true);
        Trace.Listeners.Add(new TimedLog());
        try{
            await this.Warmed("Live");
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
            // 部品だけを外す。物の数は変わらないので、描画のプロセスは気づけない。
            var Fewer=JsonNode.Parse(Text)!;
            var Parts=Fewer["root"]!["children"]!.AsArray().Single(Node=>(string?)Node!["name"]=="SM_Cylinder")!["components"]!.AsArray();
            Parts.Remove(Parts.Single(Part=>((string)Part!["type"]!).EndsWith(".StaticMesh",StringComparison.Ordinal)));
            using var Selected=await this.Settled("structure-part-before");
            var Whole=this.Source;
            Clock.Restart();
            this.ShowText(Fewer,IdOf(Fewer,"SM_Cylinder"));
            await this.Until(()=>this.Source!=Whole&&!this.Is("ViewSwapping")&&this.Notice.Length==0,40,"部品を外しても、新しい版になりません。");
            Console.WriteLine($"部品を外してから、ゲームの絵が合うまで {Clock.Elapsed.TotalSeconds:0.0} 秒");
            using(var Removed=await this.Settled("structure-part-removed")){Require(Difference(Selected,Removed)>.001,"外した部品が、ゲームの絵に残ります。");}
            this.ShowText(JsonNode.Parse(Text)!,IdOf(JsonNode.Parse(Text)!,"SM_Cylinder"));
            await this.Calm("外した部品を戻しても、合いません。");
            using(var Returned=await this.Settled("structure-part-returned")){Require(Difference(Selected,Returned)<.001,$"外した部品を戻しても、元の絵になりません。 {Difference(Selected,Returned):0.0000}");}
            Require(this.ViewProcess==Process,"部品を外しただけで、描画のプロセスを作り直しました。");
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
            await this.Until(()=>this.Source!=Old&&!this.Is("ViewSwapping")&&this.Notice.Length==0&&this.Pictured,40,"C# の誤りを直しても、新しい版になりません。");
            Console.WriteLine($"C# を直して保存してから、新しい版になるまで {Clock.Elapsed.TotalSeconds:0.0} 秒");
            Require(this.ViewProcess==Process,"C# を直しただけで、描画のプロセスを作り直しました。");
            await this.KeepsMoving("差し替えた後");
            await this.CheckBusyEdits(Text,Process);
            // 「実行」はシーンを保存する。
            await this.CheckRun();
        }finally{this.RestoreGame();}
    }
    private string Folder=>Path.Combine(Options.Games,"Walk");
    private async Task Calm(string Message,double Seconds=60){
        // 保存に気づくまでの間は、まだ前の版で落ち着いている。
        await Task.Delay(500);
        await this.Until(()=>!this.Is("Matching")&&!this.Is("ViewSwapping")&&!this.Stale&&this.Pictured&&this.Notice.Length==0,Seconds,Message);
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
        // 最初に描くときに失敗する版。前の版を描き続け、同じ中身を保存し直しても、知らせを消さない。
        const string Fails="namespace Walk;\nusing CSharpGameEngine.Entities;\n[SystemPhase(SystemPhase.Presentation)]\ninternal struct StudioProbeFails:ISystem{public void Update(ref Transform Place)=>throw new System.InvalidOperationException(\"probe-first-draw\");}\n";
        File.WriteAllText(this.Broken,Fails);
        await this.Until(()=>this.Notice.Contains("新しい版を始められない",StringComparison.Ordinal),60,"最初の描画で失敗したことを知らせません。");
        Require(this.Pictured&&this.ViewProcess==Process,"最初の描画で失敗したら、前の版の絵が消えました。");
        File.WriteAllText(this.Broken,Fails+"\n");
        await Task.Delay(300);
        File.WriteAllText(this.Broken,Fails);
        await Task.Delay(6000);
        Require(this.Notice.Contains("新しい版を始められない",StringComparison.Ordinal)&&this.Pictured,"同じ中身を保存し直すと、前の版を最新のように見せます。 "+this.Notice);
        File.WriteAllText(this.Broken,"namespace Walk;\npublic struct StudioProbePart{public int Amount=98;public StudioProbePart(){}}\n");
        await this.Calm("最初の描画の失敗を直しても、合いません。");
        Require(this.ViewProcess==Process,"最初の描画に失敗しただけで、描画のプロセスを作り直しました。");
        // コンパイラーが落ちても、次の編集で起動し直す。
        var Live=typeof(StudioPage).GetField("Live",Hidden)!.GetValue(this.Page)!;
        var Game=(LiveGame)Live.GetType().GetField("Item1")!.GetValue(Live)!;
        using(var Child=System.Diagnostics.Process.GetProcessById((int)typeof(LiveGame).GetProperty("CompilerProcessId",Hidden)!.GetValue(Game)!)){Child.Kill();}
        var Before=this.Source;
        File.WriteAllText(this.Broken,"namespace Walk;\npublic struct StudioProbePart{public int Amount=7;public StudioProbePart(){}}\n");
        await this.Until(()=>this.Source!=Before,60,"コンパイラーが落ちた後、新しい版を作れません。");
        await this.Calm("コンパイラーが落ちた後、合いません。");
        Require(this.ViewProcess==Process,"続けて編集しただけで、描画のプロセスを作り直しました。");
        // 失敗した版も含めて、すべて片付くこと。片付けは少し後に裏で行う。
        var Releasing=Stopwatch.StartNew();
        await this.Until(()=>typeof(StudioPage).Assembly.GetType("AIGameEngine.Studio.GameView")!.GetProperty("Unreleased",Hidden)!.GetValue(this.Running) is 0,20,"続けて編集すると、古い版がメモリに残ります。");
        Console.WriteLine($"続けた編集の後、古い版がすべて片付くまで {Releasing.Elapsed.TotalSeconds:0.0} 秒");
        // 描画のプロセスが落ちたら、理由を出す。C# を保存すれば、元に戻る。
        using(var Child=System.Diagnostics.Process.GetProcessById(Process!.Value)){Child.Kill();}
        await this.Until(()=>this.Notice.Contains("軽い表示",StringComparison.Ordinal),20,"描画のプロセスが落ちたことを知らせません。");
        File.WriteAllText(this.Broken,"namespace Walk;\npublic struct StudioProbePart{public int Amount=8;public StudioProbePart(){}}\n");
        await this.Calm("描画のプロセスが落ちた後、保存しても戻りません。");
        // 描く処理が終わらない版。直して保存すれば、返事を待つ時間の上限を待たずに戻る。
        File.WriteAllText(this.Broken,"namespace Walk;\nusing CSharpGameEngine.Entities;\n[SystemPhase(SystemPhase.Presentation)]\ninternal struct StudioProbeEndless:ISystem{public void Update(ref Transform Place){while(true){}}}\n");
        await this.Until(()=>this.Notice.Contains("新しい版を読み込んでいます",StringComparison.Ordinal),40,"差し替えに時間がかかっていることを知らせません。");
        await Task.Delay(1000);
        Require(this.Pictured,"差し替えを待つ間に、前の絵が消えました。");
        var Stuck=Stopwatch.StartNew();
        File.WriteAllText(this.Broken,"namespace Walk;\npublic struct StudioProbePart{public int Amount=9;public StudioProbePart(){}}\n");
        await this.Calm("終わらない処理を直して保存しても、戻りません。");
        Console.WriteLine($"終わらない処理を直してから、新しい版になるまで {Stuck.Elapsed.TotalSeconds:0.0} 秒");
        // 始まって少したってから終わらなくなる版。差し替えは済んでいるので、返事を待っている版はない。
        static string Draws(string Body)=>"namespace Walk;\nusing CSharpGameEngine.Entities;\n[SystemPhase(SystemPhase.Presentation)]\ninternal struct StudioProbeDraws:ISystem{private static int Count;public void Update(ref Transform Place){"+Body+"}}\n";
        File.WriteAllText(this.Broken,Draws("if(++Count>2000){while(true){}}"));
        await this.Until(()=>this.Is("ViewSwapping"),40,"新しい版を頼みません。");
        var Same=0;
        await this.Until(()=>{
            var Now=this.Pictures;
            (Same,this.LastPictures)=(!this.Is("ViewSwapping")&&Now==this.LastPictures?Same+1:0,Now);
            return Same>40;
        },40,"途中で終わらなくなる版が、止まりません。");
        Stuck.Restart();
        File.WriteAllText(this.Broken,"namespace Walk;\npublic struct StudioProbePart{public int Amount=10;public StudioProbePart(){}}\n");
        await this.Calm("途中で終わらなくなった版を直して保存しても、戻りません。");
        Console.WriteLine($"途中で終わらなくなった版を直してから、新しい版になるまで {Stuck.Elapsed.TotalSeconds:0.0} 秒");
        // 正しい版に差し替えている間に、誤りを保存する。差し替えが済んでも、誤りの知らせを消さない。
        File.WriteAllText(this.Broken,Draws("if(Count++==0){System.Threading.Thread.Sleep(6000);}"));
        await this.Until(()=>this.Is("ViewSwapping"),40,"新しい版を頼みません。");
        File.WriteAllText(this.Broken,"this is not C#");
        await this.Until(()=>this.Notice.Contains("ビルドに失敗",StringComparison.Ordinal),40,"差し替えの間の C# の誤りを知らせません。");
        Require(this.Is("ViewSwapping"),"誤りを知らせる前に、差し替えが終わりました。");
        await this.Until(()=>!this.Is("ViewSwapping"),40,"差し替えが終わりません。");
        await Task.Delay(1500);
        Require(this.Notice.Contains("ビルドに失敗",StringComparison.Ordinal),"前の版への差し替えが済むと、C# の誤りの知らせが消えます。 "+this.Notice);
        // 普通のビルドが要る「実行」に失敗しても、3D 画面の理由が残る。
        var Asset=Path.Combine(Directory.CreateDirectory(Path.Combine(this.Folder,"Assets")).FullName,"試し.txt");
        try{
            File.WriteAllText(Asset,"1");
            new ButtonAutomationPeer(this.Find<Button>("RunGameButton")).Invoke();
            await this.Until(()=>this.Is("LiveBuilding"),20,"普通のビルドを始めません。");
            Require(this.Notice.Contains("裏でビルド",StringComparison.Ordinal),"普通のビルドをしていることを知らせません。 "+this.Notice);
            await this.Until(()=>!this.Is("LiveBuilding"),90,"普通のビルドが終わりません。");
            await Task.Delay(500);
            Require(this.Notice.Contains("ビルドに失敗",StringComparison.Ordinal),"「実行」に失敗すると、3D 画面の理由が消えます。 "+this.Notice);
        }finally{Directory.Delete(Path.GetDirectoryName(Asset)!,true);}
        File.WriteAllText(this.Broken,"namespace Walk;\npublic struct StudioProbePart{public int Amount=11;public StudioProbePart(){}}\n");
        await this.Until(()=>this.Is("LiveBuilding"),20,"普通のビルドに失敗した後、作り直しません。");
        await this.Calm("普通のビルドに失敗した後、直して保存しても戻りません。");
        Require(!this.Is("CatalogStale"),"誤りを直しても、詳細の欄に失敗の知らせが出ます。");
        await this.CheckTyping();
    }
    private int LastPictures;
    /// <summary>数値を打っている間に型の一覧が新しくなっても、打った文字を失わず、終えてから欄を作り直すこと。</summary>
    private async Task CheckTyping(){
        var Area=this.Find<FrameworkElement>("ComponentView");
        var Kind=typeof(StudioPage).Assembly.GetType("AIGameEngine.Studio.NumberCell")!;
        IEnumerable<DependencyObject> Under(DependencyObject At)=>Enumerable.Range(0,Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(At)).Select(Index=>Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(At,Index)).SelectMany(Child=>Under(Child).Prepend(Child));
        // 欄を作り直した直後は、まだ画面に組み上がっていない。
        await this.Until(()=>Under(Area).Any(Kind.IsInstanceOfType),5,"選んだ物の数値の欄がありません。");
        var Cell=Under(Area).First(Kind.IsInstanceOfType);
        var Box=(TextBox)Kind.BaseType!.GetProperty("Box",Hidden)!.GetValue(Cell)!;
        Kind.BaseType!.GetMethod("Begin",Hidden)!.Invoke(Cell,null);
        await Task.Delay(100);
        var Before=this.Find<TextBox>("Code").Text;
        Box.Text="1+";
        typeof(StudioPage).GetMethod("RefreshTypes",Hidden)!.Invoke(this.Page,null);
        await Task.Delay(1200);
        Require(Under(Area).Contains(Cell)&&Box.Text=="1+"&&!Box.IsReadOnly,"打っている間に型の一覧が新しくなると、打った文字が消えます。");
        // マウスの下に出る説明の吹き出しは、入力ではない。
        var Tip=new ToolTip{Content="説明"};
        ToolTipService.SetToolTip(this.Find<TextBlock>("Status"),Tip);
        Tip.IsOpen=true;
        await Task.Delay(100);
        Kind.BaseType!.GetMethod("Finish",Hidden)!.Invoke(Cell,[false]);
        await this.Until(()=>!Under(Area).Contains(Cell)&&!this.Is("DetailWaiting"),5,"打ち終わっても、欄を作り直しません。");
        Require(Tip.IsOpen,"吹き出しを出したままにする確認が、できていません。");
        Tip.IsOpen=false;
        ToolTipService.SetToolTip(this.Find<TextBlock>("Status"),null);
        Require(this.Find<TextBox>("Code").Text==Before,"取り消した入力で、シーンの値が変わりました。");
        // 名前を打っている間も同じ。
        typeof(StudioPage).GetMethod("RenameNode",Hidden)!.Invoke(this.Page,[false]);
        var Rename=typeof(StudioPage).GetField("EndRename",Hidden)!;
        typeof(StudioPage).GetMethod("RefreshTypes",Hidden)!.Invoke(this.Page,null);
        await Task.Delay(1000);
        Require(Rename.GetValue(this.Page)!=null,"名前を打っている間に型の一覧が新しくなると、打った名前が消えます。");
        ((Action<bool>)Rename.GetValue(this.Page)!)(false);
        await this.Until(()=>!this.Is("DetailWaiting"),5,"名前を打ち終わっても、欄を作り直しません。");
        // 値を変えた直後に欄を作り直しても、3D 画面にはその値を渡す。
        await this.Until(()=>Under(Area).Any(Kind.IsInstanceOfType),5,"作り直した後、数値の欄がありません。");
        var Fresh=Under(Area).First(Kind.IsInstanceOfType);
        Kind.BaseType!.GetMethod("Begin",Hidden)!.Invoke(Fresh,null);
        ((TextBox)Kind.BaseType!.GetProperty("Box",Hidden)!.GetValue(Fresh)!).Text="1.25";
        await Task.Delay(100);
        Kind.BaseType!.GetMethod("Finish",Hidden)!.Invoke(Fresh,[true]);
        typeof(StudioPage).GetMethod("RefreshDetail",Hidden)!.Invoke(this.Page,null);
        await this.Until(()=>!this.Is("DetailWaiting"),5,"値を変えた後、欄を作り直しません。");
        await Task.Delay(500);
        var Written=this.Find<TextBox>("Code").Text;
        Require(Written!=Before,"変えた値が、シーンに入りません。");
        var Given=typeof(StudioPage).GetField("ViewportDocument",Hidden)!.GetValue(this.Page)!;
        Require((string?)Given.GetType().GetProperty("Text")!.GetValue(Given)==Written,"値を変えた直後に欄を作り直すと、3D 画面に古い値が残ります。");
        // この後の「実行」を、変更のないシーンで測る。
        this.Find<TextBox>("Code").Text=Before;
        typeof(StudioPage).GetMethod("RefreshDetail",Hidden)!.Invoke(this.Page,null);
        await this.Calm("値を戻しても、3D 画面が落ち着きません。");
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
            // 経路の地図があるゲームで壁を動かしたら、動かす前に地図を焼き直す。
            var Map=Directory.EnumerateFiles(Path.Combine(this.Folder,"bin","Debug"),"*.cgenav",SearchOption.AllDirectories).Single();
            var (OldMap,OldText)=(File.ReadAllBytes(Map),this.Find<TextBox>("Code").Text);
            var Scene=JsonNode.Parse(OldText)!;
            var Wall=Scene["root"]!["children"]!.AsArray().Single(Node=>(string?)Node!["name"]=="SM_Cylinder")!;
            Wall["components"]!.AsArray().Single(Part=>((string)Part!["type"]!).EndsWith(".Transform",StringComparison.Ordinal))!["members"]!["Position"]!["U"]=1.5;
            this.ShowText(Scene,(string)Wall["id"]!);
            foreach(var Name in new[]{"壁を動かした後","続けてもう一度"}){
                await Task.Delay(3000);
                File.Delete(Picture);
                typeof(StudioPage).GetMethod("DropPrepared",Hidden)!.Invoke(this.Page,null);
                var Clock=Stopwatch.StartNew();
                new ButtonAutomationPeer(this.Find<Button>("RunGameButton")).Invoke();
                await this.Until(()=>File.Exists(Picture)&&new FileInfo(Picture).Length>0,90,"実行しても、絵が出ません。 "+this.Find<TextBlock>("Status").Text);
                Console.WriteLine($"{Name}の「実行」から 2 コマ目まで {Clock.Elapsed.TotalSeconds:0.0} 秒");
            }
            await this.KeepsMoving("「実行」の後");
            Require(!File.ReadAllBytes(Map).AsSpan().SequenceEqual(OldMap),"壁を動かしても、経路の地図が前のままです。");
        }finally{
            Environment.SetEnvironmentVariable("CGE_AUTOMATION_FRAMES",null);
            Environment.SetEnvironmentVariable("CGE_AUTOMATION_CAPTURE",null);
        }
    }
}
