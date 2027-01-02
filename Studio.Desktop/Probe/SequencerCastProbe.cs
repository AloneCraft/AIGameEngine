using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Behaviour;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;

/// <summary>同じ時間割を 2 か所に置き、画面の操作だけで、役の相手を置いた所ごとに替える。</summary>
internal sealed class SequencerCastProbe(WorkspaceOptions Options,string Output,string Result):Application{
    private const string Game="Sequencer Cast Probe",ScenePath="Scenes/Gate.json";
    private const string SceneText="""
        {
          "schemaVersion": 3,
          "namespace": "Sample",
          "className": "Gate",
          "root": {"id": "root", "name": "Gate", "components": [{"type": "AIGameEngine.Entities.Transform", "members": {}}], "children": [
            {"id": "front", "name": "正面の扉", "components": [
              {"type": "AIGameEngine.Entities.Transform", "members": {"Position": {"R": -2, "U": 0, "F": 0}}},
              {"type": "AIGameEngine.Runtime.Windows.PrimitiveMesh", "members": {"Type": "Box"}}], "children": []},
            {"id": "back", "name": "裏の扉", "components": [
              {"type": "AIGameEngine.Entities.Transform", "members": {"Position": {"R": 2, "U": 0, "F": 5}, "Rotation": {"EulerRuf": {"R": 0, "U": 0.25, "F": 0}}}},
              {"type": "AIGameEngine.Runtime.Windows.PrimitiveMesh", "members": {"Type": "Box"}}], "children": []}
          ]}
        }
        """;
    private Window? Window;
    private StudioPage Page=null!;
    private InputInjector Injector=null!;
    private string Folder="",First="",Second="";
    private int Passed,Failed;
    private (int X,int Y) Pointer;

    internal static void Prepare(string Games){
        var Folder=Directory.CreateDirectory(Path.Combine(Games,Game,"Scenes")).FullName;
        File.WriteAllText(Path.Combine(Games,Game,"game.json"),"{\"template\":\"Own\"}");
        File.WriteAllText(Path.Combine(Folder,"Gate.json"),SceneText);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        this.Page=new StudioPage(Options);
        this.Window=new Window{Content=this.Page};
        this.Page.Loaded+=async(_,_)=>{
            try{
                this.Injector=InputInjector.TryCreate()??throw new InvalidOperationException("試験用の入力を作れません。");
                this.Folder=Options.Open().GameDirectory(Game);
                this.Find<CheckBox>("Audio").IsChecked=false;
                this.Page.OpenFile(ScenePath);
                await this.Settle();
                await this.All();
            }catch(Exception Error){
                this.Failed++;
                Console.WriteLine("FAIL 準備："+Error);
            }finally{
                File.WriteAllText(Result,"{\"measures\":{\"passed\":"+this.Passed+",\"failed\":"+this.Failed+"}}");
                this.Page.Stop();
                this.Exit();
            }
        };
        this.Window.Activate();
    }

