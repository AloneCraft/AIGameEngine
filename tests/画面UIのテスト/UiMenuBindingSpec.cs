using System.Numerics;
using CSharpGameEngine.Ui;
using static CSharpGameEngine.Tests.UiMenuSamples;
namespace CSharpGameEngine.Tests;
/// <summary>画面ファイルに書いた値、繰り返しの行、知らせの中身、1 字ずつ出す文。正しい答えは、設計書「画面ファイル」と「操作と状態」。</summary>
public class UiMenuBindingSpec{
    /// <summary>ECS の代わり。型ごとに、行と、その項目の値を持つ。</summary>
    private sealed class World:IUiValues{
        private readonly Dictionary<string,SortedDictionary<int,(UiRow Row,Dictionary<string,UiValue>Values)>>Types=[];
        internal UiRow Add(string Type,int Number,params (string Member,UiValue Value)[]Values){
            var Row=new UiRow(Number,1);
            if(!this.Types.TryGetValue(Type,out var Rows)){ this.Types.Add(Type,Rows=[]); }
            Rows[Number]=(Row,Values.ToDictionary(Item=>Item.Member,Item=>Item.Value));
            return Row;
        }
        internal void Remove(string Type,int Number)=>this.Types[Type].Remove(Number);
        internal void Set(string Type,int Number,string Member,UiValue Value)=>this.Types[Type][Number].Values[Member]=Value;
        public IReadOnlyList<UiRow>?RowsOf(string Type){
            if(!this.Types.TryGetValue(Type,out var Rows)){ return null; }
            return [.. Rows.Values.Select(Item=>Item.Row)];
        }
        public UiValue Read(string Type,string Member,UiRow?Row){
            if(!this.Types.TryGetValue(Type,out var Rows)){ return UiValue.None; }
            if(Row is { }Wanted){ return Rows[Wanted.Number].Values.GetValueOrDefault(Member,UiValue.Unbuilt); }
            if(Rows.Count==0){ return UiValue.None; }
            if(Rows.Count>1){ return UiValue.Many; }
            return Rows.Values.Single().Values.GetValueOrDefault(Member,UiValue.Unbuilt);
        }
    }
    /// <summary>探した絵の名前を残す。</summary>
    private sealed class Asking(List<string>Asked):IUiMeasure{
        public Vector2 Text(string Font,string Text,float Size)=>Measure.Text(Font,Text,Size);
        public Vector2 Image(string Path){
            Asked.Add(Path);
            return Vector2.Zero;
        }
    }
    private const string Rules="""{"menu":{},"item":{"height":40,"size":20,"parts":["label","value"]},"toggle":{"height":40,"size":20},"slider":{"height":40,"size":20,"parts":["label","bar"]},"group":{},"text":{"size":20,"width":1800},"value":{"size":20},"gauge":{"height":20,"width":100,"parts":["bar"],"bar":{"width":100,"height":20,"fill":"#00FF00"}},"image":{"height":20,"width":20}}""";
    private const string Tools="""{"kind":"item","name":"道具の行","repeat":"道具","sort":"{行.並び}","text":"{行.名前}","value":"{行.個数}","action":{"event":"道具を使う","道具":"{行}"}}""";
    private static UiMenu Create(string Children,IUiValues Values){
        var Result=UiMenuSamples.Menu(InMenu(Children),Rules);
        Result.Refresh(Values);
        return Result;
    }
    private static UiMenu Outside(string Children,IUiValues Values){
        var Result=UiMenuSamples.Menu($$"""{"schema":"cge-ui/1","kind":"screen","name":"画面","children":[{{Children}}]}""",Rules);
        Result.Refresh(Values);
        return Result;
    }
    private static World Bag(params (int Number,string Name,int Order)[]Items){
        var Result=new World();
        foreach(var (Number,Name,Order) in Items){ Result.Add("道具",Number,("名前",UiValue.Words(Name)),("個数",UiValue.Whole(Number*10)),("並び",UiValue.Whole(Order))); }
        return Result;
    }
    private static string[]Letters(UiMenu Menu,UiMenuState At){
        var Draws=new List<UiDraw>();
        UiMenuPainter.Paint(Menu,At,UiMenuLayout.Create(Menu,At,new Vector2(1920f,1080f),Measure),"","",Measure,Draws);
        return [.. Draws.Select(Draw=>Draw.Text).Where(Text=>!string.IsNullOrEmpty(Text))];
    }
    private static string[]Letters(UiMenu Menu)=>Letters(Menu,Menu.Settle(default));
    private static int[]Rows(UiMenu Menu)=>[.. Menu.ItemsOf(Menu.Opened(default)[0]).Select(Item=>Item.Row?.Number??-1)];
    private static UiEvent Decide(UiMenu Menu,UiMenuState At){
        var Signals=new List<UiMenuSignal>();
        Assert.True(Menu.Decide(ref At,Signals));
        return Assert.Single(Signals).Event!;
    }

