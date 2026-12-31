using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Input.Preview.Injection;

/// <summary>
/// 行動のグラフのタブを、マウスとキーで操作し、保存した C# の文字を、手で書いた答えと比べる。結果は通った数と落ちた数でファイルに書く。
/// </summary>
internal sealed class BehaviorGraphPaneProbe(WorkspaceOptions Options,string Output,string Result):Application{
    private const string Game="Behavior Graph Probe",Source="Behaviour/見張り.cs",Other="Behaviour/部品.cs";
    /// <summary>人が書いたコード。3 行だけ、改行の種類を変えてある。</summary>
    private static readonly string Original=
        """
        using AIGameEngine.Runtime.Behaviour;
        using static AIGameEngine.Runtime.Behaviour.BehaviorNodes;
        namespace Sample;
        // 見張りの動き
        public partial struct 見張り:IBehaviorGraph{
            static ref readonly 視界 B=>ref Read<視界>();   // 読む部品
            static ref 記憶 M=>ref Write<記憶>();
            public static BehaviorNode Root=>Selector(追跡,巡回);
            static BehaviorNode 追跡=>Do<追う>().When( B.距離<5 );   // 5 歩
            static BehaviorNode 巡回=>Sequence(
                東へ, // まず東
                数える
            );
            static BehaviorNode 東へ=>Do(new 歩く{行き先=B.東});
            static BehaviorNode 数える=>Set(ref M.回数,M.回数+1);
        }

        """.ReplaceLineEndings("\n").Replace("// 見張りの動き\n","// 見張りの動き\r\n",StringComparison.Ordinal).Replace("東へ, // まず東\n","東へ, // まず東\r\n",StringComparison.Ordinal);
    private const string Parts=
        """
        using AIGameEngine.Runtime.Behaviour;
        namespace Sample;
        public struct 視界{ public int 距離;public int 東; }
        public struct 記憶{ public int 回数; }
        public struct 追う:IBehaviorAction{ public BehaviorResult Result{get;set;} }
        public struct 歩く:IBehaviorAction{ public int 行き先;public BehaviorResult Result{get;set;} }
        """;
    private Window? Window;
    private StudioPage Page=null!;
    private InputInjector Injector=null!;
    private string Folder="";
    private int Passed,Failed;
    private (int X,int Y) Pointer;

