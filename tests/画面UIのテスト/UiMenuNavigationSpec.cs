using System.Numerics;
using CSharpGameEngine.Ui;
using static CSharpGameEngine.Tests.UiMenuSamples;
namespace CSharpGameEngine.Tests;
/// <summary>意味の操作と、キー、マウス、指の読み替え。正しい答えは、設計書「操作と状態」の表。</summary>
public class UiMenuNavigationSpec{
    private static UiMenuState At(string Path,string Selected)=>new(Path,Selected);
    private static UiMenuState After(UiMenu Menu,UiMenuState From,params UiArrow[]Arrows){
        foreach(var Arrow in Arrows){ Menu.Arrow(ref From,Arrow,[]); }
        return From;
    }
    private static string[]Names(IEnumerable<UiMenuSignal>Signals)=>[.. Signals.Select(Signal=>Signal.Part.Name)];

    [Fact,Trait("Category","Unit")]
    public void 標準の見た目の矢印は設計書の場所ごとの表のとおりになる(){
        var Menu=Standard();
        var Start=Menu.Settle(default);
        Assert.Equal(At("","ファイル"),Start);
        (UiMenuState From,UiArrow Arrow,UiMenuState To)[]Table=[
            (Start,UiArrow.Down,At("ファイル","新規作成")),(Start,UiArrow.Up,Start),(Start,UiArrow.Left,At("","設定")),(Start,UiArrow.Right,At("","道具")),
            (At("ファイル","新規作成"),UiArrow.Up,At("ファイル","開き直す")),(At("ファイル","新規作成"),UiArrow.Down,At("ファイル","別の窓で開く")),
            (At("ファイル","新規作成"),UiArrow.Left,At("","ファイル")),(At("ファイル","新規作成"),UiArrow.Right,At("道具","")),
            (At("ファイル","開き直す"),UiArrow.Left,At("","ファイル")),(At("ファイル","開き直す"),UiArrow.Right,At("ファイル/開き直す","自動")),
            (At("ファイル/開き直す","自動"),UiArrow.Down,At("ファイル/開き直す","UTF-8")),(At("ファイル/開き直す","自動"),UiArrow.Left,At("ファイル","開き直す")),
            (At("ファイル/開き直す","自動"),UiArrow.Right,At("道具","")),
            //隣が下位を持たなければ、選ぶだけ。まとまりの中の項目も、同じ並びの 1 つ
            (At("道具",""),UiArrow.Right,At("","設定")),(At("ファイル","上書き保存"),UiArrow.Down,At("ファイル","開き直す")),(At("ファイル","上書き保存"),UiArrow.Up,At("ファイル","別の窓で開く")),
        ];
        foreach(var (From,Arrow,To) in Table){ Assert.Equal((From,Arrow,To),(From,Arrow,After(Menu,From,Arrow))); }
    }

