using AIGameEngine.Studio;

namespace AIGameEngine.Authoring.Tests;

public sealed class DockLayoutTests{
    private static DockTabs Tabs(double Weight,params string[] Panes)=>new(Weight,Panes,Panes[0]);
    /// <summary>上に「3D・コード」と「一覧／詳細」、下に「素材・ログ」。</summary>
    private static DockLayout Sample()=>new(new DockSplit(1,false,[
        new DockSplit(.7,true,[Tabs(.8,"view","code"),new DockSplit(.2,false,[Tabs(.4,"tree"),Tabs(.6,"detail","chat")])]),
        Tabs(.3,"files","log"),
    ]),[]);
    private static string Text(DockNode? Node)=>Node switch{
        DockTabs Tabs=>$"{Tabs.Weight:0.##}[{string.Join(',',Tabs.Panes.Select(Pane=>Pane==Tabs.Active?Pane+"*":Pane))}]",
        DockSplit Split=>$"{Split.Weight:0.##}{(Split.Columns?"横":"縦")}({string.Join(' ',Split.Children.Select(Text))})",
        _=>"なし",
    };
    private const string SampleText="1縦(0.7横(0.8[view*,code] 0.2縦(0.4[tree*] 0.6[detail*,chat])) 0.3[files*,log])";

    [Fact,Trait("Category","Unit")]public void Activate(){
        var Layout=Sample().Activate("code");
        Assert.True(Layout.IsShown("code"));
        Assert.False(Layout.IsShown("view"));
        Assert.True(Layout.IsShown("tree"));
        Assert.False(Layout.IsShown("いない窓"));
    }

    [Fact,Trait("Category","Unit")]public void Close(){
        {
            //手前の窓を閉じると、左隣が手前になる。
            Assert.Equal(["view"],Sample().Activate("code").Close("code").GroupOf("view")!.Panes);
            Assert.True(Sample().Activate("code").Close("code").IsShown("view"));
        }
        {
            //最後の 1 つを閉じると、空いた枠が消えて、残りが広がる。
            Assert.Equal("1縦(0.7横(0.8[view*,code] 0.2[detail*,chat]) 0.3[files*,log])",Text(Sample().Close("tree").Root));
        }
        {
            //同じ向きになった入れ子は、割合を保ってほどける。
            var Layout=Sample().Close("view").Close("code");
            Assert.Equal("1縦(0.28[tree*] 0.42[detail*,chat] 0.3[files*,log])",Text(Layout.Root));
        }
        {
            //全部閉じても壊れず、また開ける。
            var Empty=Sample().Panes.Aggregate(Sample(),(Layout,Pane)=>Layout.Close(Pane));
            Assert.Null(Empty.Root);
            Assert.Equal("1[view*]",Text(Empty.Open("view",Sample()).Root));
        }
    }

    [Fact,Trait("Category","Unit")]public void Dock(){
        {
            //同じ場所のタブに加えると、手前に出る。
            var Layout=Sample().Dock("log","tree",DockSide.Center);
            Assert.Equal("1縦(0.7横(0.8[view*,code] 0.2縦(0.4[tree,log*] 0.6[detail*,chat])) 0.3[files*])",Text(Layout.Root));
        }
        {
            //同じ向きの枠の中では、相手の場所を半分に分ける。
            var Layout=Sample().Dock("log","view",DockSide.Left);
            Assert.Equal("1縦(0.7横(0.4[log*] 0.4[view*,code] 0.2縦(0.4[tree*] 0.6[detail*,chat])) 0.3[files*])",Text(Layout.Root));
        }
        {
            //自分のタブの組の横にも出せる。
            var Layout=Sample().Dock("code","code",DockSide.Bottom);
            Assert.Equal("1縦(0.7横(0.8縦(0.5[view*] 0.5[code*]) 0.2縦(0.4[tree*] 0.6[detail*,chat])) 0.3[files*,log])",Text(Layout.Root));
        }
        {
            //1 つだけの場所の横に、その窓自身は付けられない。
            Assert.Equal(SampleText,Text(Sample().Dock("tree","tree",DockSide.Right).Root));
            Assert.Equal(SampleText,Text(Sample().Dock("tree","いない窓",DockSide.Right).Root));
        }
        {
            //どう動かしても、窓は減りも増えもしない。
            var Layout=Sample();
            var Names=Layout.Panes.Order().ToArray();
            foreach(var Pane in Names){
                foreach(var Beside in Names){
                    foreach(var Side in Enum.GetValues<DockSide>()){
                        Layout=Layout.Dock(Pane,Beside,Side);
                        Assert.Equal(Names,Layout.Panes.Order());
                    }
                }
            }
        }
    }

