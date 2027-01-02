using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Uno.UI.Hosting;

internal static class Program{
    [STAThread]
    private static int Main(string[] Args){
        if(Args.Contains("--portable-input")){PortableInputProbe.Run();return 0;}
        if(Args.Contains("--shader-check")){return ShaderProbe.Run();}
        var Defaults=WorkspaceOptions.Parse([]);
        var Engine=Defaults.Engine;
        var Output=Directory.CreateDirectory(Path.Combine(Engine,".artifacts","verification","uno-"+Guid.NewGuid().ToString("N"))).FullName;
        // 利用者の文字の大きさなどの設定を、読みも書きもしない。
        Environment.SetEnvironmentVariable("AIGE_STUDIO_SETTINGS",Path.Combine(Output,"studio-settings.json"));
        // 試験の入力は実キーに表れない。利用者が押しているキーも、結果に混ぜない。
        AppContext.SetSwitch("AIGameEngine.Studio.InjectedKeys",true);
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
        if(Args.Contains("--physics-diagnostics-ui")){
            const string FixtureOption="--physics-fixture=";
            const string TimingOption="--substep-timing=";
            var Timing=Args.FirstOrDefault(A=>A.StartsWith(TimingOption,StringComparison.Ordinal))?[TimingOption.Length..];
            if(Timing!=null&&Timing is not ("fixed" or "adaptive")){throw new ArgumentException(TimingOption);}
            if(Args.FirstOrDefault(A=>A.StartsWith(FixtureOption,StringComparison.Ordinal)) is {} Fixture){
                Options=Options with{Games=Path.GetFullPath(Fixture[FixtureOption.Length..])};
            }else{
                PhysicsDiagnosticsProbe.Prepare(Options);
            }
            Builder.App(()=>new PhysicsDiagnosticsProbe(Options,Output,NativeGpu,Timing)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--asset-window")){
            var Source=Environment.GetEnvironmentVariable("STUDIO_ASSET_PROBE_SOURCE")
                ??throw new ArgumentException("STUDIO_ASSET_PROBE_SOURCE を設定してください。");
            const string Game="Asset Window Probe";
            var Workspace=Options.Open();
            Workspace.Create(Game,"TopDown");
            var Asset=Workspace.ImportAssetAsync(Game,Source,default).GetAwaiter().GetResult();
            var Mesh=Asset.Children.FirstOrDefault(Child=>Child is {Name:"Shared Instance",BlenderObject:not null,AssetPath:not null})
                ??Asset.Children.First(Child=>Child.AssetPath!=null);
            UnoPlatformHostBuilder.Create().App(()=>new AssetWindowProbe(Options,Game,Asset,Mesh))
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
        if(Args.Contains("--asset-references")){
            const string Game=AssetReferenceProbe.GameName;
            var Workspace=Options.Open();
            Workspace.Create(Game,"TopDown");
            var Folder=Directory.CreateDirectory(Path.Combine(Output,"asset-source")).FullName;
            var Source=Path.Combine(Folder,"crate.gltf");
            AssetReimportProbe.WriteTriangle(Source,1,ReplaceLikeBlender:false,MeshName:"Crate");
            var Asset=Workspace.ImportAssetAsync(Game,Source,default).GetAwaiter().GetResult();
            var Mesh=Asset.Children.Single(Child=>Child.Name=="Crate"&&Child.AssetPath!=null);
            const string ScenePath="Scenes/Lvl_TopDown.json";
            var Scene=Workspace.Read(Game,ScenePath);
            var (Text,Id)=SceneEditing.AddImportedMesh(Scene,"Crate",Mesh.AssetPath!,Mesh.HasSkin,0,0,0);
            Workspace.Save(Game,ScenePath,Text,Scene.Revision);
            UnoPlatformHostBuilder.Create().App(()=>new AssetReferenceProbe(Options,Game,Source,ScenePath,Id))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        // 手本の場面を、画面の操作だけで作り直して比べる。--scene-authoring=<手本の場面の JSON>
        const string RebuildOption="--scene-authoring=";
        if(Args.FirstOrDefault(Arg=>Arg.StartsWith(RebuildOption,StringComparison.Ordinal)) is {} Rebuild){
            var Example=Path.GetFullPath(Rebuild[RebuildOption.Length..]);
            Options=Options with{Games=Path.Combine(Output,"scene-authoring-games")};
            SceneAuthoringProbe.Prepare(Options.Open(),Example);
            UnoPlatformHostBuilder.Create().App(()=>new SceneAuthoringProbe(Options,Output,Example))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--effect-blocks")){
            EffectBlocksProbe.Prepare(Options.Open());
            const string MeasureOption="--measure=";
            var Measure=Args.FirstOrDefault(static Arg=>Arg.StartsWith(MeasureOption,StringComparison.Ordinal))?[MeasureOption.Length..];
            UnoPlatformHostBuilder.Create().App(()=>new EffectBlocksProbe(Options,Output,Measure))
                .UseHeadless(Host=>Host.WithSize(1600,900)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--component-forms")){
            ComponentFormsProbe.Prepare(Options.Open());
            UnoPlatformHostBuilder.Create().App(()=>new ComponentFormsProbe(Options,Output))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--dcc-ui-panes")){
            DccUiPanesProbe.Prepare(Options.Open());
            UnoPlatformHostBuilder.Create().App(()=>new DccUiPanesProbe(Options,Output))
                .UseHeadless(Host=>Host.WithSize(1600,900)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--ui-look")){
            UiLookPaneProbe.Prepare(Engine,Options.Games);
            var Measure=Args.SkipWhile(static Arg=>Arg!="--ui-look").Skip(1).FirstOrDefault();
            UnoPlatformHostBuilder.Create().App(()=>new UiLookPaneProbe(Options,Output,Measure))
                .UseHeadless(Host=>Host.WithSize(1600,900)).Build().Run();
            return Environment.ExitCode;
        }
        // 行動のグラフを、画面の操作だけで書き換える。--behavior-graph=<結果を書くファイル>
        const string GraphOption="--behavior-graph=";
        if(Args.FirstOrDefault(Arg=>Arg.StartsWith(GraphOption,StringComparison.Ordinal)) is {} Graph){
            BehaviorGraphPaneProbe.Prepare(Options.Games);
            UnoPlatformHostBuilder.Create().App(()=>new BehaviorGraphPaneProbe(Options,Output,Graph[GraphOption.Length..]))
                .UseHeadless(Host=>Host.WithSize(1700,900)).Build().Run();
            return Environment.ExitCode;
        }
        // シーケンサーを、画面の操作だけで使う。--sequencer=<結果を書くファイル>
        const string SequencerOption="--sequencer=";
        if(Args.FirstOrDefault(Arg=>Arg.StartsWith(SequencerOption,StringComparison.Ordinal)) is {} Sequencer){
            SequencerProbe.Prepare(Options.Games);
            UnoPlatformHostBuilder.Create().App(()=>new SequencerProbe(Options,Output,Sequencer[SequencerOption.Length..]))
                .UseHeadless(Host=>Host.WithSize(1700,950)).Build().Run();
            return Environment.ExitCode;
        }
        // 同じ演出を 2 か所に置き、役の相手を替える。--sequencer-cast=<結果を書くファイル>
        const string SequencerCastOption="--sequencer-cast=";
        if(Args.FirstOrDefault(Arg=>Arg.StartsWith(SequencerCastOption,StringComparison.Ordinal)) is {} SequencerCast){
            SequencerCastProbe.Prepare(Options.Games);
            UnoPlatformHostBuilder.Create().App(()=>new SequencerCastProbe(Options,Output,SequencerCast[SequencerCastOption.Length..]))
                .UseHeadless(Host=>Host.WithSize(1700,950)).Build().Run();
            return Environment.ExitCode;
        }
        // 「ゲームと同じ表示」を確かめる。シーンを一時的に書き換えてビルドするので、試験用のゲームを渡す。最後に元へ戻す。
        // 表示の試験（--studio-game-view=）、その中のドラッグだけの短い試験（--studio-game-drag=）、時間のかかるビルドの試験（--studio-game-build=）、その中の「実行」だけの短い試験（--studio-game-run=）、ブラウザーでの「実行」の試験（--studio-browser-run=）を分ける。同じゲームで同時には動かさない。
        const string ViewOption="--studio-game-view=",DragOption="--studio-game-drag=",ViewBuildOption="--studio-game-build=",RunOption="--studio-game-run=",BrowserOption="--studio-browser-run=";
        if(Args.FirstOrDefault(Arg=>Arg.StartsWith(ViewOption,StringComparison.Ordinal)||Arg.StartsWith(DragOption,StringComparison.Ordinal)||Arg.StartsWith(ViewBuildOption,StringComparison.Ordinal)||Arg.StartsWith(RunOption,StringComparison.Ordinal)||Arg.StartsWith(BrowserOption,StringComparison.Ordinal)) is {} View){
            Options=Options with{Games=Path.GetFullPath(View[(View.IndexOf('=')+1)..])};
            var Part=View.StartsWith(RunOption,StringComparison.Ordinal)?StudioGpuProbe.Part.Run:View.StartsWith(DragOption,StringComparison.Ordinal)?StudioGpuProbe.Part.Drag:View.StartsWith(ViewBuildOption,StringComparison.Ordinal)?StudioGpuProbe.Part.Build:View.StartsWith(BrowserOption,StringComparison.Ordinal)?StudioGpuProbe.Part.Browser:StudioGpuProbe.Part.View;
            UnoPlatformHostBuilder.Create().GraphicsBackend(Uno.UI.Composition.WebGpu.WebGpuBackend.CreateGraphicsProvider())
                .App(()=>new StudioGpuProbe(Options,Output,Part)).UseWin32().Build().Run();
            return Environment.ExitCode;
        }
        // コード欄の画面写真。--code-view=<ゲームの置き場> --code-game=<ゲーム名> --code-file=<相対パス>
        const string CodeOption="--code-view=";
        if(Args.FirstOrDefault(Arg=>Arg.StartsWith(CodeOption,StringComparison.Ordinal)) is {} Code){
            string Value(string Key)=>Args.First(Arg=>Arg.StartsWith(Key,StringComparison.Ordinal))[Key.Length..];
            Options=Options with{Games=Path.GetFullPath(Code[CodeOption.Length..])};
            UnoPlatformHostBuilder.Create().App(()=>new CodeViewProbe(Options,Output,Value("--code-game="),Value("--code-file=")))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        // ゲームが 1 つもない Studio で、エンジンのデモを開いて実行する試験と、窓の上段の試験。
        if(Args.Contains("--studio-demo")||Args.Contains("--studio-window")){
            var Part=Args.Contains("--studio-demo")?StudioGpuProbe.Part.Demo:StudioGpuProbe.Part.TitleBar;
            UnoPlatformHostBuilder.Create().GraphicsBackend(Uno.UI.Composition.WebGpu.WebGpuBackend.CreateGraphicsProvider())
                .App(()=>new StudioGpuProbe(Options,Output,Part)).UseWin32().Build().Run();
            return Environment.ExitCode;
        }
        const string GpuOption="--studio-gpu-games=";
        if(Args.FirstOrDefault(Arg=>Arg.StartsWith(GpuOption,StringComparison.Ordinal)) is {} Gpu){
            Options=Options with{Games=Path.GetFullPath(Gpu[GpuOption.Length..])};
            UnoPlatformHostBuilder.Create().GraphicsBackend(Uno.UI.Composition.WebGpu.WebGpuBackend.CreateGraphicsProvider())
                .App(()=>new StudioGpuProbe(Options,Output,StudioGpuProbe.Part.Light)).UseWin32().Build().Run();
            return Environment.ExitCode;
        }
        // ビルド済みのゲームが入ったフォルダーを渡すと、全部の物の詳細を開いて確かめる。ゲームは書き換えない。
        const string BuiltOption="--studio-ui-games=";
        if(Args.FirstOrDefault(Arg=>Arg.StartsWith(BuiltOption,StringComparison.Ordinal)) is {} Built){
            Options=Options with{Games=Path.GetFullPath(Built[BuiltOption.Length..])};
            UnoPlatformHostBuilder.Create().App(()=>new StudioUiProbe(Options,Output,true))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        // 保存した演出のあるゲームの置き場を渡すと、画面から動画を書き出して絵を調べる。--scene=<シーン> で開くシーンを選ぶ。
        const string VideoOption="--timeline-video=",SceneOption="--scene=";
        if(Args.FirstOrDefault(Arg=>Arg.StartsWith(VideoOption,StringComparison.Ordinal)) is {} Video){
            Options=Options with{Games=Path.GetFullPath(Video[VideoOption.Length..])};
            var Scene=Args.First(Arg=>Arg.StartsWith(SceneOption,StringComparison.Ordinal))[SceneOption.Length..];
            UnoPlatformHostBuilder.Create().App(()=>new TimelineVideoProbe(Options,Scene))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        // 独立した窓。--native-webgpu を付けると、本物の窓で調べる。
        if(Args.Contains("--outside-windows")){
            UiConsistencyExploratoryProbe.Prepare(Options.Games);
            if(NativeGpu){Builder.App(()=>new OutsideWindowProbe(Options,Output,Native:true)).Build().Run();}
            else{
                UnoPlatformHostBuilder.Create().App(()=>new OutsideWindowProbe(Options,Output,Native:false))
                    .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            }
            return Environment.ExitCode;
        }
        // 表示言語を切り替えて画面を撮る。
        if(Args.Contains("--studio-language")){
            UiConsistencyExploratoryProbe.Prepare(Options.Games);
            UnoPlatformHostBuilder.Create().App(()=>new LanguageMenuProbe(Options,Output))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        // 窓の並びを選ぶ、戻す、名前を付けて残す。
        if(Args.Contains("--dock-presets")){
            UiConsistencyExploratoryProbe.Prepare(Options.Games);
            UnoPlatformHostBuilder.Create().App(()=>new DockPresetProbe(Options,Output))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        // ビルドできるゲームの置き場を渡すと、画面から広報の看板と予告映像を書き出して絵を調べる。
        const string PublicityOption="--publicity=";
        if(Args.FirstOrDefault(Arg=>Arg.StartsWith(PublicityOption,StringComparison.Ordinal)) is {} Publicity){
            Options=Options with{Games=Path.GetFullPath(Publicity[PublicityOption.Length..])};
            var Scene=Args.First(Arg=>Arg.StartsWith(SceneOption,StringComparison.Ordinal))[SceneOption.Length..];
            UnoPlatformHostBuilder.Create().App(()=>new PublicityProbe(Options,Scene))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--ui-exploratory")){
            UiConsistencyExploratoryProbe.Prepare(Options.Games);
            var Narrow=Args.Contains("--narrow");
            UnoPlatformHostBuilder.Create().App(()=>new UiConsistencyExploratoryProbe(Options,Output,Narrow))
                .UseHeadless(Host=>Host.WithSize(Narrow?960:1280,Narrow?640:800)).Build().Run();
            return Environment.ExitCode;
        }
        if(Args.Contains("--studio-ui")){
            StudioUiProbe.Prepare(Options.Open());
            UnoPlatformHostBuilder.Create().App(()=>new StudioUiProbe(Options,Output))
                .UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        // 速さを調べる画面。--studio-profile=<ゲームの置き場> は前に測った結果を見せ、--studio-profile-run=<ゲームの置き場> は実際に測る。
        const string ProfileOption="--studio-profile";
        if(Args.FirstOrDefault(Arg=>Arg.StartsWith(ProfileOption,StringComparison.Ordinal)) is {} Profile){
            var Real=Profile.Contains('=');
            if(Real){Options=Options with{Games=Path.GetFullPath(Profile[(Profile.IndexOf('=')+1)..])};}
            else{ProfilePaneProbe.Prepare(Options.Open());}
            UnoPlatformHostBuilder.Create().App(()=>new ProfilePaneProbe(Options,Output,Real,Profile.StartsWith("--studio-profile-run=",StringComparison.Ordinal)))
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
        if(Args.Contains("--topdown-ui")){
            Options.Open().Create("TopDown UI","TopDown");
            UnoPlatformHostBuilder.Create().App(()=>new TopDownSceneProbe(Options)).UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
            return Environment.ExitCode;
        }
        Options.Open().Create("Studio Test","ThirdPerson");
        if(Args.Contains("--language")){LanguageProbe.Run(Options).GetAwaiter().GetResult();return 0;}
        Options.Open().Save("Studio Test",Probe.FlowSourceFile,Probe.FlowSource,"new");
        UnoPlatformHostBuilder.Create().App(()=>new Probe(Options,Output)).UseHeadless(Host=>Host.WithSize(1280,800)).Build().Run();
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

internal sealed class Probe(WorkspaceOptions Options,string Output):Application{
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
            try{await this.Check(Page);}
            catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{Page.Stop();this.Exit();}
        };
        this.TestWindow=new Window{Content=Page};
        this.TestWindow.Activate();
    }
    private async Task Check(StudioPage Page){
        T Control<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        Control<CheckBox>("Audio").IsChecked=false;
        if(Control<Grid>("ViewportDock").Visibility!=Visibility.Visible||Control<Grid>("SceneDock").Visibility!=Visibility.Visible){
            throw new InvalidDataException("初期画面でビューポートとシーン階層が表示されません。");
        }
        var Forward=CameraFlight.Step(FlightKeys.Forward,MathF.PI/2,.01f,5);
        var Diagonal=CameraFlight.Step(FlightKeys.Forward|FlightKeys.Right,0,.01f,5);
        var Opposed=CameraFlight.Step(FlightKeys.Forward|FlightKeys.Back,0,.01f,5);
        if(MathF.Abs(Forward.X-.05f)>.0001f||MathF.Abs(Forward.Z)>.0001f
            ||MathF.Abs(Diagonal.Length()-.05f)>.0001f||Opposed.LengthSquared()!=0){
            throw new InvalidDataException("カメラ移動方向または斜め移動の速度が一致しません。");
        }
        var Browser=Control<ContentBrowserPane>("Browser");
        await ContentProbe.Choose(Browser,"Game/"+FlowSourceFile);
        await ContentProbe.GoTop(Browser,"コンテンツ");
        var Search=ContentProbe.Search(Browser);
        Search.Text="FlowProbe.cs";await Task.Yield();
        if(!Browser.Items.Select(static Item=>Item.Path).SequenceEqual(["Game/"+FlowSourceFile])){throw new InvalidDataException("コンテンツブラウザの検索による絞り込みに失敗しました。");}
        Search.Text="";await Task.Yield();
        var Name=Page.LibraryFiles.First(PathName=>PathName!=FlowSourceFile&&PathName.EndsWith(".cs",StringComparison.Ordinal));
        Page.OpenFile(Name);
        if(Control<Grid>("SourceDock").Visibility!=Visibility.Visible){throw new InvalidDataException("ファイル選択でコードに切り替わりません。");}
        if(Control<ListView>("Nodes").Items.Count==0){throw new InvalidDataException("コードを開くとシーン階層が消えます。");}
        var ChatTab=(IToggleProvider)new ToggleButtonAutomationPeer(Control<ToggleButton>("ChatToggle"));
        ChatTab.Toggle();
        if(Control<Grid>("ChatDock").Visibility!=Visibility.Visible){throw new InvalidDataException("AI チャットを開けません。");}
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
        Page.OpenFile(FlowSourceFile);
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
        var ScenePath=Page.LibraryFiles.First(PathName=>PathName.EndsWith(".json",StringComparison.Ordinal));
        Page.OpenFile(ScenePath);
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
        var R=AssetReferenceProbe.Descendants(Body).OfType<TextBox>()
            .Single(Input=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(Input)=="Position.R");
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
    }
}
