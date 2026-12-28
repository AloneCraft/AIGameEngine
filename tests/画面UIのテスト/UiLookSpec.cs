using System.Text;
using System.Text.Json.Nodes;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Tests;
/// <summary>見た目ファイルの読み込みと、重ねる順。</summary>
public class UiLookSpec{
    private const UiStates Every=(UiStates)255;
    private static UiLookTarget Item(string Name)=>UiLookTarget.Of(Samples.Screen(Samples.Text("メニュー.cgeui")).Find(Name)!);
    private static string?Value(UiLook Look,UiLookTarget Target,UiStates Active,string Path)=>Look.Resolve(Target,Active)[Path]?.Json.ToJson();
    private static UiLook Rules(string Rules)=>Samples.Look($$"""{"schema":"cge-ui-theme/2","rules":{{Rules}}}""");

    /// <summary>設計書の「重ねる順」から手で並べた、弱い順の鍵。相手は「ファイル」の中の「残す」の中の「上書き保存」（2 段目）。</summary>
    private static readonly (string?Container,string Key)[]WeakToStrong=[
        (null,"item"),(null,"item@2"),(null,"item#上書き保存"),
        ("menu","item"),("menu","item@2"),("menu","item#上書き保存"),("menu@2","item"),("menu@2","item@2"),("menu@2","item#上書き保存"),("menu#ファイル","item"),("menu#ファイル","item@2"),("menu#ファイル","item#上書き保存"),
        ("group","item"),("group","item@2"),("group","item#上書き保存"),("group@2","item"),("group#残す","item"),("group#残す","item@2"),("group#残す","item#上書き保存"),
        (null,"item:open"),(null,"item@2:open"),(null,"item#上書き保存:open"),("menu","item:open"),("group","item:open"),("group#残す","item#上書き保存:open"),
        (null,"item:hover"),("menu","item:hover"),(null,"item:selected"),("group#残す","item:selected"),(null,"item:pressed"),("menu#ファイル","item:pressed"),
        (null,"item:disabled"),("group","item@2:disabled"),(null,"item:closed"),(null,"item#上書き保存:closed"),("menu","item:closed"),
    ];
    /// <summary>当たらない鍵。どれも、当たる物より強い書き方にしてある。</summary>
    private static readonly (string?Container,string Key)[]Others=[
        (null,"item@1:closed"),(null,"item#設定:closed"),(null,"text:closed"),("menu@1","item:closed"),("menu#主メニュー","item:closed"),("menu#開き直す","item:closed"),("group@1","item:closed"),("menu#ファイル","toggle:closed"),
    ];

    private static UiLook Ranked(int Count,Random Random){
        var Rules=new JsonObject();
        void Add((string?Container,string Key)Rule,int Size){
            var Owner=Rules;
            if(Rule.Container is { }Container){
                if(Rules[Container] is null){ Rules[Container]=new JsonObject{["inside"]=new JsonObject()}; }
                Owner=(JsonObject)Rules[Container]!["inside"]!;
            }
            Owner[Rule.Key]=new JsonObject{["size"]=Size};
        }
        for(var Rank=1;Rank<=Count;Rank++){ Add(WeakToStrong[Rank-1],Rank); }
        foreach(var Other in Others){ Add(Other,999); }
        return UiLookSpec.Rules(Samples.Shuffle(Rules,Random)!.ToJsonString());
    }

    [Fact,Trait("Category","Unit")]
    public void 重ねる順は手で並べた表のとおりで書いた順によらない(){
        var Target=Item("上書き保存");
        for(var Count=1;Count<=WeakToStrong.Length;Count++){
            for(var Seed=0;Seed<4;Seed++){
                Assert.Equal((Count,Count.ToString()),(Count,Value(Ranked(Count,new(Seed*100+Count)),Target,Every,"size")));
            }
        }
        //入っていない状態は当たらない
        var All=Ranked(WeakToStrong.Length,new(1));
        Assert.Equal("19",Value(All,Target,UiStates.None,"size"));
        Assert.Equal("29",Value(All,Target,UiStates.Open|UiStates.Selected,"size"));
        Assert.Equal("27",Value(All,Target,UiStates.Hover,"size"));
    }