    [Fact,Trait("Category","Unit")]public void Reorder(){
        Assert.Equal(["code","view"],Sample().Reorder("view",1).GroupOf("view")!.Panes);
        Assert.Equal(["code","view"],Sample().Reorder("code",-3).GroupOf("view")!.Panes);
        Assert.Equal(SampleText,Text(Sample().Reorder("いない窓",0).Root));
    }

    [Fact,Trait("Category","Unit")]public void DockEdge(){
        Assert.Equal("1横(0.25[log*] 0.75縦(0.7横(0.8[view*,code] 0.2縦(0.4[tree*] 0.6[detail*,chat])) 0.3[files*]))",Text(Sample().DockEdge("log",DockSide.Left).Root));
        Assert.Equal("1縦(0.56横(0.8[view*,code] 0.2縦(0.4[tree*] 0.6[detail*,chat])) 0.24[files*] 0.2[log*])",Text(Sample().DockEdge("log",DockSide.Bottom,.2).Root));
    }

    [Fact,Trait("Category","Unit")]public void Float(){
        var Layout=Sample().Float("log",10,20,300,200);
        Assert.Equal(["files"],Layout.GroupOf("files")!.Panes);
        Assert.Equal(300,Layout.FloatOf("log")!.Width);
        {
            //動かした窓は、いちばん手前（最後）になる。
            var Two=Layout.Float("tree",0,0,300,200).MoveFloat("log",50,60,400,250);
            Assert.Equal(["tree","log"],Two.Floats.Select(Item=>Item.Tabs.Active));
            Assert.Equal(50,Two.FloatOf("log")!.X);
        }
        {
            //浮いた窓の横へ付けようとしたら、その窓のタブに加える。
            Assert.Equal(["log","tree"],Layout.Dock("tree","log",DockSide.Left).FloatOf("log")!.Tabs.Panes);
        }
        {
            //浮いた窓を元の並びへ戻せる。
            var Back=Layout.Dock("log","files",DockSide.Center);
            Assert.Empty(Back.Floats);
            Assert.Equal(["files","log"],Back.GroupOf("log")!.Panes);
        }
    }

    [Fact,Trait("Category","Unit")]public void Open(){
        {
            //閉じた窓を 1 つずつ開き直すと、並びも割合も元へ戻る。
            foreach(var Pane in Sample().Panes.ToArray()){
                var Back=Sample().Close(Pane).Open(Pane,Sample());
                Assert.Equal(Text(Sample().Activate(Pane).Root),Text(Back.Root));
            }
        }
        {
            //同じタブの仲間も閉じていれば、隣の場所から割り出す。
            var Layout=Sample().Close("files").Close("log");
            Assert.Equal("1横(0.8[view*,code] 0.2縦(0.4[tree*] 0.6[detail*,chat]))",Text(Layout.Root));
            Assert.Equal("1縦(0.7横(0.8[view*,code] 0.2縦(0.4[tree*] 0.6[detail*,chat])) 0.3[log*])",Text(Layout.Open("log",Sample()).Root));
        }
        {
            //隣が全部閉じていれば、1 つ外側の隣を使う。
            var Layout=Sample().Close("tree").Close("detail").Close("chat").Open("detail",Sample());
            Assert.Equal("1縦(0.7横(0.8[view*,code] 0.2[detail*]) 0.3[files*,log])",Text(Layout.Root));
        }
        {
            //もう開いている窓は、手前に出すだけ。
            Assert.Equal(Text(Sample().Activate("chat").Root),Text(Sample().Open("chat",Sample()).Root));
        }
        {
            //元の並びにない窓は、下の端に開く。
            Assert.True(Sample().Open("新しい窓",Sample()).IsShown("新しい窓"));
        }
        {
            //浮いていた窓は、同じ場所に浮いて開く。
            var Home=Sample().Float("log",10,20,300,200);
            Assert.Equal(20,Home.Close("log").Open("log",Home).FloatOf("log")!.Y);
        }
        {
            //外へ出した窓は、閉じて開き直すと、同じ場所の外に出る。
            var Out=new DockLayout(new DockTabs(1,["view","side"],"view"),[]).Float("side",-50,60,400,300,Outside:true);
            var Again=Out.Close("side").Open("side",Out);
            Assert.Equal(Out.ToJson(),Again.ToJson());
            Assert.True(Again.FloatOf("side")!.Outside);
        }
        {
            //並べてあった窓は、仲間が外にいても、並びの中に開く。
            var Home=new DockLayout(new DockSplit(1,true,[new DockTabs(.7,["view","tool"],"view"),new DockTabs(.3,["tree"],"tree")]),[]);
            var Made=Home.Close("tool").Float("view",0,0,400,300,Outside:true).Open("tool",Home);
            Assert.Null(Made.FloatOf("tool"));
            Assert.Equal(["view"],Made.FloatOf("view")!.Tabs.Panes);
        }
    }

