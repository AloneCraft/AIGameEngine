using Target=AIGameEngine.Authoring.BehaviorGraphEditing;

namespace AIGameEngine.Authoring.Tests;

/// <summary>グラフの操作が、C# の決まった所だけを書き換えるか。答えは手で書いた C# の文字である。</summary>
public sealed class BehaviorGraphEditing{
    private const string G="Sample.見張り";
    /// <summary>人が書いた、そろっていないコード。空白、コメント、行の替え方がばらばらになっている。</summary>
    private static readonly string Source=
        """
        // 見張りの動き
        using CSharpGameEngine.Runtime.Behaviour;
        using static CSharpGameEngine.Runtime.Behaviour.BehaviorNodes;
        namespace Sample;

        public struct 視界{ public int 距離;   public int 東; }  // 見る
        public partial struct 見張り:IBehaviorGraph{
            static ref readonly 視界 B=>ref Read<視界>();   // 読む部品
            static ref 記憶 M => ref Write<記憶>();
            private const int 近い=5;

            /// <summary>始まり</summary>
            public static BehaviorNode Root=>Selector(追跡,巡回);
            // 見つけた時
            static BehaviorNode 追跡=>Do<追う>().When( B.距離<近い );   // 5 歩
            static BehaviorNode 巡回=>Sequence(
                東へ, // まず東
                一息,

                数える // 最後
            );
            /// <summary>東</summary>
            static BehaviorNode 東へ=>Do(new 歩く{行き先=B.東});
            [FormerName("Wait1")] static BehaviorNode 一息 => Wait( 2 );
        #if DEBUG
            static BehaviorNode 数える=>Set(ref M.回数 , M.回数+1);
        #endif
            static BehaviorNode 余り=>Repeat(中,3,BehaviorResult.Success);
            static BehaviorNode 中=>Parallel(BehaviorCount.Any,BehaviorCount.All);
        }

        """.ReplaceLineEndings("\n");//このファイル自身の改行に、答えを左右させない
    /// <summary>元の文字の 1 か所ずつを変えた、正しい答えを作る。</summary>
    private static string With(string Text,params (string From,string To)[] Changes){
        foreach(var (From,To) in Changes){
            Assert.Equal(2,Text.Split(From).Length);
            Text=Text.Replace(From,To,StringComparison.Ordinal);
        }
        return Text;
    }
    /// <summary>操作の結果を比べ、元に戻すと 1 文字も違わず、やり直すと同じ結果になることも確かめる。改行の種類も変えて試す。</summary>
    private static void Check(string Text,Action<Target> Do,params (string From,string To)[] Changes){
        //改行が 1 つも無いファイルでは、合わせる物がないので \n になる
        foreach(var End in Text.Contains('\n')?new[]{"\n","\r\n"}:["\n"]){
            var Before=Text.ReplaceLineEndings(End);
            var After=With(Before,[..Changes.Select(Item=>(Item.From.ReplaceLineEndings(End),Item.To.ReplaceLineEndings(End)))]);
            Target Editing=new(Before);
            Do(Editing);
            Assert.Equal(After,Editing.Text);
            Editing.Undo();
            Assert.Equal(Before,Editing.Text);
            Editing.Redo();
            Assert.Equal(After,Editing.Text);
        }
    }
    /// <summary>断られ、理由に決めた言葉が入り、何も変わらない。</summary>
    private static void Refused(string Reason,Action<Target> Do,string? Text=null){
        Text??=Source;
        Target Editing=new(Text);
        var Error=Assert.ThrowsAny<Exception>(()=>Do(Editing));
        Assert.True(Error is ArgumentException or InvalidOperationException,Error.ToString());
        Assert.Contains(Reason,Error.Message,StringComparison.Ordinal);
        Assert.Equal((Text,"",false),(Editing.Text,Editing.LayoutText,Editing.CanUndo));
    }
    private static string Small(string Members)=>"namespace Sample;\npublic partial struct 見張り:IBehaviorGraph{\n"+string.Concat(Members.Split('|').Select(static Line=>"    "+Line+"\n"))+"}\n";
    private static string[] Reasons(string Members,string Node="Root")=>[..new Target(Small(Members)).Graph(G).Find(Node)!.Problems.Select(static Problem=>Problem.Text)];

    [Fact,Trait("Category","Unit")]public void Text(){
        //開いただけでは、改行の混ざったファイルも、終わりに改行の無いファイルも変わらない
        foreach(var Text in new[]{Source,Source.Replace("\n","\r\n"),"\uFEFF"+Source.TrimEnd(),"a\r\nb\nc\r"+Source,"","class A{"}){
            Target Editing=new(Text);
            Assert.Equal((Text,"",false,false),(Editing.Text,Editing.LayoutText,Editing.CanUndo,Editing.CanRedo));
        }
    }

