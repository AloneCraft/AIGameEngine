using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;

/// <summary>
/// 手本の場面を、画面の操作（ボタンと欄）だけで作り直し、物、部品、値が同じかを比べる。
/// 手本のゲームは読むだけで、出力先に作った写しへ保存する。
/// </summary>
internal sealed class SceneAuthoringProbe(WorkspaceOptions Options,string Output,string Example):Application {
    private const string GameName="Scene Authoring Probe";
    private const string SceneName="作り直し";
    private const string TransformType="CSharpGameEngine.Entities.Transform";
    private Window? Window;

    /// <summary>手本のゲームから、部品の一覧だけを写した空のゲームを用意する。</summary>
    internal static void Prepare(GameWorkspace Workspace,string Example){
        var Source=Path.GetDirectoryName(Path.GetDirectoryName(Example))!;
        var Game=Workspace.GameDirectory(GameName);
        if(Directory.Exists(Game)){Directory.Delete(Game,true);}
        Directory.CreateDirectory(Path.Combine(Game,"Scenes"));
        Directory.CreateDirectory(Path.Combine(Game,".cge"));
        File.WriteAllText(Path.Combine(Game,"game.json"),"""{"template":"Own"}""");
        File.Copy(Path.Combine(Source,ComponentCatalog.RelativePath),Path.Combine(Game,ComponentCatalog.RelativePath));
        var Namespace=(string)JsonNode.Parse(File.ReadAllText(Example))!["namespace"]!;
        File.WriteAllText(Path.Combine(Game,"Scenes","空.json"),SceneEditing.NewScene(Namespace,"空"));
    }