    [Fact,Trait("Category","Unit")]public void BringIn(){
        {
            //外の窓は元の場所へ戻り、中で浮いた窓はそのまま残る。
            var Layout=Sample().Float("detail",2000,0,300,200,Outside:true).Float("log",10,10,300,200);
            var Back=Layout.BringIn(Sample());
            Assert.Null(Back.FloatOf("detail"));
            Assert.Contains("chat",Back.GroupOf("detail")!.Panes);
            Assert.NotNull(Back.FloatOf("log"));
        }
        {
            //その窓を外に置いている並びには合わせず、次の並びに合わせる。
            var Away=Sample().Float("tree",2000,0,300,200,Outside:true);
            Assert.Null(Away.BringIn(Away,Sample()).FloatOf("tree"));
            Assert.True(Away.BringIn(Away,Sample()).Contains("tree"));
        }
        {
            //どの並びにもない窓は閉じる。
            Assert.False(Sample().Float("home",0,0,300,200,Outside:true).BringIn(Sample()).Contains("home"));
        }
    }

    [Fact,Trait("Category","Unit")]public void SameAs(){
        {
            //手前のタブの違いは数えない。
            Assert.True(Sample().SameAs(Sample().Activate("code")));
            Assert.True(new DockLayout(null,[]).SameAs(new(null,[])));
        }
        {
            //割合、タブの順番、閉じた窓、浮いた窓の場所の違いは数える。
            Assert.False(Sample().SameAs(Sample().Resize([],0,.1)));
            Assert.False(Sample().SameAs(Sample().Reorder("code",0)));
            Assert.False(Sample().SameAs(Sample().Close("tree")));
            Assert.False(Sample().SameAs(new(null,[])));
            var Floated=Sample().Float("log",10,10,300,200);
            Assert.True(Floated.SameAs(DockLayout.Parse(Floated.ToJson())!));
            Assert.False(Floated.SameAs(Floated.MoveFloat("log",20,10,300,200)));
            Assert.False(Floated.SameAs(Sample().Float("log",10,10,300,200,Outside:true)));
        }
    }

    [Fact,Trait("Category","Unit")]public void Resize(){
        Assert.Equal("1縦(0.6横(0.8[view*,code] 0.2縦(0.4[tree*] 0.6[detail*,chat])) 0.4[files*,log])",Text(Sample().Resize([],0,-.1).Root));
        Assert.Equal("1縦(0.7横(0.8[view*,code] 0.2縦(0.5[tree*] 0.5[detail*,chat])) 0.3[files*,log])",Text(Sample().Resize([0,1],0,.1).Root));
        //端まで動かしても、消えない。
        Assert.Equal("1縦(0.95横(0.8[view*,code] 0.2縦(0.4[tree*] 0.6[detail*,chat])) 0.05[files*,log])",Text(Sample().Resize([],0,5).Root));
    }

    [Fact,Trait("Category","Unit")]public void Keep(){
        var Doubled=new DockLayout(new DockSplit(1,true,[Tabs(.5,"view","古い窓"),Tabs(.5,"view","tree")]),[]);
        Assert.Equal("1横(0.5[view*] 0.5[tree*])",Text(Doubled.Keep(new HashSet<string>{"view","tree"}).Root));
    }