    [Fact,Trait("Category","Unit")]
    public void 字の中の値は今の値に置き換わる(){
        var Values=new World();
        Values.Add("財布",3,("お金",UiValue.Whole(1200)),("持ち主",UiValue.Words("灯守")));
        var Menu=Create("""{"kind":"item","name":"店","text":"{財布.持ち主} は {財布.お金} 円","action":"押す"}""",Values);
        Assert.Equal(["灯守 は 1200 円"],Letters(Menu));
        Values.Set("財布",3,"お金",UiValue.Whole(-5));
        Menu.Refresh(Values);
        Assert.Equal(["灯守 は -5 円"],Letters(Menu));
        Assert.Empty(Menu.Unread);
    }

    [Theory,Trait("Category","Unit")]
    [InlineData(0L,1L,"0"),InlineData(1L,2L,"0.5"),InlineData(1L,3L,"0.33"),InlineData(2L,3L,"0.67"),InlineData(-1L,4L,"-0.25"),InlineData(1L,8L,"0.13"),InlineData(-1L,8L,"-0.13")]
    [InlineData(1999L,1000L,"2"),InlineData(1994L,1000L,"1.99"),InlineData(-1L,1000L,"0"),InlineData(7L,1L,"7"),InlineData(9007199254740993L,1L,"9007199254740993")]
    public void 小数は四捨五入して小数第2位まで出す(long Top,long Bottom,string Expected)=>Assert.Equal(Expected,UiValue.Fixed(((Int128)Top<<UiValue.FractionBits)/Bottom).Shown);

    [Fact,Trait("Category","Unit")]
    public void 読めない値は決めた出し方になり場所と直し方が残る(){
        var Values=new World();
        const string Parts="""
            {"kind":"item","name":"字","text":"残り {財布.お金}","action":"押す"},{"kind":"item","name":"見える","text":"見える","visible":"{財布.ある}","action":"押す"},
            {"kind":"item","name":"使える","text":"使える","enabled":"{財布.ある}","action":"押す"}
            """;
        var None=Create(Parts,Values);
        Assert.Equal(["残り —","使える"],Letters(None));
        Assert.Equal(["字","使える"],None.ItemsOf(None.Opened(default)[0]).Select(Item=>Item.Name));
        var At=new UiMenuState("","使える");
        Assert.False(None.Decide(ref At,[]));
        //0 個の時の visible は、よくある事なので、知らせない
        Assert.Equal([("字",UiValueKind.None),("使える",UiValueKind.None)],None.Unread.Select(Item=>(Item.Part.Name,Item.Kind)).OrderByDescending(Item=>Item.Name,StringComparer.Ordinal));
        Assert.All(None.Unread,Item=>Assert.Matches(@"^画面\.cgeui\(\d+,\d+\): 「.*財布 を持つ Entity が 1 つも無い。",Item.ToString()));
        foreach(var Number in new[]{1,2}){ Values.Add("財布",Number,("お金",UiValue.Whole(5)),("ある",UiValue.Flag(true))); }
        var Many=Create(Parts,Values);
        Assert.Equal(["残り —","使える"],Letters(Many));
        Assert.Equal([("使える",UiValueKind.Many),("字",UiValueKind.Many),("見える",UiValueKind.Many)],Many.Unread.Select(Item=>(Item.Part.Name,Item.Kind)).OrderBy(Item=>Item.Name,StringComparer.Ordinal));
        Values.Remove("財布",2);
        Many.Refresh(Values);
        Assert.Equal(["残り 5","見える","使える"],Letters(Many));
        //もう 1 回読み直すと、前の分の知らせも消える
        Many.Refresh(Values);
        Letters(Many);
        Assert.Empty(Many.Unread);
    }