    [Fact,Trait("Category","Unit")]public void PlacesChanged(){
        Target Editing=new(Source,new Func<string>(static()=>{Target Placed=new(Source);Placed.Move(G,new Dictionary<string,BehaviorPlace>{["Root"]=new(1,2)});return Placed.LayoutText;})());
        Assert.False(Editing.PlacesChanged);
        //足して元に戻すと、使った番号だけが残る。見える違いはない
        Editing.AddNode(G,"Invert");
        Assert.False(Editing.PlacesChanged);
        Editing.Undo();
        Assert.Contains("Invert",Editing.LayoutText,StringComparison.Ordinal);
        Assert.False(Editing.PlacesChanged);
        Editing.Move(G,new Dictionary<string,BehaviorPlace>{["Root"]=new(3,4)});
        Assert.True(Editing.PlacesChanged);
        Editing.MarkSaved();
        Assert.False(Editing.PlacesChanged);
        Editing.Undo();
        Assert.True(Editing.PlacesChanged);
    }

    [Fact,Trait("Category","Unit")]public void HasGraph(){
        Assert.True(Target.HasGraph(Source));
        Assert.True(Target.HasGraph("partial struct A:CSharpGameEngine.Runtime.Behaviour.IBehaviorGraph{"));
        Assert.False(Target.HasGraph("// IBehaviorGraph\npublic struct A:ISystem{}"));
    }

    [Fact,Trait("Category","Unit")]public void Graph(){
        {
            //種類、子の順番、設定、前の名前、行を読む
            var Graph=Assert.Single(new Target(Source.Replace("#if DEBUG\n","").Replace("#endif\n","")).Graphs);
            Assert.Equal(("見張り",G),(Graph.Name,Graph.FullName));
            Assert.Equal(["Root","追跡","巡回","東へ","一息","数える","余り","中"],Graph.Nodes.Select(static Node=>Node.Name));
            Assert.Equal(["Selector","Do","Sequence","Do","Wait","Set","Repeat","Parallel"],Graph.Nodes.Select(static Node=>Node.Word));
            Assert.Equal(["東へ","一息","数える"],Graph.Find("巡回")!.Children);
            Assert.Equal(["中"],Graph.Find("余り")!.Children);
            Assert.Equal("巡回",Graph.ParentOf("一息")!.Name);
            Assert.Equal([new("B","視界",false),new BehaviorPartView("M","記憶",true)],Graph.Parts);
            Assert.Equal(["Wait1"],Graph.Find("一息")!.FormerNames);
            Assert.Equal((13,"static BehaviorNode 東へ=>Do(new 歩く{行き先=B.東});"),(Graph.Find("Root")!.Line,Slice("東へ")));
            string Slice(string Name)=>Source.Replace("#if DEBUG\n","").Replace("#endif\n","").Substring(Graph.Find(Name)!.Start,Graph.Find(Name)!.Length);
            string Value(string Node,string Key)=>Graph.Find(Node)!.Values[Key];
            Assert.Equal(("追う","","B.距離<近い",""),(Value("追跡","Action"),Value("追跡","Start"),Value("追跡","When"),Value("追跡","Abort")));
            Assert.Equal(("歩く","new 歩く{行き先=B.東}"),(Value("東へ","Action"),Value("東へ","Start")));
            Assert.Equal(("2","M.回数","M.回数+1"),(Value("一息","Seconds"),Value("数える","Target"),Value("数える","Value")));
            Assert.Equal(("3","BehaviorResult.Success"),(Value("余り","Times"),Value("余り","Until")));
            Assert.Equal(("BehaviorCount.Any","BehaviorCount.All"),(Value("中","Success"),Value("中","Failure")));
            //つないでいないノードは警告、子の無いノードは間違いになる
            Assert.Equal([],Graph.Problems);
            Assert.Equal(["余り","中"],Graph.Nodes.Where(static Node=>Node.Problems.Count>0).Select(static Node=>Node.Name));
            Assert.True(Assert.Single(Graph.Find("余り")!.Problems).IsWarning);
            Assert.True(Graph.Find("中")!.HasError);
        }
        {
            //名前を付けた引数と、順番を替えた引数
            var Graph=new Target(Small("public static BehaviorNode Root=>Repeat(Until:BehaviorResult.Success,Child:A);|static BehaviorNode A=>Timeout(Seconds:2,Child:C).When(Abort:BehaviorAbort.None,Condition:true);|static BehaviorNode C=>BehaviorNodes.Do<N.行く>(new(){速さ=1});|static BehaviorNode @while=>Graph<N.別>();")).Graph(G);
            Assert.Equal(["A"],Graph.Find("Root")!.Children);
            Assert.Equal(("","BehaviorResult.Success"),(Graph.Find("Root")!.Values["Times"],Graph.Find("Root")!.Values["Until"]));
            Assert.Equal(("2","true","BehaviorAbort.None"),(Graph.Find("A")!.Values["Seconds"],Graph.Find("A")!.Values["When"],Graph.Find("A")!.Values["Abort"]));
            Assert.Equal(("N.行く","new(){速さ=1}"),(Graph.Find("C")!.Values["Action"],Graph.Find("C")!.Values["Start"]));
            Assert.Equal("N.別",Graph.Find("while")!.Values["Graph"]);
        }
        {
            //1 つのファイルに分けて書いたグラフと、2 つのグラフ
            Target Editing=new("namespace A{ partial struct X:IBehaviorGraph{ public static BehaviorNode Root=>Sequence(B); } partial struct X{ static BehaviorNode B=>Wait(1); } }\nnamespace C.D{ partial struct Y:IBehaviorGraph{ public static BehaviorNode Root=>Wait(1); } struct Z:ISystem{} }");
            Assert.Equal(["A.X","C.D.Y"],Editing.Graphs.Select(static Graph=>Graph.FullName));
            Assert.All(Editing.Graphs.SelectMany(static Graph=>Graph.Nodes),static Node=>Assert.Empty(Node.Problems));
        }
        {
            //間違いの理由は、そのノードに付く
            Assert.Contains("子がつながっていません",Assert.Single(Reasons("public static BehaviorNode Root=>Sequence();")),StringComparison.Ordinal);
            Assert.Contains("「無い」",Assert.Single(Reasons("public static BehaviorNode Root=>Sequence(無い);")),StringComparison.Ordinal);
            Assert.Contains("別の宣言",Assert.Single(Reasons("public static BehaviorNode Root=>Sequence(Wait(1));")),StringComparison.Ordinal);
            Assert.Contains("秒",Assert.Single(Reasons("public static BehaviorNode Root=>Wait();")),StringComparison.Ordinal);
            Assert.Contains("0 より小さい",Assert.Single(Reasons("public static BehaviorNode Root=>Wait(-1);")),StringComparison.Ordinal);
            Assert.Contains("呼び出し",Assert.Single(Reasons("public static BehaviorNode Root=>作る();")),StringComparison.Ordinal);
            Assert.Contains("When",Assert.Single(Reasons("public static BehaviorNode Root=>Wait(1).When(true).When(true);")),StringComparison.Ordinal);
            Assert.Contains("static BehaviorNode",Assert.Single(Reasons("public static BehaviorNode Root{get{return Wait(1);}}")),StringComparison.Ordinal);
            Assert.Contains("C# の書き方",Reasons("public static BehaviorNode Root=>Wait(1;")[0],StringComparison.Ordinal);
            Assert.Contains("親は 1 つ",Assert.Single(Reasons("public static BehaviorNode Root=>Sequence(A,B);|static BehaviorNode A=>Sequence(C);|static BehaviorNode B=>Sequence(C);|static BehaviorNode C=>Wait(1);","B")),StringComparison.Ordinal);
            Assert.Contains("始まり",Assert.Single(Reasons("public static BehaviorNode Root=>Sequence(A);|static BehaviorNode A=>Sequence(Root);","A")),StringComparison.Ordinal);
            Assert.Contains("輪",Assert.Single(Reasons("public static BehaviorNode Root=>Wait(1);|static BehaviorNode A=>Sequence(B);|static BehaviorNode B=>Sequence(A);","A")),StringComparison.Ordinal);
            Assert.Contains("今あるノード",Assert.Single(Reasons("public static BehaviorNode Root=>Sequence(A);|[FormerName(\"Root\")]static BehaviorNode A=>Wait(1);","A")),StringComparison.Ordinal);
            Assert.Contains("始まり",Assert.Single(new Target(Small("")).Graph(G).Problems).Text,StringComparison.Ordinal);
            Assert.Contains("partial",Assert.Single(new Target("struct A:IBehaviorGraph{public static BehaviorNode Root=>Wait(1);}").Graphs[0].Problems).Text,StringComparison.Ordinal);
        }
    }