    [Fact,Trait("Category","Unit")]public void Parse(){
        var Layout=Sample().Activate("chat").Float("log",10,20,300,200);
        var Read=DockLayout.Parse(Layout.ToJson())!;
        Assert.Equal(Layout.ToJson(),Read.ToJson());
        Assert.Equal(Text(Layout.Root),Text(Read.Root));
        foreach(var Broken in new[]{null,"","{","[]","{\"root\":{\"weight\":1}}","{\"root\":{\"weight\":\"a\",\"panes\":[]}}","{\"root\":null,\"floats\":[{}]}"}){Assert.Null(DockLayout.Parse(Broken));}
    }
}

public sealed class DockArrangementTests{
    private static readonly DockLayout Two=new(new DockSplit(1,true,[new DockTabs(.75,["view"],"view"),new DockTabs(.25,["tree","detail"],"tree")]),[]);

    [Fact,Trait("Category","Unit")]public void Of(){
        {
            //場所と境で、すき間なく全体を埋める。
            var Made=DockArrangement.Of(Two,1004,500,4);
            Assert.Equal(new DockArea(0,0,750,500),Made.Places[0].Area);
            Assert.Equal(new DockArea(754,0,250,500),Made.Places[1].Area);
            Assert.Equal(new DockArea(750,0,4,500),Made.Dividers.Single().Area);
            Assert.Equal(1000,Made.Dividers.Single().Length);
        }
        {
            //1 つだけを広げる。
            var Made=DockArrangement.Of(Two,1000,500,4,"detail");
            Assert.Equal(new DockArea(0,0,1000,500),Made.Places.Single().Area);
        }
        {
            //浮いた窓は、画面の外へ出ない。
            var Made=DockArrangement.Of(Two.Float("detail",5000,-20,300,200),1000,500,4);
            Assert.Equal(new DockArea(700,0,300,200),Made.Places.Single(Place=>Place.Floating).Area);
        }
        {
            //外へ出した窓は、Studio の中に場所を取らない。
            var Made=DockArrangement.Of(Two.Float("detail",5000,-20,300,200,Outside:true),1000,500,4);
            Assert.DoesNotContain(Made.Places,static Place=>Place.Tabs.Panes.Contains("detail"));
        }
        {
            //大きさがまだ決まっていないときも、壊れない。
            Assert.Equal(2,DockArrangement.Of(Two,0,0,4).Places.Length);
        }
    }

    [Fact,Trait("Category","Unit")]public void Share(){
        Assert.Equal([750,250],DockArrangement.Share([.75,.25],1000,100));
        Assert.Equal([900,100],DockArrangement.Share([.98,.02],1000,100));
        Assert.Equal([98,2],DockArrangement.Share([.98,.02],100,100));
    }

    [Fact,Trait("Category","Unit")]public void Drop(){
        var Made=DockArrangement.Of(Two,1004,500,4);
        {
            //中央の目印では、タブに加える。
            var Target=Made.Drop("tree",375,250,1004,500,30)!;
            Assert.Equal(("view",DockSide.Center),(Target.Beside,Target.Side));
        }
        {
            //右の目印では、右半分を見せる。
            var Target=Made.Drop("tree",375+38,250,1004,500,30)!;
            Assert.Equal(DockSide.Right,Target.Side);
            Assert.Equal(new DockArea(375,0,375,500),Target.Preview);
        }
        {
            //タブの並びの上でも、タブに加える。
            Assert.Equal(DockSide.Center,Made.Drop("tree",100,10,1004,500,30)!.Side);
        }
        {
            //全体の端の目印。
            var Target=Made.Drop("tree",20,250,1004,500,30)!;
            Assert.Equal((null,DockSide.Left),(Target.Beside,Target.Side));
        }
        {
            //目印でない場所では、どこにも付かない。
            Assert.Null(Made.Drop("tree",100,400,1004,500,30));
        }
        {
            //1 つだけの窓を、自分の場所には離せない。
            Assert.DoesNotContain(Made.Targets("view",375,250,1004,500),Target=>Target.Beside!=null);
        }
        {
            //浮いた窓をつかんだときは、自分に隠れた真下の窓へ付けられる。
            var Floated=DockArrangement.Of(Two.Float("tree",200,100,400,300),1004,500,4);
            var Target=Floated.Drop("tree",375,250,1004,500,30)!;
            Assert.Equal(("view",DockSide.Center),(Target.Beside,Target.Side));
        }
    }
}
