using System.Numerics;
using CSharpGameEngine.Ui;
using static CSharpGameEngine.Tests.UiMenuSamples;
namespace CSharpGameEngine.Tests;
/// <summary>並べた位置、押せる場所、描く物の並び。位置の答えは、見本の値から手で計算した。</summary>
public class UiMenuLayoutSpec{
    private static readonly Vector2 Wide=new(1920f,1080f);
    private static UiMenuState At(string Path,string Selected)=>new(Path,Selected);
    private static UiMenuLayout Lay(UiMenu Menu,UiMenuState State,UiMenuScroll?Scroll=null)=>UiMenuLayout.Create(Menu,State,Wide,Measure,Scroll);
    private static (float X,float Y,float Width,float Height)Of(UiBox?Box)=>(Box!.Place.X,Box.Place.Y,Box.Size.X,Box.Size.Y);
    private static UiBox Inner(UiMenuLayout Layout,string Name,string Part)=>Layout.Row(Name)!.Children.Single(Child=>Child.Inner==Part);
    private static List<UiDraw>Paint(UiMenu Menu,UiMenuState State,string Hovered="",string Pressed=""){
        var Result=new List<UiDraw>();
        UiMenuPainter.Paint(Menu,State,Lay(Menu,State),Hovered,Pressed,Measure,Result);
        return Result;
    }

    [Fact,Trait("Category","Unit")]
    public void 見本1の位置は手計算と一致する(){
        var Menu=Standard();
        var Layout=Lay(Menu,At("ファイル/開き直す","自動"));
        //帯：画面の幅、高さ 40。「ファイル」は 12+88+33+12、2 字の行は 12+44+12
        Assert.Equal((0f,0f,1920f,40f),Of(Layout.Surface("主メニュー")));
        Assert.Equal((0f,0f,145f,40f),Of(Layout.Row("ファイル")));
        Assert.Equal((145f,0f,68f,40f),Of(Layout.Row("道具")));
        Assert.Equal((213f,0f,68f,40f),Of(Layout.Row("設定")));
        //一覧：帯の下。一番広い行は「上書き保存 (S)」の 22+110+33 に、左右 12 ずつ
        Assert.Equal((0f,40f,197f,168f),Of(Layout.Surface("ファイル")));
        Assert.Equal((4f,44f,189f,40f),Of(Layout.Row("新規作成")));
        Assert.Equal((4f,84f,189f,40f),Of(Layout.Row("別の窓で開く")));
        Assert.Equal((4f,124f,189f,40f),Of(Layout.Row("上書き保存")));
        Assert.Equal((4f,164f,189f,40f),Of(Layout.Row("開き直す")));
        //中の部品：印は字の大きさの四角。label が余りを取り、後ろは右端へ寄る。字は縦の中央（高さ 33）
        Assert.Equal((16f,133f,22f,22f),Of(Inner(Layout,"上書き保存","icon")));
        Assert.Equal((38f,127.5f,110f,33f),Of(Inner(Layout,"上書き保存","label")));
        Assert.Equal((148f,127.5f,33f,33f),Of(Inner(Layout,"上書き保存","access")));
        Assert.Equal((159f,173f,22f,22f),Of(Inner(Layout,"開き直す","arrow")));
        //その中の一覧：開いた行の右上
        Assert.Equal((193f,164f,87f,88f),Of(Layout.Surface("開き直す")));
        Assert.Equal((197f,168f,79f,40f),Of(Layout.Row("自動")));
        Assert.Equal((197f,208f,79f,40f),Of(Layout.Row("UTF-8")));
        //show が false の部品と、開いていないメニューは出ない
        Assert.Null(Layout.Row("所持金"));
        Assert.Null(Layout.Surface("道具"));
        //説明は、選んでいる物にある時だけ、左下に出る
        Assert.Null(Layout.Made(UiKind.HelpLine));
        Assert.Equal((0f,1034f,156f,46f),Of(Lay(Menu,At("ファイル","上書き保存")).Made(UiKind.HelpLine)));
    }

