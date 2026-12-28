using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
namespace CSharpGameEngine.CodeAnalysis.Tests;
/// <summary>画面ファイル（<c>.cgeui</c>）に書いた値と知らせを C# と比べる。正しい答えは、設計書「画面ファイル」と「操作と状態」の表。</summary>
public sealed class UiBindingSpec {
    private const string Path="Assets/UI/店.cgeui";
    private const string Usings="""
        global using System; global using System.IO; global using System.Linq; global using System.Collections.Generic; global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;
        global using CSharpGameEngine.Lighting; global using CSharpGameEngine.Runtime.Animation; global using CSharpGameEngine.Runtime.Character; global using CSharpGameEngine.Runtime.Lighting;
        global using Logical = Logical128;
        """;
    private const string Game="""
        using CSharpGameEngine.Entities;
        using CSharpGameEngine.Numerics;
        namespace Sample;
        public struct 財布 { public int お金; public bool ある; public string 持ち主; public float 重さ; public LogicalScalar 利率; public Entity 主; public int[] 履歴; private int 秘密; public readonly int 倍=>this.お金*2; public static int 全部; }
        public struct 道具 { public string 名前; public int 個数; public bool 新しい; }
        public sealed class 帳面 { public int 数; }
        internal struct 内緒 { public int 数; }
        public readonly record struct 押す:IEvent;
        public readonly record struct 道具を使う(Entity 道具):IEvent;
        public readonly record struct 買う(int 番号):IEvent;
        public readonly record struct 変える(float 値):IEvent;
        public readonly record struct 決める(LogicalScalar 量,string 名):IEvent;
        public struct 書ける:IEvent { public byte 小さい; public bool 急ぐ; }
        public readonly record struct 並べる(int[] 列):IEvent;
        """;
    private const string Receivers="""
        namespace Sample { internal struct 受け手:CSharpGameEngine.Entities.ISystem {
            public void Update(in 押す 知らせ){} public void Update(in 道具を使う 知らせ){} public void Update(in 買う 知らせ){} public void Update(in 変える 知らせ){} public void Update(in 決める 知らせ){} public void Update(in 書ける 知らせ){} public void Update(in 並べる 知らせ){}
        } }
        """;
    private const string Press="\"action\":\"押す\"";
    private static string Item(string Rest)=>$$"""{"kind":"item","name":"行",{{Rest}}}""";
    private static string Screen(string Children)=>$$"""
        {"schema":"cge-ui/1","kind":"screen","name":"店","children":[
        {{Children}}
        ]}
        """;

    /// <summary>どれも正しい書き方。誤りも警告も出ない。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("字に数と字を入れる","\"text\":\"{財布.持ち主} {財布.お金} {財布.重さ} {財布.利率} {財布.倍}\",\"action\":\"押す\"")]
    [InlineData("説明に出す","\"text\":\"店\",\"help\":\"{財布.持ち主}は{財布.お金}枚\",\"action\":\"押す\"")]
    [InlineData("使えるかを読む","\"text\":\"店\",\"enabled\":\"{財布.ある}\",\"visible\":\"{財布.ある}\",\"action\":\"押す\"")]
    [InlineData("行を並べて渡す","\"repeat\":\"道具\",\"sort\":\"{行.名前}\",\"text\":\"{行.名前}\",\"value\":\"{行.個数}\",\"enabled\":\"{行.新しい}\",\"action\":{\"event\":\"道具を使う\",\"道具\":\"{行}\"}")]
    [InlineData("整数を渡す","\"text\":\"店\",\"action\":{\"event\":\"買う\",\"番号\":-3}")]
    [InlineData("整数の項目を渡す","\"text\":\"店\",\"action\":{\"event\":\"買う\",\"番号\":\"{財布.お金}\"}")]
    [InlineData("整数を論理数へ渡す","\"text\":\"店\",\"action\":{\"event\":\"決める\",\"量\":\"{財布.お金}\",\"名\":\"灯\"}")]
    [InlineData("論理数を論理数へ渡す","\"text\":\"店\",\"action\":{\"event\":\"決める\",\"量\":\"{財布.利率}\",\"名\":\"{財布.持ち主}\"}")]
    [InlineData("書ける項目へ渡す","\"text\":\"店\",\"action\":{\"event\":\"書ける\",\"小さい\":255,\"急ぐ\":true}")]
    [InlineData("Entity の項目を渡す","\"text\":\"店\",\"action\":{\"event\":\"道具を使う\",\"道具\":\"{財布.主}\"}")]
    [InlineData("言葉の表の名前","\"text\":\"@{無い.型}\",\"action\":\"押す\"")]
    public void 正しい書き方では何も出ない(string Name,string Rest)=>Assert.Equal((Name,""),(Name,Told(Screen(Item(Rest)),Receivers).Text));

