using System.Reflection;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Numerics;
using Windows.Foundation;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI.Input.Preview.Injection;
using SkiaSharp;
using Uno.UI.Hosting;

internal static class Program{
    [STAThread]
    private static int Main(string[] Args){
        if(Args.Contains("exec")&&Environment.GetEnvironmentVariable("AIGE_TEST_SCENE_PLAN_CHAT")=="1"){
            AiScenePlanProbe.RunCodexFixture();
            return 0;
        }
        if(Args.Contains("exec")&&Environment.GetEnvironmentVariable("AIGE_TEST_TOPDOWN_SCORE_CHAT")=="1"){
            TopDownScoreReviewProbe.RunCodexFixture(Args);
            return 0;
        }
        if(Args.Contains("--portable-input")){PortableInputProbe.Run();return 0;}
        var Defaults=WorkspaceOptions.Parse([]);
        var Engine=Defaults.Engine;
        var Output=Directory.CreateDirectory(Path.Combine(Engine,".artifacts","verification","uno-"+Guid.NewGuid().ToString("N"))).FullName;
        var NativeGpu=Args.Contains("--native-webgpu");
        var Builder=UnoPlatformHostBuilder.Create();
        if(NativeGpu){
            Builder.GraphicsBackend(Uno.UI.Composition.WebGpu.WebGpuBackend.CreateGraphicsProvider()).UseWin32();
        }else{
            Builder.UseHeadless(Host=>Host.WithSize(1280,800));
        }
        if(Args.Contains("--viewport-fallback")){
            Builder.App(()=>new ViewportFallbackProbe(Output,NativeGpu)).Build().Run();
            return Environment.ExitCode;
        }
        var Options=Defaults with{Games=Path.Combine(Output,"Games")};
        if(Args.Contains("--ai-scene-plan")||Args.Contains("--ai-scene-plan-play")||Args.Contains("--ai-design-chat")){
            Builder.App(()=>new AiScenePlanProbe(Options,Args.Contains("--ai-scene-plan-play"),Args.Contains("--ai-design-chat"))).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--impact-fracture-studio")){
            Builder.App(()=>new ImpactFractureStudioProbe(Options)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--metaball-studio")){
            Builder.App(()=>new MetaballStudioProbe(Options)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--inspector-systems")){
            var probe=SystemUsageProbe.Prepare(Options,Args.FirstOrDefault(a=>a.StartsWith("--system-index="))?["--system-index=".Length..]);
            Builder.App(()=>new SystemUsageProbe(Options,probe)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--asset-search-ux")){
            AssetSearchProbe.Prepare(Options,Output);
            Builder.App(()=>new AssetSearchProbe(Options,Output)).Build().Run();
            return Environment.ExitCode;
        }
        const string ReleaseCourseOption="--release-asset-course=";
        if(Args.FirstOrDefault(Argument=>Argument.StartsWith(ReleaseCourseOption,StringComparison.Ordinal)) is { } ReleaseCourse){
            var Replacement=Environment.GetEnvironmentVariable("STUDIO_RELEASE_ASSET")
                ??throw new ArgumentException("公開用素材のパスを STUDIO_RELEASE_ASSET に指定してください。");
            Options=Options with{Games=Path.GetFullPath(ReleaseCourse[ReleaseCourseOption.Length..])};
            Builder.App(()=>new CourseReleaseAssetProbe(Options,Replacement,Args.Contains("--reopen"),Args.Contains("--play"))).Build().Run();
            return Environment.ExitCode;
        }
        const string SwitchCourseOption="--switch-course=";
        if(Args.FirstOrDefault(Argument=>Argument.StartsWith(SwitchCourseOption,StringComparison.Ordinal)) is { } SwitchCourse){
            Options=Options with{Games=Path.GetFullPath(SwitchCourse[SwitchCourseOption.Length..])};
            Builder.App(()=>new SwitchCourseProbe(Options,Args.Contains("--play"))).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--firstperson-course")){
            Builder.App(()=>new FirstPersonCourseProbe(Options)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--viewport-transform-check")){
            TopDownSceneProbe.CheckGizmo();
            TopDownNativeEditProbe.CheckCancellation();
            return 0;
        }
        if(Args.Contains("--sun-and-plane-check")){
            SunAndPlaneProbe.Run();
            return 0;
        }
        const string AssetEditOption="--asset-native-edit=";
        if(Args.FirstOrDefault(Arg=>Arg.StartsWith(AssetEditOption,StringComparison.Ordinal)) is { } AssetEdit){
            if(!NativeGpu){throw new ArgumentException("--native-webgpu が必要です。");}
            Options=Options with{Games=Path.GetFullPath(AssetEdit[AssetEditOption.Length..])};
            var SourceName=Args.FirstOrDefault(Arg=>Arg.StartsWith("--asset-source=",StringComparison.Ordinal))?["--asset-source=".Length..]??"Replacement.gltf";
            Builder.App(()=>new TopDownNativeEditProbe(Options,Output,"FirstPerson",ImportedSource:SourceName)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--topdown-native-edit")||Args.Contains("--firstperson-native-edit")){
            if(!NativeGpu){throw new ArgumentException("--native-webgpu が必要です。");}
            var Template=Args.Contains("--firstperson-native-edit")?"FirstPerson":"TopDown";
            Options.Open().Create(Template+" Win32 Edit Probe",Template);
            Builder.App(()=>new TopDownNativeEditProbe(Options,Output,Template)).Build().Run();
            return Environment.ExitCode;
        }
        const string ReportOption="--physics-report-ui=";
        if(Args.FirstOrDefault(A=>A.StartsWith(ReportOption,StringComparison.Ordinal)) is { } Report){
            var ReportPath=Path.GetFullPath(Report[ReportOption.Length..]);
            Builder.App(()=>new PhysicsDiagnosticsProbe(Options,Output,NativeGpu,ReportPath:ReportPath)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--physics-diagnostics-ui")){
            const string FixtureOption="--physics-fixture=";
            const string TimingOption="--substep-timing=";
            var Timing=Args.FirstOrDefault(A=>A.StartsWith(TimingOption,StringComparison.Ordinal))?[TimingOption.Length..];
            if(Timing!=null&&Timing is not ("fixed" or "adaptive")){throw new ArgumentException(TimingOption);}
            if(Args.FirstOrDefault(A=>A.StartsWith(FixtureOption,StringComparison.Ordinal)) is { } Fixture){
                Options=Options with{Games=Path.GetFullPath(Fixture[FixtureOption.Length..])};
            }else{
                PhysicsDiagnosticsProbe.Prepare(Options);
            }
            Builder.App(()=>new PhysicsDiagnosticsProbe(Options,Output,NativeGpu,Timing)).Build().Run();
            return Environment.ExitCode;
        }
        const string StarterCourseOption="--starter-assets-course=";
        if(Args.FirstOrDefault(Argument=>Argument.StartsWith(StarterCourseOption,StringComparison.Ordinal)) is { } StarterCourse){
            Options=Options with{Games=Path.GetFullPath(StarterCourse[StarterCourseOption.Length..])};
            const string Game="FirstPerson Course";
            var Workspace=Options.Open();
            _=Workspace.Inspect(Game);
            if(!Workspace.Games().Contains("Starter Assets Probe")){Workspace.Create("Starter Assets Probe","TopDown");}
            Builder.App(()=>new StarterAssetsProbe(Options,Game,Course:true)).Build().Run();
            return Environment.ExitCode;
        }
        const string FabCourseOption="--fab-course=";
        if(Args.FirstOrDefault(Argument=>Argument.StartsWith(FabCourseOption,StringComparison.Ordinal)) is { } FabCourse){
            Options=Options with{Games=Path.GetFullPath(FabCourse[FabCourseOption.Length..])};
            var Source=Environment.GetEnvironmentVariable("STUDIO_ASSET_PROBE_SOURCE")
                ??throw new ArgumentException("実際に取得した Fab ファイルを STUDIO_ASSET_PROBE_SOURCE に指定してください。");
            Builder.App(()=>new StarterAssetsProbe(Options,"FirstPerson Course",FabSource:Path.GetFullPath(Source))).Build().Run();
            return Environment.ExitCode;
        }
        const string BlenderCourseOption="--blender-course=";
        if(Args.FirstOrDefault(Argument=>Argument.StartsWith(BlenderCourseOption,StringComparison.Ordinal)) is { } BlenderCourse){
            Options=Options with{Games=Path.GetFullPath(BlenderCourse[BlenderCourseOption.Length..])};
            var Source=Environment.GetEnvironmentVariable("STUDIO_ASSET_PROBE_SOURCE")
                ??throw new ArgumentException("作業用 .blend を STUDIO_ASSET_PROBE_SOURCE に指定してください。");
            Builder.App(()=>new StarterAssetsProbe(Options,"FirstPerson Course",BlenderSource:Path.GetFullPath(Source))).Build().Run();
            return Environment.ExitCode;
        }
        const string MediaCourseOption="--media-course=";
        if(Args.FirstOrDefault(Argument=>Argument.StartsWith(MediaCourseOption,StringComparison.Ordinal)) is { } MediaCourse){
            Options=Options with{Games=Path.GetFullPath(MediaCourse[MediaCourseOption.Length..])};
            Builder.App(()=>new StarterAssetsProbe(Options,"FirstPerson Course",Media:true)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--starter-assets")){
            const string Game="Starter Assets Probe";
            Options.Open().Create(Game,"TopDown");
            Builder.App(()=>new StarterAssetsProbe(Options,Game)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--asset-window")||Args.Contains("--vrm-export")){
            var Source=Environment.GetEnvironmentVariable("STUDIO_ASSET_PROBE_SOURCE")
                ??throw new ArgumentException("STUDIO_ASSET_PROBE_SOURCE を設定してください。");
            var Update=Environment.GetEnvironmentVariable("STUDIO_ASSET_PROBE_UPDATE_FBX");
            if(Update!=null){
                if(!Path.GetExtension(Source).Equals(".fbx",StringComparison.OrdinalIgnoreCase)||
                    !Path.GetExtension(Update).Equals(".fbx",StringComparison.OrdinalIgnoreCase)){
                    throw new ArgumentException("FBX の再取り込み試験には元ファイルと更新版の FBX が必要です。");
                }
                var Copy=Path.Combine(Output,Path.GetFileName(Source));
                File.Copy(Source,Copy);
                Source=Copy;
            }
            const string Game="Asset Window Probe";
            var Workspace=Options.Open();
            Workspace.Create(Game,"TopDown");
            var Asset=Workspace.ImportAssetAsync(Game,Source,default).GetAwaiter().GetResult();
            var Mesh=Asset.Children.FirstOrDefault(Child=>Child is {Name:"Shared Instance",BlenderObject:not null,AssetPath:not null})
                ??Asset.Children.First(Child=>Child.AssetPath!=null);
            UnoPlatformHostBuilder.Create().App(()=>new AssetWindowProbe(Options,Game,Asset,Mesh,Update,Args.Contains("--vrm-export")))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--asset-reimport")){
            const string Game=AssetReimportProbe.GameName;
            var Workspace=Options.Open();
            Workspace.Create(Game,"TopDown");
            var Folder=Directory.CreateDirectory(Path.Combine(Output,"asset-source")).FullName;
            var Source=Path.Combine(Folder,"probe.gltf");
            AssetReimportProbe.WriteTriangle(Source,1,ReplaceLikeBlender:false);
            var Asset=Workspace.ImportAssetAsync(Game,Source,default).GetAwaiter().GetResult();
            var Mesh=Path.Combine(Workspace.GameDirectory(Game),Asset.Children.First(Child=>Child.AssetPath!=null).AssetPath!);
            var Initial=Path.Combine(Output,"initial-mesh.glb");
            File.Copy(Mesh,Initial);
            // Studio を閉じている間の保存として、取り込みより新しい時刻で書き換える。
            AssetReimportProbe.WriteTriangle(Source,2,ReplaceLikeBlender:false);
            File.SetLastWriteTimeUtc(Source,DateTime.UtcNow.AddSeconds(5));
            UnoPlatformHostBuilder.Create().App(()=>new AssetReimportProbe(Options,Source,Mesh,Initial))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--asset-reference-reopen")){
            var Reopen=WorkspaceOptions.Parse(Args);
            var Source=Reopen.Open().ImportedAssets(AssetReferenceProbe.GameName).Single().Path;
            Builder.App(()=>new AssetReferenceProbe(Reopen,AssetReferenceProbe.GameName,Source,Reopen:true)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--asset-references")){
            const string Game=AssetReferenceProbe.GameName;
            var Workspace=Options.Open();
            Workspace.Create(Game,"FirstPerson");
            var Folder=Directory.CreateDirectory(Path.Combine(Output,"asset-source")).FullName;
            var Source=Path.Combine(Folder,"crate.glb");
            Console.WriteLine("再起動確認の --games "+Options.Games);
            AssetReferenceProbe.WriteMeshes(Source,"Crate","Marker");
            Workspace.ImportAssetAsync(Game,Source,default).GetAwaiter().GetResult();
            UnoPlatformHostBuilder.Create().App(()=>new AssetReferenceProbe(Options,Game,Source))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--component-forms")){
            ComponentFormsProbe.Prepare(Options.Open());
            UnoPlatformHostBuilder.Create().App(()=>new ComponentFormsProbe(Options,Output))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--topdown-authoring")){TopDownAuthoringProbe.Run(Options);return 0;}
        if(Args.Contains("--topdown-review-ui")||Args.Contains("--topdown-live-ai")){
            Options.Open().Create("TopDown AI","TopDown");
            var Captured=Args.FirstOrDefault(A=>A.StartsWith("--review-scene=",StringComparison.Ordinal))?["--review-scene=".Length..];
            UnoPlatformHostBuilder.Create().App(()=>new TopDownReviewProbe(Options,Args.Contains("--topdown-live-ai"),Captured))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--topdown-score-review-ui")||Args.Contains("--firstperson-course-review-ui")){
            if(Args.Contains("--firstperson-course-review-ui")){Environment.SetEnvironmentVariable("AIGE_TEST_FIRSTPERSON_COURSE_CHAT","1");}
            var ReviewOptions=WorkspaceOptions.Parse(Args);
            var Evidence=Args.ElementAt(Array.IndexOf(Args,"--evidence")+1);
            UnoPlatformHostBuilder.Create().App(()=>new TopDownScoreReviewProbe(ReviewOptions,Evidence))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--topdown-debug-ui")){
            var DebugOptions=WorkspaceOptions.Parse(Args);
            UnoPlatformHostBuilder.Create().App(()=>new TopDownDebuggerProbe(DebugOptions,Args.Contains("--edit-score"),Args.Contains("--stop-at-breakpoint")))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--firstperson-course-debug-ui")){
            var DebugOptions=WorkspaceOptions.Parse(Args);
            UnoPlatformHostBuilder.Create().App(()=>new FirstPersonCourseDebuggerProbe(DebugOptions))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        var CreationTemplate=Args.FirstOrDefault(Argument=>Argument is "--topdown-creation-ui" or "--topdown-pickup-ui" or "--topdown-camera-light-ui" or "--topdown-particle-ui" or "--thirdperson-creation-ui" or "--firstperson-creation-ui" or "--vehicle-creation-ui") switch{
            "--firstperson-creation-ui"=>"FirstPerson",
            "--thirdperson-creation-ui"=>"ThirdPerson",
            "--vehicle-creation-ui"=>"Vehicle",
            null=>null,
            _=>"TopDown"
        };
        if(Args.Contains("--topdown-ui")||CreationTemplate!=null){
            var Pickup=Args.Contains("--topdown-pickup-ui");
            var Creation=CreationTemplate!=null;
            if(!Creation){TopDownSceneProbe.Prepare(Options);}
            var CameraLight=Args.Contains("--topdown-camera-light-ui");
            var Particle=Args.Contains("--topdown-particle-ui");
            UnoPlatformHostBuilder.Create().App(()=>new TopDownSceneProbe(Options,Creation,Pickup,CreationTemplate??"TopDown",CameraLight,Particle)).UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        Options.Open().Create("Studio Test","ThirdPerson");
        if(Args.Contains("--language")){LanguageProbe.Run(Options).GetAwaiter().GetResult();return 0;}
        var LanguageUi=Args.Contains("--language-ui");
        if(LanguageUi){Options.Open().Save("Studio Test",Probe.LanguageSourceFile,Probe.LanguageSource,"new");}
        Options.Open().Save("Studio Test",Probe.FlowSourceFile,Probe.FlowSource,"new");
        Options.Open().Save("Studio Test","GameDesign.md","# Studio Probe\n","new");
        var ViewportPlacement=Args.Contains("--viewport-placement");
        var CoordinateFields=Args.Contains("--coordinate-fields");
        if(ViewportPlacement||CoordinateFields){Options.Open().Save("Studio Test",Probe.ViewportScene,
            """{"root":{"id":"test-root","name":"Root","children":[],"components":[]}}""","new");}
        Builder.App(()=>new Probe(Options,Output,LanguageUi,Args.Contains("--project-list-density"),ViewportPlacement,CoordinateFields)).Build().Run();
        return Environment.ExitCode;
    }
}

internal sealed class ViewportFallbackProbe(string Output,bool NativeGpu):Application{
    private Window? Window;

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new ViewportCheckPage();
        this.Window=new Window{Content=Page};
        Page.Loaded+=async (_,_)=>{
            try{
                var Status=(TextBlock)Page.FindName("ViewportStatus");
                if(NativeGpu){
                    for(int Attempt=0;Attempt<100&&Status.Text.Contains("初期化しています");Attempt++){await Task.Delay(50);}
                    if(!Status.Text.Contains("WASD",StringComparison.Ordinal)){throw new InvalidDataException(Status.Text);}
                    File.WriteAllText(Path.Combine(Output,"viewport-webgpu.txt"),Status.Text);
                    Console.WriteLine("Win32 で WebGPU ビューポートを初期化しました。 "+Output);
                    return;
                }
                var Bitmap=new RenderTargetBitmap();
                await RequireFallback();
                var Tab=(ToggleButton)Page.FindName("ViewportTab");
                var Invoke=(IToggleProvider)new ToggleButtonAutomationPeer(Tab);
                Invoke.Toggle();
                await Task.Yield();
                var Surface=(Grid)Page.FindName("ViewportSurface");
                if(Surface.Children.Count!=0){throw new InvalidDataException("ビューポートが閉じません。");}
                Invoke.Toggle();
                await Task.Yield();
                if(Surface.Children.Count!=1){throw new InvalidDataException("ビューポートが再表示されません。");}
                await RequireFallback();
                File.WriteAllText(Path.Combine(Output,"viewport-fallback.txt"),Status.Text);
                Console.WriteLine("Skia で WebGPU の利用不可表示とビューポートの再表示を確認しました。");

                async Task RequireFallback(){
                    await Bitmap.RenderAsync(Page);
                    for(int Attempt=0;Attempt<100&&!Status.Text.Contains("初期化できません");Attempt++){await Task.Delay(50);}
                    if(!Status.Text.Contains("初期化できません")){throw new InvalidDataException(Status.Text);}
                }
            }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{this.Exit();}
        };
        this.Window.Activate();
    }
}

internal sealed class Probe(WorkspaceOptions Options,string Output,bool LanguageUi=false,bool ProjectListDensity=false,bool ViewportPlacement=false,bool CoordinateFields=false):Application{
    internal const string ViewportScene="Scenes/ViewportProbe.json";
    internal const string LanguageSourceFile="Source/EditorAssist.cs";
    internal const string LanguageSource="class EditorAssist { int Count => 1; int Read() => this.Count; }";
    internal const string FlowSourceFile="Source/FlowProbe.cs";
    internal const string FlowSource="""
        class FlowProbe
        {
            int Update(bool ready, int count)
            {
                if (ready)
                {
                    while (count > 0) { count--; }
                }
                else
                {
                    count++;
                }
                foreach (var item in new[] { 1, 2 }) { count += item; }
                switch (count) { case 1: break; default: count--; break; }
                var result = count switch { 0 => 10, _ => 20 };
                return ready ? result : 0;
            }
        }
        """;
    private Window? TestWindow;
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        Page.Loaded+=async (_,_)=>{
            try{
                if(CoordinateFields){await this.CheckCoordinates(Page);}
                else if(ProjectListDensity||ViewportPlacement){
                    if(ProjectListDensity){await CheckProjectListDensity(Page);}
                    if(ViewportPlacement){await this.CheckViewportPlacement(Page);}
                }
                else if(LanguageUi){await this.CheckLanguage(Page);}
                else{await this.Check(Page);}
            }
            catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{Page.Stop();this.Exit();}
        };
        this.TestWindow=new Window{Content=Page};
        this.TestWindow.Activate();
    }

    private async Task CheckProjectListDensity(StudioPage Page){
        await Task.Yield();
        var Panel=(StackPanel)Page.FindName("GameProjectItems");
        var FontSize=(ComboBox)Page.FindName("ContentFontSize");
        var SceneTab=(ToggleButton)Page.FindName("ViewportTab");
        var CodeTab=(ToggleButton)Page.FindName("SourceTab");
        if(SceneTab.Content is not StackPanel Navigation||Navigation.Spacing!=1){
            throw new InvalidDataException("左メニューのアイコンと名前の間隔が不正です。");
        }
        double? SmallHeight=null;
        foreach(var Index in new[]{0,3}){
            FontSize.SelectedIndex=Index;
            await Task.Yield();
            Page.UpdateLayout();
            var Rows=Panel.Children.OfType<ToggleButton>().TakeLast(2).ToArray();
            if(Rows.Length!=2||Rows[0].Content is not Grid Content||Content.Children[1] is not TextBlock Name){
                throw new InvalidDataException("ゲームの一覧を測定できません。");
            }
            var Row=Rows[0];
            var Height=Row.ActualHeight;
            var Gap=Rows[1].TransformToVisual(Panel).TransformPoint(new(0,0)).Y
                -Row.TransformToVisual(Panel).TransformPoint(new(0,Height)).Y;
            var NavigationPanel=(StackPanel)SceneTab.Parent;
            var NavGap=CodeTab.TransformToVisual(NavigationPanel).TransformPoint(new(0,0)).Y
                -SceneTab.TransformToVisual(NavigationPanel).TransformPoint(new(0,SceneTab.ActualHeight)).Y;
            if(Math.Abs(NavGap-2)>.01||Math.Abs(SceneTab.ActualHeight-Height)>1
                ||((TextBlock)Navigation.Children[1]).FontSize!=Name.FontSize){
                throw new InvalidDataException($"左メニューは行高 {SceneTab.ActualHeight:F2} px、間隔 {NavGap:F2} px。プロジェクトは行高 {Height:F2} px。");
            }
            if(Math.Abs(Gap-2)>.01||!Row.Padding.Equals(new Thickness(1))||Content.ColumnSpacing!=1
                ||Name.CharacterSpacing!=-50||Name.ActualHeight<=0||Height<Name.ActualHeight+2-.01
                ||(SmallHeight is null?Height>16:Height<=SmallHeight.Value)){
                throw new InvalidDataException($"ゲーム一覧の余白が不正です。行高 {Height:F2} px、間隔 {Gap:F2} px。");
            }
            SmallHeight??=Height;
            Console.WriteLine($"文字 {Name.FontSize:F0} px、行高 {Height:F2} px、左メニュー行高 {SceneTab.ActualHeight:F2} px、左右の行間 {Gap:F2} px、アイコンと名前の間隔 1 px、名前の字間 {Name.CharacterSpacing*Name.FontSize/1000:F2} px");
        }
        var Digits=(ComboBox)Page.FindName("CoordinateDigitsBox");
        if(Digits.SelectedIndex!=2||Digits.Items.Count!=13){throw new InvalidDataException("座標の表示桁の初期値または選択範囲が不正です。");}
        foreach(var Value in new[]{0,12}){
            Digits.SelectedIndex=Value;
            await Task.Yield();
            var Reopened=new StudioPage(Options);
            try{
                if(((ComboBox)Reopened.FindName("CoordinateDigitsBox")).SelectedIndex!=Value){
                    throw new InvalidDataException("再度開いた Studio で座標の表示桁が復元されません。");
                }
            }finally{Reopened.Stop();}
        }
        Console.WriteLine("座標の通常色は初期値2桁で、0桁と12桁の選択を新しい Studio 画面に復元しました。");
    }

    private async Task CheckViewportPlacement(StudioPage Page){
        T Find<T>(string Name) where T:FrameworkElement=>(T)Page.FindName(Name);
        Find<CheckBox>("Audio").IsChecked=false;
        Find<ListView>("Files").SelectedItem=ViewportScene;
        await Task.Yield();
        var Button=Find<Button>("ViewportPlacementButton");
        var Menu=(MenuFlyout)Button.Flyout;
        var Opened=new TaskCompletionSource();
        Menu.Opened+=(_,_)=>Opened.TrySetResult();
        ((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
        await Opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var Place=Menu.Items.OfType<MenuFlyoutItem>().Single(Item=>Item.Text=="床（ボックス）を追加");
        ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(Place)).Invoke();
        await Task.Yield();
        var Nodes=Find<ListView>("Nodes");
        var Floor=Nodes.Items.OfType<Grid>().Single(Row=>Row.Tag is SceneEntry {Name:"Floor"});
        if(Nodes.SelectedItem!=Floor){throw new InvalidDataException("配置した床が選択されていません。");}
        Nodes.SelectedIndex=0;

        var Notice=Find<TextBlock>("SceneNotice");
        for(var Attempt=0;Notice.Text.Length!=0&&Attempt<100;Attempt++){await Task.Delay(30);}
        if(Notice.Text.Length!=0){throw new InvalidDataException("床のプレビュー: "+Notice.Text);}
        Page.UpdateLayout();
        const BindingFlags Internal=BindingFlags.Instance|BindingFlags.NonPublic;
        var Viewport=typeof(StudioPage).GetField("NavigationPreview",Internal)!.GetValue(Page)!;
        var Host=(ContentControl)Viewport.GetType().GetProperty("InputHost",Internal)!.GetValue(Viewport)!;
        var Position=(Point?)Viewport.GetType().GetMethod("ProjectStagePoint",Internal)!.Invoke(Viewport,[Vector3.Zero])
            ??throw new InvalidDataException("床の画面上の位置を求められません。");
        var ScreenPosition=Host.TransformToVisual(null).TransformPoint(Position);
        var Mouse=InputInjector.TryCreate()??throw new InvalidDataException("ヘッドレスのマウス入力を利用できません。");
        Mouse.InjectMouseInput([
            new(){DeltaX=(int)ScreenPosition.X,DeltaY=(int)ScreenPosition.Y,MouseOptions=InjectedInputMouseOptions.Move},
            new(){MouseOptions=InjectedInputMouseOptions.LeftDown},
            new(){MouseOptions=InjectedInputMouseOptions.LeftUp},
        ]);
        await Task.Yield();
        if(Nodes.SelectedItem!=Floor||Find<TextBlock>("EntityTitle").Text!="Floor"){
            throw new InvalidDataException("床の画面位置から階層とインスペクターを選択できません。");
        }
        ((IInvokeProvider)new ButtonAutomationPeer(Find<Button>("SaveButton"))).Invoke();
        var Saved=Options.Open().Read("Studio Test",ViewportScene);
        if(!SceneEditing.Outline(Saved).Any(Node=>Node.Id==((SceneEntry)Floor.Tag).Id)){
            throw new InvalidDataException("配置した床がファイルに保存されていません。");
        }
        Console.WriteLine("ビューポートの配置メニューで床を追加し、画面位置から選び直して保存しました。");
    }

    private async Task CheckCoordinates(StudioPage Page){
        T Find<T>(string name) where T:FrameworkElement=>(T)Page.FindName(name);
        const string coordinate="-12.3456789012345678901234567890123456789";
        var workspace=Options.Open();
        var scene=workspace.Read("Studio Test",ViewportScene);
        var (text,id)=SceneEditing.AddFloor(scene);
        workspace.Save("Studio Test",ViewportScene,text,scene.Revision);
        Find<ListView>("Files").SelectedItem=ViewportScene;
        await Task.Yield();
        var nodes=Find<ListView>("Nodes");
        nodes.SelectedItem=nodes.Items.Cast<Grid>().Single(row=>((SceneEntry)row.Tag).Id==id);
        (TextBox Input,TextBlock Display,TextBox[] OtherAxes) ReadFields(){
            var card=Find<StackPanel>("ComponentCards").Children.OfType<Expander>().First(c=>Equals(c.Header,"Transform"));
            card.IsExpanded=true;
            Page.UpdateLayout();
            var axes=((StackPanel)card.Content).Children.OfType<Grid>().First(g=>g.Children.OfType<Grid>().Count()==3);
            var fields=axes.Children.OfType<Grid>().Select(axis=>(Grid)axis.Children[1]).ToArray();
            return (fields[0].Children.OfType<TextBox>().Single(),fields[0].Children.OfType<TextBlock>().Single(),
                fields.Skip(1).Select(field=>field.Children.OfType<TextBox>().Single()).ToArray());
        }
        var (input,display,otherAxes)=ReadFields();
        if(input.TextAlignment!=TextAlignment.Right){throw new InvalidDataException("R の数値が右揃えになりません。");}
        input.Focus(FocusState.Programmatic);
        await Task.Yield();
        if(display.Visibility!=Visibility.Collapsed){throw new InvalidDataException("編集時に表示レイヤーが残っています。");}
        input.Text=coordinate;
        Find<Button>("SaveButton").Focus(FocusState.Programmatic);
        await Task.Yield();
        var runs=display.Inlines.OfType<Microsoft.UI.Xaml.Documents.Run>().ToArray();
        if(display.Visibility!=Visibility.Visible||runs[0].Text!="-12.34"||runs[1].Text!=coordinate[6..]||
            runs[1].Foreground.Opacity>=1||input.Text!=coordinate){throw new InvalidDataException("表示境界または編集精度が一致しません。");}
        var save=(IInvokeProvider)new ButtonAutomationPeer(Find<Button>("SaveButton"));
        void CheckSavedAxes(string raw){
            save.Invoke();
            var saved=workspace.Read("Studio Test",ViewportScene);
            var position=SceneEditing.Inspect(saved,id)["components"]!.AsArray().Single(c=>
                ((string?)c?["type"])?.EndsWith(".Transform",StringComparison.Ordinal)==true)!["members"]!["Position"]!;
            if(position["R"]!.ToJsonString()!=raw||position["U"]!.ToJsonString()!=otherAxes[0].Text||
                position["F"]!.ToJsonString()!=otherAxes[1].Text){
                throw new InvalidDataException("座標の精度または未編集の軸が保存時に変化しました: "+raw);
            }
            (input,display,otherAxes)=ReadFields();
            runs=display.Inlines.OfType<Microsoft.UI.Xaml.Documents.Run>().ToArray();
        }
        foreach(var (raw,normal,tail) in new[]{
            ("0","0.00",""),("1.2300","1.23","00"),("-0.000001","-0.00","0001"),
            ("4503599627370497.01234567890123456789","4503599627370497.01","234567890123456789")
        }){
            input.Text=raw;
            await Task.Yield();
            if(runs[0].Text!=normal||runs[1].Text!=tail||input.Text!=raw){
                throw new InvalidDataException("表示または元の座標が一致しません: "+raw);
            }
            CheckSavedAxes(raw);
        }
        input.Text="12.3456";
        // Expander の展開アニメーションが終わったフレームを撮影する。
        await Task.Delay(500);
        Page.UpdateLayout();
        var bitmap=new RenderTargetBitmap();
        await bitmap.RenderAsync(Page);
        byte[] pixels=(await bitmap.GetPixelsAsync()).ToArray();
        if(!pixels.Any(channel=>channel!=0)){throw new InvalidDataException("座標の画面キャプチャが空です。");}
        using var image=SKImage.FromPixelCopy(new SKImageInfo(bitmap.PixelWidth,bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),pixels);
        using var png=image.Encode(SKEncodedImageFormat.Png,100);
        var filename=Path.Combine(Output,"coordinate-fields.png");
        File.WriteAllBytes(filename,png.ToArray());
        Console.WriteLine(filename);
        input.Text=coordinate;
        CheckSavedAxes(coordinate);
        Console.WriteLine("R の表示は -12.34 と薄い残余桁、編集時・保存後は全桁を保持しました。");
    }

    private async Task CheckLanguage(StudioPage Page){
        T Find<T>(string Name) where T:FrameworkElement=>(T)Page.FindName(Name);
        Find<CheckBox>("Audio").IsChecked=false;
        Find<ListView>("Files").SelectedItem=LanguageSourceFile;
        await Task.Yield();
        var Code=Find<TextBox>("Code");
        var Suggestions=Find<ListView>("Suggestions");
        var Status=Find<TextBlock>("Status");
        if(Code.Text!=LanguageSource||Find<Grid>("SourceDock").Visibility!=Visibility.Visible){
            throw new InvalidDataException("検証用の C# を開けません: "+Status.Text);
        }
        var Cursor=Code.Text.IndexOf("this.Count",StringComparison.Ordinal)+"this.".Length;
        Code.Text=LanguageSource.Remove(Cursor,"Count".Length);
        Code.Select(Cursor,0);
        await WaitFor(()=>Suggestions.Visibility==Visibility.Visible&&Suggestions.Items.Any(Item=>Item.ToString()=="Count"),
            "ピリオド直後に Count を補完できません");
        Console.WriteLine("コード画面がピリオド直後に Count の補完候補を表示しました。");
        Code.Text=LanguageSource.Replace("this.Count","this.MissingMember",StringComparison.Ordinal);
        Code.Select(0,0);
        await Task.Yield();
        var Inspect=Find<StackPanel>("CodeTools").Children.OfType<Button>().Single(Button=>Equals(Button.Content,"検査"));
        var Invoke=(IInvokeProvider)new ButtonAutomationPeer(Inspect);
        Invoke.Invoke();
        await WaitFor(()=>Suggestions.Visibility==Visibility.Visible&&Suggestions.Items.Any(Item=>
            Item.ToString()!.Contains("MissingMember",StringComparison.Ordinal)),"未保存のエラーを表示できません");
        if(Options.Open().Read("Studio Test",LanguageSourceFile).Text!=LanguageSource){
            throw new InvalidDataException("検査によって未保存のコードがディスクに書き込まれました。");
        }
        Console.WriteLine("未保存コードの MissingMember を検査で表示しました。");

        async Task WaitFor(Func<bool> Completed,string Error){
            var Deadline=DateTime.UtcNow.AddMinutes(2);
            while(!Completed()&&DateTime.UtcNow<Deadline){await Task.Delay(75);}
            if(!Completed()){throw new InvalidDataException(Error+": "+Status.Text);}
        }
    }

    private async Task Check(StudioPage Page){
        T Control<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        Control<CheckBox>("Audio").IsChecked=false;
        if(Control<Grid>("ViewportDock").Visibility!=Visibility.Visible||Control<Grid>("SceneDock").Visibility!=Visibility.Visible){
            throw new InvalidDataException("初期画面でビューポートと詳細パネルが表示されません。");
        }
        var Project=Control<Border>("ContentDock");
        var Right=Control<Grid>("DetailsPanel");
        if(Grid.GetColumn(Project)>=Grid.GetColumn(Right)||Control<ScrollViewer>("GameProject").Visibility!=Visibility.Visible){
            throw new InvalidDataException("初期画面の左側にゲーム構造が表示されません。");
        }
        ((IInvokeProvider)new ButtonAutomationPeer(Control<Button>("CloseProjectButton"))).Invoke();
        await Task.Yield();
        if(Project.Visibility!=Visibility.Collapsed){throw new InvalidDataException("左パネルを閉じられません。");}
        ((IInvokeProvider)new ButtonAutomationPeer(Control<Button>("ProjectSearchButton"))).Invoke();
        await Task.Yield();
        if(Project.Visibility!=Visibility.Visible||Right.Visibility!=Visibility.Visible){
            throw new InvalidDataException("検索時に左右パネルの表示が不正です。");
        }
        var Forward=CameraFlight.Step(FlightKeys.Forward,MathF.PI/2,.01f,5);
        var Diagonal=CameraFlight.Step(FlightKeys.Forward|FlightKeys.Right,0,.01f,5);
        var Opposed=CameraFlight.Step(FlightKeys.Forward|FlightKeys.Back,0,.01f,5);
        if(MathF.Abs(Forward.X-.05f)>.0001f||MathF.Abs(Forward.Z)>.0001f
            ||MathF.Abs(Diagonal.Length()-.05f)>.0001f||Opposed.LengthSquared()!=0){
            throw new InvalidDataException("カメラ移動方向または斜め移動の速度が一致しません。");
        }
        var Files=Control<ListView>("Files");
        var Search=Control<TextBox>("FileSearch");
        var Settings=(IInvokeProvider)new ButtonAutomationPeer(Control<Button>("StudioSettingsButton"));
        Settings.Invoke();
        await Task.Yield();
        var Key=Control<PasswordBox>("AiApiKeyInput");
        var ApplyKey=(IInvokeProvider)new ButtonAutomationPeer(Control<Button>("ApplyAiKeyButton"));
        var ClearKey=Control<Button>("ClearAiKeyButton");
        var Connection=Control<TextBlock>("AiConnectionStatus");
        Key.Password="sk-test-fixture";
        ApplyKey.Invoke();
        await Task.Yield();
        if(Key.Password.Length!=0||!ClearKey.IsEnabled||!Connection.Text.Contains("この起動中のみ",StringComparison.Ordinal)){
            throw new InvalidDataException("API キーの設定後に入力欄または接続表示が正しく更新されません。");
        }
        ((IInvokeProvider)new ButtonAutomationPeer(ClearKey)).Invoke();
        await Task.Yield();
        if(ClearKey.IsEnabled||Connection.Text!="Codex CLI"){throw new InvalidDataException("API キーの設定を解除できません。");}
        Settings.Invoke();
        await Task.Yield();
        var Library=Control<Grid>("FileLibrary");
        var PreviousVisibility=Library.Visibility;
        Library.Visibility=Visibility.Visible;
        Files.ApplyTemplate();
        Page.UpdateLayout();
        for(var Attempt=0;Attempt<20&&Files.ContainerFromIndex(1)==null;Attempt++){
            await Task.Delay(30);
            Page.UpdateLayout();
        }
        var FontPicker=Control<ComboBox>("ContentFontSize");
        foreach(var FontIndex in new[]{0,3}){
            FontPicker.SelectedIndex=FontIndex;
            Page.UpdateLayout();
            if(Files.ContainerFromIndex(0) is not ListViewItem First||Files.ContainerFromIndex(1) is not ListViewItem Second){
                throw new InvalidDataException($"ファイル一覧の先頭がレイアウトされません。項目数 {Files.Items.Count}、一覧の高さ {Files.ActualHeight:F2} px");
            }
            var Pitch=Second.TransformToVisual(Files).TransformPoint(new(0,0)).Y-First.TransformToVisual(Files).TransformPoint(new(0,0)).Y;
            if(Math.Abs(Pitch-First.ActualHeight-2)>.01||FontIndex==0&&Math.Abs(Pitch-16)>.01){
                throw new InvalidDataException($"ファイル一覧の行ピッチ {Pitch:F2} px、行間 {Pitch-First.ActualHeight:F2} px");
            }
            var Label=Descendants(First).OfType<TextBlock>().First(Text=>Text.Text==(string)Files.Items[0]);
            if(Label.FontSize!=Files.FontSize){throw new InvalidDataException("ファイル名に文字サイズの設定が反映されません。");}
            Console.WriteLine($"ファイル一覧の文字サイズ {Label.FontSize:F0} px、行ピッチ {Pitch:F2} px、行間 {Pitch-First.ActualHeight:F2} px");
        }
        FontPicker.SelectedIndex=0;
        Library.Visibility=PreviousVisibility;
        Files.SelectedItem="GameDesign.md";
        if(Control<ToggleButton>("SpecificationTab").IsChecked!=true||Control<TextBox>("Code").Text.Trim()!="# Studio Probe"){
            throw new InvalidDataException("Markdown を開くと仕様画面に切り替わりません。");
        }
        Search.Text="FlowProbe.cs";await Task.Yield();
        if(!Files.Items.Cast<string>().SequenceEqual([FlowSourceFile])){throw new InvalidDataException("ライブラリ検索による絞り込みに失敗しました。");}
        Search.Text="";await Task.Yield();
        var Name=Files.Items.Cast<string>().First(PathName=>PathName!=FlowSourceFile&&PathName.EndsWith(".cs",StringComparison.Ordinal));
        Files.SelectedItem=Name;
        if(Control<Grid>("SourceDock").Visibility!=Visibility.Visible){throw new InvalidDataException("ファイル選択でコードに切り替わりません。");}
        if(Control<ListView>("Nodes").Items.Count==0){throw new InvalidDataException("コードを開くとシーン階層が消えます。");}
        var ChatTab=(IToggleProvider)new ToggleButtonAutomationPeer(Control<ToggleButton>("ChatTab"));
        ChatTab.Toggle();
        if(Control<Grid>("ChatDock").Visibility!=Visibility.Visible){throw new InvalidDataException("AI チャットを開けません。");}
        var Prompt=Control<TextBox>("Prompt");
        Prompt.Text="未送信";
        ChatTab.Toggle();
        ChatTab.Toggle();
        if(Prompt.Text!="未送信"){throw new InvalidDataException("AI タブを開き直すと下書きが失われます。");}
        Prompt.Text="";
        ChatTab.Toggle();
        var Code=Control<TextBox>("Code");
        var Workspace=Options.Open();
        var Doc=Workspace.Read("Studio Test",Name);
        if(Code.Text.ReplaceLineEndings("\n")!=Doc.Text.ReplaceLineEndings("\n")){throw new InvalidDataException($"選択されたソースが表示されません。{Name} {Code.Text.Length}/{Doc.Text.Length} {Control<TextBlock>("Status").Text}");}
        var Edited=Doc.Text+"\n// studio probe\n";
        Code.Text=Edited;
        var Save=(IInvokeProvider)new ButtonAutomationPeer(Control<Button>("SaveButton"));
        Save.Invoke();
        await Task.Yield();
        var Saved=Workspace.Read("Studio Test",Name);
        if(Saved.Text.ReplaceLineEndings("\n")!=Edited.ReplaceLineEndings("\n")||!Control<TextBlock>("Status").Text.StartsWith("保存しました")){throw new InvalidDataException("保存完了の表示とディスクの内容が一致しません。 "+Control<TextBlock>("Status").Text);}
        var External=Workspace.Save("Studio Test",Name,Saved.Text+"// external\n",Saved.Revision);
        Code.Text+="// conflicting edit\n";
        Save.Invoke();
        await Task.Yield();
        if(Workspace.Read("Studio Test",Name)!=External||!Control<TextBlock>("Status").Text.Contains("他の編集")){
            throw new InvalidDataException("保存競合の通知またはファイル保護に失敗しました。");
        }
        Code.Text=Saved.Text;
        Files.SelectedItem=FlowSourceFile;
        Code.Select(Code.Text.IndexOf("if (ready)",StringComparison.Ordinal),0);
        var FlowToggle=(IToggleProvider)new ToggleButtonAutomationPeer(Control<ToggleButton>("FlowToggle"));
        FlowToggle.Toggle();
        var FlowNodes=Control<StackPanel>("FlowNodes");
        IEnumerable<Button> FlowButtons()=>FlowNodes.Children.OfType<Button>()
            .Concat(FlowNodes.Children.OfType<Grid>().SelectMany(G=>G.Children.OfType<Button>()));
        for(int Attempt=0;Attempt<100&&FlowButtons().Count()<3;Attempt++){await Task.Delay(30);}
        var Else=FlowButtons().Single(B=>
            Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(B)=="false · else の本体");
        ((IInvokeProvider)new ButtonAutomationPeer(Else)).Invoke();
        await Task.Yield();
        var ElseBody=Code.Text.IndexOf('{',Code.Text.IndexOf("else",StringComparison.Ordinal));
        if(Code.SelectionStart!=ElseBody||Code.SelectionLength!=1){throw new InvalidDataException("分岐ノードから else の本体へ移動できません。");}
        Code.Select(Code.Text.IndexOf("while",StringComparison.Ordinal),0);
        await Task.Yield();
        if(!FlowButtons().Any(B=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(B)=="反復 ↺ 判定へ")){
            throw new InvalidDataException("内側の while を選択できません。");
        }
        var EditedFlow=Code.Text.Replace("count > 0","count > 2",StringComparison.Ordinal);
        Code.Text=EditedFlow;
        Code.Select(Code.Text.IndexOf("while",StringComparison.Ordinal),0);
        for(int Attempt=0;Attempt<100&&FlowNodes.Children.Count<4;Attempt++){await Task.Delay(30);}
        if(!FlowButtons().Any(B=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(B)=="while count > 2")
            ||Workspace.Read("Studio Test",FlowSourceFile).Text!=FlowSource){
            throw new InvalidDataException("未保存の条件式がフローに反映されません。");
        }
        async Task<string> SelectFlowTarget(string Start,string Label){
            Code.Select(Code.Text.IndexOf(Start,StringComparison.Ordinal),0);
            var Button=FlowButtons().Single(B=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(B)==Label);
            ((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
            await Task.Yield();
            return Code.Text.Substring(Code.SelectionStart,Code.SelectionLength);
        }
        if(await SelectFlowTarget("foreach","要素なし · ループの次へ")!="switch"
            ||await SelectFlowTarget("switch (count)","case 1:")!="case 1:"
            ||await SelectFlowTarget("switch {","_ → 20")!="20"
            ||await SelectFlowTarget("? result","false · 0")!="0"){
            throw new InvalidDataException("foreach、switch、条件演算子の分岐先が一致しません。");
        }
        Code.Select(Code.Text.IndexOf("if (ready)",StringComparison.Ordinal),0);
        if(!FlowButtons().Any(B=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(B)=="true · if の本体")){
            throw new InvalidDataException("if の条件と分岐先を表示できません。");
        }
        Page.UpdateLayout();
        for(int Attempt=0;Attempt<30&&FlowButtons().Any(B=>B.ActualHeight<=0);Attempt++){await Task.Delay(20);}
        if(FlowButtons().Any(B=>B.ActualHeight<=0)){throw new InvalidDataException("分岐ノードを配置できません。");}
        var FlowBitmap=new RenderTargetBitmap();
        await FlowBitmap.RenderAsync(Page);
        using(var FlowImage=SKImage.FromPixelCopy(new SKImageInfo(FlowBitmap.PixelWidth,FlowBitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),
            (await FlowBitmap.GetPixelsAsync()).ToArray())){
            using var FlowPng=FlowImage.Encode(SKEncodedImageFormat.Png,100);
            File.WriteAllBytes(Path.Combine(Output,"control-flow.png"),FlowPng.ToArray());
        }
        Console.WriteLine("if、while、foreach、switch 文・式、?: の表示と分岐先、未保存の条件式を確認しました。");
        Code.Text=FlowSource;
        FlowToggle.Toggle();
        Files.SelectedItem=Files.Items.Cast<string>().First(PathName=>PathName.EndsWith(".json",StringComparison.Ordinal));
        if(Control<Grid>("ViewportDock").Visibility!=Visibility.Visible){throw new InvalidDataException("シーンを開くとビューポートへ戻りません。");}
        var Nodes=Control<ListView>("Nodes");
        Nodes.SelectedIndex=1;
        await Task.Delay(350);
        var Row=(Grid)Nodes.SelectedItem;
        var Outline=(Border)Row.Children[0];
        var Selected=(SceneEntry)Row.Tag;
        var Cards=Control<StackPanel>("ComponentCards");
        if(Outline.Visibility!=Visibility.Visible||Math.Abs(Outline.Opacity-1)>.01||Control<TextBlock>("EntityTitle").Text!=Selected.Name||Cards.Children.Count==0){
            throw new InvalidDataException("選択枠とインスペクターの対象が一致しません。");
        }
        var Transform=Cards.Children.Cast<Expander>().First(C=>C.Header?.ToString()=="Transform");
        var Body=(StackPanel)Transform.Content;
        var R=Descendants(Body).OfType<TextBox>()
            .Single(Input=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(Input)=="Position.R");
        foreach(var FontIndex in new[]{0,3}){
            Control<ComboBox>("ContentFontSize").SelectedIndex=FontIndex;
            Page.UpdateLayout();
            CheckRowGaps(Control<StackPanel>("GameProjectItems"));
            CheckRowGaps(Cards);
            CheckRowGaps(Body);
        }
        Control<ComboBox>("ContentFontSize").SelectedIndex=0;
        if(!R.Padding.Equals(new Thickness(1))||!Search.Padding.Equals(new Thickness(1))){
            throw new InvalidDataException("座標入力欄または検索欄の枠内余白が 1 px ではありません。");
        }
        Page.UpdateLayout();
        var Header=Descendants(Transform).OfType<ToggleButton>().FirstOrDefault(Button=>Equals(Button.Content,Transform.Header));
        if(Header==null||!Header.Padding.Equals(new Thickness(1))||Header.ActualHeight>=25||R.ActualHeight>=25){
            throw new InvalidDataException($"既定の最小高が残っています。見出し {Header?.ActualHeight} px、座標入力欄 {R.ActualHeight} px。");
        }
        var ScenePath=(string)Files.SelectedItem;
        var Before=Workspace.Read("Studio Test",ScenePath);
        R.Text="12.375";await Task.Yield();Save.Invoke();await Task.Yield();
        var After=Workspace.Read("Studio Test",ScenePath);
        var Data=SceneEditing.Inspect(After,Selected.Id);
        var Component=Data["components"]!.AsArray().Single(C=>C!["type"]!.GetValue<string>().EndsWith(".Transform"));
        if(Before.Revision==After.Revision||Component!["members"]!["Position"]!["R"]!.GetValue<decimal>()!=12.375m){
            throw new InvalidDataException("インスペクターの位置変更が元の ECS Entity に保存されません。");
        }
        var Bitmap=new RenderTargetBitmap();
        await Bitmap.RenderAsync(Page);
        byte[] Pixels=(await Bitmap.GetPixelsAsync()).ToArray();
        if(Bitmap.PixelWidth<600||Pixels.Distinct().Count()<30){throw new InvalidDataException("UI の描画結果が空です。");}
        using var Image=SKImage.FromPixelCopy(new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),Pixels);
        using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
        var FileName=Path.Combine(Output,"studio.png");
        File.WriteAllBytes(FileName,Png.ToArray());
        Console.WriteLine("ファイル選択、保存成功、競合保護、選択枠、描画を確認しました。 "+FileName);

        static void CheckRowGaps(StackPanel Panel){
            var Rows=Panel.Children.OfType<FrameworkElement>().Where(Row=>Row.Visibility==Visibility.Visible&&Row.ActualHeight>0).ToArray();
            if(Rows.Length<2){throw new InvalidDataException(Panel.Name+" の行間を測定できません。");}
            for(var Index=1;Index<Rows.Length;Index++){
                var Before=Rows[Index-1];
                var After=Rows[Index];
                var Bottom=Before.TransformToVisual(Panel).TransformPoint(new(0,Before.ActualHeight)).Y;
                var Top=After.TransformToVisual(Panel).TransformPoint(new(0,0)).Y;
                if(Math.Abs(Top-Bottom-2)>.01){
                    throw new InvalidDataException($"{Panel.Name} の行間が {Top-Bottom:F2} px です。");
                }
            }
        }

        static IEnumerable<DependencyObject> Descendants(DependencyObject Root){
            for(var Index=0;Index<Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(Root);Index++){
                var Child=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(Root,Index);
                yield return Child;
                foreach(var Descendant in Descendants(Child)){yield return Descendant;}
            }
        }
    }
}
