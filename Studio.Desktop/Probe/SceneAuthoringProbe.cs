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
internal sealed class SceneAuthoringProbe(WorkspaceOptions Options,string Output,string Example):Application{
    private const string GameName="Scene Authoring Probe";
    // 場面の型の名前は手本と同じにする。手本の場面はどれもファイル名と同じ。
    private string SceneName=>Path.GetFileNameWithoutExtension(Example);
    private const string TransformType="AIGameEngine.Entities.Transform";
    private Window? Window;

    /// <summary>手本のファイルがあるゲームの場所（game.json のあるフォルダー）。</summary>
    private static string GameRoot(string Example){
        var Folder=Path.GetDirectoryName(Example)!;
        while(!File.Exists(Path.Combine(Folder,"game.json"))){Folder=Path.GetDirectoryName(Folder)??throw new InvalidOperationException("ゲームの中のファイルを指定してください。");}
        return Folder;
    }

    private static object Choice(ListView List,string Type)=>List.Items.Single(Item=>Item is ComponentChoice Found&&Found.Type==Type);

    /// <summary>手本のゲームから、部品の一覧だけを写した空のゲームを用意する。</summary>
    internal static void Prepare(GameWorkspace Workspace,string Example){
        var Source=GameRoot(Example);
        var Game=Workspace.GameDirectory(GameName);
        if(Directory.Exists(Game)){Directory.Delete(Game,true);}
        Directory.CreateDirectory(Path.Combine(Game,"Scenes"));
        Directory.CreateDirectory(Path.Combine(Game,".cge"));
        File.WriteAllText(Path.Combine(Game,"game.json"),"""{"template":"Own"}""");
        File.Copy(Path.Combine(Source,ComponentCatalog.RelativePath),Path.Combine(Game,ComponentCatalog.RelativePath));
        // 動きのクリップの候補は、ゲームの素材から作られる。
        var Assets=Path.Combine(Source,"Assets");
        foreach(var File_ in Directory.Exists(Assets)?Directory.EnumerateFiles(Assets,"*",SearchOption.AllDirectories):[]){
            var Copy=Path.Combine(Game,"Assets",Path.GetRelativePath(Assets,File_));
            Directory.CreateDirectory(Path.GetDirectoryName(Copy)!);
            File.Copy(File_,Copy);
        }
        // 素材を作り直すときは、手本の素材を写さない。
        var Namespace=(string?)JsonNode.Parse(File.ReadAllText(Example))!["namespace"];
        if(Namespace==null){
            Directory.Delete(Path.Combine(Game,"Assets"),true);
            Namespace="Probe";
        }
        File.WriteAllText(Path.Combine(Game,"Scenes","空.json"),SceneEditing.NewScene(Namespace,"空"));
    }

