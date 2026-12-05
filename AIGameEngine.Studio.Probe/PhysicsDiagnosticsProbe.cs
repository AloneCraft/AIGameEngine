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
namespace AIGameEngine.Studio.Probe;
internal sealed class PhysicsDiagnosticsProbe(WorkspaceOptions Options,string Output,bool NativeGpu,string?ExpectedSubstepMode=null,
    string?ReportPath=null):Application{
    private const string Game="PhysicsProbe";
    private Window?Window;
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
        Page.Loaded+=async(_,_)=>{
            try{
                if(ReportPath==null){await Check(Page);}else{await CheckReport(Page,ReportPath);}
            }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }
    private async Task CheckReport(StudioPage Page,string ReportFile){
        using var Document=JsonDocument.Parse(File.ReadAllText(ReportFile));
        var Precision=Document.RootElement.GetProperty("physicsPrecision");
        JsonElement[]Impacts;
        if(Precision.TryGetProperty("crossFrameSphereImpacts",out var Found)){
            Impacts=Found.EnumerateArray().ToArray();
        }else{
            Impacts=[];
        }
        var HasOrbit=Precision.TryGetProperty("orbitalConservation",out var Orbit);
        var HasCrossSolver=Precision.TryGetProperty("crossFrameContactSolver",out var CrossSolver);
        JsonElement[]Transitions;
        if(Precision.TryGetProperty("spherePrecisionTransitions",out var History)){
            Transitions=History.EnumerateArray().ToArray();
        }else{
            Transitions=[];
        }
        if(Impacts.Length==0&&!HasOrbit&&Transitions.Length==0&&!HasCrossSolver){
            throw new InvalidDataException("衝突、拘束ソルバー、精度切り替え、軌道の記録がありません。");
        }
        var Build=typeof(StudioPage).GetMethod("BuildPhysicsDiagnostics",BindingFlags.Instance|BindingFlags.NonPublic)
            ??throw new MissingMethodException(nameof(StudioPage),"BuildPhysicsDiagnostics");
        var Result=new PlaytestResult(Path.ChangeExtension(ReportFile,".png"),Document.RootElement);
        var Content=await(Task<ScrollViewer>)Build.Invoke(Page,[Result])!;
        var Dialog=new ContentDialog{XamlRoot=Page.XamlRoot,Title="物理精度",Content=Content,CloseButtonText="閉じる"};
        var Open=Dialog.ShowAsync();
        using var Deadline=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var Close=await WaitFor(()=>Popups(Page).OfType<Button>().FirstOrDefault(B=>Equals(B.Content,"閉じる")),Deadline.Token);
        await WaitFor(()=>Popups(Page).OfType<TextBlock>().FirstOrDefault(Row=>{bool 選んだ真偽値か;
            if(HasOrbit){
                選んだ真偽値か=Row.Text=="軌道の保存量";
            }else if(Transitions.Length>0){
                選んだ真偽値か=Row.Text=="球接触の精度切り替え";
            }else if(HasCrossSolver){
                選んだ真偽値か=Row.Text.Contains(" · 領域間拘束 ",StringComparison.Ordinal);
            }else{
                選んだ真偽値か=Row.Text.StartsWith("座標系をまたぐ球の衝突",StringComparison.Ordinal);
            }
            return 選んだ真偽値か;}),Deadline.Token);
        var Rows=Popups(Page).OfType<TextBlock>().ToArray();
        if(HasCrossSolver){
            var Tick=CrossSolver.GetProperty("tick").GetUInt64();
            var Constraints=CrossSolver.GetProperty("constraints").GetInt32();
            var Coupled=CrossSolver.GetProperty("coupledLocalConstraints").GetInt32();
            string Dispatch;
            if(CrossSolver.GetProperty("dispatch").GetString()=="parallel"){
                Dispatch="並列";
            }else{
                Dispatch="直列";
            }
            var WorkerLimit=CrossSolver.GetProperty("workerLimit").GetInt32();
            var Islands=CrossSolver.GetProperty("islands").GetInt32();
            var Summary=$"ティック {Tick} · 領域間拘束 {Constraints} 件 · 連成した領域内拘束 {Coupled} 件";
            var Execution=$"{Dispatch} · ワーカー上限 {WorkerLimit} · 拘束グループ {Islands}";
            var Index=Array.FindIndex(Rows,Row=>Row.Text==Summary);
            if(Index<0||Index+1>=Rows.Length||Rows[Index+1].Text!=Execution){
                throw new InvalidDataException("Studio の領域間ソルバー表示がレポートと一致しません。");
            }
        }
        foreach(var Impact in Impacts){
            var Tick=Impact.GetProperty("tick").GetUInt64();
            var Header=Rows.FirstOrDefault(Row=>Row.Text.StartsWith($"座標系をまたぐ球の衝突 · ティック {Tick} + ",StringComparison.Ordinal));
            var First=Impact.GetProperty("firstEntityId").GetInt32();
            var Second=Impact.GetProperty("secondEntityId").GetInt32();
            var Depth=Impact.GetProperty("penetrationMetres").GetString()??"—";
            var Impulse=Impact.GetProperty("normalImpulseNewtonSeconds").GetString();
            var Frames=$"{Impact.GetProperty("firstFrameId").GetString()} → {Impact.GetProperty("secondFrameId").GetString()}";
            if(Header==null||VisualTreeHelper.GetParent(Header)is not StackPanel{Spacing:2}
                ||!Rows.Any(Row=>Row.Text==$"Entity {First} / {Second} · 貫入 {Depth} m · 法線力積 {Impulse} N·s")
                ||!Rows.Any(Row=>Row.Text==Frames)){
                throw new InvalidDataException("Studio の表示が衝突レポートと一致しません。 "
                    +string.Join(" / ",Rows.Select(Row=>Row.Text)));
            }
        }
        if(HasOrbit){
            string Field(string Name)=>Orbit.GetProperty(Name).ToString();
            string AxisValues(string Name){
                var Value=Orbit.GetProperty(Name);
                return$"R {Value.GetProperty("R")} · U {Value.GetProperty("U")} · F {Value.GetProperty("F")}";
            }
            var Expected=new[]{
                $"積分ティック {Field("integratedTick")} · 公開ティック {Field("publishedTick")} · {Field("bodyCount")} 天体",
                $"慣性座標系 {Field("inertialFrameId")} · 軌道の長さ1単位 = {Field("metresPerLengthUnit")} m",
                "直線運動量 "+AxisValues("linearMomentum"),
                "直線運動量の残差 "+AxisValues("linearMomentumResidual"),
                "角運動量 "+AxisValues("angularMomentum"),
                $"全エネルギー {Field("totalEnergy")} · 運動 {Field("kineticEnergy")} · 重力ポテンシャル {Field("potentialEnergy")}",
            };
            if(Field("status")!="Success"||Expected.Any(Text=>!Rows.Any(Row=>Row.Text==Text))){
                throw new InvalidDataException("Studio の表示が軌道の保存量と一致しません。");
            }
        }
        foreach(var Transition in Transitions){
            var Tick=Transition.GetProperty("tick").GetUInt64();
            var Pair=Transition.GetProperty("pairId").GetString();
            var From=Transition.GetProperty("from").GetString();
            var To=Transition.GetProperty("to").GetString();
            var Reason=Transition.GetProperty("reason").GetString()switch{
                "LocalGeometryNotExact"=>"相対位置または半径を正確に変換できなかったため高精度で判定",
                "LocalResultUncertain"=>"局所精度で判定を確定できなかったため高精度で再計算",
                "ReturnedToLocalPrecision"=>"両精度の接触結果が一致したため局所精度に復帰",
                _=>throw new InvalidDataException("対象外の精度切り替え理由です。"),
            };
            var Header=Array.FindIndex(Rows,Row=>Row.Text==$"ティック {Tick} · 接触 {Pair} · {From} → {To}");
            if(Header<0||Header+1>=Rows.Length||Rows[Header+1].Text!=Reason){
                throw new InvalidDataException($"Studio の精度切り替え表示がティック {Tick} のレポートと一致しません。");
            }
        }
        if(!Popups(Page).OfType<Image>().Any(Image=>Image.Source!=null)){
            throw new InvalidDataException("プレイテストの画像が表示されません。");
        }
        string EvidenceName;
        if(HasCrossSolver){
            EvidenceName="cross-frame-solver-ui.json";
        }else if(Transitions.Length>0){
            EvidenceName="sphere-precision-history-ui.json";
        }else if(HasOrbit){
            EvidenceName="orbital-physics-ui.json";
        }else{
            EvidenceName="cross-frame-physics-ui.json";
        }
        File.WriteAllText(Path.Combine(Output,EvidenceName),JsonSerializer.Serialize(new{
            ReportFile,Impacts=Impacts.Length,Transitions=Transitions.Length,Rows=Rows.Select(Row=>Row.Text).ToArray(),
        }));
        Click(Close);
        await Open;
        Console.WriteLine($"Studio の物理診断を確認しました。衝突 {Impacts.Length} 件、軌道 {HasOrbit}。 {Output}");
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
        if(Run.GetProperty("frames").GetInt32()!=5||!Run.GetProperty("isWarp").GetBoolean()||Run.GetProperty("d3d12Errors").GetInt32()!=0){
            throw new InvalidDataException("WARP の実行結果が条件を満たしません。");
        }
        var Physics=Run.GetProperty("physicsPrecision");
        string[]TimingRows;
        if(ExpectedSubstepMode==null){
            TimingRows=[];
        }else{
            TimingRows=CheckSubstepTiming(Page,Physics,ExpectedSubstepMode);
        }
        var Contacts=Physics.GetProperty("contactSamples").EnumerateArray().ToArray();
        var ExpectedIslands=Contacts
            .Where(Contact=>Contact.TryGetProperty("constraintIslandId",out var Id)&&Id.ValueKind==JsonValueKind.String)
            .Select(Contact=>"拘束グループ "+Contact.GetProperty("constraintIslandId").GetString())
            .Order(StringComparer.Ordinal).ToArray();
        var IslandLabels=Popups(Page).OfType<TextBlock>()
            .Where(Text=>Text.Text.StartsWith("拘束グループ ",StringComparison.Ordinal)).ToArray();
        var IslandRows=IslandLabels.Select(Text=>Text.Text).Order(StringComparer.Ordinal).ToArray();
        if(ExpectedIslands.Length==0||!IslandRows.SequenceEqual(ExpectedIslands)||
            IslandLabels.Any(Label=>VisualTreeHelper.GetParent(Label)is not StackPanel{Spacing:2})){
            throw new InvalidDataException("拘束グループの表示または行間が診断レポートと一致しません。 "+Report);
        }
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
        if(NativeGpu){await CheckGpuOverlay(Page,Overlay,Toggle,Deadline.Token);}
        var Files=(ListView)Page.FindName("Files");
        Files.SelectedItem="Scenes/OrdinaryMover.json";
        await Task.Yield();
        if(Toggle.Visibility!=Visibility.Collapsed||Overlay.Children.Count!=0){
            throw new InvalidDataException("シーン変更後も以前の接触が残っています。");
        }
        File.WriteAllText(Path.Combine(Output,"physics-diagnostics.json"),JsonSerializer.Serialize(new{
            Report,Rows,TimingRows,IslandRows,Markers,Status=ResultStatus,EditorOverlayPoints=Prepared,EditorProjectedPoints=Projected,
            NativeWebGpu=NativeGpu,OtherSceneCleared=true,
        }));
        Console.WriteLine($"接触ラベル {Rows.Length} 件と画像上のマーカー {Markers.Length} 件を確認しました。 {Output}");
    }
    private static string[]CheckSubstepTiming(StudioPage Page,JsonElement Physics,string ExpectedMode){
        var Timing=Physics.GetProperty("substepTiming");
        var Mode=Timing.GetProperty("mode").GetString();
        var Minimum=Timing.GetProperty("minimum").GetInt32();
        var Maximum=Timing.GetProperty("maximum").GetInt32();
        var Executed=Timing.GetProperty("lastCompleted");
        var Tick=Executed.GetProperty("tick").GetUInt64();
        var Rate=Executed.GetProperty("tickRateHz").GetInt32();
        var Count=Executed.GetProperty("count").GetInt32();
        var Rows=Popups(Page).OfType<TextBlock>().Select(Text=>Text.Text).ToArray();
        string Setting;
        if(ExpectedMode=="adaptive"){
            Setting=$"適応刻み {Minimum}～{Maximum} サブステップ";
        }else{
            Setting=$"固定刻み {Minimum} サブステップ";
        }
        var Step=$"ティック {Tick} · {Rate} Hz · 実行 {Count} サブステップ";
        var Duration=Rows.SingleOrDefault(Text=>Text.StartsWith("刻み時間 ",StringComparison.Ordinal));
        bool 刻みの範囲が合わないか;
        if(ExpectedMode=="adaptive"){
            刻みの範囲が合わないか=Minimum>=Maximum;
        }else{
            刻みの範囲が合わないか=Minimum!=Maximum;
        }
        if(Mode!=ExpectedMode||刻みの範囲が合わないか
            ||Tick==0||Rate!=60||Count<Minimum||Count>Maximum||!Rows.Contains(Setting)||!Rows.Contains(Step)
            ||Duration==null||!Duration.Contains("ms",StringComparison.Ordinal)){
            throw new InvalidDataException("物理の時間刻みが実行結果と一致しません。 "+Timing.GetRawText());
        }
        return[Setting,Step,Duration];
    }
    private async Task CheckGpuOverlay(StudioPage Page,Canvas Overlay,CheckBox Toggle,CancellationToken Token){
        await WaitFor(()=>{Canvas?選んだ値2;
        if(Overlay.Visibility==Visibility.Visible&&Popups(Page).Count()==0){
            選んだ値2=Overlay;
        }else{
            選んだ値2=null;
        }
        return 選んだ値2;},Token);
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
        await WaitFor(()=>{Canvas?選んだ値3;
        if(Targets.Select(Canvas.GetLeft).Where((X,I)=>Math.Abs(X-Before[I])>5).Count()==Targets.Length){
            選んだ値3=Overlay;
        }else{
            選んだ値3=null;
        }
        return 選んだ値3;},Token);
        using var Moved=await Capture("overlay-after-orbit");
        if(Targets.Any(Target=>Target.Visibility!=Visibility.Visible||!HasMarker(Moved,Target))){
            throw new InvalidDataException("視点変更後の WebGPU の合成画像に接触点がありません。");
        }
        async Task<SKBitmap>Capture(string Name){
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
    private static async Task<T>WaitFor<T>(Func<T?>Find,CancellationToken Token)where T:class{
        while(true){
            if(Find()is{}Found){return Found;}
            await Task.Delay(75,Token);
        }
    }
    private static IEnumerable<DependencyObject>Popups(StudioPage Page)=>
        VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot).SelectMany(Popup=>Descendants(Popup.Child));
    private static IEnumerable<DependencyObject>Descendants(DependencyObject?Root){
        if(Root==null){yield break;}
        yield return Root;
        for(int Index=0;Index<VisualTreeHelper.GetChildrenCount(Root);Index++){
            foreach(var Element in Descendants(VisualTreeHelper.GetChild(Root,Index))){yield return Element;}
        }
    }
    private static void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
}