    /// <summary>テンプレートから作るとエンジンの配布物が要るので、画面が開ける最小のゲームを直接置く。</summary>
    internal static void Prepare(string Games){
        var Folder=Directory.CreateDirectory(Path.Combine(Games,Game,"Behaviour")).FullName;
        File.WriteAllText(Path.Combine(Games,Game,"game.json"),"{\"template\":\"Own\"}");
        File.WriteAllText(Path.Combine(Folder,"見張り.cs"),Original);
        File.WriteAllText(Path.Combine(Folder,"部品.cs"),Parts);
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
                // ノードを全部押せるように、グラフを広く使う。
                this.Find<DockHost>("Docks").Hide("content");
                this.Find<DockHost>("Docks").Hide("log");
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
        await this.Case("グラフのあるファイルだけに、タブが出る",async()=>{
            await this.Open(Other);
            Equal(Visibility.Collapsed,this.Tab.Visibility);
            await this.Open(Source);
            Equal(Visibility.Visible,this.Tab.Visibility);
            await this.Push(this.Tab);
            Equal(true,this.Tab.IsChecked);
        });
        await this.Case("C# の宣言が、カードと線になる",async()=>{
            Equal("Root,追跡,巡回,東へ,数える",string.Join(",",this.Cards.Select(NameOf)));
            Equal("ノード 追跡 行動 追う 条件 B.距離<5",AutomationProperties.GetName(this.Card("追跡")));
            Equal("Root>追跡,Root>巡回,巡回>東へ,巡回>数える",this.Wires);
            Equal(false,this.Unsaved);
            await this.Picture("open");
        });
        await this.Case("足すと、選んだノードの下につながり、Wait1 と名が付く",async()=>{
            await this.Click(this.Card("巡回"));
            await this.Push("足す 待つ");
            Equal("Root>追跡,Root>巡回,巡回>東へ,巡回>数える,巡回>Wait1",this.Wires);
            Equal(true,this.Unsaved);
            this.CodeIs(("        数える\n    );","        数える,\n        Wait1\n    );"),("M.回数+1);\n","M.回数+1);\n    static BehaviorNode Wait1=>Wait(1);\n"));
        });
        await this.Case("値と名前を、キーで変える",async()=>{
            await this.Type("秒","0.5f",VirtualKey.Enter);
            await this.Click(this.Card("Wait1"));
            await this.Press(VirtualKey.F2);
            Equal("名前",this.Focused);
            await this.Type("名前","一息",VirtualKey.Enter);
            this.CodeIs(("        数える\n    );","        数える,\n        一息\n    );"),("M.回数+1);\n","M.回数+1);\n    static BehaviorNode 一息=>Wait(0.5f);\n"));
        });
        await this.Case("間違った値は、書かずに理由を出す",async()=>{
            var Before=this.Code;
            await this.Type("秒","1)",VirtualKey.Enter);
            Require(this.Named<TextBlock>("グラフの知らせ").Text.Contains("読めません",StringComparison.Ordinal),"理由が出ない");
            Equal(Before,this.Code);
            await this.Click(this.Card("Root"));
            await this.Click(this.Card("一息"));
            Equal("0.5f",this.Named<TextBox>("秒").Text);
        });
        await this.Case("順番と親を、右の欄で変える",async()=>{
            await this.Push("先に行う");
            Equal("Root>追跡,Root>巡回,巡回>東へ,巡回>一息,巡回>数える",this.Wires);
            await this.Choose("親","（つながない）");
            Equal("Root>追跡,Root>巡回,巡回>東へ,巡回>数える",this.Wires);
            Require(AutomationProperties.GetName(this.Card("一息")).Contains("注意: ",StringComparison.Ordinal),"つないでいない注意が出ない");
        });
        await this.Case("下の丸から引いて、つなぐ",async()=>{
            var From=this.Center(this.Card("巡回"));
            await this.Drag(new(From.X,From.Y+this.Card("巡回").ActualHeight/2-2),this.Center(this.Card("一息")));
            Equal("Root>追跡,Root>巡回,巡回>東へ,巡回>数える,巡回>一息",this.Wires);
            // 自分の下のノードへは、つなげない。
            await this.Drag(new(From.X,From.Y+this.Card("巡回").ActualHeight/2-2),this.Center(this.Card("Root")));
            Equal("Root>追跡,Root>巡回,巡回>東へ,巡回>数える,巡回>一息",this.Wires);
        });
        await this.Case("行動の部品を、ゲームの中の候補から選ぶ",async()=>{
            await this.Click(this.Card("追跡"));
            Equal("歩く,追う",string.Join(",",(string[])this.Named<ComboBox>("行動の部品").ItemsSource));
            await this.Choose("行動の部品","歩く");
            await this.Choose("変わった時","BehaviorAbort.Self");
            Equal("ノード 追跡 行動 歩く 条件 B.距離<5",AutomationProperties.GetName(this.Card("追跡")));
            Require(this.Code.Contains("Do<歩く>().When( B.距離<5,BehaviorAbort.Self );   // 5 歩",StringComparison.Ordinal),this.Code);
        });
        await this.Case("要る値を尋ねてから足す",async()=>{
            var Before=this.Code;
            await this.Click(this.Card("巡回"));
            await this.Push("足す 値を書く");
            Equal(Before,this.Code);
            await this.Type("書く所","M.回数");
            await this.Type("値","0");
            await this.Push("足す");
            Require(this.Code.Contains("static BehaviorNode Set1=>Set(ref M.回数,0);",StringComparison.Ordinal),this.Code);
            await this.Click(this.Card("Set1"));
            await this.Press(VirtualKey.Delete);
            Equal(Before,this.Code);
            Equal("巡回",this.Selected);
        });
        await this.Case("名前と値を続けて書き換えても、両方が残る",async()=>{
            var Before=this.Code;
            await this.Click(this.Card("巡回"));
            await this.Push("足す 待つ");
            this.Named<TextBox>("秒").Text="0.25f";
            this.Named<TextBox>("名前").Text="小休止";
            await this.Click(this.Card("Root"));
            Require(this.Code.Contains("static BehaviorNode 小休止=>Wait(0.25f);",StringComparison.Ordinal),this.Code);
            Equal("",this.Named<TextBlock>("グラフの知らせ").Text);
            await this.Click(this.Card("小休止"));
            await this.Press(VirtualKey.Delete);
            Equal(Before,this.Code);
        });
        await this.Case("元に戻して、やり直す",async()=>{
            var Now=this.Code;
            for(var Count=0;Count<30&&this.PaneButton("元に戻す（Ctrl+Z）").IsEnabled;Count++){await this.Press(VirtualKey.Z,VirtualKey.Control);}
            Require(Now!=Lines(Original),"まだ何も変えていない");
            Equal(Lines(Original),this.Code);
            Equal(false,this.Unsaved);
            for(var Count=0;Count<30&&this.PaneButton("やり直す（Ctrl+Y）").IsEnabled;Count++){await this.Press(VirtualKey.Y,VirtualKey.Control);}
            Equal(Now,this.Code);
        });
        await this.Case("矢印で、つながりに沿って移る",async()=>{
            await this.Click(this.Card("Root"));
            foreach(var (Key,Name) in new[]{(VirtualKey.Down,"追跡"),(VirtualKey.Right,"巡回"),(VirtualKey.Down,"東へ"),(VirtualKey.Right,"数える"),(VirtualKey.Up,"巡回"),(VirtualKey.Up,"Root")}){
                await this.Press(Key);
                Equal(Name,this.Selected);
            }
        });
        var Edited=Original.Replace("Do<追う>().When( B.距離<5 )","Do<歩く>().When( B.距離<5,BehaviorAbort.Self )",StringComparison.Ordinal)
            .Replace("        数える\n    );","        数える,\n        一息\n    );",StringComparison.Ordinal).Replace("M.回数+1);\n","M.回数+1);\n    static BehaviorNode 一息=>Wait(0.5f);\n",StringComparison.Ordinal);
        await this.Case("保存しても、触っていない所は改行の種類まで変わらない",async()=>{
            await this.Press(VirtualKey.S,VirtualKey.Control);
            Equal(false,this.Unsaved);
            Equal(Edited,this.Saved(Source));
            Require(this.PaneButton("元に戻す（Ctrl+Z）").IsEnabled,"保存すると、元に戻せなくなった");
        });
        await this.Case("動かした場所は、隣のファイルだけに書く",async()=>{
            var Written=File.GetLastWriteTimeUtc(this.PathOf(Source));
            var (Before,Child,Alone)=(this.Center(this.Card("巡回")),this.Center(this.Card("東へ")),this.Center(this.Card("追跡")));
            await this.Drag(Before,new(Before.X+60,Before.Y+40));
            Equal(true,this.Unsaved);
            // 下のノードも一緒に動き、ほかのノードは動かない。
            Equal((60.0,40.0),Moved(Before,this.Center(this.Card("巡回"))));
            Equal((60.0,40.0),Moved(Child,this.Center(this.Card("東へ"))));
            Equal((0.0,0.0),Moved(Alone,this.Center(this.Card("追跡"))));
            await this.Push(this.Find<Button>("SaveButton"));
            Equal(Written,File.GetLastWriteTimeUtc(this.PathOf(Source)));
            Require(this.Saved(Source+".graph.json").Contains("巡回",StringComparison.Ordinal),"場所を書いていない");
            await this.Open(Other);
            await this.Open(Source);
            await this.Push(this.Tab);
            // 切り替えた時の動きが終わるまで待つ。
            await Until(()=>Moved(Before,this.Center(this.Card("巡回")))==(60.0,40.0),"開き直すと、場所が違う");
            await this.Picture("moved");
        });
        await this.Case("保存した名前を変えると、前の名前の印が付く",async()=>{
            await this.Click(this.Card("数える"));
            await this.Type("名前","覚える",VirtualKey.Enter);
            await this.Push(this.Find<Button>("SaveButton"));
            Equal(Edited.Replace("        数える,","        覚える,",StringComparison.Ordinal).Replace("    static BehaviorNode 数える","    [FormerName(\"数える\")]\n    static BehaviorNode 覚える",StringComparison.Ordinal),this.Saved(Source));
        });
        await this.Case("コードで直すと、グラフも変わる。間違いは、そのノードに理由が出る",async()=>{
            await this.Push(this.Find<ToggleButton>("SourceTab"));
            var Box=this.Find<TextBox>("Code");
            Box.Text=Box.Text.Replace("Sequence(","Selector(",StringComparison.Ordinal).Replace("一息=>Wait(0.5f)","一息=>Invert()",StringComparison.Ordinal);
            await this.Push(this.Tab);
            Require(AutomationProperties.GetName(this.Card("巡回")).StartsWith("ノード 巡回 選ぶ",StringComparison.Ordinal),"グラフが古い");
            Require(AutomationProperties.GetName(this.Card("一息")).Contains("間違い: ",StringComparison.Ordinal),"理由が出ない");
            await this.Picture("wrong");
            await this.Click(this.Card("一息"));
            await this.Press(VirtualKey.Delete);
            Require(!this.Cards.Any(static Item=>AutomationProperties.GetName(Item).Contains("間違い: ",StringComparison.Ordinal)),"消しても間違いが残る");
        });
        await this.Case("コードを見ると、宣言が選ばれる",async()=>{
            await this.Click(this.Card("東へ"));
            await this.Push(Descendants(this.Page).OfType<Button>().Single(static Item=>AutomationProperties.GetName(Item).StartsWith("コードを見る",StringComparison.Ordinal)));
            Equal("static BehaviorNode 東へ=>Do(new 歩く{行き先=B.東});",this.Find<TextBox>("Code").SelectedText);
            await this.Push(this.Tab);
        });
        await this.Case("実行中のノードに、色と言葉が付く",async()=>{
            var Watched=Path.Combine(Output,"watch.json");
            void Write(params string[] Items)=>File.WriteAllText(Watched,"{\"version\":1,\"graphs\":["+string.Join(",",Items)+"]}");
            static string Item(string Graph,string Entity,params string[] Names)=>$$"""{"graph":"{{Graph}}","entity":"{{Entity}}","tick":1,"result":"Running","running":[{{string.Join(",",Names.Select(static Name=>"\""+Name+"\""))}}]}""";
            Write(Item("Sample.見張り","1:1","Root","巡回","東へ"),Item("Sample.見張り","2:1","Root","追跡"),Item("Sample.別","3:1","数える"));
            this.Page.WatchGraph(Watched);
            await Until(()=>this.Running=="Root,巡回,東へ","動いているノードが出ない");
            Equal(Windows.UI.Color.FromArgb(255,0xF0,0xB3,0x5A),((SolidColorBrush)Descendants(this.Card("東へ")).OfType<Border>().First().BorderBrush).Color);
            await this.Picture("running");
            await this.Choose("動きを見る物","2:1");
            Equal("Root,追跡",this.Running);
            Write(Item("Sample.見張り","2:1","Root","巡回","覚える"));
            await Until(()=>this.Running=="Root,巡回,覚える","新しい様子にならない");
            this.Page.StopGraphWatch(Watched);
            Equal("",this.Running);
            Equal(false,File.Exists(Watched));
        });
        await this.Case("グラフの無いファイルへ移ると、タブが消えてコードに戻る",async()=>{
            await this.Open(Other);
            Equal(Visibility.Collapsed,this.Tab.Visibility);
            Equal(true,this.Find<ToggleButton>("SourceTab").IsChecked);
            Equal(Visibility.Visible,this.Find<Grid>("SourceDock").Visibility);
        });
    }