    [Theory,Trait("Category","Unit")]
    [InlineData(1920f,1080f,1f)][InlineData(2520f,1080f,1f)][InlineData(1080f,1920f,1f)][InlineData(1080f,1080f,1f)][InlineData(640f,480f,1f)][InlineData(1920f,1080f,1.5f)][InlineData(1080f,1920f,1.5f)]
    public void はみ出しと重なりと届かない項目が無い(float Width,float Height,float Letters){
        string Theme(string Json)=>Json.Replace("\"size\": 22",$"\"size\": {22f*Letters}").Replace("\"size\":20",$"\"size\":{20f*Letters}").Replace("\"height\": 40",$"\"height\": {40f*Letters}").Replace("\"height\":40",$"\"height\":{40f*Letters}");
        var Long=InMenu(Submenu("長い",[.. Enumerable.Range(0,60).Select(Index=>Item("行"+Index))])+","+Item("次"));
        var Menus=Looks.Select(Look=>UiMenuSamples.Menu(Everything,Theme(Look.Rules)))
            .Append(UiMenuSamples.Menu(Long,Theme(Looks[0].Rules))).Append(UiMenuSamples.Menu(Long,Theme(Looks[1].Rules)))
            .Append(new(Samples.Screen(Samples.Text("メニュー.cgeui")),Samples.Look(Theme(Samples.Text("標準.cgeuitheme")))));
        foreach(var Menu in Menus){
            foreach(var State in Explore(Menu)){
                var Layout=UiMenuLayout.Create(Menu,State,new(Width,Height),Measure);
                if(State.Selected.Length>0){ Assert.NotNull(Layout.Row(State.Selected)); }
                foreach(var Opened in Menu.Opened(State)){
                    var Rows=Menu.ItemsOf(Opened).Select(Part=>Layout.Row(Part.Name)).OfType<UiBox>().ToArray();
                    for(var Index=0;Index<Rows.Length;Index++){
                        var Row=Rows[Index];
                        Assert.True(Row.Place.X>=-0.01f&&Row.Place.Y>=-0.01f&&Row.Place.X+Row.Size.X<=Width+0.01f&&Row.Place.Y+Row.Size.Y<=Height+0.01f,$"{State} の {Row.Part!.Name} が画面の外にある。{Row.Place} {Row.Size}");
                        foreach(var Part in Row.Children){
                            Assert.True(Part.Place.X>=Row.Place.X-0.01f&&Part.Place.Y>=Row.Place.Y-0.01f&&Part.Place.X+Part.Size.X<=Row.Place.X+Row.Size.X+0.01f&&Part.Place.Y+Part.Size.Y<=Row.Place.Y+Row.Size.Y+0.01f,$"{State} の {Row.Part!.Name} の {Part.Inner} が行からはみ出す。");
                        }
                        foreach(var Other in Rows[(Index+1)..]){
                            var Apart=Row.Place.X+Row.Size.X<=Other.Place.X+0.01f||Other.Place.X+Other.Size.X<=Row.Place.X+0.01f||Row.Place.Y+Row.Size.Y<=Other.Place.Y+0.01f||Other.Place.Y+Other.Size.Y<=Row.Place.Y+0.01f;
                            Assert.True(Apart,$"{State} の {Row.Part!.Name} と {Other.Part!.Name} が重なる。");
                        }
                    }
                }
            }
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 長い一覧は選んだ行が見えるように一行ずつ送る(){
        var Items=string.Join(",",Enumerable.Range(0,30).Select(Index=>Item("行"+Index)));
        var Menu=UiMenuSamples.Menu(InMenu(Items),"""{"menu":{"rows":5,"padding":4},"item":{"height":40,"size":20}}""");
        var Scroll=new UiMenuScroll();
        string[]Shown(string Selected){
            var Layout=Lay(Menu,At("",Selected),Scroll);
            Assert.Equal(208f,Layout.Surface("外")!.Size.Y);
            return [.. Menu.ItemsOf(Menu.Opened(default)[0]).Where(Part=>Layout.Row(Part.Name) is not null).Select(Part=>Part.Name)];
        }
        Assert.Equal(["行0","行1","行2","行3","行4"],Shown("行0"));
        Assert.Equal(["行0","行1","行2","行3","行4"],Shown("行4"));
        Assert.Equal(["行1","行2","行3","行4","行5"],Shown("行5"));
        Assert.Equal(["行1","行2","行3","行4","行5"],Shown("行2"));
        Assert.Equal(["行25","行26","行27","行28","行29"],Shown("行29"));
        Assert.Equal(["行0","行1","行2","行3","行4"],Shown("行0"));
        {
            //控えを捨てても、選んだ行は見える
            Assert.NotNull(Lay(Menu,At("","行17"),new()).Row("行17"));
        }
        {
            //車輪で送っている間は、選んだ行を追わない。行き過ぎない
            Scroll.FollowsSelection=false;
            Scroll.First["外"]=3;
            Assert.Equal(["行3","行4","行5","行6","行7"],Shown("行0"));
            Scroll.First["外"]=99;
            Assert.Equal(["行25","行26","行27","行28","行29"],Shown("行0"));
            Assert.Equal(25,Scroll.First["外"]);
        }
        {
            //rows が無ければ、画面に入るだけ。1080÷40 で 27 行
            var Free=UiMenuSamples.Menu(InMenu(Items),"""{"menu":{},"item":{"height":40,"size":20}}""");
            Assert.Equal(27,Enumerable.Range(0,30).Count(Index=>Lay(Free,At("","行0")).Row("行"+Index) is not null));
        }
        {
            //続きがある側の端に、印を 1 つずつ出す
            int Marks(string Selected)=>Paint(Menu,At("",Selected)).Count(Draw=>Draw.Kind==UiDrawKind.Fill);
            var OneEnd=Marks("行0");
            Assert.True(OneEnd>0);
            Assert.Equal(OneEnd*2,Marks("行10"));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 車輪は今のメニューを一行ずつ送り矢印で選んだ行へ戻る(){
        var Items=string.Join(",",Enumerable.Range(0,30).Select(Index=>Item("行"+Index)));
        var Menu=UiMenuSamples.Menu(InMenu(Items),"""{"menu":{"rows":5},"item":{"height":40,"size":20}}""");
        var Control=new UiMenuControl();
        var State=Menu.Settle(default);
        UiMenuLayout Shown()=>Lay(Menu,State,Control.Scroll);
        void Step(UiMenuInput Input)=>State=Control.Step(Menu,State,in Input,1f/60f,Shown(),[]);
        Step(new(Scroll:2f));
        Assert.Equal("行0",State.Selected);
        Assert.Null(Shown().Row("行1"));
        Assert.NotNull(Shown().Row("行6"));
        Step(new(MoveY:1f));
        Assert.Equal("行1",State.Selected);
        Assert.NotNull(Shown().Row("行1"));
        {
            //押したまま動かした時も、行の高さごとに 1 行送る。決定はしない
            var Point=Shown().Row("行3")!.Place+new Vector2(5f,20f);
            var Signals=new List<UiMenuSignal>();
            void Drag(Vector2 To,bool Held){ State=Control.Step(Menu,State,new(To,Held),1f/60f,Shown(),Signals); }
            Drag(Point,false);
            Drag(Point,true);
            Drag(Point-new Vector2(0f,81f),true);
            Assert.NotNull(Shown().Row("行7"));
            Drag(Point-new Vector2(0f,81f),false);
            Assert.Empty(Signals);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 下位メニューは書いた場所に出てはみ出す時は内側へ戻る(){
        var Screen=InMenu(Item("一")+","+Submenu("甲",Item("子1"),Item("子2")));
        //行は 100×40。外の一覧は (10,20) から始まる。甲は 2 行目
        UiMenuLayout Open(string Outer,string Sub="")=>Lay(UiMenuSamples.Menu(Screen,$$"""{"menu@1":{"x":10,"y":20{{Outer}} },"menu@2":{"x":3,"y":5{{Sub}} },"item":{"width":100,"height":40,"size":20} }"""),At("甲","子1"));
        Assert.Equal((13f,105f,100f,80f),Of(Open(",\"submenu\":\"below\"").Surface("甲")));
        Assert.Equal((113f,65f,100f,80f),Of(Open(",\"submenu\":\"beside\"").Surface("甲")));
        Assert.Equal((113f,65f,100f,80f),Of(Open("").Surface("甲")));
        Assert.Equal((13f,25f,100f,80f),Of(Open(",\"submenu\":\"over\"").Surface("甲")));
        Assert.NotNull(Open(",\"submenu\":\"over\"").Row("一"));
        {
            //replace の親は見えず、押せない
            var Layout=Open(",\"submenu\":\"replace\"");
            Assert.Equal((13f,25f,100f,80f),Of(Layout.Surface("甲")));
            Assert.Null(Layout.Row("一"));
            Assert.Null(Layout.Surface("外"));
            Assert.Null(Layout.HitAt(new(11f,21f)).Box);
        }
        {
            //下位の place は、親の書き方より強い。x と y で画面の外へ出る分は、内側へ戻す
            Assert.Equal((1820f,1000f,100f,80f),Of(Open(",\"submenu\":\"below\"",",\"place\":\"bottom-right\"").Surface("甲")));
            var Center=Open("",",\"place\":\"center\"").Surface("甲");
            Assert.Equal((913f,505f,100f,80f),Of(Center));
        }
        {
            //右と下の端では、内側へ戻す
            var Menu=UiMenuSamples.Menu(Screen,"""{"menu@1":{"place":"bottom-right"},"menu@2":{},"item":{"width":100,"height":40,"size":20}}""");
            Assert.Equal((1820f,1000f,100f,80f),Of(Lay(Menu,At("甲","子1")).Surface("甲")));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 余りと寄せ方と間と重ねた部品(){
        var Screen=InMenu("""{"kind":"item","name":"甲","text":"あ","help":"いう","value":99,"action":"押す"},{"kind":"item","name":"乙","text":"ああああ","action":"押す"}""");
        const string Rules="""{"menu":{"gap":6,"padding":[10,20],"align":"ALIGN"},"item":{"size":20,"gap":5,"padding":4,"parts":[["label","help"],"value"],"value":{"size":10}},"item#甲":{"height":100}}""";
        {
            //甲：label と help が縦に重なる。幅 40、間 5、値 10、縁 4 ずつ
            var Layout=Lay(UiMenuSamples.Menu(Screen,Rules.Replace("ALIGN","start")),At("","甲"));
            Assert.Equal((0f,0f,108f,184f),Of(Layout.Surface("外")));
            Assert.Equal((10f,20f,63f,100f),Of(Layout.Row("甲")));
            //乙：help も value も無いので、間も取らない
            Assert.Equal((10f,126f,88f,38f),Of(Layout.Row("乙")));
            var Parts=Layout.Row("甲")!.Children;
            Assert.Equal(["label","help","value"],Parts.Select(Part=>Part.Inner));
            Assert.Equal((14f,40f,20f,30f),Of(Parts[0]));
            Assert.Equal((14f,70f,40f,30f),Of(Parts[1]));
            Assert.Equal((59f,62.5f,10f,15f),Of(Parts[2]));
        }
        Assert.Equal((10f,20f,88f,100f),Of(Lay(UiMenuSamples.Menu(Screen,Rules.Replace("ALIGN","stretch")),At("","甲")).Row("甲")));
        Assert.Equal((22.5f,20f,63f,100f),Of(Lay(UiMenuSamples.Menu(Screen,Rules.Replace("ALIGN","center")),At("","甲")).Row("甲")));
        Assert.Equal((35f,20f,63f,100f),Of(Lay(UiMenuSamples.Menu(Screen,Rules.Replace("ALIGN","end")),At("","甲")).Row("甲")));
        {
            //grow は、余りを割合で分ける
            var Menu=UiMenuSamples.Menu(InMenu(Item("一")+","+Item("二")),"""{"menu":{"layout":"row","width":400},"item":{"width":50,"height":10,"grow":1},"item#二":{"grow":3}}""");
            var Layout=Lay(Menu,default);
            Assert.Equal((0f,0f,125f,10f),Of(Layout.Row("一")));
            Assert.Equal((125f,0f,275f,10f),Of(Layout.Row("二")));
        }
        {
            //行ごとの並びの x は、並べた後のずれ。4 行目は先頭に戻り、ほかの行は動かない
            var Menu=UiMenuSamples.Menu(InMenu(string.Join(",",Enumerable.Range(0,4).Select(Index=>Item("行"+Index)))),"""{"menu":{},"item":{"width":50,"height":10,"x":[0,38,-14]}}""");
            var Layout=Lay(Menu,default);
            Assert.Equal([0f,38f,-14f,0f],Enumerable.Range(0,4).Select(Index=>Layout.Row("行"+Index)!.Place.X));
            Assert.Equal([0f,10f,20f,30f],Enumerable.Range(0,4).Select(Index=>Layout.Row("行"+Index)!.Place.Y));
        }
        {
            //width のある字は、その幅で折り返す
            var Menu=UiMenuSamples.Menu("""{"schema":"cge-ui/1","kind":"screen","name":"画面","children":[{"kind":"text","name":"文","text":"あいうえお"}]}""","""{"text":{"size":20,"width":50}}""");
            Assert.Equal((0f,0f,50f,90f),Of(Lay(Menu,default).Row("文")));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 押せる場所は状態で動かず重なりは奥で開いた方と近い方を選ぶ(){
        {
            var Json=Samples.Text("標準.cgeuitheme").Replace("\"item:open\": {","\"item:pressed\": { \"size\": 60 }, \"item:hover\": { \"parts\": [\"label\"] }, \"item:open\": { \"size\": 50,");
            var Menu=new UiMenu(Samples.Screen(Samples.Text("メニュー.cgeui")),Samples.Look(Json));
            var Plain=Standard();
            foreach(var State in Explore(Plain)){
                foreach(var Part in Menu.Document.Parts){ Assert.Equal(Lay(Plain,State).Row(Part.Name)?.Place,Lay(Menu,State).Row(Part.Name)?.Place); }
            }
        }
        {
            //over で重なった所は、奥で開いた物
            var Menu=UiMenuSamples.Menu(InMenu(Submenu("甲",Item("子1"))+","+Item("乙")),"""{"menu":{"submenu":"over"},"item":{"width":100,"height":40}}""");
            var Layout=Lay(Menu,At("甲","子1"));
            Assert.Equal("子1",Layout.HitAt(new(50f,20f)).Box!.Part!.Name);
            Assert.Equal("乙",Layout.HitAt(new(50f,60f)).Box!.Part!.Name);
            Assert.Equal((null,false),(Layout.HitAt(new(500f,500f)).Box,Layout.HitAt(new(500f,500f)).IsOnSurface));
        }
        {
            //同じメニューの中では、中心が近い方。同じなら後の方
            var Menu=UiMenuSamples.Menu(InMenu(Item("一")+","+Item("二")),"""{"menu":{"padding":5},"item":{"width":100,"height":40},"item#二":{"y":-20}}""");
            var Layout=Lay(Menu,default);
            Assert.Equal("一",Layout.HitAt(new(50f,30f)).Box!.Part!.Name);
            Assert.Equal("二",Layout.HitAt(new(50f,40f)).Box!.Part!.Name);
            Assert.Equal("二",Layout.HitAt(new(50f,35f)).Box!.Part!.Name);
            //面の縁は、項目ではないが「何も無い所」でもない
            Assert.Equal((null,true),(Layout.HitAt(new(2f,2f)).Box,Layout.HitAt(new(2f,2f)).IsOnSurface));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 面を全部描いてから字を描き奥のメニューを先に描く(){
        var Menu=Standard();
        var Draws=Paint(Menu,At("ファイル","別の窓で開く"));
        int Text(string Value)=>Draws.FindIndex(Draw=>Draw.Kind==UiDrawKind.Text&&Draw.Text==Value);
        int Face(float X,float Y,float Width,float Height)=>Draws.FindIndex(Draw=>Draw.Kind==UiDrawKind.Fill&&Draw.Place==new Vector2(X,Y)&&Draw.Size==new Vector2(Width,Height));
        Assert.True(Face(0f,0f,1920f,40f)>=0);
        Assert.True(Face(0f,0f,145f,40f)>Face(0f,0f,1920f,40f));
        Assert.True(Text("ファイル")>Face(0f,0f,145f,40f));
        Assert.True(Face(0f,40f,197f,168f)>Text("設定"));
        Assert.True(Face(4f,84f,189f,40f)>Face(0f,40f,197f,168f));
        Assert.True(Text("新規作成")>Face(4f,84f,189f,40f));
        Assert.True(Text("(S)")>0);
        //選んでいる行と、開いている行は選択の色。使えない行は薄い字。どちらも sRGB のまま
        Assert.Equal(new Vector4(0xCC,0xE4,0xF7,0xFF)/255f,Draws[Face(4f,84f,189f,40f)].Color);
        Assert.Equal(new Vector4(0xCC,0xE4,0xF7,0xFF)/255f,Draws[Face(0f,0f,145f,40f)].Color);
        Assert.Equal(new Vector4(0x5A,0x5A,0x5A,0xFF)/255f,Draws[Text("別の窓で開く")].Color);
        Assert.Equal(new Vector4(0x1A,0x1A,0x1A,0xFF)/255f,Draws[Text("新規作成")].Color);
        Assert.Equal(("Assets/Fonts/NotoSansJP.cgefont",22f),(Draws[Text("新規作成")].Source,Draws[Text("新規作成")].FontSize));
        //まとまりは、隣との境に線を引く。場所は取らない
        Assert.True(Face(4f,124f,189f,1f)>=0);
        Assert.True(Face(4f,164f,189f,1f)>=0);
        //印の絵と、説明
        Assert.Contains(Draws,Draw=>Draw.Kind==UiDrawKind.Image&&Draw.Source=="Assets/UI/標準/保存.png");
        Assert.True(Text("窓が 1 つの時だけ使えます")==Draws.Count-1);
    }

    [Fact,Trait("Category","Unit")]
    public void 値と単位と題名と帯(){
        var Screen=$$"""
            {"schema":"cge-ui/1","kind":"screen","name":"画面","cancel":"閉じる","children":[
            {"kind":"menu","name":"外","text":"持ち物","children":[{"kind":"slider","name":"音","text":"音","value":5,"min":0,"max":10,"step":1,"unit":"割","action":"変える"},{{Submenu("甲",Item("子"))}}]},
            {"kind":"value","name":"金","text":"金","value":"{財布.お金}","unit":"円"},{"kind":"value","name":"階","value":3,"unit":"円"},
            {"kind":"gauge","name":"体力","text":"HP","value":25,"max":100}]}
            """;
        const string Look="""
            {"schema":"cge-ui-theme/2","units":{"割":"{0} 割","円":"¥{0}"},"rules":{"menu":{"place":"right"},"item":{},"value":{"size":20},
            "slider":{"size":20,"parts":["bar","value"],"bar":{"width":200,"height":10,"fill":"#102030"}},"gauge":{"size":20,"low":0.3,"bar":{"width":100,"height":8,"fill":"#00FF00"}},
            "gauge:low":{"bar":{"fill":"#FF0000"}},"title":{"size":30,"place":"top"},"back":{"width":40,"height":40,"place":"bottom-left","fill":"#010203"},"cursor":{"width":10,"height":10,"x":-12,"fill":"#040506"}}}
            """;
        var Menu=new UiMenu(Samples.Screen(Screen),Samples.Look(Look));
        var Draws=Paint(Menu,At("","音"));
        string[]Texts=[.. Draws.Where(Draw=>Draw.Kind==UiDrawKind.Text).Select(Draw=>Draw.Text)];
        Assert.Contains("5 割",Texts);
        Assert.Contains("¥—",Texts);
        Assert.Contains("¥3",Texts);
        Assert.Contains("持ち物",Texts);
        Assert.Contains("甲",Paint(Menu,At("甲","子")).Where(Draw=>Draw.FontSize==30f).Select(Draw=>Draw.Text));
        //帯は、今の量の割合だけ塗る。25 % は low の 30 % 以下
        Assert.Contains(Draws,Draw=>Draw.Size==new Vector2(100f,10f)&&Draw.Color==new Vector4(0x10,0x20,0x30,0xFF)/255f);
        Assert.Contains(Draws,Draw=>Draw.Size==new Vector2(25f,8f)&&Draw.Color==new Vector4(1f,0f,0f,1f));
        //cursor は、選んでいる項目の左端に、縦の中央を合わせる
        var Layout=Lay(Menu,At("","音"));
        var Row=Layout.Row("音")!;
        Assert.Equal((Row.Place.X-12f,Row.Place.Y+Row.Size.Y*0.5f-5f,10f,10f),Of(Layout.Made(UiKind.Cursor)));
        Assert.Equal(UiKind.Back,Layout.HitAt(new(20f,1060f)).Box!.Kind);
        Assert.Equal((960f-45f,0f,90f,45f),Of(Layout.Made(UiKind.Title)));
    }

    [Fact,Trait("Category","Unit")]
    public void まだ描けない値は名前を返す(){
        Assert.Empty(UiMenuPainter.NotDrawn(Samples.Look(Samples.Text("標準.cgeuitheme"))));
        var Missing=UiMenuPainter.NotDrawn(Samples.Look(Samples.Text("切り抜き.cgeuitheme")));
        foreach(var Name in new[]{"scene","tilt","motion"}){ Assert.Contains(Name,Missing); }
        Assert.DoesNotContain("fill",Missing);
        Assert.Equal(Missing.Distinct().Count(),Missing.Count);
    }
}