    [Fact,Trait("Category","Unit")]public void AddGraph(){
        {
            //using をほかの using の後に足し、グラフを終わりに足す
            Target Editing=new("using System;\nnamespace Sample;\nclass A{}");
            Assert.Equal("Sample.番人",Editing.AddGraph("番人"));
            Assert.Equal("using System;\nusing CSharpGameEngine.Runtime.Behaviour;\nusing static CSharpGameEngine.Runtime.Behaviour.BehaviorNodes;\nnamespace Sample;\nclass A{}\npublic partial struct 番人:IBehaviorGraph{\n    public static BehaviorNode Root=>Selector();\n}\n",Editing.Text);
        }
        {
            //空のファイルと、中かっこの名前空間
            Target Editing=new("");
            Assert.Equal("番人",Editing.AddGraph("番人"));
            Assert.StartsWith("using CSharpGameEngine.Runtime.Behaviour;\n",Editing.Text,StringComparison.Ordinal);
            Editing=new("namespace N\r\n{\r\n    class A{}\r\n}\r\n");
            Assert.Equal("N.番人",Editing.AddGraph("番人"));
            Assert.EndsWith("    class A{}\r\n    public partial struct 番人:IBehaviorGraph{\r\n        public static BehaviorNode Root=>Selector();\r\n    }\r\n}\r\n",Editing.Text,StringComparison.Ordinal);
        }
        {
            //要る using があれば、足すのはグラフだけ
            Check(Source,static Editing=>Editing.AddGraph("番人"),("BehaviorCount.All);\n}\n","BehaviorCount.All);\n}\npublic partial struct 番人:IBehaviorGraph{\n    public static BehaviorNode Root=>Selector();\n}\n"));
        }
        Refused("もうあります",static Editing=>Editing.AddGraph("視界"));
        Refused("名前にできません",static Editing=>Editing.AddGraph("1番"));
    }