    private async Task All(){
        await this.Case("落とした物が、アウトライナーの演出の下に、役として並ぶ",async()=>{
            await this.Push(this.Find<Button>("AddSequenceButton"));
            this.First=this.NodeRows.Select(static Row=>(SceneEntry)Row.Tag).Single(static Entry=>Entry.Name=="演出").Id;
            await this.DropNode("front",this.Find<Grid>("TimelineDock"));
            var Role=this.RolesOf(this.First).Single();
            Equal(("正面の扉","front",false),(Role.Role,Role.ActorId,Role.FromStart));
            Equal(this.First,((SceneEntry)this.Row(Role.Id).Tag).Parent);
            await this.Push(this.Named<Button>("正面の扉 位置 をキーにする"));
            await this.Go(60);
            this.Page.FinishTransform("front","Position",At(0,0,0),"move","正面の扉 を移動","");
            await this.Settle();
            await this.Push(this.Named<Button>("正面の扉 位置 をキーにする"));
            await this.Push(this.Find<Button>("SaveButton"));
        });
        await this.Case("演出を複製して選ぶと、同じ時間割のまま、複製した方の役が出る",async()=>{
            await this.Click(this.Row(this.First));
            await this.Push(this.Find<Button>("DuplicateNodeButton"));
            this.Second=this.NodeRows.Select(static Row=>(SceneEntry)Row.Tag).Single(Entry=>Entry.Name=="演出"&&Entry.Id!=this.First).Id;
            Require(this.Rows.Contains("役 正面の扉"),"役が出ない: "+string.Join(",",this.Rows));
            Equal("front",this.RolesOf(this.Second).Single().ActorId);
        });
        await this.Case("役の行に落とすと、その演出だけ相手が替わり、行の名前に出る",async()=>{
            var Before=this.Rows.Count;
            await this.DropNode("back",this.Line("役 正面の扉"));
            Equal(Before,this.Rows.Count);
            var Role=this.RolesOf(this.Second).Single();
            Equal(("正面の扉","back",true),(Role.Role,Role.ActorId,Role.FromStart));
            Equal("front",this.RolesOf(this.First).Single().ActorId);
            Require(this.LabelOf(Role.Id).Contains("正面の扉 → 裏の扉",StringComparison.Ordinal),"アウトライナーに相手が出ない: "+this.LabelOf(Role.Id));
            Require(string.Concat(Descendants(this.Line("役 正面の扉")).OfType<TextBlock>().Select(static Text=>Text.Text)).Contains("裏の扉",StringComparison.Ordinal),"行に相手が出ない");
            await this.Picture("recast");
        });
        await this.Case("相手の向きで動かしてキーにすると、時間割には手本の向きで入る。初期値は変わらない",async()=>{
            await this.Go(120);
            // 裏の扉から見て右へ 2 m の所から、さらに上へ 3 m。
            this.Page.FinishTransform("back","Position",At(2,3,3),"move","裏の扉 を移動","");
            await this.Until(()=>this.Find<TextBlock>("Status").Text.Contains('◇'),"◇ を押すように案内しない");
            await this.Push(this.Named<Button>("正面の扉 位置 をキーにする"));
            Equal("0 / 3 / 0",this.ValueOf("正面の扉 位置"));
            Equal("2 / 0 / 5",this.Place("back"));
            // 0 秒では、仮の値にせず、始まりの姿を動かす。
            await this.Go(0);
            this.Page.FinishTransform("back","Position",At(4,0,5),"move","裏の扉 を移動","");
            await this.Settle();
            Equal("4 / 0 / 5",this.Place("back"));
            await this.Go(120);
            Equal("0 / 3 / 0",this.ValueOf("正面の扉 位置"));
        });
        await this.Case("保存すると、2 つの演出が、それぞれの扉を動かす",async()=>{
            await this.Push(this.Find<Button>("SaveButton"));
            Equal("すべて保存済み",Ui.GetLabel(this.Find<Button>("SavedStatus")));
            var (Saved,Asset)=(File.ReadAllText(this.PathOf(ScenePath)),SequenceAsset.Parse(File.ReadAllText(this.PathOf("Assets/Sequences/演出.sequence.json"))));
            string Shown(string Player)=>string.Join(",",new[]{"front","back"}.Select(Id=>{
                var Place=this.Part(Id,"Transform",SceneEditing.ApplySequence(Saved,Asset,2,Player).Text)!["Position"]!;
                return string.Join("/",new[]{"R","U","F"}.Select(Axis=>Math.Round((double)Place[Axis]!,3)+0));
            }));
            Equal("0/3/0,4/0/5",Shown(this.First));
            Equal("-2/0/0,4/3/3",Shown(this.Second));
        });
        await this.Case("行の人の印から、基準を替え、相手を外し、選んでいる物にする",async()=>{
            await this.Push(this.Named<Button>("正面の扉 の相手を決める"));
            await this.Picture("menu");
            var Start=this.InPopups<CheckBox>(static _=>true);
            Equal(true,Start.IsChecked);
            ((IToggleProvider)new CheckBoxAutomationPeer(Start)).Toggle();
            await this.Settle();
            Equal(false,this.RolesOf(this.Second).Single().FromStart);
            await this.Push(this.InPopup("だれもやらない"));
            Equal(null,this.RolesOf(this.Second).Single().ActorId);
            Equal("front",this.RolesOf(this.First).Single().ActorId);
            await this.Click(this.Row("back"));
            await this.Push(this.Named<Button>("正面の扉 の相手を決める"));
            await this.Push(this.InPopup("「裏の扉」にする"));
            Equal("back",this.RolesOf(this.Second).Single().ActorId);
        });
        await this.Case("元の演出を選ぶと、元の扉に戻る",async()=>{
            await this.Click(this.Row(this.First));
            Require(!string.Concat(Descendants(this.Line("役 正面の扉")).OfType<TextBlock>().Select(static Text=>Text.Text)).Contains("裏の扉",StringComparison.Ordinal),"複製した方の相手が残っている");
            await this.Go(0);
            await this.Go(60);
            this.Page.FinishTransform("front","Position",At(0,1,0),"move","正面の扉 を移動","");
            await this.Until(()=>this.Find<TextBlock>("Status").Text.Contains('◇'),"◇ を押すように案内しない");
            Equal("0 / 1 / 0",this.ValueOf("正面の扉 位置"));
        });
    }