    /// <summary>誤りは SYSGEN048。画面ファイルの場所と、直し方が出る。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("型の名前","\"text\":\"{財付.お金}\"","財付 が C# に無い","財布")]
    [InlineData("項目の名前","\"text\":\"{財布.お全}\"","お全 が無い","お金")]
    [InlineData("外から見えない項目","\"text\":\"{財布.秘密}\"","秘密 が無い","")]
    [InlineData("型そのものの項目","\"text\":\"{財布.全部}\"","全部 が無い","")]
    [InlineData("入り切りを字に出す","\"text\":\"{財布.ある}\"","bool","string の項目を C# に作り")]
    [InlineData("Entity を字に出す","\"text\":\"{財布.主}\"","Entity","string の項目を C# に作り")]
    [InlineData("並びを字に出す","\"text\":\"{財布.履歴}\"","int[]","string の項目を C# に作り")]
    [InlineData("数で見えるかを決める","\"text\":\"店\",\"visible\":\"{財布.お金}\"","visible","C# で済ませた項目")]
    [InlineData("字で使えるかを決める","\"text\":\"店\",\"enabled\":\"{財布.持ち主}\"","enabled","C# で済ませた項目")]
    [InlineData("行の型","\"repeat\":\"道貝\",\"text\":\"{行.名前}\"","道貝 が C# に無い","道具")]
    [InlineData("行の項目","\"repeat\":\"道具\",\"text\":\"{行.名}\"","道具 に、読める項目 名 が無い","名前")]
    [InlineData("入り切りで並べる","\"repeat\":\"道具\",\"sort\":\"{行.新しい}\",\"text\":\"{行.名前}\"","並べる順","")]
    [InlineData("クラス","\"text\":\"{帳面.数}\"","帳面","struct にする")]
    [InlineData("公開でない型","\"text\":\"{内緒.数}\"","内緒","public にする")]
    [InlineData("エンジンが渡す型","\"text\":\"{State.FixedTick}\"","State","Entity に付ける struct")]
    [InlineData("説明の項目","\"text\":\"店\",\"help\":\"{財布.お全}\"","お全 が無い","お金")]
    [InlineData("知らせの型","\"text\":\"{買う.番号}\"","買う","Entity に付ける struct")]
    public void 値の間違いは場所と直し方を出してビルドを止める(string Name,string Rest,string Problem,string Fix){
        var (Text,Problems)=Told(Screen(Item(Rest+","+Press)),Receivers);
        var Found=Assert.Single(Problems);
        Assert.Equal((Name,"SYSGEN048",DiagnosticSeverity.Error),(Name,Found.Id,Found.Severity));
        Assert.Equal((Path,1),(Found.Location.GetLineSpan().Path,Found.Location.GetLineSpan().StartLinePosition.Line));
        Assert.Contains(Problem,Text);
        Assert.Contains(Fix,Text);
    }

    [Theory,Trait("Category","Unit")]
    [InlineData("字で量を出す","{\"kind\":\"gauge\",\"name\":\"量\",\"value\":\"{財布.持ち主}\",\"max\":10}")]
    [InlineData("入り切りで上限を決める","{\"kind\":\"gauge\",\"name\":\"量\",\"value\":\"{財布.お金}\",\"max\":\"{財布.ある}\"}")]
    [InlineData("字で下限を決める","{\"kind\":\"slider\",\"name\":\"量\",\"text\":\"量\",\"value\":3,\"min\":\"{財布.持ち主}\",\"max\":10,\"action\":\"変える\"}")]
    [InlineData("入り切りで刻みを決める","{\"kind\":\"slider\",\"name\":\"量\",\"text\":\"量\",\"value\":3,\"max\":10,\"step\":\"{財布.ある}\",\"action\":\"変える\"}")]
    [InlineData("まとまりの中の行の項目","{\"kind\":\"group\",\"name\":\"組\",\"repeat\":\"道具\",\"children\":[{\"kind\":\"value\",\"name\":\"値\",\"value\":\"{行.個}\"}]}")]
    [InlineData("数で絵を選ぶ","{\"kind\":\"image\",\"name\":\"絵\",\"source\":\"{財布.お金}\"}")]
    [InlineData("数で切り替える","{\"kind\":\"toggle\",\"name\":\"切\",\"text\":\"切\",\"value\":\"{財布.お金}\",\"action\":\"切る\"}")]
    [InlineData("入り切りを値に出す","{\"kind\":\"value\",\"name\":\"値\",\"value\":\"{財布.ある}\"}")]
    public void 部品ごとに使える値の種類が違う(string Name,string Part)=>Assert.Equal((Name,"SYSGEN048"),(Name,Assert.Single(Told(Screen(Part),Receivers+"\nnamespace Sample { public readonly record struct 切る(bool 値):CSharpGameEngine.Entities.IEvent; internal struct 切り手:CSharpGameEngine.Entities.ISystem { public void Update(in 切る 知らせ){} } }").Problems).Id));