    [Fact,Trait("Category","Unit")]public void AddNode(){
        {
            //最後のノードの次に、種類と番号の名前で足す。前の名前にある番号は使わない
            Check(Source,static Editing=>Assert.Equal("Wait2",Editing.AddNode(G,"Wait",new Dictionary<string,string>{["Seconds"]="0.5f"})),
                ("BehaviorCount.All);\n","BehaviorCount.All);\n    static BehaviorNode Wait2=>Wait(0.5f);\n"));
        }
        {
            //足すと同時につなぐ。元に戻すのは 1 回
            Check(Source,static Editing=>Editing.AddNode(G,"Sequence",Parent:"Root"),
                ("Selector(追跡,巡回)","Selector(追跡,巡回,Sequence1)"),("BehaviorCount.All);\n","BehaviorCount.All);\n    static BehaviorNode Sequence1=>Sequence();\n"));
        }
        {
            //種類ごとの書き方
            var Cases=new (string Word,(string,string)[] Values,string Code)[]{
                ("Sequence",[],"Sequence()"),("Selector",[],"Selector()"),("Parallel",[],"Parallel()"),("Parallel",[("Failure","BehaviorCount.All")],"Parallel(BehaviorCount.All,BehaviorCount.All)"),
                ("Repeat",[],"Repeat()"),("Repeat",[("Times","3")],"Repeat(Times:3)"),("Invert",[],"Invert()"),("Cooldown",[("Seconds","2")],"Cooldown(Seconds:2)"),("Timeout",[("Seconds","2")],"Timeout(Seconds:2)"),
                ("Condition",[("Condition","B.距離<5")],"Condition(B.距離<5)"),("Set",[("Target","M.回数"),("Value","0")],"Set(ref M.回数,0)"),
                ("Do",[("Action","追う")],"Do<追う>()"),("Do",[("Action","歩く"),("Start","new 歩く{速さ=1}")],"Do(new 歩く{速さ=1})"),("Do",[("Action","歩く"),("Start","new(){速さ=1}")],"Do<歩く>(new(){速さ=1})"),("Graph",[("Graph","番人")],"Graph<番人>()"),
            };
            foreach(var (Word,Values,Code) in Cases){
                Target Editing=new(Source);
                var Name=Editing.AddNode(G,Word,Values.ToDictionary(static Item=>Item.Item1,static Item=>Item.Item2));
                Assert.Equal(Word=="Wait"?"Wait2":Word+"1",Name);
                Assert.Equal(With(Source,("BehaviorCount.All);\n",$"BehaviorCount.All);\n    static BehaviorNode {Name}=>{Code};\n")),Editing.Text);
            }
        }
        {
            //消した番号は、戻す操作をした後も、ファイルを開き直した後も使い回さない
            Target Editing=new(Source);
            Assert.Equal("Invert1",Editing.AddNode(G,"Invert"));
            Editing.Delete(G,"Invert1");
            Assert.Equal("Invert2",Editing.AddNode(G,"Invert"));
            Editing.Undo();
            Assert.Equal("Invert3",Editing.AddNode(G,"Invert"));
            Editing=new(Editing.Text,Editing.LayoutText);
            Editing.Delete(G,"Invert3");
            Assert.Equal("Invert4",Editing.AddNode(G,"Invert"));
            //場所のファイルが無くても、今ある番号とは重ならない
            Assert.Equal("Invert5",new Target(Editing.Text).AddNode(G,"Invert"));
        }
        {
            //手で書いた番号も数える。ほかの種類の番号とは混ざらない
            Target Editing=new(Small("public static BehaviorNode Root=>Sequence(Wait7);|static BehaviorNode Wait7=>Wait(1);|static int Wait8=>1;"));
            Editing.Delete(G,"Wait7");
            Assert.Equal("Wait9",Editing.AddNode(G,"Wait",new Dictionary<string,string>{["Seconds"]="1"}));
            Assert.Equal("Sequence1",Editing.AddNode(G,"Sequence"));
        }
        {
            //周りの空白の入れ方に合わせる。1 行に書いた struct にも足せる
            Check("partial struct A : IBehaviorGraph { public static BehaviorNode Root => Sequence(B, C); static BehaviorNode B => Wait(1); }",static Editing=>Editing.AddNode("A","Invert",Parent:"Root"),
                ("Sequence(B, C)","Sequence(B, C, Invert1)"),("Wait(1); }","Wait(1);\n    static BehaviorNode Invert1 => Invert();\n }"));
            Check("partial struct A:IBehaviorGraph{}",static Editing=>Assert.Equal("Invert1",Editing.AddNode("A","Invert")),("{}","{\n    static BehaviorNode Invert1=>Invert();\n}"));
        }
        {
            //場所を決めて足す
            Target Editing=new(Source);
            var Name=Editing.AddNode(G,"Invert",Place:new(30,-40));
            Assert.Equal(new(30,-40),Editing.Places(G)[Name]);
        }
        Refused("種類",static Editing=>Editing.AddNode(G,"Jump"));
        Refused("行動の部品",static Editing=>Editing.AddNode(G,"Do"));
        Refused("秒",static Editing=>Editing.AddNode(G,"Wait"));
        Refused("設定はありません",static Editing=>Editing.AddNode(G,"Wait",new Dictionary<string,string>{["Seconds"]="1",["Times"]="1"}));
        Refused("読めません",static Editing=>Editing.AddNode(G,"Wait",new Dictionary<string,string>{["Seconds"]="1);x("}));
        Refused("子をつなげません",static Editing=>Editing.AddNode(G,"Invert",Parent:"一息"));
        Refused("ありません",static Editing=>Editing.AddNode("Sample.無い","Invert"));
    }