    // ---- 画面を読む ----

    private T Find<T>(string Name) where T:FrameworkElement=>(T)this.Page.FindName(Name);
    private ToggleButton Tab=>this.Find<ToggleButton>("GraphTab");
    /// <summary>同じ名前が隠れた窓にもあるときは、見えている方。空のお知らせのように隠れた物しか無いときは、それを返す。</summary>
    private T Named<T>(string Name) where T:FrameworkElement{
        var Found=Descendants(this.Page).OfType<T>().Where(Item=>AutomationProperties.GetName(Item)==Name).ToArray();
        return Found.SingleOrDefault(AssetReferenceProbe.IsShown)??Found.Single();
    }
    /// <summary>行動のグラフのタブの中のボタン。同じ名前のボタンが、ほかのタブにもある。</summary>
    private Button PaneButton(string Name)=>Descendants(Descendants(this.Page).Single(static Item=>Item.GetType().Name=="BehaviorGraphPane")).OfType<Button>().Single(Item=>AutomationProperties.GetName(Item)==Name);
    private ContentControl[] Cards=>[..Descendants(this.Page).OfType<ContentControl>().Where(static Item=>AutomationProperties.GetName(Item).StartsWith("ノード ",StringComparison.Ordinal))];
    private static string NameOf(FrameworkElement Card)=>AutomationProperties.GetName(Card).Split(' ')[1];
    private ContentControl Card(string Name)=>this.Cards.Single(Item=>NameOf(Item)==Name);
    private string Running=>string.Join(",",this.Cards.Where(static Item=>AutomationProperties.GetName(Item).EndsWith(" 実行中",StringComparison.Ordinal)).Select(NameOf));
    private string Wires=>string.Join(",",Descendants(this.Page).OfType<Microsoft.UI.Xaml.Shapes.Path>().Select(static Item=>Item.Tag).OfType<(string From,string To)>().Select(static Item=>Item.From+">"+Item.To));
    private bool Unsaved=>this.Find<FrameworkElement>("UnsavedMark").Visibility==Visibility.Visible;
    private string Code=>Lines(this.Find<TextBox>("Code").Text);
    private string Selected=>this.FocusedItem is ContentControl Item&&this.Cards.Contains(Item)?NameOf(Item):"なし";
    private DependencyObject? FocusedItem=>FocusManager.GetFocusedElement(this.Page.XamlRoot!) as DependencyObject;
    private string Focused=>this.FocusedItem is {} Item?AutomationProperties.GetName(Item):"";
    private static string Lines(string Text)=>Text.ReplaceLineEndings("\n");
    private void CodeIs(params (string From,string To)[] Changes){
        var Expected=Lines(Original);
        foreach(var (From,To) in Changes){Expected=Expected.Replace(From,To,StringComparison.Ordinal);}
        Equal(Expected,this.Code);
    }
    private string PathOf(string Name)=>Path.Combine(this.Folder,Name);
    private string Saved(string Name)=>File.ReadAllText(this.PathOf(Name));
    private Point Center(FrameworkElement Item)=>Item.TransformToVisual(this.Page).TransformPoint(new(Item.ActualWidth/2,Item.ActualHeight/2));
    private static (double,double) Moved(Point From,Point To)=>(Math.Round(To.X-From.X),Math.Round(To.Y-From.Y));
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
            await this.Picture("fail-"+this.Failed);
        }
    }
    private static void Require(bool Condition,string Message){
        if(!Condition){throw new InvalidDataException(Message);}
    }
    private static void Equal<T>(T Expected,T Actual)=>Require(EqualityComparer<T>.Default.Equals(Expected,Actual),$"「{Expected}」のはずが「{Actual}」");
    private static async Task Until(Func<bool> Condition,string Message){
        for(var Count=0;Count<100;Count++){
            if(Condition()){return;}
            await Task.Delay(30);
        }
        throw new InvalidDataException(Message);
    }
    private async Task Settle(){
        await Task.Delay(40);
        this.Page.UpdateLayout();
        await Task.Delay(20);
    }
    private async Task Open(string Name){
        this.Page.OpenFile(Name);
        await Until(()=>this.Find<TextBlock>("FileTitle").Text==Name,Name+" が開かない");
        await this.Settle();
    }
    private async Task Push(string Name){
        if(Name.StartsWith("足す ",StringComparison.Ordinal)){
            await this.Push(this.Named<Button>("ノードを足す"));
            var Item=VisualTreeHelper.GetOpenPopupsForXamlRoot(this.Page.XamlRoot)
                .SelectMany(Popup=>Descendants(Popup.Child)).OfType<Button>()
                .Single(Button=>AutomationProperties.GetName(Button)==Name);
            await this.Push(Item);
            return;
        }
        await this.Push(this.Named<Button>(Name));
    }
    private async Task Push(ButtonBase Target){
        Require(Target.IsEnabled,"押せない");
        Target.Focus(FocusState.Programmatic);
        await this.Settle();
        if(Target is ToggleButton Toggle){
            await this.Click(Toggle);
            return;
        }
        ((IInvokeProvider)new ButtonAutomationPeer((Button)Target)).Invoke();
        await this.Settle();
    }
    private async Task Choose(string Name,string Value){
        var Box=this.Named<ComboBox>(Name);
        Require(((IEnumerable<string>)Box.ItemsSource).Contains(Value),$"「{Name}」に「{Value}」が無い");
        Box.SelectedItem=Value;
        await this.Settle();
    }
    /// <summary>欄の文字を書き替える。確定するキーを渡さなければ、ほかの所へ移って確定する。</summary>
    private async Task Type(string Name,string Value,VirtualKey? Then=null){
        var Box=this.Named<TextBox>(Name);
        Box.Focus(FocusState.Programmatic);
        Box.Text=Value;
        await this.Settle();
        if(Then is {} Key){await this.Press(Key);}
    }
    private async Task Press(VirtualKey Key,params VirtualKey[] Held){
        InjectedInputKeyboardInfo Info(VirtualKey Item,bool Up)=>new(){VirtualKey=(ushort)Item,KeyOptions=Up?InjectedInputKeyOptions.KeyUp:InjectedInputKeyOptions.None};
        foreach(var Item in Held.Append(Key)){this.Injector.InjectKeyboardInput([Info(Item,false)]);}
        foreach(var Item in Held.Append(Key).Reverse()){this.Injector.InjectKeyboardInput([Info(Item,true)]);}
        await this.Settle();
    }
    /// <summary>入力の注入は、前の位置からの差で動かす。</summary>
    private void Mouse(Point At){
        var (X,Y)=((int)Math.Round(At.X),(int)Math.Round(At.Y));
        this.Injector.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.Move,DeltaX=X-this.Pointer.X,DeltaY=Y-this.Pointer.Y}]);
        this.Pointer=(X,Y);
    }
    private void MouseButton(InjectedInputMouseOptions Button)=>this.Injector.InjectMouseInput([new(){MouseOptions=Button}]);
    private Task Click(FrameworkElement Item){
        var At=this.Center(Item);
        return this.Drag(At,At);
    }
    private async Task Drag(Point From,Point To){
        this.Mouse(From);
        await Task.Delay(20);
        this.MouseButton(InjectedInputMouseOptions.LeftDown);
        await Task.Delay(20);
        if(From!=To){
            this.Mouse(new Point((From.X+To.X)/2,(From.Y+To.Y)/2));
            await Task.Delay(20);
            this.Mouse(To);
            await Task.Delay(20);
        }
        this.MouseButton(InjectedInputMouseOptions.LeftUp);
        await this.Settle();
    }
    private async Task Picture(string Name){
        this.Page.UpdateLayout();
        await Task.Delay(60);
        var Bitmap=new RenderTargetBitmap();
        await Bitmap.RenderAsync(this.Page);
        using var Image=SKImage.FromPixelCopy(new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),(await Bitmap.GetPixelsAsync()).ToArray());
        using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
        var FileName=Path.Combine(Output,"behavior-graph-"+Name+".png");
        File.WriteAllBytes(FileName,Png.ToArray());
        Console.WriteLine("画面を保存しました: "+FileName);
    }
}
