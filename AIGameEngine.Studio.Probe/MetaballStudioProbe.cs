using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using System.Text.Json.Nodes;

internal sealed class MetaballStudioProbe(WorkspaceOptions Options):Application{
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Workspace=Options.Open();
        const string Game="Metaball Workshop";
        Workspace.Create(Game,"TopDown");
        var Page=new StudioPage(Options,Game);
        var Window=new Window{Content=Page};
        Page.Loaded+=async (_,_)=>{
            try{await Verify(Page,Workspace,Game);}
            catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{Page.Stop();this.Exit();}
        };
        Window.Activate();
    }

    private static async Task Verify(StudioPage Page,GameWorkspace Workspace,string Game){
        T Find<T>(string Name) where T:FrameworkElement=>(T)Page.FindName(Name);
        static void Click(Button Control)=>((IInvokeProvider)new ButtonAutomationPeer(Control)).Invoke();
        var Status=Find<TextBlock>("Status");
        var Code=Find<TextBox>("Code");
        var PathName=Workspace.TemplateStartupScene("TopDown");
        var Initial=Workspace.Read(Game,PathName);
        Find<CheckBox>("Audio").IsChecked=false;
        //ビューで面を1点選ぶ。クリックと同じ処理を、画面なしで中央付近の点から順に試す。
        const System.Reflection.BindingFlags 非公開=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        object? 非公開の値(string Name)=>typeof(StudioPage).GetField(Name,非公開)?.GetValue(Page)??typeof(StudioPage).GetProperty(Name,非公開)?.GetValue(Page);
        for(var 回数=0;回数<600&&非公開の値("SceneGeometry")==null;回数++){await Task.Delay(50);}
        if(非公開の値("SceneGeometry")==null){throw new TimeoutException("シーンの形状が用意されません。 "+Status.Text);}
        var ビュー=(FrameworkElement)非公開の値("NavigationPreview")!;
        var 面を選ぶ=typeof(StudioPage).GetMethod("SelectViewportNode",非公開)!;
        System.Numerics.Vector3? 選んだ点=null;
        foreach(var (行,列) in from 行 in Enumerable.Range(1,19).OrderBy(Value=>Math.Abs(Value-12))
                from 列 in Enumerable.Range(1,19).OrderBy(Value=>Math.Abs(Value-6)) select (行,列)){
            面を選ぶ.Invoke(Page,[new Windows.Foundation.Point(Math.Max(ビュー.ActualWidth,1280)*列/20,Math.Max(ビュー.ActualHeight,800)*行/20)]);
            await Task.Yield();
            if(非公開の値("SelectedSurfacePosition") is System.Numerics.Vector3 点&&MathF.Abs(点.X)+MathF.Abs(点.Z) is >2 and <8){選んだ点=点;break;}
        }
        if(選んだ点 is not { } 面の点){throw new InvalidDataException("ビューで原点から 2〜8 m の面を選べません。");}
        var 置く位置=(System.Numerics.Vector3)typeof(StudioPage).Assembly.GetType("AIGameEngine.Studio.ScenePreviewGeometry")!
            .GetMethod("RelativeToSceneRoot",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!.Invoke(null,[Code.Text,面の点])!;
        var Place=Find<Button>("ViewportPlacementButton");
        var Menu=(MenuFlyout)Place.Flyout;
        var Item=Menu.Items.OfType<MenuFlyoutItem>().Single(Entry=>Entry.Text=="メタボールを追加");
        var Open=new TaskCompletionSource();
        Menu.Opened+=(_,_)=>Open.TrySetResult();
        Click(Place);
        await Open.Task.WaitAsync(TimeSpan.FromSeconds(5));
        ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(Item)).Invoke();
        await Task.Yield();
        var 追加前=SceneEditing.Outline(Initial).Select(Node=>Node.Id).ToHashSet();
        var 表面=SceneEditing.Outline(Initial with{Text=Code.Text}).Where(Node=>!追加前.Contains(Node.Id))
            .Single(Node=>Has(Initial with{Text=Code.Text},Node.Id,ComponentForms.MetaballSurfaceType));
        if(Children(Initial with{Text=Code.Text},表面.Id).Count!=2){throw new InvalidDataException("メタボールの発生源が2個ではありません。 "+Status.Text);}
        var 表面の位置=Member(Initial with{Text=Code.Text},表面.Id,"AIGameEngine.Entities.Transform")!["Position"]!;
        if(Math.Abs((double)(decimal)表面の位置["R"]!-置く位置.X)>.01||Math.Abs((double)(decimal)表面の位置["U"]!-(置く位置.Y+1))>.01||
            Math.Abs((double)(decimal)表面の位置["F"]!-置く位置.Z)>.01){
            throw new InvalidDataException($"選んだ面の上に置かれません。 選んだ点 {置く位置} 表面 {表面の位置.ToJsonString()}");
        }
        var 元の発生源=Children(Initial with{Text=Code.Text},表面.Id).Select(Child=>(string)Child["id"]!).ToHashSet();
        var 発生源を追加=Descendants(Find<StackPanel>("ComponentCards")).OfType<Button>().Single(Control=>Equals(Control.Content,"発生源を追加"));
        Click(発生源を追加);
        await Task.Yield();
        var 追加後=Children(Initial with{Text=Code.Text},表面.Id);
        if(追加後.Count!=3){throw new InvalidDataException("発生源を追加できません。 "+Status.Text);}
        var 新しい発生源=追加後.Select(Child=>(string)Child["id"]!).Single(Id=>!元の発生源.Contains(Id));
        var 位置=Descendants(Find<StackPanel>("ComponentCards")).OfType<TextBox>()
            .Where(Field=>AutomationProperties.GetName(Field).StartsWith("Position.",StringComparison.Ordinal))
            .ToDictionary(Field=>AutomationProperties.GetName(Field));
        位置["Position.R"].Text="1.5";
        Click(Find<Button>("SaveButton"));
        await Task.Yield();
        var Saved=Workspace.Read(Game,PathName);
        void 保存内容を確かめる(Document Scene,string 場面){
            var Surface=Member(Scene,表面.Id,ComponentForms.MetaballSurfaceType);
            if(Children(Scene,表面.Id).Count!=3||(float?)Surface?["Threshold"]!=.3f||(int?)Surface?["Resolution"]!=28){
                throw new InvalidDataException(場面+"の表面と発生源が異なります。");
            }
            var Transform=Member(Scene,新しい発生源,"AIGameEngine.Entities.Transform");
            if((decimal?)Transform?["Position"]?["R"]!=1.5m||Member(Scene,新しい発生源,ComponentForms.MetaballEmitterType) is null){
                throw new InvalidDataException(場面+"の発生源の位置が異なります。 "+Transform?.ToJsonString());
            }
        }
        保存内容を確かめる(Saved,"保存");
        Click(Find<Button>("UndoSceneButton"));
        await Task.Yield();
        if(Children(Initial with{Text=Code.Text},表面.Id).Count==3&&
            (decimal?)Member(Initial with{Text=Code.Text},新しい発生源,"AIGameEngine.Entities.Transform")?["Position"]?["R"]==1.5m){
            throw new InvalidDataException("Undo で発生源の変更が戻りません。");
        }
        Click(Find<Button>("RedoSceneButton"));
        await Task.Yield();
        保存内容を確かめる(Initial with{Text=Code.Text},"Redo");
        Click(Find<Button>("SaveButton"));
        var Reloaded=new StudioPage(new WorkspaceOptions(Workspace.EngineRoot,Workspace.GamesRoot,Workspace.AssetRoot),Game);
        保存内容を確かめる(Workspace.Read(Game,PathName),"再読込");
        Reloaded.Stop();
        Console.WriteLine("Studio のメタボールの追加・発生源の追加・位置の編集・保存・Undo/Redo・再読込を確認しました。");
        Console.WriteLine("PROJECT "+Workspace.GameDirectory(Game));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject Root){
        yield return Root;
        IEnumerable<object?> Next=Root switch{
            Panel Container=>Container.Children,
            Expander Card=>[Card.Content],
            ContentControl Control=>[Control.Content],
            Border Frame=>[Frame.Child],
            _=>[],
        };
        foreach(var Child in Next.OfType<DependencyObject>()){
            foreach(var Found in Descendants(Child)){yield return Found;}
        }
    }
    private static List<JsonNode> Children(Document Scene,string Id)=>
        SceneEditing.Inspect(Scene,Id)["children"]?.AsArray().OfType<JsonNode>().ToList()??[];
    private static JsonNode? Member(Document Scene,string Id,string Type)=>
        SceneEditing.Inspect(Scene,Id)["components"]!.AsArray().SingleOrDefault(Node=>(string?)Node?["type"]==Type)?["members"];
    private static bool Has(Document Scene,string Id,string Type)=>
        SceneEditing.Inspect(Scene,Id)["components"]!.AsArray().Any(Node=>(string?)Node?["type"]==Type);
}