    [Fact,Trait("Category","Unit")]
    public void 並ぶ向きと下位の向きが重なる時はもう一方の軸で開いて戻る(){
        var Screen=InMenu(Submenu("甲",Item("子1"),Item("子2"))+","+Item("乙"));
        (string Outer,string Opens,string Inner,UiArrow Open,UiArrow Back)[]Table=[
            ("row","below","column",UiArrow.Down,UiArrow.Left),("row","below","row",UiArrow.Down,UiArrow.Up),
            ("row","beside","column",UiArrow.Down,UiArrow.Left),("row","over","row",UiArrow.Down,UiArrow.Up),
            ("column","beside","column",UiArrow.Right,UiArrow.Left),("column","beside","row",UiArrow.Right,UiArrow.Up),
            ("column","below","row",UiArrow.Right,UiArrow.Up),("column","replace","column",UiArrow.Right,UiArrow.Left),
        ];
        foreach(var (Outer,Opens,Inner,Open,Back) in Table){
            var Menu=UiMenuSamples.Menu(Screen,$$"""{"menu@1":{"layout":"{{Outer}}","submenu":"{{Opens}}"},"menu@2":{"layout":"{{Inner}}"},"item":{} }""");
            Assert.Equal((Outer,Opens,Inner,At("甲","子1")),(Outer,Opens,Inner,After(Menu,At("","甲"),Open)));
            Assert.Equal((Outer,Opens,Inner,At("","甲")),(Outer,Opens,Inner,After(Menu,At("甲","子1"),Back)));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 矢印と決定と戻るだけで全部の項目に届き一番外側へ戻れる(){
        foreach(var (Name,Rules) in Looks){
            var Menu=UiMenuSamples.Menu(Everything,Rules);
            var Expected=Reachable(Menu.Document);
            var Found=Explore(Menu);
            foreach(var (Item,Path) in Expected){ Assert.Contains(At(Path,Item),Found); }
            Assert.Contains(At("空",""),Found);
            foreach(var State in Found){
                //選んでいる物は、必ず今のメニューの中にある
                if(State.Selected.Length>0){ Assert.Equal((Name,State.Path),(Name,Expected[State.Selected])); }
                var Back=State;
                for(var Depth=State.Path.Split('/',StringSplitOptions.RemoveEmptyEntries).Length;Depth>0;Depth--){
                    Assert.True(Menu.Back(ref Back,[]));
                    Assert.Equal(Depth-1,Back.Path.Split('/',StringSplitOptions.RemoveEmptyEntries).Length);
                }
                Assert.Equal("",Back.Path);
            }
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 見た目を替えても意味の操作は同じ項目に届き同じ知らせを出す(){
        string Play(UiMenu Menu){
            var State=Menu.Settle(default);
            var Signals=new List<UiMenuSignal>();
            var Trace=new List<string>();
            var Random=new Random(12);
            for(var Index=0;Index<1200;Index++){
                switch(Random.Next(6)){
                    case 0:Menu.Move(ref State,1);break;
                    case 1:Menu.Move(ref State,-1);break;
                    case 2:Menu.Decide(ref State,Signals);break;
                    case 3:Menu.Back(ref State,Signals);break;
                    case 4:Menu.Change(State,Random.Next(2)*2-1,Signals);break;
                    default:Menu.Open(ref State);break;
                }
                Trace.Add(State.ToString());
            }
            return string.Join("\n",Trace.Concat(Signals.Select(Signal=>$"{Signal.Part.Name} {Signal.Value}")));
        }
        var First=Play(UiMenuSamples.Menu(Everything,Looks[0].Rules));
        Assert.Contains("音量",First);
        Assert.Contains("底1",First);
        foreach(var (_,Rules) in Looks){ Assert.Equal(First,Play(UiMenuSamples.Menu(Everything,Rules))); }
    }

    [Fact,Trait("Category","Unit")]
    public void 値を変える項目は並ぶ向きと直角の矢印で変わる(){
        var Signals=new List<UiMenuSignal>();
        {
            //縦に並ぶ一覧では左右。下位メニューの中でも、左は「戻る」ではなく「減らす」
            var Menu=UiMenuSamples.Menu(Everything,Looks[0].Rules);
            var State=At("甲","音量");
            Assert.True(Menu.Arrow(ref State,UiArrow.Right,Signals));
            Assert.True(Menu.Arrow(ref State,UiArrow.Left,Signals));
            Assert.Equal(At("甲","音量"),State);
            Assert.Equal([7f,1f],Signals.Select(Signal=>Signal.Value));
            Assert.Equal(["音量","音量"],Names(Signals));
            Assert.Equal(At("甲","使えない"),After(Menu,State,UiArrow.Down));
            //決定では何もしない
            Assert.False(Menu.Decide(ref State,Signals));
            Assert.Equal(2,Signals.Count);
        }
        Signals.Clear();
        {
            //横に並ぶ一覧では上下。上が増やす
            var Menu=UiMenuSamples.Menu(Everything,Looks[0].Rules);
            var State=At("","外の値");
            Menu.Arrow(ref State,UiArrow.Up,Signals);
            Menu.Arrow(ref State,UiArrow.Down,Signals);
            Assert.Equal([8f,2f],Signals.Select(Signal=>Signal.Value));
            Assert.Equal(At("","終わり"),After(Menu,State,UiArrow.Right));
        }
        Signals.Clear();
        {
            //端では止まり、変わらなければ知らせない
            var Menu=UiMenuSamples.Menu(InMenu(Slider("下",1f)+","+Slider("零",0f)+","+Slider("上",10f)),Looks[1].Rules);
            Assert.True(Menu.Change(At("","下"),-1,Signals));
            Assert.Equal(0f,Assert.Single(Signals).Value);
            Assert.False(Menu.Change(At("","零"),-1,Signals));
            Assert.False(Menu.Change(At("","上"),1,Signals));
            Assert.Single(Signals);
            //置く値は、下限から step ずつの所か、上限にそろえる
            foreach(var (Put,Result) in ((float,float)[])[(4f,3f),(5f,6f),(9.2f,9f),(9.9f,10f),(99f,10f)]){
                Signals.Clear();
                Assert.True(Menu.Place(At("","零"),Put,Signals));
                Assert.Equal(Result,Assert.Single(Signals).Value);
            }
            Assert.False(Menu.Place(At("","零"),1f,Signals));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 使えない項目は選べるが何も起きない(){
        var Screen=InMenu(string.Join(",",
            Submenu("甲",Item("甲1")),
            """{"kind":"menu","name":"閉","text":"閉","enabled":false,"children":[{"kind":"item","name":"中","text":"中","action":"押す"}]}""",
            """{"kind":"slider","name":"値","text":"値","value":4,"min":0,"max":10,"step":1,"enabled":false,"access":"V","action":"変える"}""",
            """{"kind":"item","name":"読めない","text":"読めない","enabled":"{勇者.元気}","access":"R","action":"押す"}""",
            """{"kind":"toggle","name":"切替","text":"切替","value":true,"enabled":false,"action":"変える"}"""));
        var Menu=UiMenuSamples.Menu(Screen,"""{"menu@1":{"layout":"row","submenu":"below"},"menu@2":{},"item":{},"slider":{},"toggle":{}}""");
        var Signals=new List<UiMenuSignal>();
        foreach(var Name in new[]{"閉","値","読めない","切替"}){
            var State=Menu.Settle(default);
            Assert.True(Menu.Point(ref State,Name));
            Assert.Equal(At("",Name),State);
            Assert.False(Menu.Decide(ref State,Signals));
            Assert.False(Menu.Open(ref State));
            Assert.False(Menu.Change(State,1,Signals));
            Assert.False(Menu.Place(State,7f,Signals));
            Menu.Arrow(ref State,UiArrow.Down,Signals);
            Assert.Equal(At("",Name),State);
        }
        {
            //隣へ動く矢印でも、使えない下位メニューは開かない
            Assert.Equal(At("","閉"),After(Menu,At("甲","甲1"),UiArrow.Right));
        }
        {
            var State=Menu.Settle(default);
            Menu.Access(ref State,'r',Signals);
            Assert.Equal(At("","読めない"),State);
        }
        Assert.Empty(Signals);
    }

    [Fact,Trait("Category","Unit")]
    public void 空の一覧も開けて戻れる(){
        var Menu=Standard();
        var Signals=new List<UiMenuSignal>();
        var State=At("","道具");
        Assert.True(Menu.Decide(ref State,Signals));
        Assert.Equal(At("道具",""),State);
        Assert.Null(Menu.Chosen(State));
        Assert.False(Menu.Decide(ref State,Signals));
        Assert.False(Menu.Move(ref State,1));
        Assert.Equal(At("道具",""),Menu.Settle(State));
        Assert.True(Menu.Back(ref State,Signals));
        Assert.Equal(At("","道具"),State);
        Assert.Empty(Signals);
    }

    [Fact,Trait("Category","Unit")]
    public void メニューの無い画面は画面そのものが一覧になる(){
        var Screen=$$"""{"schema":"cge-ui/1","kind":"screen","name":"確認","cancel":"やめる","children":[{"kind":"text","name":"問い","text":"消す?"},{{Item("はい")}},{{Item("いいえ")}}]}""";
        var Menu=UiMenuSamples.Menu(Screen,"""{"screen":{"layout":"row"},"item":{},"text":{}}""");
        var Signals=new List<UiMenuSignal>();
        var State=Menu.Settle(default);
        Assert.Equal(At("","はい"),State);
        Assert.Equal(At("","いいえ"),After(Menu,State,UiArrow.Right));
        Assert.Equal(State,After(Menu,State,UiArrow.Down));
        Menu.Decide(ref State,Signals);
        Assert.True(Menu.Back(ref State,Signals));
        Assert.Equal(["はい","確認"],Names(Signals));
        Assert.Equal(At("","はい"),State);
        {
            //cancel を書いていなければ、一番外側の「戻る」は何もしない
            var Quiet=UiMenuSamples.Menu(Screen.Replace("\"cancel\":\"やめる\",",""),"""{"item":{},"text":{}}""");
            Signals.Clear();
            Assert.False(Quiet.Back(ref State,Signals));
            Assert.Empty(Signals);
        }
        {
            //押せる物が無い画面は、操作を受けない
            var Shown=new UiMenu(Samples.Screen(Samples.Text("戦いの表示.cgeui")),Samples.Look("""{"schema":"cge-ui-theme/2","rules":{}}"""));
            Assert.False(Shown.HasPressable);
            Assert.Equal(At("",""),Shown.Settle(new("","体力")));
            Assert.True(Menu.HasPressable);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 名前で指すと開いている階層まで戻って選ぶ(){
        //replace で見えなくなった親の項目も、名前なら指せる。見た目によって結果を変えないため
        foreach(var (_,Rules) in Looks){
            var Menu=UiMenuSamples.Menu(Everything,Rules);
            var State=At("甲/奥/底","底2");
            Assert.True(Menu.Point(ref State,"奥2"));
            Assert.Equal(At("甲/奥","奥2"),State);
            Assert.True(Menu.Point(ref State,"終わり"));
            Assert.Equal(At("","終わり"),State);
            //まだ開いていないメニューの中の物と、無い名前は、何も変えずに失敗を返す
            Assert.False(Menu.Point(ref State,"甲1"));
            Assert.False(Menu.Point(ref State,"無い"));
            Assert.False(Menu.Point(ref State,"組"));
            Assert.Equal(At("","終わり"),State);
        }
        {
            //読み直した階層が今の画面に無ければ、残っている所まで戻る
            var Menu=UiMenuSamples.Menu(Everything,Looks[0].Rules);
            Assert.Equal(At("甲/奥","奥1"),Menu.Settle(At("甲/奥/消えた","底1")));
            Assert.Equal(At("甲/奥/底","底2"),Menu.Settle(At("甲/奥/底","底2")));
            Assert.Equal(At("","終わり"),Menu.Settle(At("終わり","終わり")));
            Assert.Equal(["外","甲","奥"],Menu.Opened(At("甲/奥","奥1")).Select(Part=>Part.Name));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 一文字のキーは今のメニューの中だけで効く(){
        var Menu=Standard();
        var Signals=new List<UiMenuSignal>();
        var State=Menu.Settle(default);
        Assert.False(Menu.Access(ref State,'S',Signals));
        Assert.True(Menu.Access(ref State,'f',Signals));
        Assert.Equal(At("ファイル","新規作成"),State);
        Assert.False(Menu.Access(ref State,'F',Signals));
        Assert.True(Menu.Access(ref State,'S',Signals));
        Assert.Equal(At("ファイル","上書き保存"),State);
        Assert.Equal(["上書き保存"],Names(Signals));
    }

    [Fact,Trait("Category","Unit")]
    public void 入り切りは新しい値を知らせる(){
        var Menu=UiMenuSamples.Menu(InMenu("""{"kind":"toggle","name":"入","text":"入","value":true,"action":"変える"},{"kind":"toggle","name":"切","text":"切","value":false,"action":"変える"},{"kind":"toggle","name":"不明","text":"不明","value":"{音.有無}","action":"変える"}"""),"""{"menu":{},"toggle":{}}""");
        var Signals=new List<UiMenuSignal>();
        foreach(var Name in new[]{"入","切","不明"}){
            var State=At("",Name);
            //値が読めない時は、新しい値を作れないので知らせない
            Assert.Equal(Name!="不明",Menu.Decide(ref State,Signals));
        }
        Assert.Equal([("入",0f),("切",1f)],Signals.Select(Signal=>(Signal.Part.Name,Signal.Value)));
    }

    /// <summary>入力を 1 フレームずつ流す。</summary>
    private sealed class Player(UiMenu Menu){
        internal readonly UiMenuControl Control=new();
        internal readonly List<UiMenuSignal>Signals=[];
        internal UiMenuState State=Menu.Settle(default);
        internal UiMenuLayout Shown=>UiMenuLayout.Create(Menu,this.State,new(1920f,1080f),Measure,this.Control.Scroll);
        internal UiMenuState Step(UiMenuInput Input,float Seconds=1f/60f){
            this.State=this.Control.Step(Menu,this.State,in Input,Seconds,this.Shown,this.Signals);
            return this.State;
        }
        internal Vector2 Center(string Name)=>this.Shown.Row(Name)!.Place+this.Shown.Row(Name)!.Size*0.5f;
        internal void Click(Vector2 Point){
            this.Step(new(Point));
            this.Step(new(Point,Held:true));
            this.Step(new(Point));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 押し続けると間をあけて繰り返し端で止まる(){
        var Items=string.Join(",",Enumerable.Range(0,8).Select(Index=>Item("行"+Index)));
        var Player=new Player(UiMenuSamples.Menu(InMenu(Items),Looks[1].Rules));
        var Moved=new List<int>();
        for(var Frame=0;Frame<160;Frame++){
            var Before=Player.State;
            Player.Step(new(MoveY:1f),0.01f);
            if(Player.State!=Before){ Moved.Add(Frame); }
        }
        //最初はすぐ、次は 0.4 秒後、その後は 0.1 秒ごと。最後の行で止まる
        Assert.Equal(7,Moved.Count);
        Assert.Equal(0,Moved[0]);
        Assert.InRange(Moved[1],39,41);
        for(var Index=2;Index<Moved.Count;Index++){ Assert.InRange(Moved[Index]-Moved[Index-1],9,11); }
        Assert.Equal("行7",Player.State.Selected);
        //離して押し直せば、反対の端へ回る
        Player.Step(new());
        Assert.Equal("行0",Player.Step(new(MoveY:1f)).Selected);
        //向きを変えた時も、待たずに動く
        Assert.Equal("行7",Player.Step(new(MoveY:-1f)).Selected);
        //移動と同じフレームの 1 文字は使わない。決定は 1 回だけ
        Player.Step(new());
        Player.Step(new(Submit:true));
        Player.Step(new(Submit:true));
        Assert.Equal(["行7"],Names(Player.Signals));
    }

    [Fact,Trait("Category","Unit")]
    public void 開いた時に押されていたボタンは離すまで数えない(){
        var Player=new Player(Standard());
        Player.Control.Restart(new(new(10f,10f),Held:true,MoveY:1f,Submit:true,Cancel:true));
        for(var Frame=0;Frame<60;Frame++){ Player.Step(new(new(10f,10f),Held:true,MoveY:1f,Submit:true,Cancel:true)); }
        Assert.Equal(At("","ファイル"),Player.State);
        Assert.Empty(Player.Signals);
        Player.Step(new());
        Assert.Empty(Player.Signals);
        Assert.Equal(At("ファイル","新規作成"),Player.Step(new(Submit:true)));
        Player.Step(new());
        Assert.Equal(At("","ファイル"),Player.Step(new(Cancel:true)));
        Player.Step(new());
        Player.Step(new(Cancel:true));
        Assert.Equal(["メニュー画面"],Names(Player.Signals));
    }

    [Fact,Trait("Category","Unit")]
    public void カーソルは動いた時だけ選び離した時に決める(){
        var Player=new Player(Standard());
        {
            //止まったカーソルの下に項目があっても、選ばない
            var Tools=Player.Center("道具");
            Assert.Equal("ファイル",Player.Step(new(Tools)).Selected);
            Assert.Equal("ファイル",Player.Step(new(Tools)).Selected);
            Assert.Equal("道具",Player.Step(new(Tools+Vector2.UnitX)).Selected);
            Assert.Equal("道具",Player.Control.Hovered);
        }
        Player.Click(Player.Center("ファイル"));
        Assert.Equal(At("ファイル","新規作成"),Player.State);
        {
            //外側の見えている項目は、乗っただけでは選ばない
            var Setting=Player.Center("設定");
            Player.Step(new(Setting));
            Player.Step(new(Setting+Vector2.UnitX));
            Assert.Equal(At("ファイル","新規作成"),Player.State);
            Assert.Equal("設定",Player.Control.Hovered);
            //押すと、そこまで戻って決める
            Player.Step(new(Setting,Held:true));
            Assert.Equal("設定",Player.Control.Pressed);
            Assert.Empty(Player.Signals);
            Player.Step(new(Setting));
            Assert.Equal(At("","設定"),Player.State);
            Assert.Equal(["設定"],Names(Player.Signals));
        }
        {
            //別の場所で離すか、大きく動いたら、決めない
            Player.Click(Player.Center("ファイル"));
            var New=Player.Center("新規作成");
            Player.Step(new(New));
            Player.Step(new(New,Held:true));
            Player.Step(new(New+new Vector2(0f,UiMenuControl.DragLength+4f),Held:true));
            Player.Step(new(New,Held:true));
            Player.Step(new(New));
            Assert.Single(Player.Signals);
        }
        {
            //何も無い所を押すと、一番外側まで戻る。画面は閉じない
            Player.Click(Player.Center("開き直す"));
            Assert.Equal("ファイル/開き直す",Player.State.Path);
            Player.Click(new(1500f,900f));
            Assert.Equal(At("","ファイル"),Player.State);
            Assert.Single(Player.Signals);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 帯を押すと値を置き動かすと付いて来る(){
        //受け手が値を書き換えない試験なので、知らせの値だけを見る
        var Player=new Player(UiMenuSamples.Menu(InMenu(Slider("値",0f)+","+Item("次")),"""{"menu":{},"slider":{"height":40,"size":20,"label":{"width":100},"bar":{"width":200}},"item":{"height":40}}"""));
        var Row=Player.Shown.Row("値")!;
        var Bar=Row.Children.Single(Part=>Part.Inner=="bar");
        Vector2 On(float Share)=>new(Bar.Place.X+Bar.Size.X*Share,Bar.Place.Y+Bar.Size.Y*0.5f);
        Player.Step(new(On(0.3f)));
        Player.Step(new(On(0.3f),Held:true));
        Player.Step(new(On(0.6f),Held:true));
        //帯の外まで動いても、つかんでいる間は付いて来る
        Player.Step(new(On(3f)+new Vector2(0f,300f),Held:true));
        Player.Step(new(On(3f)+new Vector2(0f,300f)));
        Assert.Equal([3f,6f,10f],Player.Signals.Select(Signal=>Signal.Value));
        Assert.Equal(At("","値"),Player.State);
        //帯の外を押した時は、選ぶだけ
        Player.Signals.Clear();
        Player.Step(new(new(Row.Place.X+4f,Row.Place.Y+20f)));
        Player.Step(new(new(Row.Place.X+4f,Row.Place.Y+20f),Held:true));
        Player.Step(new(new(Row.Place.X+4f,Row.Place.Y+20f)));
        Assert.Empty(Player.Signals);
    }
}
