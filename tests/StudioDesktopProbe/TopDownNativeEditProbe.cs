using System.Numerics;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Collections.Concurrent;
using System.Reflection;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using CSharpGameEngine.Import.Gltf;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;

internal sealed class TopDownNativeEditProbe(WorkspaceOptions Options,string Output):Application{
    internal const string Game="TopDown Win32 Edit Probe";
    private const string Scene="Scenes/Lvl_TopDown.json";
    private const BindingFlags Internal=BindingFlags.Instance|BindingFlags.NonPublic;
    private Window? Window;

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page,Title="AIGameEngine Studio – TopDown Win32 Edit Probe"};
        Page.Loaded+=async (_,_)=>{
            try{await this.Check(Page);}
            catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }

    private async Task Check(StudioPage Page){
        T Find<T>(string Name) where T:FrameworkElement=>(T)Page.FindName(Name);
        T? Field<T>(string Name) where T:class=>(T?)typeof(StudioPage).GetField(Name,Internal)!.GetValue(Page);
        static void Click(Button Control)=>((IInvokeProvider)new ButtonAutomationPeer(Control)).Invoke();
        Find<CheckBox>("Audio").IsChecked=false;
        Find<ListView>("Files").SelectedItem=Scene;
        var Viewport=Field<FrameworkElement>("NavigationPreview")!;
        var Gpu=Viewport.GetType().GetProperty("IsWebGpuInitialized")!;
        await Until(()=>Gpu.GetValue(Viewport) is true&&Field<object>("SceneGeometry")!=null,
            ()=>Find<TextBlock>("ViewportNotice").Text+" / "+Find<TextBlock>("SceneNotice").Text);
        Page.UpdateLayout();
        Console.WriteLine("Win32 / WebGPU / "+Scene);
        var Host=(ContentControl)Viewport.GetType().GetProperty("InputHost",Internal)!.GetValue(Viewport)!;
        var Geometry=Field<object>("SceneGeometry")!;
        var PointerRay=Viewport.GetType().GetMethod("PointerRay",Internal)!;
        var Pick=Geometry.GetType().GetMethod("Pick",Internal)!;
        var Workspace=Options.Open();
        var Before=Workspace.Read(Game,Scene);
        var Existing=SceneEditing.Outline(Before).ToDictionary(Node=>Node.Id);
        var Editor=Find<TextBox>("Code");
        using var Timing=new GizmoEvents();
        var Mouse=InputInjector.TryCreate()??throw new InvalidOperationException("Win32 のアプリ内マウス入力を利用できません。");
        var Pointer=new Point();
        var Candidate=(
            from Row in Enumerable.Range(1,7)
            from Column in Enumerable.Range(1,7)
            let Point=new Point(Viewport.ActualWidth*Column/8,Viewport.ActualHeight*Row/8)
            let Ray=((Vector3 Origin,Vector3 Direction,float Near,float Far))PointerRay.Invoke(Viewport,[Point])!
            let Id=(string?)Pick.Invoke(Geometry,[Ray.Origin,Ray.Direction,Ray.Near,Ray.Far])
            where Id!=null&&Existing.TryGetValue(Id,out var Node)&&
                Node.Name.StartsWith("SM_",StringComparison.Ordinal)&&!Node.Name.Contains("Sky",StringComparison.OrdinalIgnoreCase)
            select (Point,Id)).FirstOrDefault();
        if(Candidate.Id==null){throw new InvalidDataException("クリック検証用の既存メッシュが表示されていません。");}
        Move(new((float)Candidate.Point.X,(float)Candidate.Point.Y));
        Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftDown},new(){MouseOptions=InjectedInputMouseOptions.LeftUp}]);
        await Until(()=>Field<string>("ActiveNodeId")==Candidate.Id,()=>"ビューポートのクリックで既存メッシュを選択できません。");
        var Name=Existing[Candidate.Id].Name;
        Console.WriteLine($"クリック選択 {Name} ({Candidate.Id}) at {Candidate.Point}");
        var Gizmo=Field<object>("ViewGizmo")!;
        var ScreenAxis=Gizmo.GetType().GetMethod("ScreenAxis",Internal)!;
        var Axis=(ValueTuple<Vector2,Vector2>?)ScreenAxis.Invoke(Gizmo,[0])
            ??throw new InvalidDataException("移動ギズモの R 軸がありません。");
        var Direction=Vector2.Normalize(Axis.Item2-Axis.Item1);
        var Start=Vector2.Lerp(Axis.Item1,Axis.Item2,.82f);
        var End=Start+Direction*35;
        var DraftBefore=Editor.Text;
        Move(Start);
        Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftDown}]);
        Move(End);
        var PreviewField=Viewport.GetType().GetField("ActivePreview",Internal)!;
        await Until(()=>{
            var Preview=PreviewField.GetValue(Viewport)!;
            return Preview.GetType().GetProperty("Transform")!.GetValue(Preview) is Matrix4x4 Matrix&&Matrix!=Matrix4x4.Identity;
        },()=>"押下中の WebGPU プレビュー変換が更新されません。");
        if(Editor.Text!=DraftBefore||Workspace.Read(Game,Scene).Revision!=Before.Revision){throw new InvalidDataException("押下中にシーンの編集が確定しました。");}
        await Until(()=>Timing.Events.Any(Event=>Event.Phase=="gpu-submit"),
            ()=>"ドラッグ中の WebGPU 提出を記録できません。");
        for(var Index=1;Index<=6;Index++){
            var Submissions=Timing.Events.Count(Event=>Event.Phase=="gpu-submit");
            Move(End+Direction*Index*5);
            await Until(()=>Timing.Events.Count(Event=>Event.Phase=="gpu-submit")>Submissions,
                ()=>"追加入力の WebGPU 提出を記録できません。");
        }
        foreach(var Submitted in Timing.Events.Where(Event=>Event.Phase=="gpu-submit")){
            var Phases=Timing.Events.Where(Event=>Event.Input==Submitted.Input)
                .Select(Event=>$"{Event.Phase}={Stopwatch.GetElapsedTime(Event.Input,Event.Tick).TotalMilliseconds:F2} ms");
            Console.WriteLine("ドラッグ入力から "+string.Join(", ",Phases));
        }
        Console.WriteLine("押下中に WebGPU プレビューが更新され、シーン編集は未確定です。");
        Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftUp}]);
        var BeforePosition=Position(Before,Candidate.Id);
        await Until(()=>Position(Before with{Text=Editor.Text},Candidate.Id)!=BeforePosition,()=>"移動ギズモのドラッグが座標に反映されません。");
        var Moved=Position(Before with{Text=Editor.Text},Candidate.Id);
        Console.WriteLine($"移動 {BeforePosition} -> {Moved}");

        var Button=Find<Button>("ViewportPlacementButton");
        var Menu=(MenuFlyout)Button.Flyout;
        var Opened=new TaskCompletionSource();
        Menu.Opened+=(_,_)=>Opened.TrySetResult();
        Click(Button);
        await Opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var Place=Menu.Items.OfType<MenuFlyoutItem>().Single(Item=>Item.Text=="床（ボックス）を追加");
        ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(Place)).Invoke();
        string? Added=null;
        await Until(()=>{
            Added=Field<string>("ActiveNodeId");
            return Added!=null&&!Existing.ContainsKey(Added)&&Find<TextBlock>("EntityTitle").Text=="Floor";
        },()=>"配置メニューで床を追加できません。");
        Click(Find<Button>("SaveButton"));
        await Until(()=>Workspace.Read(Game,Scene).Revision!=Before.Revision,()=>"シーンの保存を確認できません。");
        var Saved=Workspace.Read(Game,Scene);
        if(Position(Saved,Candidate.Id)!=Moved||!SceneEditing.Outline(Saved).Any(Node=>Node.Id==Added)){
            throw new InvalidDataException("保存されたシーンで移動後の座標または新規の床が見つかりません。");
        }
        var SettingsDock=Find<Grid>("SettingsDock");
        Click(Find<Button>("StudioSettingsButton"));
        Button? Reload=null;
        await Until(()=>{
            Page.UpdateLayout();
            Reload=Descendants(SettingsDock).OfType<Button>().SingleOrDefault(Button=>Equals(Button.Content,"再読込"));
            return SettingsDock.Visibility==Visibility.Visible&&Reload!=null;
        },()=>"設定パネルから再読込を選べません。");
        Click(Reload!);
        await Until(()=>Find<TextBlock>("Status").Text=="再読込しました",()=>Find<TextBlock>("Status").Text);
        var Reloaded=Saved with{Text=Editor.Text};
        if(Position(Reloaded,Candidate.Id)!=Moved||!SceneEditing.Outline(Reloaded).Any(Node=>Node.Id==Added)){
            throw new InvalidDataException("再読込後に移動後の座標または新規の床が復元されません。");
        }
        Console.WriteLine($"配置、保存、再読込 Floor ({Added}) / {Saved.Revision}");
        File.WriteAllText(Path.Combine(Output,"native-edit-passed.txt"),$"{Name}: {BeforePosition} -> {Moved}\nFloor: {Added}\n{Saved.Revision}");

        void Move(Vector2 Local){
            var Target=Host.TransformToVisual(null).TransformPoint(new Point(Local.X,Local.Y));
            var X=(int)Math.Round(Target.X);
            var Y=(int)Math.Round(Target.Y);
            Mouse.InjectMouseInput([new(){DeltaX=X-(int)Pointer.X,DeltaY=Y-(int)Pointer.Y,MouseOptions=InjectedInputMouseOptions.Move}]);
            Pointer=new Point(X,Y);
        }
    }

    private sealed class GizmoEvents:EventListener{
        internal ConcurrentQueue<(string Phase,long Input,long Tick)> Events { get; }=new();
        protected override void OnEventSourceCreated(EventSource Source){
            if(Source.Name=="AIGameEngine-Studio-Gizmo"){this.EnableEvents(Source,EventLevel.Informational);}
        }
        protected override void OnEventWritten(EventWrittenEventArgs Event){
            if(Event.Payload is { Count:3 } Fields&&Fields[0] is string Phase&&Fields[1] is long Input&&Fields[2] is long Tick){
                this.Events.Enqueue((Phase,Input,Tick));
            }
        }
    }

    internal static void CheckCancellation(){
        const string Scene="""
            {"root":{"id":"root","components":[],"children":[
                {"id":"mesh","components":[{"type":"CSharpGameEngine.Runtime.Windows.StaticMesh","members":{"AssetPath":"mesh.glb"}}]},
                {"id":"floor","components":[{"type":"CSharpGameEngine.Runtime.Windows.PrimitiveMesh","members":{"Type":"Box"}}]}]}}
            """;
        var Type=typeof(StudioPage).Assembly.GetType("AIGameEngine.Studio.ScenePreviewGeometry",throwOnError:true)!;
        var Read=Type.GetMethod("Read",BindingFlags.Static|BindingFlags.NonPublic,null,
            [typeof(string),typeof(Func<string,ImportedScene?>),typeof(CancellationToken)],null)!;
        using var Cancellation=new CancellationTokenSource();
        var Calls=0;
        ImportedScene? Resolve(string _){Calls++;Cancellation.Cancel();return null;}
        if(Read.Invoke(null,[Scene,(Func<string,ImportedScene?>)Resolve,Cancellation.Token])!=null||Calls!=1){
            throw new InvalidDataException("取込中のキャンセルで途中の描画データが破棄されません。");
        }
        if(Read.Invoke(null,[Scene,(Func<string,ImportedScene?>)Resolve,Cancellation.Token])!=null||Calls!=1){
            throw new InvalidDataException("キャンセル済みの読み込みで素材が再び読み込まれました。");
        }
        var Full=Read.Invoke(null,[Scene,(Func<string,ImportedScene?>)(_=>null),CancellationToken.None])!;
        if(((float[])Type.GetProperty("Vertices")!.GetValue(Full)!).Length==0){
            throw new InvalidDataException("キャンセルされていないデータの床が読み込まれません。");
        }
        Console.WriteLine("プレビューの読込中・開始前のキャンセルで例外を投げず、途中の描画データを破棄しました。");
    }

    private static string Position(Document Doc,string Id)=>SceneEditing.Inspect(Doc,Id)["components"]!.AsArray()
        .Single(Component=>Component?["type"]?.GetValue<string>().EndsWith(".Transform",StringComparison.Ordinal)==true)!
        ["members"]!["Position"]?.ToJsonString()??"{}";

    private static async Task Until(Func<bool> Condition,Func<string> Error){
        for(var Attempt=0;Attempt<160;Attempt++){
            if(Condition()){return;}
            await Task.Delay(50);
        }
        throw new InvalidDataException(Error());
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject Parent){
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Parent);Index++){
            var Child=VisualTreeHelper.GetChild(Parent,Index);
            yield return Child;
            foreach(var Descendant in Descendants(Child)){yield return Descendant;}
        }
    }
}
