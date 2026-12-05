using AIGameEngine.Authoring;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
/// <summary>
/// 同じ素材の二つの配置に対して、形状の更新、改名後の参照の置き換えと保持を確かめる。
/// </summary>
namespace AIGameEngine.Studio.Probe;
internal sealed class AssetReferenceProbe(WorkspaceOptions Options,string Game,string SourcePath,bool Reopen=false):Application{
    internal const string GameName="Asset Reference Probe";
    private const string ScenePath="Scenes/Lvl_FirstPerson.json";
    private const string MeshType="AIGameEngine.Runtime.Windows.StaticMesh";
    private Window?Window;
    internal static void WriteMeshes(string PathName,params string[]Names)=>WriteMeshes(PathName,1f,Names);
    private static void WriteMeshes(string PathName,float CrateHeight,params string[]Names){
        var Sizes=new[]{CrateHeight,3f};
        var Model=new{
            asset=new{version="2.0"},scene=0,scenes=new[]{new{nodes=Enumerable.Range(0,Names.Length)}},
            nodes=Names.Select((Name,Index)=>new{name=Name,mesh=Index}),
            meshes=Names.Select(Name=>{int 選んだ値;
            if(Name=="Marker"){
                選んだ値=1;
            }else{
                選んだ値=0;
            }
            return new{name=Name,primitives=new[]{new{attributes=new{POSITION=選んだ値}}}};}),
            buffers=new[]{new{byteLength=72}},
            bufferViews=Sizes.Select((_,Index)=>new{buffer=0,byteOffset=Index*36,byteLength=36}),
            accessors=Sizes.Select((Size,Index)=>new{bufferView=Index,componentType=5126,count=3,type="VEC3",
                min=new[]{0f,0f,0f},max=new[]{1f,Size,0f}})
        };
        var Json=JsonSerializer.SerializeToUtf8Bytes(Model);
        var Padded=(Json.Length+3)&~3;
        var Temporary=PathName+".tmp";
        using(var Writer=new BinaryWriter(File.Create(Temporary))){
            Writer.Write(0x46546c67);Writer.Write(2);Writer.Write(20+Padded+8+72);
            Writer.Write(Padded);Writer.Write(0x4e4f534a);Writer.Write(Json);
            for(var Index=Json.Length;Index<Padded;Index++){Writer.Write((byte)' ');}
            Writer.Write(72);Writer.Write(0x004e4942);
            foreach(var Size in Sizes){
                foreach(var Value in new[]{0f,0f,0f,1f,0f,0f,0f,Size,0f}){Writer.Write(Value);}
            }
        }
        File.Move(Temporary,PathName,true);
    }
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async(_,_)=>{
            try{
                T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
                Find<CheckBox>("Audio").IsChecked=false;
                ((IToggleProvider)new ToggleButtonAutomationPeer(Find<ToggleButton>("AssetLibraryToggle"))).Toggle();
                await Task.Yield();
                var Workspace=Options.Open();
                var Tree=Find<StackPanel>("AssetTree");
                var Name=Path.GetFileName(SourcePath);
                void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
                var Initial=Workspace.Read(Game,ScenePath);
                var Evidence=Path.Combine(Options.Games,"asset-reference-placements.json");
                if(Reopen){
                    Find<ListView>("Files").SelectedItem=ScenePath;
                    await Task.Yield();
                    var Expected=JsonSerializer.Deserialize<Dictionary<string,ExpectedPlacement>>(File.ReadAllText(Evidence))!;
                    var Nodes=Find<ListView>("Nodes").Items.OfType<Grid>().Select(Row=>((SceneEntry)Row.Tag).Id).ToHashSet();
                    if(Expected.Count!=2){throw new InvalidDataException("保存時の配置が2件ではありません。");}
                    foreach(var(Id,Recorded)in Expected){
                        var Current=Placement(Initial,Id);
                        if(!Nodes.Contains(Id)||Current.Mesh!=Recorded.Mesh||Current.Right!=Recorded.Right||
                            !File.Exists(Path.Combine(Workspace.GameDirectory(Game),Current.Mesh))){
                            throw new InvalidDataException("Studio 再起動後に配置または参照が変わりました。 "+Id);
                        }
                    }
                    Console.WriteLine("Studio を別プロセスで開き、階層、2件の Entity ID、位置、参照、保持した GLB を確認しました。");
                    return;
                }
                var OriginalNodes=SceneEditing.Outline(Initial).Select(Node=>Node.Id).ToHashSet();
                var OriginalParts=Workspace.Inspect(Game).Files.Where(SceneEditing.IsPartPath).ToHashSet();
                var Source=Tree.Children.OfType<Expander>().Single();
                Source.IsExpanded=true;
                Click(Named<Button>("メッシュ · Crate"));
                await Task.Yield();
                Click(Find<Button>("AssetPlaceButton"));
                await Task.Yield();
                Click(Find<Button>("SaveScenePartButton"));
                await Task.Yield();
                var Part=Workspace.Inspect(Game).Files.Where(SceneEditing.IsPartPath).Except(OriginalParts).Single();
                if(SceneEditing.PartName(Workspace.Read(Game,Part))!="Crate"){throw new InvalidDataException("メッシュを部品に保存できませんでした。");}
                Click(Find<Button>("UndoSceneButton"));
                await Task.Yield();
                for(var Index=0;Index<2;Index++){
                    Click(Find<Button>("PlaceScenePartButton"));
                    await Task.Yield();
                }
                var PositionField=Descendants(Find<StackPanel>("ComponentCards")).OfType<TextBox>()
                    .Single(Input=>AutomationProperties.GetName(Input)=="Position.R");
                PositionField.Text="8";
                await Task.Yield();
                Click(Find<Button>("SaveButton"));
                await Task.Yield();
                var Placed=Workspace.Read(Game,ScenePath);
                var Ids=SceneEditing.Outline(Placed).Where(Node=>!OriginalNodes.Contains(Node.Id)).Select(Node=>Node.Id).ToArray();
                if(Ids.Length!=2){throw new InvalidDataException("同じ素材を二つ配置できませんでした。 "+Find<TextBlock>("Status").Text);}
                (string Mesh,decimal Right)Placement(Document Scene,string Id){
                    var Components=SceneEditing.Inspect(Scene,Id)["components"]!.AsArray();
                    var Mesh=(string)Components.Single(Component=>(string?)Component!["type"]==MeshType)!["members"]!["AssetPath"]!;
                    var Right=(decimal)Components.Single(Component=>(string?)Component!["type"]=="AIGameEngine.Entities.Transform")!
                        ["members"]!["Position"]!["R"]!;
                    return(Mesh,Right);
                }
                void RequirePlacements(string ExpectedMesh){
                    var Scene=Options.Open().Read(Game,ScenePath);
                    var Current=Ids.Select(Id=>Placement(Scene,Id)).ToArray();
                    if(Current.Any(Item=>Item.Mesh!=ExpectedMesh)||Ids.Any(Id=>Placement(Scene,Id).Right!=Placement(Placed,Id).Right)
                        ||!Current.Select(Item=>Item.Right).Order().SequenceEqual([0m,8m])){
                        throw new InvalidDataException("配置済み Entity の位置または参照が維持されませんでした。");
                    }
                }
                var Original=Placement(Placed,Ids[0]).Mesh;
                RequirePlacements(Original);
                var MeshFile=Path.Combine(Workspace.GameDirectory(Game),Original);
                var Before=File.ReadAllBytes(MeshFile);
                var OriginalChild=Workspace.ImportedAssets(Game).Single().Children.Single(Child=>Child.Name=="Crate");
                WriteMeshes(SourcePath,"Marker","Crate");
                using(var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30))){
                    while(File.ReadAllBytes(MeshFile).SequenceEqual(Before)){await Task.Delay(100,Timeout.Token);}
                }
                await WaitForHeader(Name+" · 最新");
                var Reopened=Options.Open().ImportedAssets(Game).Single().Children.Single(Child=>Child.Name=="Crate");
                var Variant=File.ReadAllBytes(MeshFile);
                var JsonLength=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(Variant.AsSpan(12));
                var Geometry=JsonNode.Parse(Variant.AsSpan(20,JsonLength))!["meshes"]![0]!;
                if(Reopened.Id!=OriginalChild.Id||Reopened.AssetPath!=Original||
                    (string?)Geometry["name"]!="Crate"||(int?)Geometry["primitives"]![0]!["attributes"]!["POSITION"]!=0){
                    throw new InvalidDataException("GLB のメッシュ順変更後に別の形状または新しい子 ID が割り当てられました。");
                }
                RequirePlacements(Original);
                if(Workspace.Read(Game,ScenePath)!=Placed){throw new InvalidDataException("形状の変更でシーンが書き換わりました。");}
                WriteMeshes(SourcePath,2f,"Marker","Crate");
                using(var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30))){
                    while(File.ReadAllBytes(MeshFile).SequenceEqual(Variant)){await Task.Delay(100,Timeout.Token);}
                }
                await WaitForHeader(Name+" · 最新");
                RequirePlacements(Original);
                Console.WriteLine("アセットから二つ配置し、別々の位置に保存しました。形状の再取り込み後も両方の ID・位置・参照が維持されました。");
                async Task WaitForHeader(string Expected){
                    using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    while((string?)Tree.Children.OfType<Expander>().SingleOrDefault()?.Header!=Expected){
                        if(Timeout.IsCancellationRequested){
                            throw new TimeoutException($"見出しが「{Expected}」になりません。 現在: {Tree.Children.OfType<Expander>().SingleOrDefault()?.Header} 状態: {Find<TextBlock>("Status").Text}");
                        }
                        await Task.Delay(100);
                    }
                }
                T Named<T>(string Label)where T:FrameworkElement=>Descendants(Tree).OfType<T>()
                    .Single(Item=>AutomationProperties.GetName(Item)==Label);
                ComboBox[]Choices()=>Ids.Select(Id=>Named<ComboBox>("置き換え先 · Crate · StaticMesh.AssetPath · "+Id)).ToArray();
                WriteMeshes(SourcePath,"CrateRenamed");
                await WaitForHeader(Name+" · 確認待ち 2 件");
                var Changes=Choices();
                if(Changes.Length!=2||Changes.Any(Choice=>(string?)Choice.SelectedItem!="メッシュ · CrateRenamed")){
                    throw new InvalidDataException("二つの参照に改名後のメッシュが提案されません。");
                }
                RequirePlacements(Original);
                foreach(var Id in Ids){
                    Click(Named<Button>("シーンで選択 · "+Id));
                    await Task.Yield();
                    if((Find<ListView>("Nodes").SelectedItem as Grid)?.Tag is not SceneEntry Node||Node.Id!=Id){
                        throw new InvalidDataException("同名の参照から正しい Entity を選択できませんでした。");
                    }
                }
                Click(Named<Button>("参照の置き換えを適用 · "+Name));
                await WaitForHeader(Name+" · 最新");
                var Renamed=Workspace.ImportedAssets(Game).Single().Children.Single(Child=>Child.Name=="CrateRenamed").AssetPath!;
                RequirePlacements(Renamed);
                if(Descendants(Tree).OfType<ComboBox>().Any()){throw new InvalidDataException("適用後も確認欄が残っています。");}
                Console.WriteLine("改名したメッシュの参照を確認待ちにし、提案どおりに置き換えました。");
                // 2回目: 「変更しない」を選ぶとシーンは変わらず、同じ参照は再表示しない。
                WriteMeshes(SourcePath,"Marker");
                await WaitForHeader(Name+" · 確認待ち 2 件");
                foreach(var Choice in Choices()){Choice.SelectedIndex=0;}
                Click(Named<Button>("参照の置き換えを適用 · "+Name));
                await WaitForHeader(Name+" · 最新");
                RequirePlacements(Renamed);
                Console.WriteLine("「変更しない」を選んだ参照はそのまま残し、確認欄を閉じました。");
                File.WriteAllText(Evidence,JsonSerializer.Serialize(Ids.ToDictionary(Id=>Id,Id=>{
                    var Item=Placement(Workspace.Read(Game,ScenePath),Id);
                    return new ExpectedPlacement(Item.Mesh,Item.Right);
                })));
            }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }
    private sealed record ExpectedPlacement(string Mesh,decimal Right);
    internal static IEnumerable<FrameworkElement>Descendants(FrameworkElement Root){
        yield return Root;
        IEnumerable<UIElement>Children=Root switch{
            Panel Panel=>Panel.Children,
            Border{Child:{}Child}=>[Child],
            ContentControl{Content:UIElement Content}=>[Content],
            _=>[]
        };
        foreach(var Child in Children.OfType<FrameworkElement>()){
            foreach(var Item in Descendants(Child)){yield return Item;}
        }
    }
}
