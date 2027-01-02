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

/// <summary>シーケンサーを、画面の操作だけで使う。物を落とし、時刻を選び、動かし、◇ を押して、保存した時間割をゲームと同じ読み手で確かめる。</summary>
internal sealed class SequencerProbe(WorkspaceOptions Options,string Output,string Result):Application{
    private const string Game="Sequencer Probe",ScenePath="Scenes/Gate.json";
    private const string SceneText="""
        {
          "schemaVersion": 3,
          "namespace": "Sample",
          "className": "Gate",
          "root": {"id": "root", "name": "Gate", "components": [{"type": "AIGameEngine.Entities.Transform", "members": {}}], "children": [
            {"id": "left", "name": "扉", "components": [
              {"type": "AIGameEngine.Entities.Transform", "members": {"Position": {"R": -2, "U": 0, "F": 0}}},
              {"type": "AIGameEngine.Runtime.Windows.PrimitiveMesh", "members": {"Type": "Box"}}], "children": []},
            {"id": "right", "name": "扉", "components": [
              {"type": "AIGameEngine.Entities.Transform", "members": {"Position": {"R": 2, "U": 0, "F": 0}}},
              {"type": "AIGameEngine.Runtime.Windows.PrimitiveMesh", "members": {"Type": "Box"}}], "children": []}
          ]}
        }
        """;
    private Window? Window;
    private StudioPage Page=null!;
    private InputInjector Injector=null!;
    private string Folder="";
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
        await this.Case("演出を足すと、アウトライナーに出て、3D 画面を隠さずにタイムラインが開く",async()=>{
            await this.Push(this.Find<Button>("AddSequenceButton"));
            Require(this.Nodes.Contains("演出"),"アウトライナーに出ない: "+string.Join("、",this.Nodes));
            Equal((true,true),(this.Docks.IsShown("timeline"),this.Docks.IsShown("viewport")));
            Require(File.Exists(this.PathOf("Assets/Sequences/演出.timeline.json"))&&File.Exists(this.PathOf("Assets/Sequences/演出.sequence.json")),"時間割のファイルがない");
            await this.Picture("empty");
        });
        await this.Case("アウトライナーの行を落とすと、キーのない役になる",async()=>{
            await this.DropNode("left");
            Equal("役 扉,扉 位置,扉 回転,扉 大きさ",string.Join(",",this.Rows));
            Equal("扉",this.Mark("left"));
            Equal(null,this.Mark("right"));
            Equal("-2 / 0 / 0",this.Place("left"));
            Equal("扉",this.Find<TextBlock>("EntityTitle").Text);
        });
        await this.Case("同じ名前の物は、別の役になる",async()=>{
            await this.DropNode("right");
            Require(this.Rows.Contains("役 扉 2"),"別の役にならない: "+string.Join(",",this.Rows));
            Equal(("扉","扉 2"),(this.Mark("left"),this.Mark("right")));
            await this.Picture("roles");
        });
        await this.Case("時刻を選び、物を動かし、◇ を押すとキーになる。初期値は変わらない",async()=>{
            await this.Push(this.Named<Button>("扉 位置 をキーにする"));
            await this.Go(120);
            this.Page.FinishTransform("left","Position",At(-2,3,0),"move","扉 を移動","");
            await this.Until(()=>this.Find<TextBlock>("Status").Text.Contains('◇'),"◇ を押すように案内しない");
            Equal("-2 / 0 / 0",this.Place("left"));
            await this.Push(this.Named<Button>("扉 位置 をキーにする"));
            await this.Go(60);
            Equal("-2 / 1.5 / 0",this.ValueOf("扉 位置"));
            Equal("-2 / 0 / 0",this.Place("left"));
            await this.Picture("keys");
        });
        await this.Case("◇ を押さずに時刻を動かすと、仮の値は消える",async()=>{
            await this.Go(180);
            this.Page.FinishTransform("left","Position",At(-2,9,0),"move","扉 を移動","");
            await this.Settle();
            await this.Go(60);
            Require(this.Find<TextBlock>("Status").Text.Contains("消えました",StringComparison.Ordinal),"消えたことを知らせない");
            await this.Go(180);
            Equal("-2 / 3 / 0",this.ValueOf("扉 位置"));
            await this.Push(this.Named<Button>("扉 位置 をキーにする"));
            Equal("-2 / 3 / 0",this.ValueOf("扉 位置"));
        });
        await this.Case("まだキーのない項目を動かすと、シーンの値が変わる",async()=>{
            this.Page.FinishTransform("left","Scale",At(2,2,2),"scale","扉 を拡縮","");
            await this.Settle();
            Equal(2d,(double?)this.Transform("left")["Scale"]!["U"]);
        });
        await this.Case("保存すると、演出とシーンが一緒に残り、落とした扉だけが動く",async()=>{
            await this.Push(this.Find<Button>("SaveButton"));
            Equal("すべて保存済み",Ui.GetLabel(this.Find<Button>("SavedStatus")));
            Equal("扉",this.Mark("left",File.ReadAllText(this.PathOf(ScenePath))));
            var Played=new List<string>();
            SequenceAsset.Parse(File.ReadAllText(this.PathOf("Assets/Sequences/演出.sequence.json"))).Evaluate(LogicalScalar.One,(Node,Property,Value)=>{
                Value.Number.U.TryToSingle(out var Up);
                Played.Add($"{Node} {Property} {Up}");
            });
            Equal("扉 Position 1.5",string.Join(",",Played));
        });
        await this.Case("キーをドラッグすると、3 つの軸が一緒に動く",async()=>{
            await this.Drag(this.KeyAt(0,1,120),this.KeyAt(0,1,90));
            await this.Go(45);
            Equal("-2 / 1.5 / 0",this.ValueOf("扉 位置"));
            await this.Drag(this.KeyAt(0,1,90),this.KeyAt(0,1,90));
            await this.Push(this.Named<Button>("選んだ物を削除"));
            await this.Go(90);
            Equal("-2 / 1.5 / 0",this.ValueOf("扉 位置"));
        });
        await this.Case("ほかの物を選んでも、編集中の演出はそのまま",async()=>{
            await this.Click(this.Row("right"));
            Equal("扉",this.Find<TextBlock>("EntityTitle").Text);
            Require(this.Rows.Contains("役 扉 2")&&this.Docks.IsShown("timeline"),"演出が閉じた");
        });
        await this.Case("保存していない変更があれば、別の演出を開く前に確かめる",async()=>{
            await this.Push(this.Find<Button>("AddSequenceButton"));
            Require(this.Rows.Contains("役 扉"),"確かめずに替わった");
            await this.Push(this.InPopup("保存して続ける"));
            await this.Settle();
            Require(this.Nodes.Contains("演出2")&&this.Rows.Count==0,"新しい演出が開かない: "+string.Join(",",this.Rows));
            await this.Click(this.Row(this.IdOf("演出")));
            Require(this.Rows.Contains("役 扉")&&this.Rows.Contains("役 扉 2"),"選んでも、前の演出が開かない: "+string.Join(",",this.Rows));
            await this.Go(90);
            Equal("-2 / 1.5 / 0",this.ValueOf("扉 位置"));
        });
    }

    // ---- 画面の中の物 ----

    private T Find<T>(string Name)where T:FrameworkElement=>(T)this.Page.FindName(Name);
    private DockHost Docks=>this.Find<DockHost>("Docks");
    private T Named<T>(string Name)where T:FrameworkElement=>Descendants(this.Page).OfType<T>().First(Item=>AutomationProperties.GetName(Item)==Name);
    private IEnumerable<Grid> NodeRows=>this.Find<ListView>("Nodes").Items.OfType<Grid>();
    private List<string> Nodes=>[..this.NodeRows.Select(static Row=>((SceneEntry)Row.Tag).Name)];
    private Grid Row(string Id)=>this.NodeRows.Single(Row=>((SceneEntry)Row.Tag).Id==Id);
    private string IdOf(string Name)=>this.NodeRows.Select(static Row=>(SceneEntry)Row.Tag).Single(Entry=>Entry.Name==Name).Id;
    private List<string> Rows=>[..this.Find<StackPanel>("TimelineTracks").Children.OfType<Grid>().Select(static Row=>AutomationProperties.GetName(Row))];
    private string ValueOf(string Row)=>AutomationProperties.GetItemStatus(this.Find<StackPanel>("TimelineTracks").Children.OfType<Grid>().Single(Item=>AutomationProperties.GetName(Item)==Row));
    private Button InPopup(string Name)=>VisualTreeHelper.GetOpenPopupsForXamlRoot(this.Page.XamlRoot).SelectMany(static Popup=>Descendants(Popup.Child)).OfType<Button>().Single(Item=>Ui.GetLabel(Item)==Name);
    private JsonObject Node(string Id,string? Text=null)=>Walk(JsonNode.Parse(Text??this.Find<TextBox>("Code").Text)!["root"]!.AsObject()).Single(Item=>(string?)Item["id"]==Id);
    private static IEnumerable<JsonObject> Walk(JsonObject Node)=>Node["children"]!.AsArray().OfType<JsonObject>().SelectMany(Walk).Prepend(Node);
    private JsonObject? Part(string Id,string Type,string? Text=null)=>this.Node(Id,Text)["components"]!.AsArray().OfType<JsonObject>().SingleOrDefault(Part=>((string)Part["type"]!).EndsWith("."+Type,StringComparison.Ordinal))?["members"]!.AsObject();
    private JsonObject Transform(string Id)=>this.Part(Id,"Transform")!;
    private string? Mark(string Id,string? Text=null)=>(string?)this.Part(Id,"SequenceTarget",Text)?["Name"];
    private string Place(string Id)=>string.Join(" / ",new[]{"R","U","F"}.Select(Axis=>this.Transform(Id)["Position"]![Axis]!.ToJsonString()));
    private string PathOf(string Name)=>Path.Combine(this.Folder,Name);
    private static JsonElement At(double R,double U,double F)=>JsonSerializer.SerializeToElement(new Dictionary<string,double>{["R"]=R,["U"]=U,["F"]=F});
    private Point Center(FrameworkElement Item)=>Item.TransformToVisual(this.Page).TransformPoint(new(Item.ActualWidth/2,Item.ActualHeight/2));
    /// <summary>役の番号と、その下の項目の番号から、タイムラインの絵の中のキーの場所を求める。</summary>
    private Point KeyAt(int Role,int Item,long Tick){
        var Row=this.Find<StackPanel>("TimelineTracks").Children.OfType<Grid>().ElementAt(Role+Item);
        var Host=this.Find<Border>("TimelineVisualHost");
        var Left=Host.TransformToVisual(this.Page).TransformPoint(default).X+1;
        return new(Left+Row.ActualWidth+(Host.ActualWidth-2-Row.ActualWidth-36)*Tick/180,this.Center(Row).Y);
    }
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
    private async Task DropNode(string Id){
        await this.Drag(this.Center(this.Row(Id)),this.Center(this.Find<Grid>("TimelineDock")));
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
        var FileName=Path.Combine(Output,"sequencer-"+Name+".png");
        File.WriteAllBytes(FileName,Png.ToArray());
        Console.WriteLine("画面を保存しました: "+FileName);
    }
}
