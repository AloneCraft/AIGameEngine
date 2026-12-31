using System.Reflection;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Ellipse=Microsoft.UI.Xaml.Shapes.Ellipse;

internal sealed class PhysicsDiagnosticsProbe(WorkspaceOptions Options,string Output,bool NativeGpu,string? ExpectedSubstepMode=null):Application{
    private const string Game="PhysicsProbe";
    private Window? Window;

    internal static void Prepare(WorkspaceOptions Options){
        var Workspace=Options.Open();
        Workspace.Create(Game,"TopDown");
        var Scene=Workspace.Read(Game,"Scenes/Lvl_TopDown.json");
        var SceneJson=JsonNode.Parse(Scene.Text)!.AsObject();
        var Namespace=SceneJson["namespace"]!.GetValue<string>();
        var Order=4;
        Add("OrdinaryAnchor","-7",3,false);
        Add("OrdinaryMover","-4",3,true);
        Add("PreciseAnchor","3",-3,false);
        Add("PreciseMover","6.9999999999999999999457898913757247782996273599565029144287109375",-3,true);
        Add("OffscreenAnchor","65536",3,false);
        Add("OffscreenMover","65539",3,true);
        Add("UnrelatedAnchor","32768",3,false,OwnedByLevel:false);
        Add("UnrelatedMover","32771",3,true);
        Workspace.Save(Game,Scene.Path,SceneJson.ToJsonString(),Scene.Revision);

        void Add(string Name,string R,int F,bool Dynamic,bool OwnedByLevel=true){
            var Components=new JsonArray(
                Component("Entities.Transform",new JsonObject{
                    ["Position"]=new JsonObject{["R"]=JsonNode.Parse(R),["U"]=5,["F"]=F},
                    ["Scale"]=new JsonObject{["R"]=1,["U"]=1,["F"]=1},
                }),
                Component("Runtime.Physics.Collider",new JsonObject{["Shape"]="Sphere",["Radius"]=2}));
            if(Dynamic){
                Components.Add(Component("Runtime.Physics.RigidBody",new JsonObject{["MotionType"]="Dynamic",["Mass"]=1,["GravityFactor"]=0}));
                Components.Add(Component("Runtime.Physics.PhysicsVelocity",new JsonObject()));
                Components.Add(Component("Runtime.Physics.PhysicsRotation",new JsonObject()));
            }
            var Node=new JsonObject{["id"]=Guid.NewGuid().ToString("D"),["name"]=Name,["components"]=Components,["children"]=new JsonArray()};
            if(!Dynamic&&OwnedByLevel){SceneJson["root"]!["children"]!.AsArray().Add(Node);return;}
            var Part=new JsonObject{
                ["schemaVersion"]=3,["namespace"]=Namespace,["className"]=Name,["startupOrder"]=Order++,["root"]=Node,
            };
            Workspace.Save(Game,$"Scenes/{Name}.json",Part.ToJsonString(),"new");
        }
        static JsonObject Component(string Type,JsonObject Members)=>new(){["type"]="AIGameEngine."+Type,["members"]=Members};
    }

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async (_,_)=>{
            try{await this.Check(Page);}
            catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }

    private async Task Check(StudioPage Page){
        var Status=(TextBlock)Page.FindName("Status");
        Click((Button)Page.FindName("PhysicsDiagnosticsButton"));
        using var Deadline=new CancellationTokenSource(TimeSpan.FromMinutes(7));
        var Request=await WaitFor(()=>Popups(Page).OfType<NumberBox>().FirstOrDefault(),Deadline.Token);
        Request.Value=5;
        Click(await WaitFor(()=>Popups(Page).OfType<Button>().FirstOrDefault(B=>Equals(B.Content,"計測")),Deadline.Token));
        await WaitFor(()=>Popups(Page).OfType<TextBlock>().FirstOrDefault(T=>T.Text.StartsWith("保存型 ",StringComparison.Ordinal)),Deadline.Token);
        var Rows=Popups(Page).OfType<TextBlock>().Where(T=>T.Text.StartsWith("Entity ",StringComparison.Ordinal)).Select(T=>T.Text).ToArray();
        if(!Rows.Any(Text=>Text.Contains("保存型で計算",StringComparison.Ordinal))||
            !Rows.Any(Text=>Text.Contains("拡張整数で計算",StringComparison.Ordinal))||Status.Text!="物理精度の計測が完了しました"||
            !Popups(Page).OfType<Image>().Any(I=>I.Source!=null)){
            throw new InvalidDataException("プレイテスト結果を表示できません。 "+Status.Text+" "+string.Join(" / ",Rows));
        }
        var Directory=Options.Open().GameDirectory(Game);
        var Report=System.IO.Directory.GetFiles(Path.Combine(Directory,".cge","playtests"),"report.json",SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc).First();
        using var Json=JsonDocument.Parse(File.ReadAllText(Report));
        var Run=Json.RootElement;
        if(Run.GetProperty("frames").GetInt32()!=5||Run.GetProperty("isWarp").GetBoolean()||Run.GetProperty("d3d12Errors").GetInt32()!=0){
            throw new InvalidDataException("GPU の実行結果が条件を満たしません。");
        }
        var Physics=Run.GetProperty("physicsPrecision");
        string[] TimingRows=ExpectedSubstepMode==null?[]:CheckSubstepTiming(Page,Physics,ExpectedSubstepMode);
        var Contacts=Physics.GetProperty("contactSamples").EnumerateArray().ToArray();
        var Points=Contacts.SelectMany(C=>C.GetProperty("points").EnumerateArray()).ToArray();
        var Markers=Popups(Page).OfType<Ellipse>().Select(AutomationProperties.GetName)
            .Where(Name=>Name.StartsWith("接触位置 · ",StringComparison.Ordinal)).ToArray();
        if(Markers.Length!=Points.Count(P=>P.TryGetProperty("capturePosition",out _))
            ||!Markers.Contains("接触位置 · 保存型で計算")||!Markers.Contains("接触位置 · 拡張整数で計算")
            ||!Points.Any(P=>P.GetProperty("positionMetres").GetProperty("R").GetString()!.StartsWith("655",StringComparison.Ordinal)
                &&!P.TryGetProperty("capturePosition",out _))){
            throw new InvalidDataException("画面内外の接触とマーカーの対応が一致しません。 "+Report);
        }
        var Overlay=(Canvas)Page.FindName("PhysicsViewportMarkers");
        var Toggle=(CheckBox)Page.FindName("PhysicsOverlayToggle");
        var SceneDefinition="PhysicsProbe.Scenes.Lvl_TopDown";
        var Matching=Contacts.Where(C=>
            (C.TryGetProperty("firstSceneDefinition",out var First)&&First.GetString()==SceneDefinition)
            ||(C.TryGetProperty("secondSceneDefinition",out var Second)&&Second.GetString()==SceneDefinition)).ToArray();
        var Prepared=Overlay.Children.Count;
        if(Toggle.Visibility!=Visibility.Visible||Toggle.IsChecked!=true||Prepared<2||Matching.Length>=Contacts.Length||
            Prepared!=Matching.Sum(C=>C.GetProperty("points").GetArrayLength())){
            throw new InvalidDataException("現在のシーンに属する接触を編集ビューポートへ渡せません。 "+Report);
        }
        var Projected=Overlay.Children.OfType<Ellipse>().Count(M=>M.Visibility==Visibility.Visible
            &&double.IsFinite(Canvas.GetLeft(M))&&double.IsFinite(Canvas.GetTop(M)));
        if(Projected<2||Projected>=Prepared){
            throw new InvalidDataException("編集カメラの画角内外がマーカーの座標に反映されません。 "+Report);
        }
        var ResultStatus=Status.Text;
        Click(await WaitFor(()=>Popups(Page).OfType<Button>().FirstOrDefault(B=>Equals(B.Content,"閉じる")),Deadline.Token));
        if(NativeGpu){await this.CheckGpuOverlay(Page,Overlay,Toggle,Deadline.Token);}
        var Files=(ListView)Page.FindName("Files");
        ProbeFiles.Select(Files,"Scenes/OrdinaryMover.json");
        await Task.Yield();
        if(Toggle.Visibility!=Visibility.Collapsed||Overlay.Children.Count!=0){
            throw new InvalidDataException("シーン変更後も以前の接触が残っています。");
        }
        File.WriteAllText(Path.Combine(Output,"physics-diagnostics.json"),JsonSerializer.Serialize(new{
            Report,Rows,TimingRows,Markers,Status=ResultStatus,EditorOverlayPoints=Prepared,EditorProjectedPoints=Projected,
            NativeWebGpu=NativeGpu,OtherSceneCleared=true,
        }));
        Console.WriteLine($"接触ラベル {Rows.Length} 件と画像上のマーカー {Markers.Length} 件を確認しました。 {Output}");
    }