    [Fact,Trait("Category","Unit")]
    public void 行は並びの値の順に出て同じ値なら番号の順になる(){
        var Menu=Create(Tools,Bag((4,"薬",2),(1,"縄",9),(7,"鍵",2),(2,"灯",-1)));
        Assert.Equal([2,4,7,1],Rows(Menu));
        Assert.Equal(["灯","20","薬","40","鍵","70","縄","10"],Letters(Menu));
        Assert.Equal(["道具の行:2.1","道具の行:4.1","道具の行:7.1","道具の行:1.1"],Menu.ItemsOf(Menu.Opened(default)[0]).Select(Item=>Item.Key));
        //sort が無ければ、番号の順
        Assert.Equal([1,2,4,7],Rows(Create(Tools.Replace("\"sort\":\"{行.並び}\",",""),Bag((4,"薬",2),(1,"縄",9),(7,"鍵",2),(2,"灯",-1)))));
        //字の並びは、文字の番号の順
        Assert.Equal([3,1,2],Rows(Create(Tools.Replace("{行.並び}","{行.名前}"),Bag((1,"b",0),(2,"c",0),(3,"B",0)))));
        //小数も、桁を落とさずに比べる
        var Fine=Bag((1,"甲",0),(2,"乙",0));
        Fine.Set("道具",1,"並び",UiValue.Fixed(((Int128)1<<64)+2));
        Fine.Set("道具",2,"並び",UiValue.Fixed(((Int128)1<<64)+1));
        Assert.Equal([2,1],Rows(Create(Tools,Fine)));
        Assert.Empty(Rows(Create(Tools,Bag())));
    }

    [Fact,Trait("Category","Unit")]
    public void 並べ替えても同じ元を選び続け消えたら同じ位置の次を選ぶ(){
        var Values=Bag((1,"甲",1),(2,"乙",2),(3,"丙",3));
        var Menu=Create(Tools,Values);
        var At=Menu.Settle(default);
        Assert.Equal(new UiRow(1,1),At.Row);
        Assert.True(Menu.Move(ref At,1));
        Assert.Equal((new UiRow(2,1),1),(At.Row,Menu.PositionOf(At)));
        void Change(Action Action){
            var Position=Menu.PositionOf(At);
            Action();
            Menu.Refresh(Values);
            At=Menu.Settle(At,Position);
        }
        Change(()=>Values.Set("道具",2,"並び",UiValue.Whole(9)));
        Assert.Equal((new UiRow(2,1),2),(At.Row,Menu.PositionOf(At)));
        Change(()=>Values.Set("道具",2,"並び",UiValue.Whole(2)));
        //真ん中が消えたら、同じ位置に来た次の行
        Change(()=>Values.Remove("道具",2));
        Assert.Equal((new UiRow(3,1),1),(At.Row,Menu.PositionOf(At)));
        //最後が消えたら、前の行
        Change(()=>Values.Remove("道具",3));
        Assert.Equal((new UiRow(1,1),0),(At.Row,Menu.PositionOf(At)));
        Change(()=>Values.Remove("道具",1));
        Assert.Equal(("",null),(At.Selected,At.Row));
        Change(()=>Values.Add("道具",8,("名前",UiValue.Words("新")),("個数",UiValue.Whole(1)),("並び",UiValue.Whole(1))));
        Assert.Equal(new UiRow(8,1),At.Row);
        //番号が同じでも、世代が違えば別の物
        Assert.Equal(new UiRow(8,1),Menu.Settle(At with { Row=new UiRow(8,2) }).Row);
        Assert.Equal(0,Menu.PositionOf(At with { Row=new UiRow(8,2) }));
    }