    /// <summary>誤りは SYSGEN049。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("名前","\"押ず\"","押ず が C# に無い","押す")]
    [InlineData("イベントでない型","\"財布\"","財布","IEvent")]
    [InlineData("項目が足りない","\"買う\"","番号 に渡す値が無い","\"event\": \"買う\"")]
    [InlineData("余分な項目","{\"event\":\"買う\",\"番号\":1,\"番\":2}","項目 番 が無い","番号")]
    [InlineData("小数を整数へ","{\"event\":\"買う\",\"番号\":1.5}","番号 は int","1.5 は渡せない")]
    [InlineData("大き過ぎる整数","{\"event\":\"書ける\",\"小さい\":256,\"急ぐ\":true}","小さい は byte","256 は渡せない")]
    [InlineData("負の数を byte へ","{\"event\":\"書ける\",\"小さい\":-1,\"急ぐ\":true}","小さい は byte","-1 は渡せない")]
    [InlineData("字を整数へ","{\"event\":\"買う\",\"番号\":\"3\"}","番号 は int","\"3\" は渡せない")]
    [InlineData("論理数を整数へ","{\"event\":\"買う\",\"番号\":\"{財布.利率}\"}","番号 は int","{財布.利率}")]
    [InlineData("整数を Entity へ","{\"event\":\"道具を使う\",\"道具\":\"{財布.お金}\"}","Entity","{財布.お金}")]
    [InlineData("入り切りを字へ","{\"event\":\"決める\",\"量\":1,\"名\":true}","名 は string","true は渡せない")]
    [InlineData("渡せない型の項目","{\"event\":\"並べる\",\"列\":1}","列 は int[]","画面から渡せない")]
    public void 知らせの間違いは場所と直し方を出してビルドを止める(string Name,string Action,string Problem,string Fix){
        var (Text,Problems)=Told(Screen(Item("\"text\":\"店\",\"action\":"+Action)),Receivers);
        var Found=Assert.Single(Problems,static Item=>Item.Severity==DiagnosticSeverity.Error);
        Assert.Equal((Name,"SYSGEN049"),(Name,Found.Id));
        Assert.Equal((Path,1),(Found.Location.GetLineSpan().Path,Found.Location.GetLineSpan().StartLinePosition.Line));
        Assert.Contains(Problem,Text);
        Assert.Contains(Fix,Text);
    }

    [Theory,Trait("Category","Unit")]
    [InlineData("toggle","押す","値 を足す"),InlineData("toggle","変える","bool にする"),InlineData("slider","押す","値 を足す"),InlineData("slider","数える","LogicalScalar にする"),InlineData("slider","変える","")]
    public void 切り替えとつまみは新しい値を受ける項目が要る(string Kind,string Event,string Fix){
        var Value="\"value\":true";
        if(Kind=="slider"){ Value="\"value\":3,\"max\":10"; }
        var (Text,Problems)=Told(Screen($$"""{"kind":"{{Kind}}","name":"行","text":"行",{{Value}},"action":"{{Event}}"}"""),Receivers+"\nnamespace Sample { public readonly record struct 数える(int 値):CSharpGameEngine.Entities.IEvent; internal struct 数え手:CSharpGameEngine.Entities.ISystem { public void Update(in 数える 知らせ){} } }");
        if(Fix.Length==0){
            Assert.Empty(Problems);
            return;
        }
        Assert.Equal("SYSGEN049",Assert.Single(Problems).Id);
        Assert.Contains(Fix,Text);
    }