    [Fact,Trait("Category","Unit")]public void Connect(){
        {
            //最後、始め、途中
            Check(Source,static Editing=>Editing.Connect(G,"Root","余り"),("(追跡,巡回)","(追跡,巡回,余り)"));
            Check(Source,static Editing=>Editing.Connect(G,"Root","余り",0),("(追跡,巡回)","(余り,追跡,巡回)"));
            Check(Source,static Editing=>Editing.Connect(G,"Root","余り",1),("(追跡,巡回)","(追跡,余り,巡回)"));
        }
        {
            //1 行に 1 つ書いてあれば、行を足す。コメントは元の子の横に残る
            Check(Source,static Editing=>Editing.Connect(G,"巡回","余り"),("        数える // 最後\n","        数える, // 最後\n        余り\n"));
            Check(Source,static Editing=>Editing.Connect(G,"巡回","余り",1),("        一息,\n","        余り,\n        一息,\n"));
        }
        {
            //終わる数の後に、最初の子を足す
            Check(Source,static Editing=>{Editing.Disconnect(G,"中");Editing.Connect(G,"中","余り");Assert.False(Editing.Graph(G).Find("中")!.HasError);Editing.Undo();Editing.Undo();Editing.Delete(G,"余り");},("    static BehaviorNode 余り=>Repeat(中,3,BehaviorResult.Success);\n",""));
            Check(Small("public static BehaviorNode Root=>Parallel(BehaviorCount.Any,BehaviorCount.All);|static BehaviorNode A=>Wait(1);"),static Editing=>Editing.Connect(G,"Root","A"),("BehaviorCount.All)","BehaviorCount.All,A)"));
        }
        {
            //別の親から移す。1 つしか持てない親では、前の子と入れ替わる
            Check(Source,static Editing=>Editing.Connect(G,"Root","一息"),("(追跡,巡回)","(追跡,巡回,一息)"),("        一息,\n",""));
            Check(Source,static Editing=>Editing.Connect(G,"余り","追跡"),("(追跡,巡回)","(巡回)"),("Repeat(中,","Repeat(追跡,"));
        }
        {
            //子を外した後に残る設定の前へ足す
            Check(Small("public static BehaviorNode Root=>Repeat(Times:3);|static BehaviorNode A=>Wait(1);"),static Editing=>Editing.Connect(G,"Root","A"),("Repeat(Times:3)","Repeat(A,Times:3)"));
            Check(Small("public static BehaviorNode Root=>Invert();|static BehaviorNode @if=>Wait(1);"),static Editing=>Editing.Connect(G,"Root","if"),("Invert()","Invert(@if)"));
        }
        Refused("輪",static Editing=>Editing.Connect(G,"中","余り"));
        Refused("輪",static Editing=>Editing.Connect(G,"余り","余り"));
        Refused("始まり",static Editing=>Editing.Connect(G,"余り","Root"));
        Refused("もう",static Editing=>Editing.Connect(G,"Root","追跡"));
        Refused("子をつなげません",static Editing=>Editing.Connect(G,"一息","中"));
        Refused("ありません",static Editing=>Editing.Connect(G,"Root","無い"));
    }

    [Fact,Trait("Category","Unit")]public void Disconnect(){
        Check(Source,static Editing=>Editing.Disconnect(G,"追跡"),("(追跡,巡回)","(巡回)"));
        Check(Source,static Editing=>Editing.Disconnect(G,"巡回"),("(追跡,巡回)","(追跡)"));
        //1 行に 1 つ書いてあれば、その行を消す。空の行と、ほかの子のコメントは残る
        Check(Source,static Editing=>Editing.Disconnect(G,"一息"),("        一息,\n",""));
        Check(Source,static Editing=>Editing.Disconnect(G,"東へ"),("        東へ, // まず東\n",""));
        //後ろの設定の意味が変わらないように、名前が付く
        Check(Source,static Editing=>Editing.Disconnect(G,"中"),("Repeat(中,3,BehaviorResult.Success)","Repeat(Times:3,Until:BehaviorResult.Success)"));
        //2 か所につないだ間違いも、全部外せる
        Check(Small("public static BehaviorNode Root=>Sequence(A,A,B);|static BehaviorNode A=>Wait(1);|static BehaviorNode B=>Sequence(A);"),static Editing=>Editing.Disconnect(G,"A"),("Sequence(A,A,B)","Sequence(B)"),("Sequence(A)","Sequence()"));
        {
            //最後の子を外すと、前の子のコメントは残る
            Target Editing=new(Small("public static BehaviorNode Root=>Sequence(|    A, // 一|    B|);|static BehaviorNode A=>Wait(1);|static BehaviorNode B=>Wait(1);"));
            Editing.Disconnect(G,"B");
            Assert.Equal(Small("public static BehaviorNode Root=>Sequence(|    A // 一|);|static BehaviorNode A=>Wait(1);|static BehaviorNode B=>Wait(1);"),Editing.Text);
        }
        {
            //つないでいなければ、何も変わらない
            Target Editing=new(Source);
            Editing.Disconnect(G,"余り");
            Assert.Equal((Source,false),(Editing.Text,Editing.CanUndo));
        }
    }