    [Fact,Trait("Category","Unit")]
    public void 開いているメニューが消えたら残っている一番奥まで戻る(){
        var Values=new World();
        Values.Add("旗",1,("ある",UiValue.Flag(true)));
        var Menu=Create("""{"kind":"item","name":"先","text":"先","action":"押す"},{"kind":"menu","name":"甲","text":"甲","children":[{"kind":"item","name":"甲1","text":"甲1","action":"押す"},{"kind":"menu","name":"奥","text":"奥","visible":"{旗.ある}","children":[{"kind":"item","name":"奥1","text":"奥1","action":"押す"}]}]}""",Values);
        var At=Menu.Settle(new UiMenuState("甲/奥","奥1"));
        Assert.Equal(new UiMenuState("甲/奥","奥1"),At);
        Values.Set("旗",1,"ある",UiValue.Flag(false));
        Menu.Refresh(Values);
        Assert.Equal(new UiMenuState("甲","甲1"),Menu.Settle(At,0));
    }

    /// <summary>まとまりを並べると、中の部品は、どれも同じ行の値を読み、同じ行を渡す。</summary>
    [Fact,Trait("Category","Unit")]
    public void まとまりを行の数だけ並べると中の部品も同じ行を読む(){
        var Values=Bag((1,"縄",2),(2,"鍵",1));
        var Menu=Create("""{"kind":"group","name":"組","repeat":"道具","sort":"{行.並び}","children":[{"kind":"value","name":"数","value":"{行.個数}"},{"kind":"item","name":"使う","text":"{行.名前}","action":{"event":"道具を使う","道具":"{行}"}}]}""",Values);
        Assert.Equal(["20","鍵","10","縄"],Letters(Menu));
        Assert.Equal([2,1],Rows(Menu));
        Assert.Equal(new UiRow(1,1),Decide(Menu,Menu.Settle(new("","使う",new UiRow(1,1))))["道具"].Row);
        Assert.Equal(new UiRow(2,1),Decide(Menu,Menu.Settle(new("","使う",new UiRow(2,1))))["道具"].Row);
    }

    /// <summary>一番外側のメニュー、それを入れたまとまり、画面そのものも、今は無い物にできる。</summary>
    [Fact,Trait("Category","Unit")]
    public void 今は無いメニューと画面は出ず選べず操作も受けない(){
        const string Menu="""{"kind":"menu","name":"外"WHEN,"text":"題","children":[{"kind":"item","name":"買う","text":"買う","action":"買う"}]}""";
        const string When=",\"visible\":\"{会話.話す}\"";
        var Rest="""{"kind":"text","name":"見出し","text":"見出し"}""";
        foreach(var (Name,Head,Children) in new[]{
            ("メニュー","",Menu.Replace("WHEN",When)),
            ("まとまり","","""{"kind":"group","name":"組"WHEN,"children":[""".Replace("WHEN",When)+Menu.Replace("WHEN","")+"]}"),
            ("画面",When,Menu.Replace("WHEN","")),
        }){
            var Values=new World();
            Values.Add("会話",1,("話す",UiValue.Flag(false)));
            var Now=UiMenuSamples.Menu($$"""{"schema":"cge-ui/1","kind":"screen","name":"画面"{{Head}},"pause":true,"children":[{{Rest}},{{Children}}]}""",Rules);
            Now.Refresh(Values);
            string[]Wanted=["見出し"];
            if(Name=="画面"){ Wanted=[]; }
            Assert.Equal((Name,string.Join(",",Wanted)),(Name,string.Join(",",Letters(Now))));
            Assert.Equal((Name,false,Name!="画面"),(Name,Now.TakesInput,Now.IsPausing));
            var At=Now.Settle(new("","買う"));
            Assert.Equal((Name,""),(Name,At.Selected));
            var Signals=new List<UiMenuSignal>();
            Assert.False(Now.Decide(ref At,Signals));
            Assert.Empty(Signals);
            Values.Set("会話",1,"話す",UiValue.Flag(true));
            Now.Refresh(Values);
            Assert.Equal((Name,true,true),(Name,Now.TakesInput,Now.IsPausing));
            Assert.Contains("買う",Letters(Now));
            Assert.Equal("買う",Decide(Now,Now.Settle(At)).Name);
        }
        //項目が 0 個でも、メニューがあれば「戻る」を受ける。メニューの無い画面は、押せる物がある間だけ受ける
        Assert.True(Create(Tools,Bag()).TakesInput);
        Assert.False(Outside(Tools,Bag()).TakesInput);
        //読むだけの窓も、「戻る」で閉じられる
        var Notice=UiMenuSamples.Menu("""{"schema":"cge-ui/1","kind":"screen","name":"画面","cancel":"閉じる","children":[{"kind":"menu","name":"外","children":[{"kind":"text","name":"文","text":"お知らせ"}]}]}""",Rules);
        Assert.True(Notice.TakesInput);
        var Closing=new List<UiMenuSignal>();
        var Layout=UiMenuLayout.Create(Notice,Notice.Settle(default),new Vector2(1920f,1080f),Measure);
        var Control=new UiMenuControl();
        foreach(var Input in new UiMenuInput[]{new(),new(Submit:true),new(MoveY:1f),new(Scroll:3f),new(Cancel:true)}){ Control.Step(Notice,Notice.Settle(default),in Input,0.1f,Layout,Closing); }
        Assert.Equal("閉じる",Assert.Single(Closing).Event!.Name);
        Assert.True(Outside(Tools,Bag((1,"縄",1))).TakesInput);
    }