    [Fact,Trait("Category","Unit")]
    public void 同じ名前の型が2つあれば誤りにしゲームの型をエンジンの型より先に使う(){
        var Line=Screen(Item("\"text\":\"{店主.歳}\","+Press));
        var Two=Told(Line,Receivers+"\nnamespace A { public struct 店主 { public int 歳; } } namespace B { public struct 店主 { public int 歳; } }");
        Assert.Equal("SYSGEN048",Assert.Single(Two.Problems).Id);
        Assert.Contains("A.店主、B.店主",Two.Text);
        Assert.Equal("",Told(Line,Receivers+"\nnamespace A { public struct 店主 { public int 歳; } } namespace CSharpGameEngine.B { public struct 店主 { public int 歳; } }").Text);
    }

    [Fact,Trait("Category","Unit")]
    public void まとまりの行とつまみの下限と刻みに値を書ける(){
        const string Parts="""
            {"kind":"group","name":"組","repeat":"道具","children":[{"kind":"value","name":"値","value":"{行.個数}"},{"kind":"item","name":"使う","text":"{行.名前}","action":{"event":"道具を使う","道具":"{行}"}}]},
            {"kind":"slider","name":"量","text":"量","value":"{財布.お金}","min":"{財布.重さ}","max":"{財布.お金}","step":"{財布.利率}","action":"変える"}
            """;
        Assert.Equal("",Told(Screen(Parts),Receivers).Text);
    }

    /// <summary>使わない型まで毎フレーム集めると、画面に関係の無いゲームの大きさで遅くなる。</summary>
    [Fact,Trait("Category","Unit")]
    public void 画面ファイルに無い型とイベントのコードは作らない(){
        var (Result,_)=Run(Screen(Item("\"text\":\"{財布.お金}\","+Press)),Receivers,"Windows",IsUi);
        var Made=Result.GeneratedTrees.Single(static Tree=>Tree.FilePath.Contains("UiBinding",StringComparison.Ordinal)).ToString();
        foreach(var Name in new[]{"Sample.財布","Sample.押す"}){ Assert.Contains(Name,Made); }
        foreach(var Name in new[]{"道具","買う","変える","決める","書ける","並べる","内緒"}){ Assert.DoesNotContain(Name,Made); }
    }

    [Fact,Trait("Category","Unit")]
    public void 壊れた画面ファイルでは生成器が止まらない(){
        foreach(var Text in new[]{"","{","[]","{\"children\":3}","{\"children\":[1,null,{\"action\":[],\"text\":{},\"repeat\":4}]}"}){ Assert.Equal((Text,""),(Text,Told(Text,Receivers).Text)); }
    }

    // ---- 時期 ----

    private static readonly string OnePress=Screen(Item("\"text\":\"店\","+Press));
    private static string InGame(string Code)=>"\nnamespace Sample { using CSharpGameEngine.Entities; "+Code+" }";

    /// <summary>固定ティックは 1 フレームに 0 回のことがあり、止めた画面では必ずそうなる。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("FixedSimulation"),InlineData("PhysicsSimulation"),InlineData("PostPhysics")]
    public void 固定ティックで画面の知らせを受けるのは誤り(string Phase){
        var (Text,Problems)=Told(OnePress,InGame($$"""[SystemPhase(SystemPhase.{{Phase}})] internal struct 店員:ISystem { public void Update(in 押す 知らせ){} }"""));
        Assert.Equal(("SYSGEN050",DiagnosticSeverity.Error),(Assert.Single(Problems).Id,Problems[0].Severity));
        Assert.Contains(Phase,Text);
        Assert.Contains("[SystemPhase(SystemPhase.FrameInput)]",Text);
    }

    [Fact,Trait("Category","Unit")]
    public void 固定ティックの送り手と画面が同じ知らせを送るのは誤り(){
        var Sender=InGame("[SystemPhase(SystemPhase.FixedSimulation)] internal struct 自動:ISystem { public void Update(ref 財布 財布,in EventWriter<押す> 口){} } internal struct 店員:ISystem { public void Update(in 押す 知らせ){} }");
        var (Text,Problems)=Told(OnePress,Sender);
        Assert.Contains(Problems,static Item=>Item.Id=="SYSGEN050"&&Item.Severity==DiagnosticSeverity.Error);
        Assert.Contains("イベントを 2 つに分け",Text);
        //同じ System が、画面の知らせと固定ティックの知らせの両方を受けるのも、時期が決まらない
        var Both=Told(OnePress,InGame("[SystemPhase(SystemPhase.FixedSimulation)] internal struct 自動:ISystem { public void Update(ref 財布 財布,in EventWriter<買う> 口){} } internal struct 店員:ISystem { public void Update(in 押す 知らせ){} public void Update(in 買う 知らせ){} }"));
        Assert.Equal("SYSGEN050",Assert.Single(Both.Problems).Id);
        Assert.Contains("別の System に分ける",Both.Text);
    }