    private static IEnumerable<DependencyObject> Tree(DependencyObject Node){
        yield return Node;
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Node);Index++){
            foreach(var Child in Tree(VisualTreeHelper.GetChild(Node,Index))){yield return Child;}
        }
    }

    /// <summary>画面に描かれる前の欄も含めて、入れ子の部品をたどる。</summary>
    private static IEnumerable<FrameworkElement> Parts(object? Node){
        if(Node is not FrameworkElement Element){yield break;}
        yield return Element;
        var Children=Element switch{
            Panel Panel=>Panel.Children.Cast<object?>(),
            ContentControl Holder=>[Holder.Content],
            Border Border=>[Border.Child],
            _=>[],
        };
        foreach(var Child in Children){
            foreach(var Found in Parts(Child)){yield return Found;}
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async (_,_)=>{
            var Missing=new List<string>();
            try{
                T Find<T>(string Name) where T:FrameworkElement=>(T)Page.FindName(Name);
                Find<CheckBox>("Audio").IsChecked=false;
                var Workspace=Options.Open();
                var Status=Find<TextBlock>("Status");
                var Nodes=Find<ListView>("Nodes");
                var Cards=Find<StackPanel>("ComponentCards");
                var Tools=Find<StackPanel>("NodeTools");
                Task Wait()=>Task.Delay(30);
                void Invoke(Button Target)=>((IInvokeProvider)new ButtonAutomationPeer(Target)).Invoke();
                Button Tool(string Label)=>Tools.Children.OfType<Button>().Single(Item=>(string)Item.Content==Label);
                T InPopup<T>(string Label) where T:FrameworkElement=>VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot)
                    .SelectMany(Popup=>Tree(Popup.Child)).OfType<T>().Last(Item=>AutomationProperties.GetName(Item)==Label);

                var Target=JsonNode.Parse(File.ReadAllText(Example))!.AsObject();
                Find<ListView>("Files").SelectedItem="Scenes/空.json";
                await Task.Delay(300);
                Invoke(Tool("新しい場面"));
                await Task.Delay(200);
                InPopup<TextBox>("場面の名前").Text=SceneName;
                Invoke(InPopup<Button>("場面を作成"));
                await Task.Delay(300);
                const string Made="Scenes/"+SceneName+".json";
                if(!File.Exists(Path.Combine(Workspace.GameDirectory(GameName),Made))){throw new InvalidDataException("場面を作れません。 "+Status.Text);}

                Grid Row(string Id)=>Nodes.Items.Cast<Grid>().Single(Item=>((SceneEntry)Item.Tag).Id==Id);
                string Selected()=>((SceneEntry)((Grid)Nodes.SelectedItem).Tag).Id;
                async Task Select(string Id){
                    if(Nodes.SelectedItem is Grid Now&&((SceneEntry)Now.Tag).Id==Id){return;}
                    Nodes.SelectedItem=Row(Id);
                    await Wait();
                }
                async Task Rename(string Name){
                    var Head=Find<Button>("EntityHead");
                    Invoke(Head);
                    await Wait();
                    Tree(Head).OfType<TextBox>().First(Item=>AutomationProperties.GetName(Item)=="名前").Text=Name;
                    Find<TextBox>("NodeSearch").Focus(FocusState.Programmatic);
                    await Wait();
                }
                async Task Choose(string Type){
                    Invoke(Tool("部品を追加"));
                    await Wait();
                    InPopup<TextBox>("部品を検索").Text=Type;
                    await Wait();
                    InPopup<ListView>("部品の一覧").SelectedItem=Type;
                    await Task.Delay(250);
                }
                IEnumerable<(string Path,JsonNode? Value)> Leaves(string Path,JsonNode? Value){
                    if(Value is JsonObject Object){
                        if(Object["EulerRuf"] is JsonObject Turn){Object=Turn;}
                        return Object.SelectMany(Pair=>Leaves(Path+"."+Pair.Key,Pair.Value));
                    }
                    if(Value is JsonArray Array){return Array.SelectMany((Item,Index)=>Leaves(Path+"."+Index,Item));}
                    return [(Path,Value)];
                }
                async Task Fill(string Node,string Type,JsonObject Members){
                    var Card=Cards.Children.OfType<Expander>().FirstOrDefault(Item=>(string?)ToolTipService.GetToolTip(Item)==Type);
                    if(Card==null){Missing.Add(Node+": 部品の欄がない "+Type+" 出ている欄="+string.Join(",",Cards.Children.OfType<Expander>().Select(Item=>Item.Header))+" 状態="+Status.Text);return;}
                    if(!Card.IsExpanded){Card.IsExpanded=true;}
                    Card.UpdateLayout();
                    await Task.Delay(60);
                    // 一覧は、要素の数だけ「追加」を押す。押すたびに詳細の欄は作り直される。
                    foreach(var List in Members.Where(Pair=>Pair.Value is JsonArray)){
                        for(var Index=0;Index<((JsonArray)List.Value!).Count;Index++){
                            var Add=Parts(Card.Content).OfType<Button>().FirstOrDefault(Item=>AutomationProperties.GetName(Item)==List.Key+" に追加");
                            if(Add==null){Missing.Add(Node+": 一覧を増やせない "+List.Key);break;}
                            Invoke(Add);
                            await Task.Delay(200);
                            Card=Cards.Children.OfType<Expander>().First(Item=>(string?)ToolTipService.GetToolTip(Item)==Type);
                            Card.IsExpanded=true;
                            await Task.Delay(100);
                        }
                    }
                    foreach(var Member in Members){
                        foreach(var (Path,Value) in Leaves(Member.Key,Member.Value)){
                            var Control=Parts(Card.Content).OfType<Control>().FirstOrDefault(Item=>AutomationProperties.GetName(Item)==Path);
                            var Text=Value?.GetValueKind()==JsonValueKind.String?(string)Value!:Value?.ToJsonString()??"";
                            if(Control is TextBox Box){Box.Text=Text;}
                            else if(Control is CheckBox Check){Check.IsChecked=Value?.GetValueKind()==JsonValueKind.True;}
                            else if(Control is ComboBox Combo){Combo.SelectedItem=Text;}
                            else{Missing.Add(Node+": 欄がない "+Type[(Type.LastIndexOf('.')+1)..]+"."+Path+" 出ている欄="+string.Join(",",Parts(Card.Content).OfType<Control>().Select(Item=>AutomationProperties.GetName(Item)).Where(Item=>Item.Length>0).Distinct().Take(12)));}
                        }
                    }
                    await Wait();
                }
                async Task Build(JsonObject Node,string Id){
                    var Name=(string)Node["name"]!;
                    await Select(Id);
                    if(((SceneEntry)Row(Id).Tag).Name!=Name){await Rename(Name);await Select(Id);}
                    foreach(var Component in Node["components"]!.AsArray().OfType<JsonObject>()){
                        var Type=(string)Component["type"]!;
                        if(Type!=TransformType){await Choose(Type);}
                        if(Component["members"] is JsonObject Members&&Members.Count>0){await Fill(Name,Type,Members);}
                    }
                    if(!Node["components"]!.AsArray().OfType<JsonObject>().Any(Item=>(string?)Item["type"]==TransformType)){
                        await Select(Id);
                        Invoke(Tool("部品を外す"));
                        await Wait();
                        InPopup<ListView>("部品の一覧").SelectedItem=TransformType;
                        await Task.Delay(250);
                    }
                    foreach(var Child in (Node["children"] as JsonArray??[]).OfType<JsonObject>()){
                        await Select(Id);
                        Invoke(Tool("追加"));
                        await Wait();
                        await Build(Child,Selected());
                    }
                }
                var Clock=System.Diagnostics.Stopwatch.StartNew();
                await Build(Target["root"]!.AsObject(),((SceneEntry)((Grid)Nodes.Items[0]).Tag).Id);
                if(Target["startupOrder"] is { } Order){
                    Invoke(Tool("起動順"));
                    await Task.Delay(200);
                    InPopup<TextBox>("起動順").Text=Order.ToJsonString();
                    Invoke(InPopup<Button>("起動順を反映"));
                    await Task.Delay(200);
                }
                Invoke(Find<Button>("SaveButton"));
                await Task.Delay(200);
                var Saved=JsonNode.Parse(Workspace.Read(GameName,Made).Text)!.AsObject();
                var Count=0;
                foreach(var Key in new[]{"startupOrder","namespace","schemaVersion"}){
                    if(!JsonNode.DeepEquals(Target[Key],Saved[Key])){Missing.Add("場面の欄が違う "+Key+" 手本="+Target[Key]?.ToJsonString()+" 作り直し="+Saved[Key]?.ToJsonString());}
                }
                Compare(Target["root"]!.AsObject(),Saved["root"]!.AsObject(),ComponentCatalog.Load(Workspace.GameDirectory(GameName))!,Missing,ref Count);
                Console.WriteLine($"物 {Count} 個を {Clock.Elapsed.TotalSeconds:0} 秒で作り直しました。違い {Missing.Count} 件。");
            }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{
                File.WriteAllLines(System.IO.Path.Combine(Output,"scene-authoring.txt"),Missing);
                foreach(var Line in Missing.Take(30)){Console.WriteLine(Line);}
                if(Missing.Count>0){Environment.ExitCode=1;}
                Page.Stop();
                this.Exit();
            }
        };
        this.Window.Activate();
    }

    /// <summary>物の名前、部品の並び、値を順に比べる。手本にある値だけを見る。ID は比べない。</summary>
    private static void Compare(JsonObject Expected,JsonObject Actual,ComponentCatalog Catalog,List<string> Differences,ref int Count){
        Count++;
        var Name=(string)Expected["name"]!;
        if((string?)Actual["name"]!=Name){Differences.Add(Name+": 名前が違う "+Actual["name"]);}
        var Parts=(Actual["components"] as JsonArray??[]).OfType<JsonObject>().ToDictionary(Item=>(string)Item["type"]!);
        var Wanted=Expected["components"]!.AsArray().OfType<JsonObject>().ToArray();
        foreach(var Part in Wanted){
            var Type=(string)Part["type"]!;
            var Short=Type[(Type.LastIndexOf('.')+1)..];
            if(!Parts.TryGetValue(Type,out var Found)){Differences.Add(Name+": 部品がない "+Short);continue;}
            foreach(var Member in Part["members"] as JsonObject??new JsonObject()){
                var Value=(Found["members"] as JsonObject)?[Member.Key];
                // 書かれていない値は、C# の既定値で動く。
                Value??=Catalog.Component(Type)?.Members.FirstOrDefault(Item=>Item.Name==Member.Key)?.Default;
                if(!Same(Member.Value,Value)){Differences.Add($"{Name}: 値が違う {Short}.{Member.Key} 手本={Member.Value?.ToJsonString()} 作り直し={Value?.ToJsonString()??"なし"}");}
            }
        }
        if(Parts.Count!=Wanted.Length){Differences.Add(Name+": 部品の数が違う 作り直しだけにある="+string.Join(",",Parts.Keys.Except(Wanted.Select(Item=>(string)Item["type"]!))));}
        var Children=(Expected["children"] as JsonArray??[]).OfType<JsonObject>().ToArray();
        var Made=(Actual["children"] as JsonArray??[]).OfType<JsonObject>().ToArray();
        if(Children.Length!=Made.Length){Differences.Add(Name+$": 子の数が違う {Children.Length} / {Made.Length}");}
        for(var Index=0;Index<Math.Min(Children.Length,Made.Length);Index++){Compare(Children[Index],Made[Index],Catalog,Differences,ref Count);}
    }

    private static bool Same(JsonNode? Expected,JsonNode? Actual){
        if(Expected is JsonObject Object){return Actual is JsonObject Other&&Object.All(Pair=>Same(Pair.Value,Other[Pair.Key]));}
        if(Expected is JsonArray Array){return Actual is JsonArray Items&&Items.Count==Array.Count&&Array.Select((Item,Index)=>Same(Item,Items[Index])).All(Equal=>Equal);}
        if(Expected?.GetValueKind()==JsonValueKind.Number){
            return Actual?.GetValueKind()==JsonValueKind.Number&&double.Parse(Expected.ToJsonString(),System.Globalization.CultureInfo.InvariantCulture)
                ==double.Parse(Actual.ToJsonString(),System.Globalization.CultureInfo.InvariantCulture);
        }
        return JsonNode.DeepEquals(Expected,Actual);
    }
}