    [Fact,Trait("Category","Unit")]
    public void 出そろう前に押しても選んでいる物も開いている階層も変わらない(){
        var Values=Say("こんにちは");
        var Menu=UiMenuSamples.Menu("""{"schema":"cge-ui/1","kind":"screen","name":"画面","children":[{"kind":"text","name":"せりふ","text":"{会話.文}","reveal":0.1},{"kind":"menu","name":"外","children":[{"kind":"menu","name":"中","text":"中","children":[{"kind":"item","name":"奥","text":"奥","action":"奥"}]},{"kind":"item","name":"横","text":"横","action":"横"}]}]}""",Rules);
        Menu.Refresh(Values);
        var At=Menu.Advance(Menu.Settle(new("中","奥")),0.1f);
        var Shown=UiMenuLayout.Create(Menu,At,new Vector2(1920f,1080f),Measure);
        var Row=Shown.Row("横")!;
        var Point=Row.Place+Row.Size*0.5f;
        Assert.Equal("横",Shown.HitAt(Point).Box!.Part!.Name);
        var Signals=new List<UiMenuSignal>();
        UiMenuState Press(UiMenuState Now){
            var Control=new UiMenuControl();
            foreach(var Held in new[]{false,true,false}){ Now=Control.Step(Menu,Now,new UiMenuInput(Point,Held,0f,0f,false,false,0f,""),0.01f,Shown,Signals); }
            return Now;
        }
        var Next=Press(At);
        Assert.Equal(("中","奥"),(Next.Path,Next.Selected));
        Assert.Empty(Signals);
        Assert.Contains("こんにちは",Letters(Menu,Next));
        Next=Press(Next);
        Assert.Equal(("","横"),(Next.Path,Next.Selected));
        Assert.Equal("横",Assert.Single(Signals).Event!.Name);
    }

    [Fact,Trait("Category","Unit")]
    public void 知らせは押した行と書いた値を持つ(){
        var Values=Bag((5,"薬",1),(6,"縄",2));
        var Menu=Create(Tools,Values);
        var At=Menu.Settle(default);
        Menu.Move(ref At,1);
        var Used=Decide(Menu,At);
        Assert.Equal("道具を使う",Used.Name);
        Assert.True(Used.TryRow("道具",out var Row));
        Assert.Equal(new UiRow(6,1),Row);
        Values.Add("店",9,("割引",UiValue.Fixed(((Int128)1<<63)+1)),("名",UiValue.Words("灯")),("数",UiValue.Whole(300)));
        var Buy=Decide(Create("""{"kind":"item","name":"買う","text":"買う","action":{"event":"買う","割引":"{店.割引}","名":"{店.名}","数":"{店.数}","定価":0.35,"字":"そのまま","急ぐ":true,"番号":-7}}""",Values),default(UiMenuState) with { Selected="買う" });
        Assert.True(Buy.TryScaled("割引",out var Exact));
        Assert.Equal(((Int128)1<<63)+1,Exact);
        Assert.True(Buy.TryWords("名",out var Name)&&Name=="灯");
        Assert.True(Buy.TryWords("字",out var Plain)&&Plain=="そのまま");
        Assert.True(Buy.TryFlag("急ぐ",out var Fast)&&Fast);
        Assert.True(Buy.TryWhole<int>("番号",out var Number)&&Number==-7);
        //0.35 は、いちばん近い 2 の 64 乗分の幾つか
        Assert.True(Buy.TryScaled("定価",out var Price));
        Assert.Equal((Int128)6456360425798343066UL,Price);
        //収まらない数と、違う種類は渡さない
        Assert.True(Buy.TryWhole<int>("数",out _));
        Assert.False(Buy.TryWhole<byte>("数",out _));
        Assert.False(Buy.TryWhole<uint>("番号",out _));
        Assert.False(Buy.TryWhole<int>("割引",out _));
        Assert.False(Buy.TryNumber("名",out _));
        Assert.False(Buy.TryRow("数",out _));
    }