    /// <summary>受けた System が続けて送る知らせも、同じフレームの中で受ける。止めた画面では、固定ティックが来ない。</summary>
    [Fact,Trait("Category","Unit")]
    public void 画面の知らせから続く知らせも同じフレームで受ける(){
        const string Clerk="internal struct 店員:ISystem { public void Update(in 押す 知らせ,in EventWriter<買う> 口){} } ";
        const string Sound="internal struct 音:ISystem { public void Update(in 買う 知らせ,in EventWriter<変える> 口){} } internal struct 灯:ISystem { public void Update(in 変える 知らせ){} } internal struct 両方:ISystem { public void Update(in 押す 知らせ){} public void Update(in 買う 知らせ){} } ";
        {
            //買う は、店員だけが送る時も、画面も送る時も、時期が 1 つに決まる
            foreach(var Items in new[]{OnePress,Screen(Item("\"text\":\"店\","+Press)+",\n"+Item("\"text\":\"店\",\"action\":{\"event\":\"買う\",\"番号\":1}").Replace("\"行\"","\"次\""))}){
                var (Result,_)=Run(Items,InGame(Clerk+Sound+"[SystemPhase(SystemPhase.FixedSimulation)] internal struct 一時計:ISystem { public void Update(ref 財布 財布)=>財布.お金++; }"),"Windows",IsUi);
                Assert.Empty(Result.Diagnostics.Where(static Item=>Own.Contains(Item.Id)));
                var Order=OrderOf(Result);
                int[]Places=[.. new[]{"Sample.店員","Sample.音","Sample.灯","Sample.一時計"}.Select(Name=>Order.IndexOf(Name))];
                Assert.All(Places,static Place=>Assert.True(Place>=0));
                Assert.Equal(Places.Order(),Places);
                Assert.InRange(Order.IndexOf("Sample.両方"),Places[0]+1,Places[3]-1);
            }
        }
        {
            //固定ティックと決めた受け手と送り手は、届かないので誤り
            var (Text,Problems)=Told(OnePress,InGame(Clerk+"[SystemPhase(SystemPhase.FixedSimulation)] internal struct 音:ISystem { public void Update(in 買う 知らせ){} }"));
            Assert.Equal("SYSGEN050",Assert.Single(Problems).Id);
            Assert.Contains("音",Text);
            (Text,Problems)=Told(OnePress,InGame(Clerk+"[SystemPhase(SystemPhase.FixedSimulation)] internal struct 自動:ISystem { public void Update(ref 財布 財布,in EventWriter<買う> 口){} } internal struct 音:ISystem { public void Update(in 買う 知らせ){} }"));
            Assert.Contains(Problems,static Item=>Item.Id=="SYSGEN050");
            Assert.Contains("イベントを 2 つに分け",Text);
        }
    }

    /// <summary>効果音のように、画面からもゲームからも送る知らせ。Presentation の受け手には、どちらも同じフレームに届く。</summary>
    [Fact,Trait("Category","Unit")]
    public void 描く時期に受けるなら画面と固定ティックの両方から送れる(){
        const string Fight="internal struct 店員:ISystem { public void Update(in 押す 知らせ,in EventWriter<買う> 口){} } internal struct 戦い:ISystem { public void Update(ref 財布 財布,in EventWriter<買う> 口){} } ";
        Assert.Equal("",Told(OnePress,InGame(Fight+"[SystemPhase(SystemPhase.Presentation)] internal struct 音:ISystem { public void Update(in 買う 知らせ){} }")).Text);
        const string Direct="[SystemPhase(SystemPhase.FixedSimulation)] internal struct 戦い:ISystem { public void Update(ref 財布 財布,in EventWriter<押す> 口){} } [SystemPhase(SystemPhase.Presentation)] internal struct 音:ISystem { public void Update(in 押す 知らせ){} }";
        Assert.Equal("",Told(OnePress,InGame(Direct)).Text);
    }

