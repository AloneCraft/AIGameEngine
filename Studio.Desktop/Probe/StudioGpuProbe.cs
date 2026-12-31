using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;

/// <summary>
/// 本物の GPU で 3D 画面を描き、画像の画素で表示を確かめる。ビルド済みのゲームが入ったフォルダーを渡す。
/// 本物の窓が画面に出る。ビルドの試験だけはゲームを書き換え、最後に戻す。途中で止まったときは、次の試験の始めに戻す。
/// </summary>
internal sealed partial class StudioGpuProbe(WorkspaceOptions Options,string Output,StudioGpuProbe.Part Test):Application{
    /// <summary>軽い表示、ゲームと同じ表示、その中のドラッグだけ、構成の変化とビルド、ブラウザーでの「実行」、エンジンのデモ、窓の上段。</summary>
    internal enum Part{Light,View,Drag,Build,Run,Browser,Demo,TitleBar}
    private Window? Window;
    private StudioPage Page=null!;
    private InputInjector Injector=null!;

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        // 軽い表示の試験では、裏でゲームをビルドしたり描いたりさせない。
        File.WriteAllText(Environment.GetEnvironmentVariable("AIGE_STUDIO_SETTINGS")!,new JsonObject{["gameView"]=Test is not (Part.Light or Part.TitleBar)}.ToJsonString());
        if(Test is not (Part.Demo or Part.TitleBar)){this.RestoreGame();}
        this.Page=new StudioPage(Options);
        this.Window=new Window{Content=this.Page};
        this.Page.AttachWindow(this.Window);
        this.Page.Loaded+=async (_,_)=>{
            try{
                IgnoreHostInput();
                switch(Test){
                    case Part.View:await this.CheckGameView();break;
                    case Part.Drag:await this.CheckDragOnly();break;
                    case Part.Build:await this.CheckGameBuild();break;
                    case Part.Run:await this.CheckGameRun();break;
                    case Part.Browser:await this.CheckBrowserRun();break;
                    case Part.Demo:await this.CheckDemo();break;
                    case Part.TitleBar:await this.CheckTitleBar();break;
                    default:await this.Check();break;
                }
                Console.WriteLine("GPU で 3D 画面を確認しました。 "+Output);
            }catch(Exception Error){
                Console.Error.WriteLine(Error);
                Environment.ExitCode=1;
            }finally{this.Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }

    /// <summary>PC を使っている人のマウスとキーを、試験の窓に届かせない。試験の操作は Uno の中へ直接送るので、影響を受けない。</summary>
    private static void IgnoreHostInput(){
        if(!OperatingSystem.IsWindows()){return;}
        using var Own=System.Diagnostics.Process.GetCurrentProcess();
        Require(Own.MainWindowHandle!=0,"試験の窓が見つかりません。");
        EnableWindow(Own.MainWindowHandle,false);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnableWindow(nint Window,bool Enable);

    private T Find<T>(string Name) where T:FrameworkElement=>(T)this.Page.FindName(Name);
    private static void Require(bool Condition,string Message){
        if(!Condition){throw new InvalidDataException(Message);}
    }

    private async Task<SKBitmap> Capture(string Name,FrameworkElement? Area=null){
        var Bitmap=new RenderTargetBitmap();
        await Bitmap.RenderAsync(Area??this.Find<Grid>("ViewportDock"));
        var Info=new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul);
        using var Image=SKImage.FromPixelCopy(Info,(await Bitmap.GetPixelsAsync()).ToArray());
        using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
        File.WriteAllBytes(Path.Combine(Output,Name+".png"),Png.ToArray());
        return SKBitmap.FromImage(Image);
    }

    // ---- マウス。OS には送らず、Uno の中だけに送る。 ----

    private FrameworkElement Preview=>(FrameworkElement)((ContentControl)this.Find<Grid>("MainViewport").Children[0]).Content!;
    private T Ask<T>(string Name,params object[] Values)=>(T)this.Preview.GetType().GetMethod(Name,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(this.Preview,Values)!;
    private (Vector3 Position,Quaternion Rotation) Pose=>((Vector3,Quaternion))this.Preview.GetType().GetProperty("ViewPose",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(this.Preview)!;
    /// <param name="Wheel">ホイールの量。Uno は、縦の移動量として受け取る。</param>
    private void Mouse(InjectedInputMouseOptions Options,int Wheel=0)=>
        this.Injector.InjectMouseInput([new InjectedInputMouseInfo{MouseOptions=Options,DeltaY=Wheel}]);
    private Point Pointer;
    private async Task MoveMouse(Point ToScene){
        var To=this.Preview.TransformToVisual(null).TransformPoint(ToScene);
        this.Injector.InjectMouseInput([new InjectedInputMouseInfo{MouseOptions=InjectedInputMouseOptions.Move,
            DeltaX=(int)Math.Round(To.X-this.Pointer.X),DeltaY=(int)Math.Round(To.Y-this.Pointer.Y)}]);
        this.Pointer=new(this.Pointer.X+Math.Round(To.X-this.Pointer.X),this.Pointer.Y+Math.Round(To.Y-this.Pointer.Y));
        await Task.Delay(40);
    }

    /// <summary>右は見回す、中は平行移動、ホイールは近づく。つかんだ場所がポインターに付いてくること。</summary>
    private async Task CheckView(){
        var From=new Point(this.Preview.ActualWidth*.5,this.Preview.ActualHeight*.6);
        var Before=this.Pose;
        await this.MoveMouse(From);
        this.Mouse(InjectedInputMouseOptions.MiddleDown);
        await this.MoveMouse(new(From.X+60,From.Y+20));
        await this.MoveMouse(new(From.X+120,From.Y+40));
        this.Mouse(InjectedInputMouseOptions.MiddleUp);
        var Panned=this.Pose;
        Require(Panned.Rotation==Before.Rotation,"中ボタンのドラッグで、視点の向きが変わりました。");
        Require(Vector3.Distance(Panned.Position,Before.Position)>.1f,"中ボタンのドラッグで、視点が動きません。");
        await this.MoveMouse(new(From.X+200,From.Y));
        Require(this.Pose==Panned,"中ボタンを離した後も、視点が動きます。");
        // つかんだ場所（床の上）の投影先が、ポインターと同じだけ動いたこと。
        var Forward=Vector3.Transform(Vector3.UnitZ,Before.Rotation);
        var Height=(float)this.Preview.ActualHeight;
        var Shift=Panned.Position-Before.Position;
        var Local=Vector3.Transform(Shift,Quaternion.Inverse(Before.Rotation));
        Require(Math.Abs(Vector3.Dot(Shift,Forward))<.001f&&Math.Abs(-Local.X/Local.Y-3)<.02f,"平行移動の向きがポインターと合いません。 "+Local);
        this.Mouse(InjectedInputMouseOptions.Wheel,120);
        await Task.Delay(40);
        Require(Vector3.Dot(this.Pose.Position-Panned.Position,Forward)>.01f,"ホイールで近づきません。");
        var Turned=this.Pose;
        this.Mouse(InjectedInputMouseOptions.RightDown);
        await this.MoveMouse(new(From.X+230,From.Y));
        this.Mouse(InjectedInputMouseOptions.RightUp);
        Require(this.Pose.Rotation!=Turned.Rotation&&this.Pose.Position==Turned.Position,"右ドラッグで見回せません。");
        await this.MoveMouse(From);
    }

    // ---- 選択とギズモ ----

    private object Gizmo=>typeof(StudioPage).GetField("ViewGizmo",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(this.Page)!;
    private T AskGizmo<T>(string Name,params object[] Values)=>(T)this.Gizmo.GetType().GetMethod(Name,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(this.Gizmo,Values)!;
    private Point Grab(int Axis){
        var At=this.AskGizmo<Vector2?>("GrabPoint",Axis)??throw new InvalidDataException("軸が画面にありません。");
        return new(At.X,At.Y);
    }
    private JsonObject TransformOf(string Name)=>JsonNode.Parse(this.Find<TextBox>("Code").Text)!["root"]!["children"]!.AsArray()
        .Single(Node=>(string?)Node!["name"]==Name)!["components"]!.AsArray().Single(Component=>((string)Component!["type"]!).EndsWith(".Transform",StringComparison.Ordinal))!["members"]!.AsObject();
    /// <summary>色の違う画素の割合。文字と道具が重なる端は除く。</summary>
    private static double Difference(SKBitmap A,SKBitmap B){
        var Count=0;
        var Total=0;
        for(var Y=30;Y<A.Height-30;Y+=2){
            for(var X=0;X<A.Width;X+=2){
                var (P,Q)=(A.GetPixel(X,Y),B.GetPixel(X,Y));
                Total++;
                if(Math.Abs(P.Red-Q.Red)+Math.Abs(P.Green-Q.Green)+Math.Abs(P.Blue-Q.Blue)>24){Count++;}
            }
        }
        return Count/(double)Total;
    }
    private void SetMotion(bool On){
        var Motion=this.Find<CheckBox>("Motion");
        if(Motion.IsChecked!=On){((IToggleProvider)new CheckBoxAutomationPeer(Motion)).Toggle();}
    }

    private async Task CheckSelectionLight(){
        await this.Select("SM_Cylinder");
        for(var Step=0;Step<7;Step++){
            await this.MoveMouse(new(this.Preview.ActualWidth*.5,this.Preview.ActualHeight*.5));
            this.Mouse(InjectedInputMouseOptions.Wheel,120);
        }
        await Task.Delay(700);
        using var First=await this.Capture("light-1");
        await Task.Delay(400);
        using var Second=await this.Capture("light-2");
        Require(Difference(First,Second)>.001,"選択の光が動きません。");
        this.SetMotion(false);
        await Task.Delay(150);
        using var Still=await this.Capture("light-still");
        await Task.Delay(300);
        using var StillAgain=await this.Capture("light-still-2");
        Require(Difference(Still,StillAgain)==0,"動きを切っても、3D 画面が動きます。");
        // 動きがなくても、白く明るい輪郭で選択が分かること。
        this.Ask<object?>("HighlightNode",-1);
        await Task.Delay(100);
        using var Plain=await this.Capture("light-none");
        Require(Difference(Still,Plain)>.005,"動きを切ると、選択した物が分かりません。");
        await this.Select("SM_Cube");
        await this.Select("SM_Cylinder");
    }

    /// <summary>ドラッグ中に物がその場で動き、離した後の読み込み結果と一致すること。離すまでシーンの文字は変わらない。</summary>
    private async Task CheckDrag(string Tool,string Member,int Axis,Vector2 By){
        var Button=this.Find<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>(Tool);
        ((IToggleProvider)new Microsoft.UI.Xaml.Automation.Peers.ToggleButtonAutomationPeer(Button)).Toggle();
        await Task.Delay(120);
        var Start=this.Grab(Axis);
        using var Before=await this.Capture(Member+"-0");
        await this.MoveMouse(Start);
        // PC が混んでいると、次の 1 枚が遅れて届く。1 秒までは待ち、それでも変わらなければ不合格にする。
        var Waiting=System.Diagnostics.Stopwatch.StartNew();
        var Changed=false;
        while(!Changed&&Waiting.ElapsedMilliseconds<1000){
            await Task.Delay(60);
            using var Hover=await this.Capture(Member+"-1-hover");
            Changed=Difference(Before,Hover)>.0001;
        }
        Require(Changed,Member+": 重ねた軸の色が変わりません。");
        Console.WriteLine($"{Member} 軸に重ねてから色が変わるまで {Waiting.ElapsedMilliseconds} ms 以内");
        var Text=this.Find<TextBox>("Code").Text;
        var Old=this.TransformOf("SM_Cylinder")[Member]!.ToJsonString();
        this.Mouse(InjectedInputMouseOptions.LeftDown);
        for(var Step=1;Step<=4;Step++){await this.MoveMouse(new(Start.X+By.X*Step/4,Start.Y+By.Y*Step/4));}
        await Task.Delay(80);
        using var During=await this.Capture(Member+"-2-drag");
        Console.WriteLine(this.Find<TextBlock>("Status").Text);
        Require(this.Find<TextBox>("Code").Text==Text,Member+": 離す前にシーンが変わりました。");
        this.Mouse(InjectedInputMouseOptions.LeftUp);
        await this.MoveMouse(new(8,this.Preview.ActualHeight*.5));
        for(var Attempt=0;Attempt<100&&this.Find<TextBlock>("SceneNotice").Text.Length>0;Attempt++){await Task.Delay(30);}
        await Task.Delay(150);
        using var After=await this.Capture(Member+"-3-after");
        var New=this.TransformOf("SM_Cylinder")[Member]!.ToJsonString();
        var (Moved,Kept)=(Difference(Before,After),Difference(During,After));
        Console.WriteLine($"{Member} {Old} → {New}  動いた割合 {Moved:0.0000}、離した前後の差 {Kept:0.0000}");
        Require(Old!=New,Member+": 値が変わりません。");
        Require(Moved>.004&&Kept<Moved*.6,Member+": ドラッグ中の見た目と、離した後の形が合いません。");
        // 途中でやめると、元に戻ること。
        Text=this.Find<TextBox>("Code").Text;
        Start=this.Grab(Axis);
        await this.MoveMouse(Start);
        this.Mouse(InjectedInputMouseOptions.LeftDown);
        await this.MoveMouse(new(Start.X+By.X,Start.Y+By.Y));
        typeof(StudioPage).GetMethod("CancelGizmoDrag",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(this.Page,null);
        this.Mouse(InjectedInputMouseOptions.LeftUp);
        await this.MoveMouse(new(8,this.Preview.ActualHeight*.5));
        await Task.Delay(100);
        using var Back=await this.Capture(Member+"-4-cancel");
        Require(this.Find<TextBox>("Code").Text==Text&&Difference(Back,After)<.0005,Member+": 途中でやめても元に戻りません。");
    }

    /// <summary>太陽を動かすと、離す前に光と空が変わり、保存する回転から読み直しても同じ見た目になること。</summary>
    private async Task CheckSun(){
        await this.Select("DirectionalLight");
        Require(this.Find<TextBlock>("SunNotice").Visibility==Visibility.Visible&&this.Find<TextBlock>("SunNotice").Text.Contains("連動中",StringComparison.Ordinal),"太陽だと分かる説明がありません。");
        using var Before=await this.Capture("sun-0");
        var (Center,Radius)=((Vector2,float))typeof(StudioPage).GetMethod("SunPlace",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(this.Page,null)!;
        var Old=this.TransformOf("DirectionalLight")["Rotation"]!.ToJsonString();
        await this.MoveMouse(new(Center.X,Center.Y));
        this.Mouse(InjectedInputMouseOptions.LeftDown);
        await this.MoveMouse(new(Center.X-30,Center.Y+20));
        await this.MoveMouse(new(Center.X-60,Center.Y+50));
        await Task.Delay(80);
        using var During=await this.Capture("sun-1-drag");
        Require(this.TransformOf("DirectionalLight")["Rotation"]!.ToJsonString()==Old,"離す前に太陽の値が変わりました。");
        this.Mouse(InjectedInputMouseOptions.LeftUp);
        await this.MoveMouse(new(8,this.Preview.ActualHeight*.5));
        for(var Attempt=0;Attempt<100&&this.Find<TextBlock>("SceneNotice").Text.Length>0;Attempt++){await Task.Delay(30);}
        await Task.Delay(150);
        using var After=await this.Capture("sun-2-after");
        var (Moved,Kept)=(Difference(Before,After),Difference(During,After));
        Console.WriteLine($"太陽 {Old} → {this.TransformOf("DirectionalLight")["Rotation"]!.ToJsonString()}  {this.Find<TextBlock>("Status").Text}  変わった割合 {Moved:0.0000}、離した前後の差 {Kept:0.0000}");
        Require(Moved>.05&&Kept<Moved*.1,"太陽を動かしている間の見た目と、離した後の見た目が合いません。");

        // Ctrl+L は、ほかの物を選んだまま使える。Ctrl を離すと終わり、しばらくしてギズモが消える。
        await this.Select("SM_Cylinder");
        var Host=(Control)this.Find<Grid>("MainViewport").Children[0];
        Host.Focus(FocusState.Programmatic);
        await this.MoveMouse(new(100,100));
        Old=this.TransformOf("DirectionalLight")["Rotation"]!.ToJsonString();
        this.Injector.InjectKeyboardInput([new InjectedInputKeyboardInfo{VirtualKey=(ushort)Windows.System.VirtualKey.Control}]);
        this.Injector.InjectKeyboardInput([new InjectedInputKeyboardInfo{VirtualKey=(ushort)Windows.System.VirtualKey.L}]);
        await this.MoveMouse(new(110,100));
        await this.MoveMouse(new(160,60));
        await Task.Delay(60);
        (await this.Capture("sun-3-key")).Dispose();
        this.Injector.InjectKeyboardInput([new InjectedInputKeyboardInfo{VirtualKey=(ushort)Windows.System.VirtualKey.L,KeyOptions=InjectedInputKeyOptions.KeyUp}]);
        this.Injector.InjectKeyboardInput([new InjectedInputKeyboardInfo{VirtualKey=(ushort)Windows.System.VirtualKey.Control,KeyOptions=InjectedInputKeyOptions.KeyUp}]);
        await Task.Delay(120);
        Require(this.TransformOf("DirectionalLight")["Rotation"]!.ToJsonString()!=Old,"Ctrl+L で太陽が動きません。");
        Require(this.Find<TextBlock>("EntityTitle").Text=="SM_Cylinder","Ctrl+L で、選んでいた物が変わりました。");
        var Label=(FrameworkElement)this.Find<Canvas>("GizmoCanvas").Children[3];
        Require(Label.Visibility==Visibility.Visible,"離した直後に太陽のギズモが消えました。");
        await Task.Delay(3200);
        Require(Label.Visibility==Visibility.Collapsed,"太陽のギズモが消えません。");
    }

    /// <summary>暗い方の平行光源は太陽にならず、向きだけを変えられること。</summary>
    private async Task CheckOtherLight(){
        var Code=this.Find<TextBox>("Code").Text;
        var Scene=JsonNode.Parse(Code)!;
        var Children=Scene["root"]!["children"]!.AsArray();
        var Copy=Children.Single(Node=>(string?)Node!["name"]=="DirectionalLight")!.DeepClone();
        Copy["id"]=Guid.NewGuid().ToString();
        Copy["name"]="FillLight";
        foreach(var Component in Copy["components"]!.AsArray()){
            if(((string)Component!["type"]!).EndsWith(".Transform",StringComparison.Ordinal)){Component["members"]!["Position"]=JsonNode.Parse("""{"R":-4,"U":4,"F":0}""");}
            if(((string)Component["type"]!).EndsWith(".DirectionalLight",StringComparison.Ordinal)){Component["members"]!["Illuminance"]=JsonNode.Parse("""{"Lux":2}""");}
        }
        // 先に書いてあっても、暗ければ太陽にしない。
        Children.Insert(0,Copy);
        typeof(StudioPage).GetMethod("ShowSceneEdit",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(this.Page,
            [new Document("Scenes/Lvl_TopDown.json",Code,"試験"),Scene.ToJsonString(),(string)Copy["id"]!]);
        await Task.Delay(100);
        for(var Attempt=0;Attempt<100&&this.Find<TextBlock>("SceneNotice").Text.Length>0;Attempt++){await Task.Delay(30);}
        await Task.Delay(200);
        (await this.Capture("light-unlinked")).Dispose();
        Require(this.Find<TextBlock>("SunNotice").Text.Contains("連動していません",StringComparison.Ordinal),"暗い方の光源が太陽として扱われます。");
        Require((string?)this.Gizmo.GetType().GetField("Mode",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(this.Gizmo)=="Rotation","連動しない光源に回転の扇が出ません。");
        await this.Select("DirectionalLight");
        Require(this.Find<TextBlock>("SunNotice").Text.Contains("連動中",StringComparison.Ordinal),"明るい方の光源が太陽になりません。");
    }

    /// <summary>ドラッグ中の描画が、画面の更新に追いつくか測る。</summary>
    private async Task MeasureDrag(){
        await this.Select("SM_Cylinder");
        var Start=this.Grab(0);
        await this.MoveMouse(Start);
        this.Mouse(InjectedInputMouseOptions.LeftDown);
        var Frames=new List<double>();
        var Clock=System.Diagnostics.Stopwatch.StartNew();
        var Next=new TaskCompletionSource();
        void Drawn(object? Sender,object Args)=>Next.TrySetResult();
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering+=Drawn;
        for(var Step=0;Step<90;Step++){
            var From=Clock.Elapsed.TotalMilliseconds;
            var Swing=Step%2==0?3:-3;
            this.Injector.InjectMouseInput([new InjectedInputMouseInfo{MouseOptions=InjectedInputMouseOptions.Move,DeltaX=Swing,DeltaY=Swing}]);
            Next=new();
            await Next.Task;
            Frames.Add(Clock.Elapsed.TotalMilliseconds-From);
        }
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering-=Drawn;
        typeof(StudioPage).GetMethod("CancelGizmoDrag",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(this.Page,null);
        this.Mouse(InjectedInputMouseOptions.LeftUp);
        Frames.Sort();
        Console.WriteLine($"ドラッグ中の 1 コマ（{this.Preview.ActualWidth:0}×{this.Preview.ActualHeight:0}） 中央 {Frames[45]:0.0}ms、遅い方から 5% {Frames[85]:0.0}ms");
        Require(Frames[45]<40,"ドラッグ中の描画が、画面の更新に追いつきません。");
    }

    /// <summary>3D 画面の明るさがゲームと合うこと。床と影の色は、同じシーンを Windows のゲームで撮った値。</summary>
    private async Task CheckBrightness(){
        async Task<SKColor[]> Look(string Name){
            using var Shot=await this.Capture(Name);
            // 上から、日なたの床、日かげの床、奥の壁の日かげ。
            return [Shot.GetPixel(80,250),Shot.GetPixel(472,430),Shot.GetPixel(60,170)];
        }
        static int Apart(SKColor A,SKColor B)=>Math.Max(Math.Max(Math.Abs(A.Red-B.Red),Math.Abs(A.Green-B.Green)),Math.Abs(A.Blue-B.Blue));
        var Text=this.Find<TextBox>("Code").Text;
        async Task Edit(Action<JsonObject>? Volume,double Lux){
            var Scene=JsonNode.Parse(Text)!;
            JsonObject Members(JsonNode Node,string Type)=>Node["components"]!.AsArray()
                .Single(Component=>((string)Component!["type"]!).EndsWith(Type,StringComparison.Ordinal))!["members"]!.AsObject();
            Volume?.Invoke(Members(Scene["root"]!,".PostProcessVolume"));
            var Sun=Scene["root"]!["children"]!.AsArray().Single(Node=>(string?)Node!["name"]=="DirectionalLight")!;
            Members(Sun,".DirectionalLight")["Illuminance"]=new JsonObject{["Lux"]=Lux};
            typeof(StudioPage).GetMethod("ShowSceneEdit",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(this.Page,
                [new Document("Scenes/Lvl_TopDown.json",this.Find<TextBox>("Code").Text,"試験"),Scene.ToJsonString(),(string)Sun["id"]!]);
            await Task.Delay(100);
            for(var Attempt=0;Attempt<100&&this.Find<TextBlock>("SceneNotice").Text.Length>0;Attempt++){await Task.Delay(30);}
            await Task.Delay(200);
        }
        static void Manual(JsonObject Volume){Volume["ExposureMethod"]="Manual";Volume["MinEv100"]=2.5;}
        await this.Select("SM_Cylinder");
        var Chosen=await Look("bright-0");
        SKColor[] Game=[new(168,165,164),new(25,37,60),new(75,81,96)];
        Console.WriteLine($"明るさ Studio {string.Join(" ",Chosen)} ／ ゲーム {string.Join(" ",Game)}");
        for(var Index=0;Index<3;Index++){Require(Apart(Chosen[Index],Game[Index])<=20,"3D 画面の明るさがゲームと違います。");}
        await this.Select("DirectionalLight");
        var Plain=await Look("bright-1-other");
        for(var Index=0;Index<3;Index++){Require(Apart(Plain[Index],Chosen[Index])<=1,"物を選ぶと、ほかの場所の明るさが変わります。");}
        await Edit(null,24);
        var Automatic=Apart((await Look("bright-2-auto"))[0],Plain[0]);
        await Edit(Manual,6);
        var Fixed=await Look("bright-3-manual");
        await Edit(Manual,24);
        var Locked=Apart((await Look("bright-4-manual"))[0],Fixed[0]);
        Console.WriteLine($"太陽を 4 倍にしたときの床の差  自動 {Automatic}、手動 {Locked}");
        Require(Locked>Automatic*1.5,"自動の露出が働いていないか、手動の露出で明るさが固定されません。");
        await Edit(null,6);
        Require(Apart((await Look("bright-5-back"))[0],Plain[0])<=1,"露出を戻しても、明るさが戻りません。");
        await this.Select("SM_Cylinder");
    }

    private async Task Select(string Name){
        var Nodes=this.Find<ListView>("Nodes");
        Nodes.SelectedItem=Nodes.Items.Cast<Grid>().First(Row=>((SceneEntry)Row.Tag).Name==Name);
        await Task.Delay(300);
    }

    private async Task OpenLevel(){
        this.Injector=InputInjector.TryCreate()??throw new InvalidOperationException("試験用の入力を作れません。");
        this.Find<CheckBox>("Audio").IsChecked=false;
        // 試験は「動き」や表示を切り替える。見ている人が、ふだんの Studio の不具合と取り違えないように名乗る。
        Ui.SetLabel(this.Find<Button>("GameButton"),"自動試験の窓");
        var Files=this.Find<ListView>("Files");
        ProbeFiles.Select(Files,ProbeFiles.Paths(Files).First(Name=>Name.EndsWith("/Lvl_TopDown.json",StringComparison.Ordinal)));
        for(int Attempt=0;Attempt<200&&this.Find<TextBlock>("ViewportNotice").Visibility==Visibility.Visible;Attempt++){await Task.Delay(50);}
        Require(this.Find<TextBlock>("ViewportNotice").Visibility==Visibility.Collapsed,this.Find<TextBlock>("ViewportNotice").Text);
        for(int Attempt=0;Attempt<200&&this.Find<TextBlock>("SceneNotice").Text.Contains("読み込み中",StringComparison.Ordinal);Attempt++){await Task.Delay(50);}
    }

    private async Task Check(){
        await this.OpenLevel();
        var Nodes=this.Find<ListView>("Nodes");
        Console.WriteLine(string.Join(" / ",Nodes.Items.Cast<Grid>().Select(Row=>((SceneEntry)Row.Tag).Name)));
        await Task.Delay(500);
        (await this.Capture("scene")).Dispose();
        foreach(var Name in new[]{"SM_Cube","SM_Cylinder","DirectionalLight"}){
            if(!Nodes.Items.Cast<Grid>().Any(Row=>((SceneEntry)Row.Tag).Name.Contains(Name,StringComparison.Ordinal))){continue;}
            await this.Select(((SceneEntry)Nodes.Items.Cast<Grid>().First(Row=>((SceneEntry)Row.Tag).Name.Contains(Name,StringComparison.Ordinal)).Tag).Name);
            (await this.Capture("select-"+Name)).Dispose();
        }
        (await this.Capture("page",this.Page)).Dispose();
        await this.CheckView();
        (await this.Capture("view-moved")).Dispose();
        await this.CheckSelectionLight();
        await this.CheckBrightness();
        await this.CheckDrag("MoveTool","Position",0,new(70,10));
        await this.CheckDrag("RotateTool","Rotation",0,new(20,40));
        await this.CheckDrag("ScaleTool","Scale",0,new(-40,0));
        await this.CheckSun();
        await this.CheckOtherLight();
        await this.MeasureDrag();
        await this.CheckMovingMarks("light");
    }

    /// <summary>選んだ物の輪郭とギズモが、何も触らなくても動き続けること。設定で切ると止まること。</summary>
    private async Task CheckMovingMarks(string Name){
        // 太陽を選ぶと、一覧と詳細の太陽のアイコンが光る。ポインターを重ねたボタンのアイコンも動く。
        await this.Select("DirectionalLight");
        var Nodes=this.Find<ListView>("Nodes");
        Nodes.ScrollIntoView(Nodes.SelectedItem);
        this.SetMotion(true);
        var Save=this.Find<Button>("SaveButton");
        await this.MoveMouse(Save.TransformToVisual(this.Preview).TransformPoint(new(Save.ActualWidth/2,Save.ActualHeight/2)));
        await Task.Delay(200);
        var Moving=(Dictionary<UiIcon,double>)typeof(StudioPage).GetField("MovingIcons",Hidden)!.GetValue(this.Page)!;
        var Kinds=Moving.Keys.Select(Icon=>Icon.Kind).Order().ToArray();
        Require(Kinds.Count(Kind=>Kind=="light")==2&&Kinds.Contains("save"),"動いているアイコンが違います。 "+string.Join("、",Kinds));
        for(var Index=0;Index<3;Index++){
            (await this.Capture($"{Name}-icons-{Index}",this.Page)).Dispose();
            await Task.Delay(300);
        }
        await this.MoveMouse(new(8,this.Preview.ActualHeight*.5));
        await this.Select("SM_Cylinder");
        foreach(var Tool in new[]{"MoveTool","RotateTool","ScaleTool"}){
            var Button=this.Find<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>(Tool);
            if(Button.IsChecked!=true){((IToggleProvider)new Microsoft.UI.Xaml.Automation.Peers.ToggleButtonAutomationPeer(Button)).Toggle();}
            this.SetMotion(true);
            await Task.Delay(700);
            var Changes=new List<double>();
            var Before=await this.Capture($"{Name}-motion-{Tool}-0");
            for(var Index=1;Index<4;Index++){
                await Task.Delay(370);
                var Now=await this.Capture($"{Name}-motion-{Tool}-{Index}");
                Changes.Add(Difference(Before,Now));
                Before.Dispose();
                Before=Now;
            }
            this.SetMotion(false);
            await Task.Delay(300);
            using var Still=await this.Capture($"{Name}-still-{Tool}");
            await Task.Delay(370);
            using var Later=await this.Capture($"{Name}-still-{Tool}-later");
            Before.Dispose();
            var Stopped=Difference(Still,Later);
            Console.WriteLine($"{Name} {Tool} 動いている間の違い {string.Join("、",Changes.Select(Change=>Change.ToString("0.0000")))}、止めたときの違い {Stopped:0.0000}");
            Require(Changes.Min()>.0005&&Stopped<.0001,Tool+" の選択の動きが見えません。");
        }
    }
}