    [Fact,Trait("Category","Unit")]
    public void 切り替えとつまみは新しい値を知らせ自分では値を変えない(){
        var Values=new World();
        Values.Add("設定",1,("全画面",UiValue.Flag(true)),("音量",UiValue.Whole(4)));
        var Menu=Create("""{"kind":"toggle","name":"全","text":"全","value":"{設定.全画面}","action":"全画面を変える"},{"kind":"slider","name":"音","text":"音","value":"{設定.音量}","min":0,"max":10,"step":3,"action":{"event":"音量を変える","先":"音楽"}}""",Values);
        Assert.True(Decide(Menu,new("","全")).TryFlag(UiEvent.NewValue,out var On));
        Assert.False(On);
        var Signals=new List<UiMenuSignal>();
        Assert.True(Menu.Change(new("","音"),1,Signals));
        Assert.True(Menu.Change(new("","音"),1,Signals));
        Assert.All(Signals,Signal=>{
            Assert.True(Signal.Event!.TryNumber(UiEvent.NewValue,out var Volume)&&Volume==7f);
            Assert.True(Signal.Event!.TryWords("先",out var Target)&&Target=="音楽");
        });
        Assert.Equal(2,Signals.Count);
        //値が読めなければ、どちらへ変えるか決まらないので、知らせない
        Values.Remove("設定",1);
        Menu.Refresh(Values);
        var At=new UiMenuState("","全");
        Assert.False(Menu.Decide(ref At,Signals));
        Assert.False(Menu.Change(new("","音"),1,Signals));
        Assert.Equal(2,Signals.Count);
    }

    private const string Talk="""{"kind":"text","name":"せりふ","text":"{会話.文}","reveal":0.1},{"kind":"menu","name":"答え","children":[{"kind":"item","name":"はい","text":"はい","access":"Y","action":"答える"}]}""";
    private static World Say(string Text){
        var Result=new World();
        Result.Add("会話",1,("文",UiValue.Words(Text)));
        return Result;
    }

    [Fact,Trait("Category","Unit")]
    public void 文は決めた秒数ごとに1字ずつ出る(){
        var Menu=Outside(Talk,Say("か\u3099あ👨‍👩‍👧\nz"));
        var At=Menu.Settle(default);
        string Shown(float Seconds)=>Letters(Menu,Menu.Advance(At,Seconds)).FirstOrDefault(Text=>Text!="はい")?.TrimEnd()??"";
        //濁点を分けて書いた字も、家族の絵文字も 1 字。改行は数えない
        Assert.Equal(["","か\u3099","か\u3099あ","か\u3099あ👨‍👩‍👧","か\u3099あ👨‍👩‍👧\nz","か\u3099あ👨‍👩‍👧\nz"],new[]{0.05f,0.1f,0.2f,0.35f,0.4f,9f}.Select(Shown));
        //細かく進めても、まとめて進めても、同じ所まで出る
        var Fine=At;
        for(var Index=0;Index<30;Index++){ Fine=Menu.Advance(Fine,0.01f); }
        Assert.Equal(Letters(Menu,Menu.Advance(At,0.3f)),Letters(Menu,Fine));
        //出そろったら、秒数は増えない
        Assert.Equal(Menu.Advance(At,9f),Menu.Advance(Menu.Advance(At,9f),9f));
    }