    /// <summary>前から FrameInput で動く System が、画面の知らせも受けるようになっても、別の処理が送る知らせの受け手は動かさない。</summary>
    [Fact,Trait("Category","Unit")]
    public void 画面と関係の無い知らせの受け手は時期が変わらない(){
        const string Hand="[SystemPhase(SystemPhase.FrameInput)] internal struct 操作:ISystem { public void Update(ref 財布 財布,in EventWriter<買う> 口){} public void Update(in 押す 知らせ){} } internal struct 弾:ISystem { public void Update(in 買う 知らせ){} } ";
        const string Clock="[SystemPhase(SystemPhase.FixedSimulation)] internal struct 一時計:ISystem { public void Update(ref 財布 財布)=>財布.お金++; }";
        var (Result,_)=Run(OnePress,InGame(Hand+Clock),"Windows",IsUi);
        Assert.Empty(Result.Diagnostics.Where(static Item=>Own.Contains(Item.Id)));
        Assert.Equal(["Sample.操作","Sample.一時計","Sample.弾"],OrderOf(Result).Where(static Name=>Name.StartsWith("Sample.",StringComparison.Ordinal)));
        Assert.Equal("",Told(OnePress,InGame(Hand+"internal struct 敵:ISystem { public void Update(ref 財布 財布,in EventWriter<買う> 口){} }")).Text);
    }

    /// <summary>描く前に値を集めた後で書くと、画面にはいつも 1 フレーム前の値が出る。</summary>
    [Fact,Trait("Category","Unit")]
    public void 描く時期に値を書く処理には順番の案内を出す(){
        string Of(string Head){
            var (Result,_)=Run(Screen(Item("\"text\":\"{財布.お金}\","+Press)),Receivers+InGame(Head+"[SystemPhase(SystemPhase.Presentation)] internal struct 写し手:ISystem { public void Update(ref 財布 財布)=>財布.お金++; }"),"Windows",IsUi);
            return string.Join("\n",Result.Diagnostics.Where(static Item=>Item.Id=="SYSGEN047").Select(static Item=>Item.GetMessage()));
        }
        Assert.Contains("'Sample.写し手'",Of(""));
        Assert.Contains("UiValuesForDraw",Of(""));
        Assert.DoesNotContain("写し手",Of("[RunsBefore(typeof(CSharpGameEngine.Runtime.Windows.UiScreenGather))] "));
    }

    /// <summary>コンストラクターの引数と同じ名前の required の項目は、C# では後からも書かなければならない。</summary>
    [Fact,Trait("Category","Unit")]
    public void 必ず書く項目のあるイベントも作れる(){
        const string Events="namespace Sample { public struct 払う:CSharpGameEngine.Entities.IEvent { public required int 番号; public string 名; public 払う(int 番号){ this.番号=番号; this.名=\"\"; } } internal struct 会計:CSharpGameEngine.Entities.ISystem { public void Update(in 払う 知らせ){} } }";
        Assert.Equal("",Told(Screen(Item("\"text\":\"店\",\"action\":{\"event\":\"払う\",\"番号\":1,\"名\":\"灯\"}")),Events).Text);
    }

    [Fact,Trait("Category","Unit")]
    public void 画面を書き替える受け手に順番の案内を出さない(){
        var (Result,_)=Run(OnePress,InGame("[SystemPhase(SystemPhase.FrameInput)] internal struct 店員:ISystem { public void Update(in 押す 知らせ){} public void Update(ref CSharpGameEngine.Runtime.Windows.UiScreen 画面)=>画面.Open=false; }"),"Windows",IsUi);
        Assert.DoesNotContain(Result.Diagnostics,static Item=>Item.Id=="SYSGEN047"&&Item.GetMessage().Contains("店員",StringComparison.Ordinal)&&Item.GetMessage().Contains("UiScreenWriteback",StringComparison.Ordinal));
    }

    /// <summary>後から画面ファイルに知らせを書き足した時に、送るコードが無いことを、動いている画面が知らせられるように。</summary>
    [Fact,Trait("Category","Unit")]
    public void 知らせを送るコードがあるかを画面に伝える(){
        string Made(string Rest)=>Run(Screen($$"""{"kind":"text","name":"字",{{Rest}}}"""),Receivers,"Windows",IsUi).Result.GeneratedTrees.Single(static Tree=>Tree.FilePath.Contains("UiBinding",StringComparison.Ordinal)).ToString();
        Assert.Contains("IsSending = true",Made("\"text\":\"店\","+Press));
        Assert.DoesNotContain("IsSending = true",Made("\"text\":\"{財布.お金}\""));
    }

    [Fact,Trait("Category","Unit")]
    public void 受け手が無ければ画面ファイルの行に警告を出す(){
        var (Text,Problems)=Told(OnePress,"");
        var Found=Assert.Single(Problems);
        Assert.Equal(("SYSGEN051",DiagnosticSeverity.Warning),(Found.Id,Found.Severity));
        Assert.Equal((Path,1),(Found.Location.GetLineSpan().Path,Found.Location.GetLineSpan().StartLinePosition.Line));
        Assert.Contains("押す を受ける System が無い",Text);
    }

