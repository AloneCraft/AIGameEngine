using System.Numerics;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Collections.Concurrent;
using System.Reflection;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using AIGameEngine.Import.Gltf;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
namespace AIGameEngine.Studio.Probe;
internal sealed class TopDownNativeEditProbe(WorkspaceOptions Options,string Output,string Template,string?ImportedSource=null):Application{
    private string Game{
        get{
            if(ImportedSource==null){
                return Template+" Win32 Edit Probe";
            }else{
                return"FirstPerson Course";
            }
        }
    }
    private string Scene=>$"Scenes/Lvl_{Template}.json";
    private const BindingFlags Internal=BindingFlags.Instance|BindingFlags.NonPublic;
    private Window?Window;
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options,Game);
        this.Window=new Window{Content=Page,Title="AIGameEngine Studio – "+Template+" Win32 Edit Probe"};
        Page.Loaded+=async(_,_)=>{
            try{await this.Check(Page);}catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }
    private async Task Check(StudioPage Page){
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        T?Field<T>(string Name)where T:class=>(T?)typeof(StudioPage).GetField(Name,Internal)!.GetValue(Page);
        static void Click(Button Control)=>((IInvokeProvider)new ButtonAutomationPeer(Control)).Invoke();
        Find<CheckBox>("Audio").IsChecked=false;
        Find<ListView>("Files").SelectedItem=Scene;
        var Viewport=Field<FrameworkElement>("NavigationPreview")!;
        var Gpu=Viewport.GetType().GetProperty("IsWebGpuInitialized")!;
        await Until(()=>Gpu.GetValue(Viewport)is true&&Field<object>("SceneGeometry")!=null,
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
        (Point Point,string?Id)FindMesh(Func<string,bool>Accept,bool AwayFromSelection=false)=>(
            from Row in Enumerable.Range(1,39).OrderBy(Value=>Math.Abs(Value-20))
            from Column in Enumerable.Range(1,39).OrderBy(Value=>Math.Abs(Value-20))
            let Point=new Point(Viewport.ActualWidth*Column/40,Viewport.ActualHeight*Row/40)
            where!AwayFromSelection||(Row>24&&Row<36&&Math.Abs(Column-20)>5)
            let Ray=((Vector3 Origin,Vector3 Direction,float Near,float Far))PointerRay.Invoke(Viewport,[Point])!
            let Id=(string?)Pick.Invoke(Geometry,[Ray.Origin,Ray.Direction,Ray.Near,Ray.Far])
            where Id!=null&&Accept(Id)
            select(Point,Id)).FirstOrDefault();
        var Candidate=FindMesh(Id=>{
            if(!Existing.TryGetValue(Id,out var Node)){
                return false;
            }
            if(Template=="FirstPerson"){
                return Node.Name.Contains("Floor",StringComparison.OrdinalIgnoreCase);
            }else{
                return Node.Name.StartsWith("SM_",StringComparison.Ordinal)&&!Node.Name.Contains("Sky",StringComparison.OrdinalIgnoreCase);
            }
        });
        if(Candidate.Id==null){throw new InvalidDataException("クリック検証用の既存メッシュが表示されていません。");}
        Move(new((float)Candidate.Point.X,(float)Candidate.Point.Y));
        Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftDown},new(){MouseOptions=InjectedInputMouseOptions.LeftUp}]);
        await Until(()=>Field<string>("ActiveNodeId")==Candidate.Id,()=>"ビューポートのクリックで既存メッシュを選択できません。");
        var Name=Existing[Candidate.Id].Name;
        if(Template=="FirstPerson"){
            Console.WriteLine("床をクリック選択 "+Name);
            var PlacedName="Wall";
            var BeforePlacement=Editor.Text;
            Vector3?SurfacePlacement=null;
            if(ImportedSource!=null){
                var Ray=((Vector3 Origin,Vector3 Direction,float Near,float Far))PointerRay.Invoke(Viewport,[Candidate.Point])!;
                var Surface=(Vector3)Geometry.GetType().GetMethod("PickPosition",Internal)!.Invoke(Geometry,[Ray.Origin,Ray.Direction,Ray.Near,Ray.Far])!;
                SurfacePlacement=(Vector3)Geometry.GetType().GetMethod("RelativeToSceneRoot",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[Before.Text,Surface])!;
                var Source=Workspace.ImportedAssets(Game).Single(Item=>Path.GetFileName(Item.Path)==ImportedSource);
                var Mesh=Source.Children.Single(Item=>Item.AssetPath!=null&&Item.Name=="Triangle");
                await PlaceFromAssetWindow(Mesh.Kind,Mesh.Name);
                PlacedName=Mesh.Name;
            }else{
                var Placement=Find<Button>("ViewportPlacementButton");
                var Flyout=(MenuFlyout)Placement.Flyout;
                var Open=new TaskCompletionSource();
                Flyout.Opened+=(_,_)=>Open.TrySetResult();
                Click(Placement);
                await Open.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var WallCommand=Flyout.Items.OfType<MenuFlyoutItem>().Single(Item=>Item.Text=="壁（ボックス）を追加");
                ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(WallCommand)).Invoke();
            }
            await Until(()=>Find<TextBlock>("EntityTitle").Text==PlacedName&&Field<object>("SceneGeometry")is{}Updated&&Updated!=Geometry,()=>"配置または描画更新が完了しません。"+Find<TextBlock>("Status").Text);
            Geometry=Field<object>("SceneGeometry")!;
            var WallId=Field<string>("ActiveNodeId")!;
            if(ImportedSource!=null){
                var Placed=Before with{Text=Editor.Text};
                var NewNodes=SceneEditing.Outline(Placed).Where(Node=>!Existing.ContainsKey(Node.Id)).ToArray();
                if(NewNodes.Length!=1||NewNodes[0].Id!=WallId){throw new InvalidDataException("1回の配置と選択 Entity が一致しません。");}
                var Highlight=(int)Viewport.GetType().GetField("SelectedNode",Internal)!.GetValue(Viewport)!;
                var GeometryIds=(string[])Geometry.GetType().GetProperty("Nodes")!.GetValue(Geometry)!;
                if(Find<ListView>("Nodes").SelectedItem is not Grid{Tag:SceneEntry Selected}||Selected.Id!=WallId||
                    Highlight<0||Highlight>=GeometryIds.Length||GeometryIds[Highlight]!=WallId||
                    !Equals(ToolTipService.GetToolTip(Find<TextBlock>("EntityTitle")),WallId)){
                    throw new InvalidDataException("配置後の階層・インスペクター・強調表示が別の Entity を選択しています。");
                }
                await ObserveFrame("placed");
                var Coordinates=System.Text.Json.Nodes.JsonNode.Parse(Position(Placed,WallId))!;
                var Actual=new Vector3((float)Coordinates["R"]!,(float)Coordinates["U"]!,(float)Coordinates["F"]!);
                var Error=Vector3.Distance(Actual,SurfacePlacement!.Value);
                Console.WriteLine($"床面の選択位置 {SurfacePlacement.Value} / 素材の配置 {Actual} / 差 {Error:F4} m");
                if(Error>.01f){throw new InvalidDataException("クリックした床と素材の配置が1 cmを超えてずれています。");}
                Click(Find<Button>("UndoSceneButton"));
                await Until(()=>Editor.Text==BeforePlacement,
                    ()=>$"配置の Undo が開始時のシーンを復元できません。{Find<TextBlock>("Status").Text} 新しい Entity が存在={SceneEditing.Outline(Before with{Text=Editor.Text}).Any(Node=>Node.Id==WallId)}");
                Click(Find<Button>("RedoSceneButton"));
                await Until(()=>Editor.Text==Placed.Text&&Field<string>("ActiveNodeId")==WallId&&Field<object>("SceneGeometry")is{}Updated&&Updated!=Geometry,()=>"配置の Redo で同じメッシュと選択が復元されません。");
                Geometry=Field<object>("SceneGeometry")!;
                Console.WriteLine("素材から配置・Undo・Redo "+PlacedName+" "+Position(Placed,WallId));
                Click(Find<Button>("FrameSelectionButton"));
                Page.UpdateLayout();
            }
            var Floor=FindMesh(Id=>Id==Candidate.Id,AwayFromSelection:ImportedSource!=null);
            if(Floor.Id==null){throw new InvalidDataException("配置後の床が見つかりません。");}
            Move(new((float)Floor.Point.X,(float)Floor.Point.Y));
            Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftDown},new(){MouseOptions=InjectedInputMouseOptions.LeftUp}]);
            await Until(()=>Field<string>("ActiveNodeId")==Floor.Id,()=>$"{PlacedName} から床に選択を戻せません。 クリック {Floor.Point} 選択 {Field<string>("ActiveNodeId")}");
            Candidate=FindMesh(Id=>Id==WallId);
            if(Candidate.Id==null){throw new InvalidDataException("配置した壁が視野内に見つかりません。");}
            Move(new((float)Candidate.Point.X,(float)Candidate.Point.Y));
            Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftDown},new(){MouseOptions=InjectedInputMouseOptions.LeftUp}]);
            await Until(()=>Field<string>("ActiveNodeId")==WallId,()=>"床から壁に選択できません。");
            Click(Find<Button>("FrameSelectionButton"));
            Page.UpdateLayout();
            var Middle=new Vector2((float)Viewport.ActualWidth/2,(float)Viewport.ActualHeight/2);
            Move(Middle);
            Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.RightDown}]);
            Move(Middle+new Vector2(30,0));
            Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.RightUp}]);
            Floor=FindMesh(Id=>Id==Floor.Id,AwayFromSelection:ImportedSource!=null);
            Candidate=FindMesh(Id=>Id==WallId);
            if(Floor.Id==null||Candidate.Id==null){throw new InvalidDataException("視点変更後、床または壁が視野内にありません。");}
            Move(new((float)Floor.Point.X,(float)Floor.Point.Y));
            Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftDown},new(){MouseOptions=InjectedInputMouseOptions.LeftUp}]);
            await Until(()=>Field<string>("ActiveNodeId")==Floor.Id,()=>"別視点で床を選択できません。");
            Move(new((float)Candidate.Point.X,(float)Candidate.Point.Y));
            Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftDown},new(){MouseOptions=InjectedInputMouseOptions.LeftUp}]);
            await Until(()=>Field<string>("ActiveNodeId")==WallId,()=>"別視点で壁を選択できません。");
            Name=PlacedName;
        }
        Console.WriteLine($"クリック選択 {Name} ({Candidate.Id}) at {Candidate.Point}");
        if(ImportedSource!=null){
            Click(Find<Button>("FrameSelectionButton"));
            Page.UpdateLayout();
            await ObserveFrame("armed");
        }
        var Gizmo=Field<object>("ViewGizmo")!;
        var ScreenAxis=Gizmo.GetType().GetMethod("ScreenAxis",Internal)!;
        var Axis=(ValueTuple<Vector2,Vector2>?)ScreenAxis.Invoke(Gizmo,[0])
            ??throw new InvalidDataException("移動ギズモの R 軸がありません。");
        var Direction=Vector2.Normalize(Axis.Item2-Axis.Item1);
        var Start=Vector2.Lerp(Axis.Item1,Axis.Item2,.82f);
        var End=Start+Direction*35;
        var DraftBefore=Editor.Text;
        if(Template=="FirstPerson"){
            if(ImportedSource!=null){
                Host.Focus(FocusState.Programmatic);
                Move(Start);
                Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftDown}]);
                Move(End);
                await Until(()=>Field<object>("DragGizmo")!=null&&Timing.Events.Any(Event=>Event.Phase=="gpu-submit"),()=>$"Esc 前の R 軸入力 {Start} → {End} / drag={Field<object>("DragGizmo")!=null}, phases={string.Join(",",Timing.Events.Select(Event=>Event.Phase))}, selection={Field<string>("ActiveNodeId")}。");
                await ObserveFrame("escape");
                await Until(()=>Field<object>("DragGizmo")==null,()=>"Esc でドラッグが取り消されません。");
                Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftUp}]);
                if(Editor.Text!=DraftBefore){throw new InvalidDataException("Esc で開始時の配置へ戻りません。");}
                Console.WriteLine("Esc でドラッグ開始時の配置に復帰");
            }
            Host.Focus(FocusState.Programmatic);
            Move(Start);
            Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftDown}]);
            Move(End);
            await Until(()=>Field<object>("DragGizmo")!=null,()=>"フォーカス移動前のドラッグが開始しません。");
            Find<Button>("ViewportPlacementButton").Focus(FocusState.Programmatic);
            await Until(()=>Field<object>("DragGizmo")==null,()=>"フォーカス移動後もギズモがドラッグ状態です。");
            Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftUp}]);
            if(Editor.Text!=DraftBefore){throw new InvalidDataException("フォーカスを失ったドラッグで座標を確定しました。");}
            Host.Focus(FocusState.Programmatic);
        }
        await ObserveFrame("before");
        Move(Start);
        Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftDown}]);
        Move(End);
        var PreviewField=Viewport.GetType().GetField("ActivePreview",Internal)!;
        await Until(()=>{
            var Preview=PreviewField.GetValue(Viewport)!;
            return Preview.GetType().GetProperty("Transform")!.GetValue(Preview)is Matrix4x4 Matrix&&Matrix!=Matrix4x4.Identity;
        },()=>"押下中の WebGPU プレビュー変換が更新されません。");
        if(Editor.Text!=DraftBefore||Workspace.Read(Game,Scene).Revision!=Before.Revision){throw new InvalidDataException("押下中にシーンの編集が確定しました。");}
        await Until(()=>Timing.Events.Any(Event=>Event.Phase=="gpu-submit"),
            ()=>"ドラッグ中の WebGPU 提出を記録できません。");
        if(Template=="FirstPerson"){
            var BeforeExit=Timing.Events.Count(Event=>Event.Phase=="gpu-submit");
            Move(new(-8,End.Y));
            await Until(()=>Timing.Events.Count(Event=>Event.Phase=="gpu-submit")>BeforeExit,
                ()=>"ビューポート外でドラッグを維持できません。");
            Move(End);
        }
        for(var Index=1;Index<=6;Index++){
            var Submissions=Timing.Events.Count(Event=>Event.Phase=="gpu-submit");
            Move(End+Direction*Index*5);
            await Until(()=>Timing.Events.Count(Event=>Event.Phase=="gpu-submit")>Submissions,
                ()=>"追加入力の WebGPU 提出を記録できません。");
        }
        await ObserveFrame("held");
        foreach(var Submitted in Timing.Events.Where(Event=>Event.Phase=="gpu-submit")){
            var Phases=Timing.Events.Where(Event=>Event.Input==Submitted.Input)
                .Select(Event=>$"{Event.Phase}={Stopwatch.GetElapsedTime(Event.Input,Event.Tick).TotalMilliseconds:F2} ms");
            Console.WriteLine("ドラッグ入力から "+string.Join(", ",Phases));
        }
        Console.WriteLine("押下中に WebGPU プレビューが更新され、シーン編集は未確定です。");
        Mouse.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftUp}]);
        var BeforePosition=Position(Before with{Text=DraftBefore},Candidate.Id);
        await Until(()=>Position(Before with{Text=Editor.Text},Candidate.Id)!=BeforePosition,()=>"移動ギズモのドラッグが座標に反映されません。");
        var Moved=Position(Before with{Text=Editor.Text},Candidate.Id);
        Console.WriteLine($"移動 {BeforePosition} -> {Moved}");
        Click(Find<Button>("UndoSceneButton"));
        await Until(()=>Position(Before with{Text=Editor.Text},Candidate.Id)==BeforePosition,()=>"移動を取り消せません。");
        Click(Find<Button>("RedoSceneButton"));
        await Until(()=>Position(Before with{Text=Editor.Text},Candidate.Id)==Moved,()=>"移動をやり直せません。");
        string?Added=null;
        if(ImportedSource==null){
            var Button=Find<Button>("ViewportPlacementButton");
            var Menu=(MenuFlyout)Button.Flyout;
            var Opened=new TaskCompletionSource();
            Menu.Opened+=(_,_)=>Opened.TrySetResult();
            Click(Button);
            await Opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var Place=Menu.Items.OfType<MenuFlyoutItem>().Single(Item=>Item.Text=="床（ボックス）を追加");
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(Place)).Invoke();
            await Until(()=>{
                Added=Field<string>("ActiveNodeId");
                return Added!=null&&!Existing.ContainsKey(Added)&&Find<TextBlock>("EntityTitle").Text=="Floor";
            },()=>"配置メニューで床を追加できません。");
        }else{
            Added=Candidate.Id;
            // 通路から新しい標識を見られるように、移動の Undo・Redo 後にインスペクターで仕上げる。
            var Card=Find<StackPanel>("ComponentCards").Children.OfType<Expander>().Single(Item=>Equals(Item.Header,"Transform"));
            Card.IsExpanded=true;
            Page.UpdateLayout();
            foreach(var(AxisName,Value)in new[]{("R","4"),("F","1")}){
                var FieldInput=Descendants(Card).OfType<TextBox>().Single(Input=>AutomationProperties.GetName(Input)=="Position."+AxisName);
                FieldInput.Focus(FocusState.Programmatic);
                FieldInput.Text=Value;
            }
            Find<Button>("SaveButton").Focus(FocusState.Programmatic);
            Moved="""{"R":4,"U":0,"F":1}""";
            await ObserveFrame("dirty");
        }
        Click(Find<Button>("SaveButton"));
        await Until(()=>Workspace.Read(Game,Scene).Revision!=Before.Revision,()=>"シーンの保存を確認できません。");
        var Saved=Workspace.Read(Game,Scene);
        if(ImportedSource!=null){await ObserveFrame("saved");}
        if(Position(Saved,Candidate.Id)!=Moved||!SceneEditing.Outline(Saved).Any(Node=>Node.Id==Added)){
            throw new InvalidDataException("保存されたシーンで移動後の座標または新規の床が見つかりません。");
        }
        var SettingsDock=Find<Grid>("SettingsDock");
        Click(Find<Button>("StudioSettingsButton"));
        Button?Reload=null;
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
        if(ImportedSource!=null){await ObserveFrame("reloaded");}
        Console.WriteLine($"配置、保存、再読込 Entity ({Added}) / {Saved.Revision}");
        File.WriteAllText(Path.Combine(Output,"native-edit-passed.txt"),$"{Name}: {BeforePosition} -> {Moved}\nEntity: {Added}\n{Saved.Revision}");
        async Task PlaceFromAssetWindow(string Kind,string MeshName){
            var Toggle=Find<ToggleButton>("AssetLibraryToggle");
            if(Toggle.IsChecked!=true){((IToggleProvider)new ToggleButtonAutomationPeer(Toggle)).Toggle();}
            var Search=Find<TextBox>("FileSearch");
            var Tree=Find<StackPanel>("AssetTree");
            Search.Text="__empty_search_result__";
            await Until(()=>!Tree.Children.OfType<Expander>().Any(),()=>"素材の検索結果を0件にできません。");
            Search.Text=MeshName;
            Expander?Group=null;
            await Until(()=>(Group=Tree.Children.OfType<Expander>().SingleOrDefault(Item=>Item.Header?.ToString()?.Split(" · ")[0]==ImportedSource))!=null,()=>"選んだ元ファイルを検索結果から復元できません。 "+string.Join(", ",Tree.Children.OfType<Expander>().Select(Item=>Item.Header)));
            Group!.IsExpanded=false;
            Group.IsExpanded=true;
            var Row=((StackPanel)Group.Content).Children.OfType<Button>().Single(Item=>AutomationProperties.GetName(Item)==Kind+" · "+MeshName);
            Click(Row);
            await Until(()=>Find<ContentControl>("AssetThumbnail").Content is Canvas{Children.Count:>0},()=>"メッシュのプレビューが表示されません。");
            Console.WriteLine("検索結果0件から目的の元ファイルと子メッシュを選択 "+ImportedSource+" / "+MeshName);
            await ObserveFrame("selected");
            var BeforePlacementText=Editor.Text;
            Click(Find<Button>("AssetPreviewButton"));
            var Dialogs=()=>VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot)
                .SelectMany(Popup=>Descendants(Popup.Child).Prepend(Popup.Child)).OfType<ContentDialog>();
            ContentDialog?Preview=null;
            await Until(()=>(Preview=Dialogs().FirstOrDefault(Dialog=>Equals(Dialog.Title,MeshName)))!=null,()=>"単体メッシュの拡大プレビューが開きません。"+Find<TextBlock>("Status").Text);
            var Close=Descendants(Preview!).OfType<Button>().Single(Button=>Equals(Button.Content,"閉じる"));
            await ObserveFrame("expanded");
            Click(Close);
            await Until(()=>!Dialogs().Contains(Preview),()=>"拡大プレビューを閉じて素材の操作に戻れません。");
            var Place=Find<Button>("AssetPlaceButton");
            if(!Place.IsEnabled||!Equals(Place.Content,"レベルに配置")||Field<ImportedAsset>("SelectedAsset")?.Name!=MeshName||Editor.Text!=BeforePlacementText){
                throw new InvalidDataException("拡大プレビューを閉じた後に配置先・シーン編集状態が変わりました。");
            }
            Console.WriteLine("拡大プレビューを開いて閉じ、同じメッシュの配置へ復帰");
            Click(Place);
        }
        void Move(Vector2 Local){
            var Target=Host.TransformToVisual(null).TransformPoint(new Point(Local.X,Local.Y));
            var X=(int)Math.Round(Target.X);
            var Y=(int)Math.Round(Target.Y);
            Mouse.InjectMouseInput([new(){DeltaX=X-(int)Pointer.X,DeltaY=Y-(int)Pointer.Y,MouseOptions=InjectedInputMouseOptions.Move}]);
            Pointer=new Point(X,Y);
        }
        async Task ObserveFrame(string Phase){
            if(Environment.GetEnvironmentVariable("STUDIO_OBSERVE_GIZMO")!="1"){return;}
            Console.WriteLine($"capture-frame {Phase}");
            if(await Task.Run(Console.ReadLine).WaitAsync(TimeSpan.FromSeconds(30))!=Phase){
                throw new InvalidDataException("画面観測の応答がありません: "+Phase);
            }
        }
    }
    private sealed class GizmoEvents:EventListener{
        internal ConcurrentQueue<(string Phase,long Input,long Tick)>Events{get;}=new();
        protected override void OnEventSourceCreated(EventSource Source){
            if(Source.Name=="AIGameEngine-Studio-Gizmo"){this.EnableEvents(Source,EventLevel.Informational);}
        }
        protected override void OnEventWritten(EventWrittenEventArgs Event){
            if(Event.Payload is{Count:3}Fields&&Fields[0]is string Phase&&Fields[1]is long Input&&Fields[2]is long Tick){
                this.Events.Enqueue((Phase,Input,Tick));
            }
        }
    }
    internal static void CheckCancellation(){
        const string Scene="""
            {"root":{"id":"root","components":[],"children":[
                {"id":"mesh","components":[{"type":"AIGameEngine.Runtime.Windows.StaticMesh","members":{"AssetPath":"mesh.glb"}}]},
                {"id":"floor","components":[{"type":"AIGameEngine.Runtime.Windows.PrimitiveMesh","members":{"Type":"Box"}}]}]}}
            """;
        var Type=typeof(StudioPage).Assembly.GetType("AIGameEngine.Studio.ScenePreviewGeometry",throwOnError:true)!;
        var Read=Type.GetMethod("Read",BindingFlags.Static|BindingFlags.NonPublic,null,
            [typeof(string),typeof(Func<string,ImportedScene?>),typeof(CancellationToken)],null)!;
        using var Cancellation=new CancellationTokenSource();
        var Calls=0;
        ImportedScene?Resolve(string _){Calls++;Cancellation.Cancel();return null;}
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
    private static async Task Until(Func<bool>Condition,Func<string>Error){
        for(var Attempt=0;Attempt<160;Attempt++){
            if(Condition()){return;}
            await Task.Delay(50);
        }
        throw new InvalidDataException(Error());
    }
    private static IEnumerable<DependencyObject>Descendants(DependencyObject Parent){
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Parent);Index++){
            var Child=VisualTreeHelper.GetChild(Parent,Index);
            yield return Child;
            foreach(var Descendant in Descendants(Child)){yield return Descendant;}
        }
    }
}