    private static string[] CheckSubstepTiming(StudioPage Page,JsonElement Physics,string ExpectedMode){
        var Timing=Physics.GetProperty("substepTiming");
        var Mode=Timing.GetProperty("mode").GetString();
        var Minimum=Timing.GetProperty("minimum").GetInt32();
        var Maximum=Timing.GetProperty("maximum").GetInt32();
        var Executed=Timing.GetProperty("lastCompleted");
        var Tick=Executed.GetProperty("tick").GetUInt64();
        var Rate=Executed.GetProperty("tickRateHz").GetInt32();
        var Count=Executed.GetProperty("count").GetInt32();
        var Rows=Popups(Page).OfType<TextBlock>().Select(Text=>Text.Text).ToArray();
        var Setting=ExpectedMode=="adaptive"?$"適応刻み {Minimum}～{Maximum} サブステップ":$"固定刻み {Minimum} サブステップ";
        var Step=$"ティック {Tick} · {Rate} Hz · 実行 {Count} サブステップ";
        var Duration=Rows.SingleOrDefault(Text=>Text.StartsWith("刻み時間 ",StringComparison.Ordinal));
        if(Mode!=ExpectedMode||(ExpectedMode=="adaptive"?Minimum>=Maximum:Minimum!=Maximum)
            ||Tick==0||Rate!=60||Count<Minimum||Count>Maximum||!Rows.Contains(Setting)||!Rows.Contains(Step)
            ||Duration==null||!Duration.Contains("ms",StringComparison.Ordinal)){
            throw new InvalidDataException("物理の時間刻みが実行結果と一致しません。 "+Timing.GetRawText());
        }
        return [Setting,Step,Duration];
    }

    private async Task CheckGpuOverlay(StudioPage Page,Canvas Overlay,CheckBox Toggle,CancellationToken Token){
        await WaitFor(()=>Overlay.Visibility==Visibility.Visible&&Popups(Page).Count()==0?Overlay:null,Token);
        var Viewport=(Grid)Page.FindName("ViewportDock");
        var Preview=((ContentControl)((Grid)Page.FindName("MainViewport")).Children[0]).Content!;
        var Orbit=Preview.GetType().GetMethod("Orbit",BindingFlags.Instance|BindingFlags.NonPublic)
            ??throw new InvalidOperationException("視点操作を呼び出せません。");
        var Targets=Overlay.Children.OfType<Ellipse>().Where(M=>M.Visibility==Visibility.Visible).ToArray();
        var Before=Targets.Select(Canvas.GetLeft).ToArray();
        using var Initial=await Capture("overlay-before");
        Toggle.IsChecked=false;
        using var Hidden=await Capture("overlay-hidden");
        for(int Index=0;Index<Targets.Length;Index++){
            var Target=Targets[Index];
            if(!HasMarker(Initial,Target)||HasMarker(Hidden,Target)){
                throw new InvalidDataException("接触点のオン・オフが WebGPU の合成画像に反映されません。");
            }
        }
        Toggle.IsChecked=true;
        Orbit.Invoke(Preview,[.08f,0f]);
        await WaitFor(()=>Targets.Select(Canvas.GetLeft).Where((X,I)=>Math.Abs(X-Before[I])>5).Count()==Targets.Length?Overlay:null,Token);
        using var Moved=await Capture("overlay-after-orbit");
        if(Targets.Any(Target=>Target.Visibility!=Visibility.Visible||!HasMarker(Moved,Target))){
            throw new InvalidDataException("視点変更後の WebGPU の合成画像に接触点がありません。");
        }

        async Task<SKBitmap> Capture(string Name){
            var Bitmap=new RenderTargetBitmap();
            await Bitmap.RenderAsync(Viewport);
            var Info=new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul);
            using var Image=SKImage.FromPixelCopy(Info,(await Bitmap.GetPixelsAsync()).ToArray());
            using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
            File.WriteAllBytes(Path.Combine(Output,Name+".png"),Png.ToArray());
            return SKBitmap.FromImage(Image);
        }

        bool HasMarker(SKBitmap Bitmap,Ellipse Target){
            var X=(int)((Canvas.GetLeft(Target)+Target.Width/2)*Bitmap.Width/Viewport.ActualWidth);
            var Y=(int)((Canvas.GetTop(Target)+Target.Height/2)*Bitmap.Height/Viewport.ActualHeight);
            var Expected=((SolidColorBrush)Target.Fill).Color;
            var Pixel=Bitmap.GetPixel(X,Y);
            return Math.Abs(Pixel.Red-Expected.R)<=5&&Math.Abs(Pixel.Green-Expected.G)<=5&&Math.Abs(Pixel.Blue-Expected.B)<=5;
        }
    }

    private static async Task<T> WaitFor<T>(Func<T?> Find,CancellationToken Token)where T:class {
        while(true){
            if(Find() is {} Found){return Found;}
            await Task.Delay(75,Token);
        }
    }

    private static IEnumerable<DependencyObject> Popups(StudioPage Page)=>
        VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot).SelectMany(Popup=>Descendants(Popup.Child));

    private static IEnumerable<DependencyObject> Descendants(DependencyObject? Root){
        if(Root==null){yield break;}
        yield return Root;
        for(int Index=0;Index<VisualTreeHelper.GetChildrenCount(Root);Index++){
            foreach(var Element in Descendants(VisualTreeHelper.GetChild(Root,Index))){yield return Element;}
        }
    }
    private static void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
}