    [Fact,Trait("Category","Unit")]
    public void 毎ティックの処理が毎フレームに移る時は警告を出す(){
        const string Mixed="internal struct 店員:ISystem { public void Update(in 押す 知らせ){} public void Update(ref 財布 財布)=>財布.お金++; }";
        var (Text,Problems)=Told(OnePress,InGame(Mixed));
        Assert.Equal(("SYSGEN052",DiagnosticSeverity.Warning),(Assert.Single(Problems).Id,Problems[0].Severity));
        Assert.Contains("別の System に分ける",Text);
        Assert.Empty(Told(OnePress,InGame("[SystemPhase(SystemPhase.FrameInput)] "+Mixed)).Problems);
        Assert.Empty(Told(OnePress,InGame("[SystemPhase(SystemPhase.FrameInput)] internal struct 店員:ISystem { public void Update(in 押す 知らせ){} } internal struct 帳簿:ISystem { public void Update(ref 財布 財布)=>財布.お金++; }")).Problems);
    }

    /// <summary>同じ時期の中は名前の順に並ぶ。「一時計」は受け手のどれよりも先の名前なので、受け手が固定ティックに残ると順が変わる。値を集めてから入力を調べ、知らせを送ってから、受け手を同じ FrameInput で動かす。描く前にも、値を集め直す。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("Browser","Browser/","Portable/"),InlineData("Android","Android/","Portable/"),InlineData("Windows")]
    public void 時期を書かない受け手は知らせと同じフレームに動く(string Platform,params string[]Folders){
        var Code=InGame("internal struct 店員:ISystem { public void Update(in 押す 知らせ){} } [SystemPhase(SystemPhase.FixedSimulation)] internal struct 一時計:ISystem { public void Update(ref 財布 財布)=>財布.お金++; }");
        var (Result,_)=Run(Screen(Item("\"text\":\"{財布.お金}\","+Press)),Code,Platform,IsRuntime,Folders);
        Assert.DoesNotContain(Result.Diagnostics,static Item=>Item.Id is "SYSGEN033" or "SYSGEN034" or "SYSGEN035" or "SYSGEN048" or "SYSGEN049" or "SYSGEN050");
        Assert.DoesNotContain(Result.Diagnostics,static Item=>Item.Id=="SYSGEN047"&&Item.GetMessage().Contains("UiValues",StringComparison.Ordinal));
        var Order=OrderOf(Result);
        const string Space="CSharpGameEngine.Runtime.Windows.";
        string[]Wanted=[Space+"UiScreenCollect",Space+"UiValuesForInput",Space+"UiScreenSolve",Space+"UiScreenWriteback",Space+"UiEventSender","Sample.店員","Sample.一時計",Space+"UiScreenGather",Space+"UiValuesForDraw",Space+"UiScreenDraw"];
        var Places=Wanted.Select(Name=>Order.IndexOf(Name)).ToArray();
        Assert.All(Places,static Place=>Assert.True(Place>=0));
        Assert.Equal(Places.Order(),Places);
    }

    [Fact,Trait("Category","Unit")]
    public void 画面ファイルが無ければ何も作らない(){
        var (Result,_)=Run(null,Receivers,"Windows",IsUi);
        Assert.DoesNotContain(Result.GeneratedTrees,static Tree=>Tree.FilePath.Contains("UiBinding",StringComparison.Ordinal));
        Assert.DoesNotContain(Result.Diagnostics,static Item=>Item.Id is "SYSGEN048" or "SYSGEN049" or "SYSGEN050" or "SYSGEN051" or "SYSGEN052");
        //時期を書かない受け手は、前と同じ固定ティックに残る。画面ファイルがあって、その知らせを送る時だけ移る
        const string Code="[SystemPhase(SystemPhase.FrameInput)] internal struct 機械:ISystem { public void Update(ref 財布 財布,in EventWriter<押す> 口){} } internal struct 店員:ISystem { public void Update(in 押す 知らせ){} } [SystemPhase(SystemPhase.FixedSimulation)] internal struct 一時計:ISystem { public void Update(ref 財布 財布)=>財布.お金++; }";
        List<string>Mine(string?Screen)=>[.. OrderOf(Run(Screen,InGame(Code),"Windows",IsUi).Result).Where(static Name=>Name.StartsWith("Sample.",StringComparison.Ordinal))];
        Assert.Equal(["Sample.機械","Sample.一時計","Sample.店員"],Mine(null));
        Assert.Equal(["Sample.機械","Sample.店員","Sample.一時計"],Mine(OnePress));
    }