    /// <summary>素材の画面で、欄とボタンだけを使って同じ中身を作る。</summary>
    private async Task MakeData(StudioPage Page,Button Open,JsonNode Target,string Relative){
        void Press(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
        T In<T>(string Label) where T:FrameworkElement=>VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot)
            .SelectMany(Popup=>Parts(Popup.Child)).OfType<T>().Last(Item=>AutomationProperties.GetName(Item)==Label);
        Press(Open);
        await Task.Delay(300);
        In<TextBox>("素材の場所").Text=Relative;
        Press(In<Button>("素材を組で作る"));
        async Task Fill(JsonNode Node,string Path_,string Prefix){
            var Items=Node is JsonObject Group
                ?Group.Select(Pair=>(Name:Pair.Key,Value:Pair.Value!)).ToArray()
                :((JsonArray)Node).Select((Value,Index)=>(Name:Index.ToString(),Value:Value!)).ToArray();
            foreach(var (Name,Value) in Items){
                var Kind=Value is JsonObject?"組":Value is JsonArray?"一覧":Value.GetValueKind() switch{
                    JsonValueKind.Number=>"数",JsonValueKind.True or JsonValueKind.False=>"真偽",_=>"文字"};
                if(Node is JsonObject){In<TextBox>(Path_+" に足す名前").Text=Name;}
                In<ComboBox>(Path_+" に足す種類").SelectedItem=Kind;
                Press(In<Button>(Path_+" に足す"));
                await Task.Delay(20);
                if(Value is JsonObject or JsonArray){
                    await Fill(Value,Prefix+Name,Prefix+Name+".");
                }else{
                    In<TextBox>(Prefix+Name).Text=Value.GetValueKind()==JsonValueKind.String?(string)Value!:Value.ToJsonString();
                    await Task.Delay(20);
                }
            }
        }
        await Fill(Target,"全体","");
        Press(In<Button>("素材を保存"));
        await Task.Delay(300);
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
                var Tools=Find<Grid>("NodeTools");
                var MoreMenu=Find<StackPanel>("SceneMoreMenu");
                Task Wait()=>Task.Delay(30);
                void Invoke(Button Target)=>((IInvokeProvider)new ButtonAutomationPeer(Target)).Invoke();
                Button Tool(string Label){
                    var Mapped=Label=="素材"?"素材を編集":Label;
                    return Tools.Children.OfType<Button>().Concat(MoreMenu.Children.OfType<Button>())
                        .Single(Item=>AutomationProperties.GetName(Item)==Mapped);
                }
                T InPopup<T>(string Label) where T:FrameworkElement=>VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot)
                    .SelectMany(Popup=>Tree(Popup.Child)).OfType<T>().Last(Item=>AutomationProperties.GetName(Item)==Label);