    // ---- 画面の中の物 ----

    private T Find<T>(string Name)where T:FrameworkElement=>(T)this.Page.FindName(Name);
    private DockHost Docks=>this.Find<DockHost>("Docks");
    private T Named<T>(string Name)where T:FrameworkElement=>Descendants(this.Page).OfType<T>().First(Item=>AutomationProperties.GetName(Item)==Name);
    private IEnumerable<Grid> NodeRows=>this.Find<ListView>("Nodes").Items.OfType<Grid>();
    private Grid Row(string Id)=>this.NodeRows.Single(Row=>((SceneEntry)Row.Tag).Id==Id);
    private List<string> Rows=>[..this.Find<StackPanel>("TimelineTracks").Children.OfType<Grid>().Select(static Row=>AutomationProperties.GetName(Row))];
    private string ValueOf(string Row)=>AutomationProperties.GetItemStatus(this.Find<StackPanel>("TimelineTracks").Children.OfType<Grid>().Single(Item=>AutomationProperties.GetName(Item)==Row));
    private Button InPopup(string Name)=>VisualTreeHelper.GetOpenPopupsForXamlRoot(this.Page.XamlRoot).SelectMany(static Popup=>Descendants(Popup.Child)).OfType<Button>().Single(Item=>Ui.GetLabel(Item)==Name);
    private JsonObject Node(string Id,string? Text=null)=>Walk(JsonNode.Parse(Text??this.Find<TextBox>("Code").Text)!["root"]!.AsObject()).Single(Item=>(string?)Item["id"]==Id);
    private static IEnumerable<JsonObject> Walk(JsonObject Node)=>Node["children"]!.AsArray().OfType<JsonObject>().SelectMany(Walk).Prepend(Node);
    private JsonObject? Part(string Id,string Type,string? Text=null)=>this.Node(Id,Text)["components"]!.AsArray().OfType<JsonObject>().SingleOrDefault(Part=>((string)Part["type"]!).EndsWith("."+Type,StringComparison.Ordinal))?["members"]!.AsObject();
    private JsonObject Transform(string Id)=>this.Part(Id,"Transform")!;
    private string? Mark(string Id,string? Text=null)=>(string?)this.Part(Id,"SequenceTarget",Text)?["Name"];
    private string Place(string Id)=>string.Join(" / ",new[]{"R","U","F"}.Select(Axis=>this.Transform(Id)["Position"]![Axis]!.ToJsonString()));
    /// <summary>アウトライナーの行に出ている文字。</summary>
    private string LabelOf(string Id)=>string.Join("|",Descendants(this.Row(Id)).OfType<TextBlock>().Select(static Text=>Text.Text));
    private IReadOnlyList<SceneSequenceRole> RolesOf(string Player)=>SceneEditing.SequenceRolesOf(this.Find<TextBox>("Code").Text,Player);
    private FrameworkElement Line(string Name)=>this.Find<StackPanel>("TimelineTracks").Children.OfType<Grid>().Single(Item=>AutomationProperties.GetName(Item)==Name);
    private T InPopups<T>(Func<T,bool> Matches)where T:DependencyObject=>VisualTreeHelper.GetOpenPopupsForXamlRoot(this.Page.XamlRoot).SelectMany(static Popup=>Descendants(Popup.Child)).OfType<T>().Single(Matches);
    private string PathOf(string Name)=>Path.Combine(this.Folder,Name);
    private static JsonElement At(double R,double U,double F)=>JsonSerializer.SerializeToElement(new Dictionary<string,double>{["R"]=R,["U"]=U,["F"]=F});
    private Point Center(FrameworkElement Item)=>Item.TransformToVisual(this.Page).TransformPoint(new(Item.ActualWidth/2,Item.ActualHeight/2));
    private static IEnumerable<DependencyObject> Descendants(DependencyObject Root){
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Root);Index++){
            var Child=VisualTreeHelper.GetChild(Root,Index);
            yield return Child;
            foreach(var Item in Descendants(Child)){yield return Item;}
        }
    }

    // ---- 操作 ----

    private async Task Case(string Name,Func<Task> Body){
        try{
            await Body();
            this.Passed++;
            Console.WriteLine("ok   "+Name);
        }catch(Exception Error){
            this.Failed++;
            Console.WriteLine($"FAIL {Name}：{Error.Message}");
            Console.WriteLine("     知らせ: "+this.Find<TextBlock>("Status").Text);
            await this.Picture("fail-"+this.Failed);
        }
    }
    private static void Require(bool Condition,string Message){
        if(!Condition){throw new InvalidDataException(Message);}
    }
    private static void Equal<T>(T Expected,T Actual)=>Require(EqualityComparer<T>.Default.Equals(Expected,Actual),$"「{Expected}」のはずが「{Actual}」");
    private async Task Until(Func<bool> Condition,string Message){
        for(var Count=0;Count<100;Count++){
            if(Condition()){return;}
            await Task.Delay(30);
        }
        throw new InvalidDataException(Message);
    }
    private async Task Settle(){
        await Task.Delay(120);
        this.Page.UpdateLayout();
        await Task.Delay(40);
    }
    private async Task Go(long Tick){
        this.Find<Slider>("TimelineScrubber").Value=Tick;
        await this.Settle();
    }
    private async Task Push(Button Target){
        Require(Target.IsEnabled,"押せない");
        ((IInvokeProvider)new ButtonAutomationPeer(Target)).Invoke();
        await this.Settle();
    }
    private async Task DropNode(string Id,FrameworkElement On){
        await this.Drag(this.Center(this.Row(Id)),this.Center(On));
        await this.Settle();
    }
    /// <summary>入力の間の時間。進めないと、土台が同じ入力とみなし、落とす操作の移動を捨てる。</summary>
    private const uint InputGap=30;
    /// <summary>入力の注入は、前の位置からの差で動かす。</summary>
    private void Mouse(Point Place){
        var (X,Y)=((int)Math.Round(Place.X),(int)Math.Round(Place.Y));
        this.Injector.InjectMouseInput([new(){TimeOffsetInMilliseconds=InputGap,MouseOptions=InjectedInputMouseOptions.Move,DeltaX=X-this.Pointer.X,DeltaY=Y-this.Pointer.Y}]);
        this.Pointer=(X,Y);
    }
    private Task Click(FrameworkElement Item)=>this.Drag(this.Center(Item),this.Center(Item));
    private async Task Drag(Point From,Point To){
        this.Mouse(From);
        await Task.Delay(30);
        this.Injector.InjectMouseInput([new(){TimeOffsetInMilliseconds=InputGap,MouseOptions=InjectedInputMouseOptions.LeftDown}]);
        await Task.Delay(30);
        for(var Step=1;Step<=6&&From!=To;Step++){
            this.Mouse(new(From.X+(To.X-From.X)*Step/6,From.Y+(To.Y-From.Y)*Step/6));
            await Task.Delay(30);
        }
        this.Injector.InjectMouseInput([new(){TimeOffsetInMilliseconds=InputGap,MouseOptions=InjectedInputMouseOptions.LeftUp}]);
        await this.Settle();
    }
    private async Task Picture(string Name){
        this.Page.UpdateLayout();
        await Task.Delay(60);
        var Bitmap=new RenderTargetBitmap();
        await Bitmap.RenderAsync(this.Page);
        using var Image=SKImage.FromPixelCopy(new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),(await Bitmap.GetPixelsAsync()).ToArray());
        using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
        var FileName=Path.Combine(Output,"sequencer-cast-"+Name+".png");
        File.WriteAllBytes(FileName,Png.ToArray());
        Console.WriteLine("画面を保存しました: "+FileName);
    }
}