    [Theory,Trait("Category","Unit")]
    [InlineData("標準.cgeuitheme")]
    [InlineData("切り抜き.cgeuitheme")]
    public void 見本の項目を入れ替えても全部の値が同じになる(string File){
        static string Everything(UiLook Look){
            var Text=new StringBuilder();
            foreach(var Part in Samples.Screen(Samples.Text("メニュー.cgeui")).Parts){
                var Targets=new List<UiLookTarget>{UiLookTarget.Of(Part)};
                if(Part is{Kind:UiKind.Menu,IsOuterMenu:false}){ Targets.Add(UiLookTarget.Row(Part)); }
                foreach(var Target in Targets){
                    for(var Active=0;Active<256;Active++){
                        var Resolved=Look.Resolve(Target,(UiStates)Active);
                        Text.Append(Target.Kind).Append(Target.Name).Append(Active);
                        foreach(var(Path,Value)in Resolved.Values.OrderBy(Item=>Item.Key,StringComparer.Ordinal)){ Text.Append(Path).Append(Samples.Canonical(Value.Json)); }
                        foreach(var(State,Values)in Resolved.Motions.OrderBy(Item=>Item.Key)){
                            Text.Append(State);
                            foreach(var(Path,Value)in Values.OrderBy(Item=>Item.Key,StringComparer.Ordinal)){ Text.Append(Path).Append(Samples.Canonical(Value.Json)); }
                        }
                        Text.Append('\n');
                    }
                }
            }
            return Text.ToString();
        }
        var Source=JsonNode.Parse(Samples.Text(File));
        var Expected=Everything(Samples.Look(Samples.Text(File)));
        Assert.Contains("\"#",Expected);
        for(var Seed=0;Seed<5;Seed++){
            Assert.Equal(Expected,Everything(Samples.Look(Samples.Shuffle(Source,new(Seed))!.ToJsonString())));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Resolve(){
        {
            //inside が 2 つ当たる時は、項目に近い入れ物が勝つ。遠い方だけに書いた値は残る
            var Look=Rules("""{"menu#ファイル":{"inside":{"item#上書き保存":{"size":10,"color":"#000000"}}},"group":{"inside":{"item":{"size":20}}}}""");
            Assert.Equal(("20","\"#000000\""),(Value(Look,Item("上書き保存"),UiStates.None,"size"),Value(Look,Item("上書き保存"),UiStates.None,"color")));
            Assert.Equal((null,null),(Value(Look,Item("新規作成"),UiStates.None,"size"),Value(Look,Item("新規作成"),UiStates.None,"color")));
        }
        {
            //inside は、入れ物の中と、中のまとまりの項目に当たり、下位メニューの中には当たらない。下位を開く行には当たる
            var Look=Rules("""{"menu#ファイル":{"inside":{"item":{"size":10}}}}""");
            Assert.Equal(("10","10",null,null),(Value(Look,Item("新規作成"),UiStates.None,"size"),Value(Look,Item("上書き保存"),UiStates.None,"size"),Value(Look,Item("自動"),UiStates.None,"size"),Value(Look,Item("設定"),UiStates.None,"size")));
            var Reopen=Samples.Screen(Samples.Text("メニュー.cgeui")).Find("開き直す")!;
            Assert.Equal("10",Value(Look,UiLookTarget.Row(Reopen),UiStates.None,"size"));
        }
        {
            //入れ子のメニューは、行と中身で別の鍵が当たる
            var Menu=Samples.Screen(Samples.Text("メニュー.cgeui")).Find("ファイル")!;
            var Look=Rules("""{"item@1":{"height":1},"item#ファイル":{"width":2},"menu@2":{"height":3},"menu#ファイル":{"width":4}}""");
            Assert.Equal(("1","2","3","4"),(Value(Look,UiLookTarget.Row(Menu),UiStates.None,"height"),Value(Look,UiLookTarget.Row(Menu),UiStates.None,"width"),Value(Look,UiLookTarget.Of(Menu),UiStates.None,"height"),Value(Look,UiLookTarget.Of(Menu),UiStates.None,"width")));
        }
        {
            //label の色と、使えない時の灰色。状態が先なので灰色が勝つ
            var Look=Rules("""{"item":{"color":"#FFFFFF","label":{"color":"#FF0000"}},"item#上書き保存":{"label":{"color":"#00FF00"}},"item:disabled":{"color":"#808080"}}""");
            Assert.Equal(("\"#00FF00\"","\"#808080\""),(Value(Look,Item("上書き保存"),UiStates.None,"label.color"),Value(Look,Item("上書き保存"),UiStates.Disabled,"label.color")));
            Assert.Equal(("\"#FF0000\"","\"#808080\"","\"#FFFFFF\""),(Value(Look,Item("設定"),UiStates.None,"label.color"),Value(Look,Item("設定"),UiStates.Disabled,"label.color"),Value(Look,Item("設定"),UiStates.None,"value.color")));
        }
        {
            //部品に書いた字の指定は中の部品にも効く。同じ強さの時だけ、中に直接書いた方が勝つ
            var Look=Rules("""{"item":{"size":10,"label":{"size":20},"help":{"grow":1}},"item#設定":{"size":30}}""");
            Assert.Equal(("20","10","30"),(Value(Look,Item("新規作成"),UiStates.None,"label.size"),Value(Look,Item("新規作成"),UiStates.None,"help.size"),Value(Look,Item("設定"),UiStates.None,"label.size")));
            Assert.Null(Value(Look,Item("設定"),UiStates.None,"icon.size"));
        }
        {
            //値ごとに重ね、並びと乱数は丸ごと置き換える
            var Look=Rules("""{"item":{"line":{"color":"#000000","width":1},"x":[1,2,3],"tilt":{"random":[1,2]},"decor":{"板":{"source":"Assets/a.png","shift":[1,1]}}},"item:selected":{"line":{"width":2},"x":[9],"tilt":4,"decor":{"板":{"shift":[2,2]}}}}""");
            var Selected=Look.Resolve(Item("設定"),UiStates.Selected);
            Assert.Equal(("\"#000000\"","2","[9]","4","\"Assets/a.png\"","[2,2]"),(Selected["line.color"]!.Json.ToJson(),Selected["line.width"]!.Json.ToJson(),Selected["x"]!.Json.ToJson(),Selected["tilt"]!.Json.ToJson(),Selected["decor.板.source"]!.Json.ToJson(),Selected["decor.板.shift"]!.Json.ToJson()));
        }
        {
            //motion は同じ状態の中だけで重ねる
            var Look=Rules("""{"item:closed":{"motion":{"time":1,"delay":2}},"item@1:closed":{"motion":{"delay":3}},"item:selected":{"motion":{"time":9}}}""");
            var Resolved=Look.Resolve(Item("設定"),Every);
            Assert.DoesNotContain(Resolved.Values.Keys,Path=>Path.Contains("motion"));
            Assert.Equal([UiStates.Selected,UiStates.Closed],Resolved.Motions.Keys.Order());
            Assert.Equal(("1","3"),(Resolved.Motions[UiStates.Closed]["motion.time"].Json.ToJson(),Resolved.Motions[UiStates.Closed]["motion.delay"].Json.ToJson()));
            Assert.Equal("9",Assert.Single(Resolved.Motions[UiStates.Selected]).Value.Json.ToJson());
        }
        {
            //値を決めた行を覚えている
            Assert.Equal(2,Samples.Look("{\"schema\":\"cge-ui-theme/2\",\"rules\":{\"item\":{\n\"size\":10}}}").Resolve(Item("設定"),UiStates.None)["label.size"]!.Location.Line);
        }
        {
            //エンジンが作る部品
            Assert.Equal("5",Value(Rules("""{"helpLine":{"size":5}}"""),UiLookTarget.Made(UiKind.HelpLine),UiStates.None,"size"));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Read(){
        const string Base="""
            {"schema":"cge-ui-theme/2","values":{"字":"#111111","幅":7},"rules":{"item":{"font":"Assets/a.cgefont","height":40,"color":"$字"},"item:selected":{"fill":"$字"},"menu":{"inside":{"item":{"width":1,"gap":2}}}},
             "scene":{"板":{"source":"Assets/a.png","shift":[1,1]}}}
            """;
        var Look=Samples.Look("""
            {"schema":"cge-ui-theme/2","base":"Assets/土台.cgeuitheme","values":{"字":"#222222"},"rules":{"item":{"height":"$幅"},"item:selected":{"fill":"#333333"},"menu":{"inside":{"item":{"width":5}}}},
             "scene":{"板":{"shift":[2,2]}}}
            """,Base);
        {
            //土台とは、同じ鍵の中を値ごとに重ねる。$ は、まとめた後の値になる
            var Resolved=Look.Resolve(Item("設定"),UiStates.None);
            Assert.Equal(("\"Assets/a.cgefont\"","7","\"#222222\"","5","2"),(Resolved["font"]!.Json.ToJson(),Resolved["height"]!.Json.ToJson(),Resolved["color"]!.Json.ToJson(),Resolved["width"]!.Json.ToJson(),Resolved["gap"]!.Json.ToJson()));
            Assert.Equal("\"#333333\"",Value(Look,Item("設定"),UiStates.Selected,"fill"));
        }
        {
            //土台で決めた値は、土台のファイルの行を指す
            Assert.Equal("Assets/土台.cgeuitheme",Look.Resolve(Item("設定"),UiStates.None)["font"]!.Location.FilePath);
            Assert.Equal("見た目.cgeuitheme",Look.Resolve(Item("設定"),UiStates.None)["width"]!.Location.FilePath);
        }
        {
            //土台と自分の同じ鍵は 1 つになる。item、item:selected、menu、menu の中の item
            Assert.Equal(4,Look.Rules.Count);
        }
    }

    [Theory,Trait("Category","Unit")]
    [InlineData("標準.cgeuitheme")]
    [InlineData("切り抜き.cgeuitheme")]
    public void どの値を壊してもその行で見つかる(string File){
        var Screen=Samples.Screen(Samples.Text("メニュー.cgeui"));
        foreach(var(Json,Line,Path)in Samples.Broken(Samples.Text(File))){
            var Problems=new UiProblems();
            var Look=UiLook.Read(Encoding.UTF8.GetBytes(Json),"見た目.cgeuitheme",_=>null,Problems);
            Assert.True(Problems.Items.Any(Problem=>Math.Abs(Problem.Location.Line-Line)<=1),Path+"\n"+string.Join("\n",Problems.Items));
            //壊れた見た目でも、組の検査は途中で止まらない
            if(Look is not null){ UiLookCheck.Check(Look,[Screen],null,Problems); }
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 前の形式は今までどおり読める(){
#pragma warning disable CS0618 // 次の版で無くなる。それまでは、読み方を確かめる。
        var Theme=UiTheme.Parse("""{"schema":"cge-ui-theme/1","font":"Assets/Fonts/NotoSansJP.cgefont","fontSize":11,"lineHeight":13,"padding":6,"cursor":"→","window":"#122028F5","border":"#D6AA5C"}"""u8.ToArray());
        Assert.Equal(("Assets/Fonts/NotoSansJP.cgefont",11f,13f,6f,"→"),(Theme.Font,Theme.FontSize,Theme.LineHeight,Theme.Padding,Theme.Cursor));
        Assert.Equal((new UiColor(0x12,0x20,0x28,0xF5),new UiColor(0xD6,0xAA,0x5C),new UiTheme().Text),(Theme.Window,Theme.Border,Theme.Text));
    }
}