                var Target=JsonNode.Parse(File.ReadAllText(Example))!.AsObject();
                if(Target["namespace"]==null){
                    var Relative=Path.GetRelativePath(GameRoot(Example),Example).Replace('\\','/');
                    await this.MakeData(Page,Tool("素材"),Target,Relative);
                    var Built=Workspace.ReadDataAsset(GameName,Relative);
                    if(!JsonNode.DeepEquals(Target,Built)){Missing.Add("素材が違う "+Built.ToJsonString());}
                    File.WriteAllText(Path.Combine(Output,"scene-authoring.txt"),"素材を作り直しました。違い "+Missing.Count+" 件。\n"+string.Join("\n",Missing));
                    Console.WriteLine(File.ReadAllText(Path.Combine(Output,"scene-authoring.txt")));
                    Environment.Exit(Missing.Count==0?0:1);
                }
                Page.OpenFile("Scenes/空.json");
                await Task.Delay(300);
                Invoke(Tool("新しい場面"));
                await Task.Delay(200);
                InPopup<TextBox>("場面の名前").Text=this.SceneName;
                Invoke(InPopup<Button>("場面を作成"));
                await Task.Delay(300);
                var Made="Scenes/"+this.SceneName+".json";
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
                    InPopup<ListView>("部品の一覧").SelectedItem=Choice(InPopup<ListView>("部品の一覧"),Type);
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
                // 移動アニメーションと粒の放出は専用の欄で、欄の名前は値の名前でなく見出し。
                string FieldName(string Type,string Path)=>Type==ComponentForms.LocomotionType
                    ?ComponentForms.LocomotionSlots.Where(Slot=>Slot.Member==Path).Select(Slot=>"クリップ · "+Slot.Label).FirstOrDefault()??Path
                    :Type==ComponentForms.ParticleBurstType
                    ?ComponentForms.ParticleFields.Where(Field=>Field.Member==Path).Select(Field=>Field.Label).FirstOrDefault()??Path
                    :Path;
                async Task Fill(string Node,string Type,JsonObject Members,string? Mesh){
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
                    async Task Keep(){
                        // 手本に書かれている値は、既定値と同じでも場面に書く。
                        // 中に値を持つ欄は、内側の欄のボタンでも書ける。
                        foreach(var Field in Members.SelectMany(Member=>Leaves(Member.Key,Member.Value).Select(Leaf=>Leaf.Path).Prepend(Member.Key))){
                            var Pin=Parts(Card.Content).OfType<Button>().FirstOrDefault(Item=>AutomationProperties.GetName(Item)==Field+" を場面に書く");
                            if(Pin!=null){Invoke(Pin);await Wait();}
                        }
                    }
                    foreach(var Member in Members){
                        foreach(var (Path,Value) in Leaves(Member.Key,Member.Value)){
                            var Control=Parts(Card.Content).OfType<Control>().FirstOrDefault(Item=>AutomationProperties.GetName(Item)==FieldName(Type,Path));
                            var Text=Value?.GetValueKind()==JsonValueKind.String?(string)Value!:Value?.ToJsonString()??"";
                            if(Control is TextBox Box){Box.Text=Text;}
                            else if(Control is CheckBox Check){Check.IsChecked=Value?.GetValueKind()==JsonValueKind.True;}
                            else if(Control is ComboBox Combo){
                                if(Type==ComponentForms.LocomotionType&&ComponentForms.LocomotionSlots.Any(Slot=>Slot.Member==Path)){
                                    Text=Workspace.AnimationClipChoices(GameName,Mesh,[]).FirstOrDefault(Choice=>Choice.Value==Text)?.Label??Text;
                                }
                                Combo.SelectedItem=Text;
                            }
                            else{Missing.Add(Node+": 欄がない "+Type[(Type.LastIndexOf('.')+1)..]+"."+Path+" 出ている欄="+string.Join(",",Parts(Card.Content).OfType<Control>().Select(Item=>AutomationProperties.GetName(Item)).Where(Item=>Item.Length>0).Distinct().Take(12)));}
                        }
                    }
                    await Keep();
                    await Wait();
                }
                async Task Build(JsonObject Node,string Id){
                    var Name=(string)Node["name"]!;
                    await Select(Id);
                    if(((SceneEntry)Row(Id).Tag).Name!=Name){await Rename(Name);await Select(Id);}
                    foreach(var Component in Node["components"]!.AsArray().OfType<JsonObject>()){
                        var Type=(string)Component["type"]!;
                        if(Type!=TransformType){await Choose(Type);}
                        if(Component["members"] is JsonObject Members&&Members.Count>0){
                            var Mesh=Node["components"]!.AsArray().OfType<JsonObject>().FirstOrDefault(Item=>(string?)Item["type"]==ComponentForms.SkeletalMeshType);
                            await Fill(Name,Type,Members,(string?)Mesh?["members"]?["AssetPath"]);
                        }
                    }
                    if(!Node["components"]!.AsArray().OfType<JsonObject>().Any(Item=>(string?)Item["type"]==TransformType)){
                        await Select(Id);
                        Invoke(Tool("部品を外す"));
                        await Wait();
                        InPopup<ListView>("部品の一覧").SelectedItem=Choice(InPopup<ListView>("部品の一覧"),TransformType);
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
                if(Target["startupOrder"] is {} Order){
                    Invoke(Tool("起動順"));
                    await Task.Delay(200);
                    InPopup<TextBox>("起動順").Text=Order.ToJsonString();
                    Invoke(InPopup<Button>("起動順を反映"));
                    await Task.Delay(200);
                }
                Invoke(Find<Button>("SaveButton"));
                await Task.Delay(200);
                var Saved=JsonNode.Parse(Workspace.Read(GameName,Made).Text)!.AsObject();
                // 絵と動きを手本と比べられるように、作った場面を手本と同じ名前で残す。
                var Kept=Directory.CreateDirectory(Path.Combine(Output,"scene-authoring-result")).FullName;
                File.WriteAllText(Path.Combine(Kept,Path.GetFileName(Example)),Workspace.Read(GameName,Made).Text);
                var Count=0;
                foreach(var Key in new[]{"startupOrder","namespace","className","schemaVersion"}){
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
                // 粒の放出の専用の欄は、既定の形を選んだままなら書かない。形の名前なので、書かなくても同じ。
                if(Value==null&&Type==ComponentForms.ParticleBurstType){Value=Catalog.Component(Type)?.Members.FirstOrDefault(Item=>Item.Name==Member.Key)?.Default;}
                // 回転を書かないことは、どの軸も回さないのと同じ。
                if(Value==null&&Member.Value is JsonObject Written&&Written["EulerRuf"] is JsonObject Turn&&Turn.All(Axis=>Axis.Value!.ToJsonString()=="0")){continue;}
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