    [Fact,Trait("Category","Unit")]public void MoveChild(){
        Check(Source,static Editing=>Editing.MoveChild(G,"巡回",0),("(追跡,巡回)","(巡回,追跡)"));
        //行とコメントはその場に残り、名前だけが入れ替わる
        Check(Source.Replace("数える // 最後","歩み // 最後").Replace("#if DEBUG\n    static BehaviorNode 数える","#if DEBUG\n    static BehaviorNode 歩み"),static Editing=>Editing.MoveChild(G,"東へ",99),
            ("        東へ, // まず東\n        一息,\n\n        歩み // 最後\n","        一息, // まず東\n        歩み,\n\n        東へ // 最後\n"));
        Refused("つないでいません",static Editing=>Editing.MoveChild(G,"余り",0));
    }

    [Fact,Trait("Category","Unit")]public void Delete(){
        //宣言の行と線だけを消す。説明の /// は一緒に消え、ほかのコメントは残る。子はつながっていないノードになる
        Check(Source,static Editing=>Editing.Delete(G,"追跡"),("(追跡,巡回)","(巡回)"),("    static BehaviorNode 追跡=>Do<追う>().When( B.距離<近い );   // 5 歩\n",""));
        Check(Source,static Editing=>Editing.Delete(G,"東へ"),("        東へ, // まず東\n",""),("    /// <summary>東</summary>\n    static BehaviorNode 東へ=>Do(new 歩く{行き先=B.東});\n",""));
        Check(Source,static Editing=>Editing.Delete(G,"一息","余り"),("        一息,\n",""),("    [FormerName(\"Wait1\")] static BehaviorNode 一息 => Wait( 2 );\n",""),("    static BehaviorNode 余り=>Repeat(中,3,BehaviorResult.Success);\n",""));
        Check(Source,static Editing=>{
            Editing.Delete(G,"巡回");
            Assert.All(new[]{"東へ","一息"},Name=>Assert.True(Assert.Single(Editing.Graph(G).Find(Name)!.Problems).IsWarning));
        },("(追跡,巡回)","(追跡)"),("    static BehaviorNode 巡回=>Sequence(\n        東へ, // まず東\n        一息,\n\n        数える // 最後\n    );\n",""));
        //1 行に続けて書いた宣言
        Check("partial struct A:IBehaviorGraph{ public static BehaviorNode Root=>Sequence(B,C); static BehaviorNode B=>Wait(1); static BehaviorNode C=>Wait(2); }",static Editing=>Editing.Delete("A","B"),("(B,C)","(C)"),("static BehaviorNode B=>Wait(1);",""));
        //書き方の間違ったノードも消せる
        Check(Small("public static BehaviorNode Root=>Sequence(A);|static BehaviorNode A=>作る(B)+1;"),static Editing=>Editing.Delete(G,"A"),("Sequence(A)","Sequence()"),("    static BehaviorNode A=>作る(B)+1;\n",""));
        Refused("消せません",static Editing=>Editing.Delete(G,"中","Root"));
        Refused("ありません",static Editing=>Editing.Delete(G,"中","無い"));
    }