    [Fact,Trait("Category","Unit")]
    public void 出そろう前の決定は残りを出すだけで次の決定から効く(){
        foreach(var Way in new[]{"決定","字"}){
            var Menu=Outside(Talk,Say("こんにちは"));
            var At=Menu.Advance(Menu.Settle(default),0.1f);
            var Signals=new List<UiMenuSignal>();
            bool Press(){
                if(Way=="字"){ return Menu.Access(ref At,'y',Signals); }
                return Menu.Decide(ref At,Signals);
            }
            Assert.Contains("こ",Letters(Menu,At));
            Assert.True(Press());
            Assert.Empty(Signals);
            Assert.Contains("こんにちは",Letters(Menu,At));
            Assert.True(Press());
            Assert.Equal("答える",Assert.Single(Signals).Event!.Name);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 文が替わると最初から出し直し値を読み直しただけでは戻らない(){
        var Values=Say("一つ目の文");
        var Menu=Outside(Talk,Values);
        var At=Menu.Advance(Menu.Settle(default),0.2f);
        Menu.Refresh(Values);
        Assert.Equal(At,Menu.Settle(At));
        Values.Set("会話",1,"文",UiValue.Words("二つ目の文"));
        Menu.Refresh(Values);
        var Next=Menu.Settle(At);
        Assert.Equal(0f,Next.RevealSeconds);
        Assert.NotEqual(At.RevealText,Next.RevealText);
        Assert.NotEqual(0UL,Next.RevealText);
        //1 字ずつ出す文が無い画面では、秒数も印も 0
        Assert.Equal((0f,0UL),(Standard().Settle(At).RevealSeconds,Standard().Settle(At).RevealText));
    }

    [Fact,Trait("Category","Unit")]
    public void 量と絵は値のとおりに出て読めなければ出ない(){
        const string Parts="""{"kind":"gauge","name":"体力","value":"{体.今}","max":"{体.最大}"},{"kind":"image","name":"顔","source":"{体.顔}"}""";
        var Values=new World();
        Values.Add("体",1,("今",UiValue.Whole(25)),("最大",UiValue.Whole(100)),("顔",UiValue.Words("Assets/顔.png")));
        var Menu=Outside(Parts,Values);
        string[]Images(){
            var Draws=new List<UiDraw>();
            UiMenuPainter.Paint(Menu,Menu.Settle(default),UiMenuLayout.Create(Menu,Menu.Settle(default),new Vector2(1920f,1080f),Measure),"","",Measure,Draws);
            return [.. Draws.Select(Draw=>Draw.Source).Where(Path=>!string.IsNullOrEmpty(Path))];
        }
        float[]Bars(){
            var Draws=new List<UiDraw>();
            UiMenuPainter.Paint(Menu,Menu.Settle(default),UiMenuLayout.Create(Menu,Menu.Settle(default),new Vector2(1920f,1080f),Measure),"","",Measure,Draws);
            return [.. Draws.Where(Draw=>Draw.Color==new Vector4(0f,1f,0f,1f)&&Draw.Size.X>0f).Select(Draw=>Draw.Size.X)];
        }
        Assert.Contains("Assets/顔.png",Images());
        Assert.Equal([25f],Bars());
        Values.Set("体",1,"最大",UiValue.Whole(50));
        Menu.Refresh(Values);
        Assert.Equal([50f],Bars());
        //上限だけが読めない時も、満タンの帯にしない
        Values.Set("体",1,"最大",UiValue.OutOfRange);
        Menu.Refresh(Values);
        Assert.Empty(Bars());
        Values.Remove("体",1);
        Menu.Refresh(Values);
        Assert.DoesNotContain("Assets/顔.png",Images());
        Assert.Empty(Bars());
        //絵が無いのは普通の状態なので、空の名前で探さない
        var Asked=new List<string>();
        UiMenuLayout.Create(Menu,Menu.Settle(default),new Vector2(1920f,1080f),new Asking(Asked));
        Assert.Empty(Asked);
        Assert.Equal(["体力","顔"],Menu.Unread.Select(Item=>Item.Part.Name).Distinct().OrderBy(Name=>Name,StringComparer.Ordinal));
    }
}