    // ---- 動かす ----

    /// <summary>System が動く順。</summary>
    private static List<string>OrderOf(GeneratorDriverRunResult Result){
        var Loop=Result.GeneratedTrees.Single(static Tree=>System.IO.Path.GetFileName(Tree.FilePath)=="GameSystem.Loop.g.cs").ToString();
        return [.. Regex.Matches(Loop,"Measurement\\?\\.Begin\\(Phase, \"([^\"]*)\"\\)").SelectMany(static Match=>Match.Groups[1].Value.Split(" + "))];
    }
    private static readonly string[]Own=["SYSGEN048","SYSGEN049","SYSGEN050","SYSGEN051","SYSGEN052"];
    private static (string Text,Diagnostic[]Problems)Told(string Screen,string Code){
        var (Result,Complete)=Run(Screen,Code,"Windows",IsUi);
        Diagnostic[]Problems=[.. Result.Diagnostics.Where(static Item=>Own.Contains(Item.Id))];
        // 作ったコードが、渡した型と合っているか。
        if(Result.GeneratedTrees.SingleOrDefault(static Tree=>Tree.FilePath.Contains("UiBinding",StringComparison.Ordinal)) is { }Made&&Problems.All(static Item=>Item.Severity!=DiagnosticSeverity.Error)){
            Assert.Empty(Complete.GetSemanticModel(Made).GetDiagnostics().Where(static Item=>Item.Severity==DiagnosticSeverity.Error));
        }
        return (string.Join("\n",Problems.Select(static Item=>Item.GetMessage())),Problems);
    }
    /// <summary>画面の部分だけのエンジン。短い時間で確かめるため。</summary>
    private static bool IsUi(string File,string[]Folders)=>File.StartsWith("Runtime/Ui/",StringComparison.Ordinal)||File=="Runtime/Windows/UiScreenView.cs";
    private static bool IsRuntime(string File,string[]Folders){
        const string Root="Runtime/";
        if(!File.StartsWith(Root,StringComparison.Ordinal)){ return false; }
        var Relative=File[Root.Length..];
        return !((string[])["Android/","Browser/","Portable/"]).Any(Folder=>Relative.StartsWith(Folder,StringComparison.Ordinal))||Folders.Any(Folder=>Relative.StartsWith(Folder,StringComparison.Ordinal));
    }
    private static (GeneratorDriverRunResult Result,CSharpCompilation Complete)Run(string?Screen,string Code,string Platform,Func<string,string[],bool>IsWanted,params string[]Folders){
        var Options=GameSystemParallelAnalyzerSpec.Options.WithPreprocessorSymbols("CGE_PLATFORM_"+Platform.ToUpperInvariant());
        var Assembly=typeof(UiBindingSpec).Assembly;
        List<SyntaxTree>Trees=[CSharpSyntaxTree.ParseText(Usings,Options),CSharpSyntaxTree.ParseText(Game,Options),CSharpSyntaxTree.ParseText(Code,Options)];
        foreach(var Resource in Assembly.GetManifestResourceNames()){
            var File=Resource.Replace('\\','/');
            if(!IsWanted(File,Folders)){ continue; }
            using StreamReader Reader=new(Assembly.GetManifestResourceStream(Resource)!);
            Trees.Add(CSharpSyntaxTree.ParseText(Reader.ReadToEnd(),Options,File));
        }
        var Compilation=CSharpCompilation.Create("Sample",Trees,
            [..GameSystemParallelAnalyzerSpec.References.Value,
                MetadataReference.CreateFromFile(System.IO.Path.Combine(AppContext.BaseDirectory,"Engine.dll")),
                MetadataReference.CreateFromFile(System.IO.Path.Combine(AppContext.BaseDirectory,"World.dll")),
                MetadataReference.CreateFromFile(System.IO.Path.Combine(AppContext.BaseDirectory,"Physics.dll"))],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable,allowUnsafe:true));
        ImmutableArray<AdditionalText>Files=[];
        if(Screen is not null){ Files=[new Text(Path,Screen)]; }
        var Result=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],Files,Options).RunGenerators(Compilation).GetRunResult();
        Assert.All(Result.Results,static Generator=>Assert.Null(Generator.Exception));
        return (Result,Compilation.AddSyntaxTrees(Result.GeneratedTrees));
    }
    private sealed class Text(string FilePath,string Content):AdditionalText {
        public override string Path=>FilePath;
        public override SourceText GetText(CancellationToken CancellationToken=default)=>SourceText.From(Content,Encoding.UTF8);
    }
}