    [Fact,Trait("Category","Unit")]public void Rename(){
        //宣言と線の名前を変え、保存した時の名前の印を付ける。同じ言葉のコメントと文字は変えない
        Check(Source,static Editing=>Editing.Rename(G,"追跡","追いかける"),("(追跡,巡回)","(追いかける,巡回)"),("    static BehaviorNode 追跡=>","    [FormerName(\"追跡\")]\n    static BehaviorNode 追いかける=>"));
        Check(Source,static Editing=>Editing.Rename(G,"東へ","東"),("        東へ,","        東,"),("    static BehaviorNode 東へ=>","    [FormerName(\"東へ\")]\n    static BehaviorNode 東=>"));
        {
            //前の名前へ戻すと、印が消える
            Target Editing=new(Source);
            Editing.Rename(G,"追跡","一");
            Editing.Rename(G,"一","二");
            Assert.Equal(["追跡"],Editing.Graph(G).Find("二")!.FormerNames);
            Editing.Rename(G,"二","追跡");
            Assert.Equal(Source,Editing.Text);
            Editing.Rename(G,"一息","Wait1");
            Assert.Equal(With(Source,("        一息,","        Wait1,"),("[FormerName(\"Wait1\")] static BehaviorNode 一息 ","[FormerName(\"一息\")] static BehaviorNode Wait1 ")),Editing.Text);
        }
        {
            //まだファイルに書いていない名前には、印を付けない。書いた後なら付ける
            Target Editing=new(Source);
            var Name=Editing.AddNode(G,"Invert");
            Editing.Rename(G,Name,"逆");
            Assert.Contains("    static BehaviorNode 逆=>Invert();\n",Editing.Text,StringComparison.Ordinal);
            Assert.Empty(Editing.Graph(G).Find("逆")!.FormerNames);
            Editing.MarkSaved();
            Editing.Rename(G,"逆","反対");
            Assert.Equal(["逆"],Editing.Graph(G).Find("反対")!.FormerNames);
            //番号は進んだまま
            Assert.Equal("Invert2",Editing.AddNode(G,"Invert"));
        }
        {
            //場所も一緒に移る
            Target Editing=new(Source);
            Editing.Move(G,new Dictionary<string,BehaviorPlace>{["追跡"]=new(7,8)});
            Editing.Rename(G,"追跡","追いかける");
            Assert.Equal(new(7,8),Editing.Places(G)["追いかける"]);
            Assert.DoesNotContain("追跡",Editing.LayoutText,StringComparison.Ordinal);
        }
        Check(Small("public static BehaviorNode Root=>Sequence(A);|static BehaviorNode A=>Wait(1);"),static Editing=>Editing.Rename(G,"A","if"),("Sequence(A)","Sequence(@if)"),("    static BehaviorNode A=>","    [FormerName(\"A\")]\n    static BehaviorNode @if=>"));
        Refused("もう使っています",static Editing=>Editing.Rename(G,"追跡","巡回"));
        Refused("もう使っています",static Editing=>Editing.Rename(G,"追跡","近い"));
        Refused("前の名前",static Editing=>Editing.Rename(G,"追跡","Wait1"));
        Refused("名前にできません",static Editing=>Editing.Rename(G,"追跡","a b"));
        Refused("始まり",static Editing=>Editing.Rename(G,"Root","始め"));
        Refused("始まり",static Editing=>Editing.Rename(G,"追跡","Root"),Source.Replace("BehaviorNode Root","BehaviorNode 元"));
    }

    [Fact,Trait("Category","Unit")]public void SetValue(){
        void Set(string Node,string Key,string Value,params (string,string)[] Changes)=>Check(Source,Editing=>{
            Editing.SetValue(G,Node,Key,Value);
            Assert.Equal(Value,Editing.Graph(G).Find(Node)!.Values[Key]);
        },Changes);
        //今ある値だけを書き換え、かっこの中の空白は残す
        Set("一息","Seconds","M.間",("Wait( 2 )","Wait( M.間 )"));
        Set("余り","Times","4",("(中,3,","(中,4,"));
        Set("中","Failure","BehaviorCount.Any",("Any,BehaviorCount.All)","Any,BehaviorCount.Any)"));
        //条件
        Set("追跡","When","B.距離<3",("When( B.距離<近い )","When( B.距離<3 )"));
        Set("追跡","Abort","BehaviorAbort.Self",("When( B.距離<近い )","When( B.距離<近い,BehaviorAbort.Self )"));
        Set("追跡","When","",("Do<追う>().When( B.距離<近い )","Do<追う>()"));
        Set("巡回","When","B.距離>9",("数える // 最後\n    );","数える // 最後\n    ).When(B.距離>9);"));
        //行動。型と、始める時の値
        Set("追跡","Action","逃げる",("Do<追う>","Do<逃げる>"));
        Set("東へ","Action","走る",("Do(new 歩く{","Do(new 走る{"));
        Set("東へ","Start","",("Do(new 歩く{行き先=B.東})","Do<歩く>()"));
        Set("東へ","Start","new(){行き先=B.東}",("Do(new 歩く{行き先=B.東})","Do<歩く>(new(){行き先=B.東})"));
        Set("追跡","Start","new 追う{速さ=2}",("Do<追う>()","Do(new 追う{速さ=2})"));
        {
            //書いていない設定を足し、空にすると元の値に戻る
            const string Code="public static BehaviorNode Root=>Repeat(A);|static BehaviorNode A=>Parallel(B);|static BehaviorNode B=>Graph<甲>();";
            Check(Small(Code),static Editing=>Editing.SetValue(G,"Root","Times","3"),("Repeat(A)","Repeat(A,3)"));
            Check(Small(Code),static Editing=>Editing.SetValue(G,"Root","Until","BehaviorResult.Failure"),("Repeat(A)","Repeat(A,Until:BehaviorResult.Failure)"));
            Check(Small(Code),static Editing=>Editing.SetValue(G,"A","Success","BehaviorCount.Any"),("Parallel(B)","Parallel(BehaviorCount.Any,BehaviorCount.Any,B)"));
            Check(Small(Code),static Editing=>Editing.SetValue(G,"B","Graph","乙"),("Graph<甲>","Graph<乙>"));
            Check(Source,static Editing=>Editing.SetValue(G,"余り","Times",""),("(中,3,BehaviorResult.Success)","(中,Until:BehaviorResult.Success)"));
            Check(Source,static Editing=>Editing.SetValue(G,"余り","Until",""),("(中,3,BehaviorResult.Success)","(中,3)"));
        }
        {
            //同じ値なら、履歴も増えない
            Target Editing=new(Source);
            Editing.SetValue(G,"一息","Seconds"," 2 ");
            Assert.False(Editing.CanUndo);
        }
        Refused("秒",static Editing=>Editing.SetValue(G,"一息","Seconds",""));
        Refused("先に",static Editing=>Editing.SetValue(G,"一息","Abort","BehaviorAbort.Self"));
        Refused("設定はありません",static Editing=>Editing.SetValue(G,"一息","Times","1"));
        foreach(var Bad in new[]{"1)","1;","1//x","1 2","(","a=1","\"","1,2","#if"}){Refused("読めません",Editing=>Editing.SetValue(G,"一息","Seconds",Bad));}
        foreach(var Bad in new[]{"1","追う()","List<","a b"}){Refused("読めません",Editing=>Editing.SetValue(G,"追跡","Action",Bad));}
    }

    [Fact,Trait("Category","Unit")]public void Move(){
        Target Editing=new(Source);
        Editing.Move(G,new Dictionary<string,BehaviorPlace>{["Root"]=new(10,20),["巡回"]=new(-5,300)});
        //C# は変わらない。場所は別の文字に入り、読み直せる
        Assert.Equal(Source,Editing.Text);
        Assert.Equal((new(10,20),new(-5,300)),(Editing.Places(G)["Root"],Editing.Places(G)["巡回"]));
        Assert.Equal(new(-5,300),new Target(Source,Editing.LayoutText).Places(G)["巡回"]);
        Editing.Undo();
        Assert.Equal("",Editing.LayoutText);
        Editing.Redo();
        Assert.Equal(new(10,20),Editing.Places(G)["Root"]);
        Editing.Delete(G,"巡回");
        Assert.DoesNotContain("巡回",Editing.LayoutText,StringComparison.Ordinal);
        Refused("ありません",static Editing=>Editing.Move(G,new Dictionary<string,BehaviorPlace>{["無い"]=default}));
    }

    [Fact,Trait("Category","Unit")]public void Undo(){
        //種類の違う操作を続けて行い、1 つずつ戻し、1 つずつやり直す
        Target Editing=new(Source);
        List<string> Seen=[Editing.Text];
        void Do(Action Work){Work();Seen.Add(Editing.Text);}
        Do(()=>Editing.AddNode(G,"Wait",new Dictionary<string,string>{["Seconds"]="1"},Parent:"Root"));
        Do(()=>Editing.Rename(G,"Wait2","待ち"));
        Do(()=>Editing.SetValue(G,"待ち","Seconds","3"));
        Do(()=>Editing.MoveChild(G,"待ち",0));
        Do(()=>Editing.Load(Editing.Text+"// 手で足した\n"));
        Do(()=>Editing.Delete(G,"追跡"));
        Assert.Equal(Seen.Count,Seen.Distinct().Count());
        for(var Index=Seen.Count-2;Index>=0;Index--){Editing.Undo();Assert.Equal(Seen[Index],Editing.Text);}
        Assert.Equal((false,true),(Editing.CanUndo,Editing.CanRedo));
        Editing.Undo();
        Assert.Equal(Source,Editing.Text);
        for(var Index=1;Index<Seen.Count;Index++){Editing.Redo();Assert.Equal(Seen[Index],Editing.Text);}
        Assert.False(Editing.CanRedo);
        //戻した後に別の操作をすると、やり直せなくなる
        Editing.Undo();
        Editing.Disconnect(G,"巡回");
        Assert.False(Editing.CanRedo);
        //古い履歴は捨てる
        for(var Index=0;Index<Target.HistoryLimit+5;Index++){Editing.SetValue(G,"待ち","Seconds",Index+10+"");}
        var Count=0;
        while(Editing.CanUndo){Editing.Undo();Count++;}
        Assert.Equal(Target.HistoryLimit,Count);
    }

    [Fact,Trait("Category","Unit")]public void ShowDiagnostics(){
        Target Editing=new(Small("public static BehaviorNode Root=>Sequence(A);|static ref readonly 視界 B=>ref Read<視界>();|static BehaviorNode A=>Wait(B.無い);"));
        Editing.ShowDiagnostics("Behaviour/見張り.cs",[
            new("/game/Behaviour/見張り.cs",5,37,"error","CS1061","無い項目"),new(@"C:\game\Behaviour\見張り.cs",3,5,"warning","X1","注意"),
            new("/game/Behaviour/見張り.cs",4,5,"error","CS0246","型がない"),new("/game/Other.cs",5,37,"error","CS1","別のファイル"),new("/game/Behaviour/見張り.cs",99,1,"error","CS2","範囲の外")]);
        var Graph=Editing.Graph(G);
        Assert.Equal([new("CS1061: 無い項目")],Graph.Find("A")!.Problems);
        Assert.Equal([new("X1: 注意",IsWarning:true)],Graph.Find("Root")!.Problems);
        Assert.Equal([new("CS0246: 型がない")],Graph.Problems);
        //場所を動かしても残り、文字を変えると消える
        Editing.Move(G,new Dictionary<string,BehaviorPlace>{["A"]=default});
        Assert.True(Editing.Graph(G).Find("A")!.HasError);
        Editing.SetValue(G,"A","Seconds","B.距離");
        Assert.False(Editing.Graph(G).Find("A")!.HasError);
    }
}
