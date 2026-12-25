using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CSharpGameEngine.CodeAnalysis.Tests;

/// <summary>C# で書いた Behavior Graph を System のコードにするか。決めた書き方から外れたら、場所と理由を付けて断るか。</summary>
public sealed class BehaviorGraphAnalyzerSpec {
    private const string Shared="""
        using System;
        using CSharpGameEngine.Entities;
        using CSharpGameEngine.Numerics;
        using CSharpGameEngine.Runtime.Behaviour;
        using static CSharpGameEngine.Runtime.Behaviour.BehaviorNodes;
        namespace Sample;
        public enum Mood { Calm,Angry }
        public struct Sight { public int Distance;public Mood Mood;public Entity Enemy;public string Name;public int[]Items;public BehaviorResult Wanted;public BehaviorAbort Abort;public int Computed=>Tools.Count(); }
        public struct Memory { public int Count; }
        public struct Run:IBehaviorAction { public int Speed;public BehaviorResult Result{get;set;} }
        public struct Walk:IBehaviorAction { public int Speed;public BehaviorResult Result{get;set;} }
        public static class Tools { public static int Total;public static int Count()=>++Total;public static BehaviorNode Make()=>default; }
        public partial struct Other:IBehaviorGraph { public static BehaviorNode Root=>Wait(1); }
        """;
    private const string Parts="""
            static ref readonly Sight S=>ref Read<Sight>();
            static ref Memory M=>ref Write<Memory>();
        """;

    /// <summary>そのまま使える書き方。生成したコードにも間違いが無い。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("全部のノード","public static BehaviorNode Root=>Selector(A,B,C,D);static BehaviorNode A=>Sequence(E,F).When(S.Distance<5,BehaviorAbort.Self);static BehaviorNode B=>Parallel(P,H);static BehaviorNode C=>Cooldown(I,1);static BehaviorNode D=>Graph<Other>();static BehaviorNode E=>Do<Run>();static BehaviorNode F=>Wait(S.Distance);static BehaviorNode P=>Do(new Walk{Speed=S.Distance*2});static BehaviorNode H=>Repeat(J,3,BehaviorResult.Success);static BehaviorNode I=>Timeout(K,0.5f);static BehaviorNode J=>Invert(L);static BehaviorNode K=>Condition(Exists(S.Enemy));static BehaviorNode L=>Set(ref M.Count,M.Count+1);")]
    [InlineData("名前を付けた引数","public static BehaviorNode Root=>Repeat(Until:BehaviorResult.Success,Child:A);static BehaviorNode A=>Wait(Seconds:2).When(Abort:BehaviorAbort.None,Condition:S.Distance<5);")]
    [InlineData("同じ行動を順番に使う","public static BehaviorNode Root=>Sequence(A,B);static BehaviorNode A=>Do<Run>();static BehaviorNode B=>Do(new Run());")]
    [InlineData("予約語と同じ名前","public static BehaviorNode Root=>Sequence(@while,Update);static BehaviorNode @while=>Do<Run>();static BehaviorNode Update=>Wait(1);")]
    [InlineData("行動の部品を読んで書く","static ref Run R=>ref Write<Run>();public static BehaviorNode Root=>Sequence(A,B);static BehaviorNode A=>Set(ref R.Speed,3);static BehaviorNode B=>Do<Run>().When(R.Speed==3);")]
    [InlineData("定数、省いた型、文字","private const int Near=5;public static BehaviorNode Root=>Sequence(A,B);static BehaviorNode A=>Do<Run>(new(){Speed=Near}).When(S.Mood==Mood.Angry);static BehaviorNode B=>Condition(S.Name==\"山\\n\");")]
    public void Accepted(string Name,string Members){
        var Diagnostics=Generate(Graph(Members),out var Made);
        Assert.True(Diagnostics.Length==0,Name+": "+string.Join("\n",Diagnostics));
        Assert.Contains("struct G",Made,StringComparison.Ordinal);
        // 毎ティック動くコードで、辞書を引かず、Func を呼ばず、集まりを作らない。
        var Flow=Made[..Made.IndexOf("struct GeneratedSystemSet",StringComparison.Ordinal)];
        Assert.Contains("struct G",Flow,StringComparison.Ordinal);
        foreach(var Word in (string[])["Dictionary<","Func<","Action<","Invoke(","System.Collections","System.Linq"]){ Assert.DoesNotContain(Word,Flow,StringComparison.Ordinal); }
    }

    /// <summary>断る書き方。番号、理由に入る言葉、赤線の場所を確かめる。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("BEHAVIOR002","中かっこの get","A","A","public static BehaviorNode Root=>Sequence(A);static BehaviorNode A{get{return Wait(1);}}")]
    [InlineData("BEHAVIOR002","フィールド","A","A","public static BehaviorNode Root=>Sequence(A);static readonly BehaviorNode A=Wait(1);")]
    [InlineData("BEHAVIOR002","関数","A","A","public static BehaviorNode Root=>Wait(1);static BehaviorNode A()=>Wait(1);")]
    [InlineData("BEHAVIOR002","名前の付いていないノード","name","Wait(1)","public static BehaviorNode Root=>Sequence(Wait(1));")]
    [InlineData("BEHAVIOR002","選び分け","Root","S.Distance<5?Wait(1):Wait(2)","public static BehaviorNode Root=>S.Distance<5?Wait(1):Wait(2);")]
    [InlineData("BEHAVIOR002","名前だけ","Root","A","public static BehaviorNode Root=>A;static BehaviorNode A=>Wait(1);")]
    [InlineData("BEHAVIOR002","ほかのノードへ付けた条件","Root","A","public static BehaviorNode Root=>A.When(S.Distance<5);static BehaviorNode A=>Wait(1);")]
    [InlineData("BEHAVIOR002","二重の条件","When","Wait(1).When(S.Distance<5).When(S.Distance<4)","public static BehaviorNode Root=>Wait(1).When(S.Distance<5).When(S.Distance<4);")]
    [InlineData("BEHAVIOR002","ほかのグラフのノード","Graph<","Other.Root","public static BehaviorNode Root=>Sequence(Other.Root);")]
    [InlineData("BEHAVIOR002","ノードを作る関数","Root","Tools.Make()","public static BehaviorNode Root=>Tools.Make();")]
    [InlineData("BEHAVIOR002","部品の宣言の中かっこ","T","T","static ref readonly Sight T{get{return ref Read<Sight>();}}public static BehaviorNode Root=>Wait(T.Distance);")]
    [InlineData("BEHAVIOR003","2 か所からつないだノード","A","A","public static BehaviorNode Root=>Sequence(B,A);static BehaviorNode B=>Invert(A);static BehaviorNode A=>Wait(1);")]
    [InlineData("BEHAVIOR003","自分をつなぐ","A","A","public static BehaviorNode Root=>Wait(1);static BehaviorNode A=>Invert(A);")]
    [InlineData("BEHAVIOR003","始まりをつなぐ","Root","Root","public static BehaviorNode Root=>Sequence(A);static BehaviorNode A=>Invert(Root);")]
    [InlineData("BEHAVIOR003","輪","B","B","public static BehaviorNode Root=>Wait(1);static BehaviorNode A=>Invert(B);static BehaviorNode B=>Invert(A);")]
    [InlineData("BEHAVIOR004","関数を呼ぶ","Count","Tools.Count()","public static BehaviorNode Root=>Wait(1).When(Tools.Count()>1);")]
    [InlineData("BEHAVIOR004","書き換わる共有の値","Total","Tools.Total","public static BehaviorNode Root=>Wait(1).When(Tools.Total>1);")]
    [InlineData("BEHAVIOR004","中で計算する値","Computed","S.Computed","public static BehaviorNode Root=>Wait(1).When(S.Computed>1);")]
    [InlineData("BEHAVIOR004","配列","Items","S.Items","public static BehaviorNode Root=>Wait(1).When(S.Items[0]>1);")]
    [InlineData("BEHAVIOR004","条件の中で書く","M.Count++","M.Count++","public static BehaviorNode Root=>Wait(1).When(M.Count++>1);")]
    [InlineData("BEHAVIOR004","条件の中の代入","M.Count=2","M.Count=2","public static BehaviorNode Root=>Wait(1).When((M.Count=2)==2);")]
    [InlineData("BEHAVIOR004","関数の値","=>","()=>true","public static BehaviorNode Root=>Wait(1).When(((Func<bool>)(()=>true))());")]
    [InlineData("BEHAVIOR004","今の時刻","Now","DateTime.Now","public static BehaviorNode Root=>Wait(1).When(DateTime.Now>DateTime.MinValue);")]
    [InlineData("BEHAVIOR004","部品でない所へ書く","Total","Tools.Total","public static BehaviorNode Root=>Set(ref Tools.Total,1);")]
    [InlineData("BEHAVIOR005","負の秒","Seconds","-1","public static BehaviorNode Root=>Wait(-1);")]
    [InlineData("BEHAVIOR005","負の時間切れ","Seconds","-0.5f","public static BehaviorNode Root=>Timeout(A,-0.5f);static BehaviorNode A=>Wait(1);")]
    [InlineData("BEHAVIOR005","0 回","Times","0","public static BehaviorNode Root=>Repeat(A,0);static BehaviorNode A=>Wait(1);")]
    [InlineData("BEHAVIOR005","決まっていない結果","Until","S.Wanted","public static BehaviorNode Root=>Repeat(A,Until:S.Wanted);static BehaviorNode A=>Wait(1);")]
    [InlineData("BEHAVIOR005","決まっていないやめ方","Abort","S.Abort","public static BehaviorNode Root=>Wait(1).When(S.Distance<5,S.Abort);")]
    [InlineData("BEHAVIOR005","割り込む相手がいない","Selector","BehaviorAbort.Lower","public static BehaviorNode Root=>Sequence(A);static BehaviorNode A=>Wait(1).When(S.Distance<5,BehaviorAbort.Lower);")]
    [InlineData("BEHAVIOR005","子が無い","Selector","Selector()","public static BehaviorNode Root=>Selector();")]
    [InlineData("BEHAVIOR005","同時に行う子が無い","Parallel","Parallel(BehaviorCount.Any,BehaviorCount.All)","public static BehaviorNode Root=>Parallel(BehaviorCount.Any,BehaviorCount.All);")]
    [InlineData("BEHAVIOR006","同時に行う同じ行動","Run","Root","public static BehaviorNode Root=>Parallel(A,B);static BehaviorNode A=>Do<Run>();static BehaviorNode B=>Invert(C);static BehaviorNode C=>Do<Run>();")]
    [InlineData("BEHAVIOR007","自分を呼び続ける","G","Graph<G>()","public static BehaviorNode Root=>Sequence(A);static BehaviorNode A=>Graph<G>();")]
    public void Refused(string Id,string Name,string Word,string Place,string Members){
        var Diagnostic=Assert.Single(Generate(Graph(Members),out _));
        Assert.True(Id==Diagnostic.Id,Name+": "+Diagnostic);
        Assert.Equal(DiagnosticSeverity.Error,Diagnostic.Severity);
        Assert.Contains(Word,Diagnostic.GetMessage(),StringComparison.Ordinal);
        Assert.Equal(Place,Diagnostic.Location.SourceTree!.GetText().ToString(Diagnostic.Location.SourceSpan));
    }

    [Fact,Trait("Category","Unit")]
    public void Types(){
        {
            //partial でない、入れ子、型引数がある、class
            Assert.Equal("BEHAVIOR001",Only("public struct G:IBehaviorGraph { public static BehaviorNode Root=>Wait(1); }"));
            Assert.Equal("BEHAVIOR001",Only("public static partial class Outer { public partial struct G:IBehaviorGraph { public static BehaviorNode Root=>Wait(1); } }"));
            Assert.Equal("BEHAVIOR001",Only("public partial struct G<T>:IBehaviorGraph { public static BehaviorNode Root=>Wait(1); }"));
            Assert.Equal("BEHAVIOR001",Only("public partial class G:IBehaviorGraph { public static BehaviorNode Root=>Wait(1); }"));
        }
        {
            //2 つのグラフが呼び合う。どちらにも理由を出す
            var Both=Generate("public partial struct G:IBehaviorGraph { public static BehaviorNode Root=>Graph<H>(); }\npublic partial struct H:IBehaviorGraph { public static BehaviorNode Root=>Graph<G>(); }",out _);
            Assert.Equal(["BEHAVIOR007","BEHAVIOR007"],Both.Select(static Diagnostic=>Diagnostic.Id));
        }
        {
            //時間を数えるので、決まった間隔で動く段階だけ
            Assert.Equal("BEHAVIOR008",Only("[SystemPhase(SystemPhase.FrameInput)]public partial struct G:IBehaviorGraph { public static BehaviorNode Root=>Wait(1); }"));
            Assert.Equal("BEHAVIOR008",Only("[SystemPhase(SystemPhase.Presentation)]public partial struct G:IBehaviorGraph { public static BehaviorNode Root=>Wait(1); }"));
            Assert.Empty(Generate("[SystemPhase(SystemPhase.PostPhysics)]public partial struct G:IBehaviorGraph { public static BehaviorNode Root=>Wait(1); }",out _));
        }
        {
            //つないでいないノードは、警告だけでグラフは動く
            var Notice=Assert.Single(Generate(Graph("public static BehaviorNode Root=>Wait(1);static BehaviorNode Lost=>Sequence(Child);static BehaviorNode Child=>Wait(2);"),out var Made));
            Assert.Equal(("BEHAVIOR009",DiagnosticSeverity.Warning),(Notice.Id,Notice.Severity));
            Assert.Contains("Lost",Notice.GetMessage(),StringComparison.Ordinal);
            Assert.Contains("struct G",Made,StringComparison.Ordinal);
        }
        static string Only(string Source)=>Assert.Single(Generate(Source,out _)).Id;
    }

    [Fact,Trait("Category","Unit")]
    public void MissingComponents(){
        const string Nodes="public static BehaviorNode Root=>Sequence(A,B);static BehaviorNode A=>Do<Run>().When(S.Distance<5);static BehaviorNode B=>Do<Walk>();";
        {
            //足りない部品を全部言う
            var Diagnostic=Assert.Single(Generate(Graph(Nodes)+"\npublic struct Shapes:ISystem { public void Spawn(ref G G,ref BehaviorGraphRuntime<G> R,ref Walk W){} }",out _));
            Assert.Equal(("BEHAVIOR010",DiagnosticSeverity.Error),(Diagnostic.Id,Diagnostic.Severity));
            Assert.Contains("Run",Diagnostic.GetMessage(),StringComparison.Ordinal);
            Assert.Contains("Sight",Diagnostic.GetMessage(),StringComparison.Ordinal);
            Assert.DoesNotContain("Walk",Diagnostic.GetMessage(),StringComparison.Ordinal);
        }
        {
            //進み具合の部品が無い組は、いつまでも動かないので知らせる
            var Diagnostic=Assert.Single(Generate(Graph(Nodes)+"\npublic struct Shapes:ISystem { public void Spawn(ref G G,ref Walk W,ref Run U,ref Sight S){} }",out _));
            Assert.Equal("BEHAVIOR010",Diagnostic.Id);
            Assert.Contains("BehaviorGraphRuntime<",Diagnostic.GetMessage(),StringComparison.Ordinal);
        }
        {
            //グラフを読むだけの System は、物の作り方を決めないので、足りないとは言わない
            Assert.Empty(Generate(Graph(Nodes)+"\npublic struct Watch:ISystem { public void Update(in G G,in BehaviorGraphRuntime<G> R,ref Memory M){ M.Count++; } }",out _));
        }
        {
            //同じ物に付けた 2 つのグラフが同じ行動を使うと、どちらが止めたか決まらない
            var Diagnostic=Assert.Single(Generate(Graph(Nodes)+"\npublic partial struct H:IBehaviorGraph { public static BehaviorNode Root=>Do<Run>(); }"
                +"\npublic struct Shapes:ISystem { public void Spawn(ref G G,ref BehaviorGraphRuntime<G> R,ref H H,ref BehaviorGraphRuntime<H> Q,ref Walk W,ref Run U,ref Sight S){} }",out _));
            Assert.Equal(("BEHAVIOR011",DiagnosticSeverity.Error),(Diagnostic.Id,Diagnostic.Severity));
            Assert.Contains("Run",Diagnostic.GetMessage(),StringComparison.Ordinal);
        }
        {
            //そろっていれば、ほかの部品が増えてもよい
            Assert.Empty(Generate(Graph(Nodes)+"\npublic struct Shapes:ISystem { public void Spawn(ref G G,ref BehaviorGraphRuntime<G> R,ref Walk W,ref Run U,ref Sight S,ref Memory M){} }",out _));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Order(){
        const string Nodes="public static BehaviorNode Root=>Do<Run>().When(S.Distance<5);";
        {
            //行動の System は、書かなくてもグラフの後に動く。グラフの前と書いた System は前に動く
            Assert.Equal("Look,G,Act",Ran(Graph(Nodes)
                +"\npublic struct Act:ISystem { public void Update(ref Run Run){ Run.Speed++; } }"
                +"\n[RunsBefore(typeof(G))]public struct Look:ISystem { public void Update(ref Sight Sight){ Sight.Distance++; } }"));
        }
        {
            //行動の System を、グラフの前に動くように書いてもよい
            Assert.Equal("Act,G",Ran(Graph(Nodes)+"\n[RunsBefore(typeof(G))]public struct Act:ISystem { public void Update(ref Run Run){ Run.Speed++; } }"));
            Assert.Equal("Act,Mid,G",Ran(Graph(Nodes)+"\npublic struct Act:ISystem { public void Update(ref Run Run){ Run.Speed++; } }\n[RunsAfter(typeof(Act)),RunsBefore(typeof(G))]public struct Mid:ISystem { public void Update(ref Sight Sight){ Sight.Distance++; } }"));
        }
        {
            //グラフの順番も、System と同じ印で書ける
            Assert.Equal("Look,G",Ran("[RunsAfter(typeof(Look))]"+Graph(Nodes)+"\npublic struct Look:ISystem { public void Update(ref Sight Sight){ Sight.Distance++; } }"));
        }
        {
            //同じ物に付けた 2 つのグラフは、有効かどうかを同じ場所に書くので、同時に動かさない
            var Loop=Text(Graph("public static BehaviorNode Root=>Do<Run>();")+"\npublic partial struct H:IBehaviorGraph { public static BehaviorNode Root=>Do<Walk>(); }"
                +"\npublic struct Shapes:ISystem { public void Spawn(ref G G,ref BehaviorGraphRuntime<G> R,ref H H,ref BehaviorGraphRuntime<H> Q,ref Run U,ref Walk W){} }");
            // 1 つだけを付けた物の分は同時に、両方を付けた物の分は後に動く。
            Assert.Equal(["Sample.G + Sample.H","Sample.H"],Entries(Loop));
        }
        static string Ran(string Source)=>string.Join(",",Entries(Text(Source)).Select(static Name=>Name.Replace("Sample.",string.Empty,StringComparison.Ordinal)));
        // 共通に置いた Other は、どの部品にも触れないので、どの組にも入る。
        static string[]Entries(string Loop)=>[..Regex.Matches(Loop,"Measurement\\?\\.Begin\\(Phase, \"([^\"]*)\"\\)")
            .Select(static Match=>string.Join(" + ",Match.Groups[1].Value.Split(" + ").Where(static Name=>Name!="Sample.Other"))).Where(static Names=>Names.Length>0)];
        static string Text(string Source){
            Assert.Empty(Generate(Source,out var Made));
            return Made;
        }
    }

    private static string Graph(string Members)=>"public partial struct G:IBehaviorGraph {\n"+Parts+"\n"+Members+"\n}";

    /// <summary>警告より重い知らせを、ソースに出てくる順に返す。</summary>
    private static ImmutableArray<Diagnostic>Generate(string Source,out string Made){
        var Options=GameSystemParallelAnalyzerSpec.Options;
        using StreamReader Reader=new(typeof(BehaviorGraphAnalyzerSpec).Assembly.GetManifestResourceStream("Behaviour/BehaviorGraph.cs")!);
        var Compilation=CSharpCompilation.Create("Sample",
            [CSharpSyntaxTree.ParseText(Shared+"\n"+Source,Options),CSharpSyntaxTree.ParseText(Reader.ReadToEnd(),Options),..GameSystemParallelAnalyzerSpec.Engine.Value],
            GameSystemParallelAnalyzerSpec.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable));
        var Result=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],parseOptions:Options).RunGenerators(Compilation).GetRunResult();
        Assert.All(Result.Results,static Generator=>Assert.Null(Generator.Exception));
        var Complete=Compilation.AddSyntaxTrees(Result.GeneratedTrees);
        // 渡したソースと、グラフから生成したコードに、C# の間違いが無い。
        Assert.Empty(Errors(Compilation.SyntaxTrees[0]));
        foreach(var Tree in Result.GeneratedTrees.Where(static Tree=>Path.GetFileName(Tree.FilePath).StartsWith("BehaviorGraph.",StringComparison.Ordinal))){ Assert.Empty(Errors(Tree)); }
        Made=string.Join("\n",Result.GeneratedTrees.Where(static Tree=>Path.GetFileName(Tree.FilePath) is var Name&&(Name.StartsWith("BehaviorGraph.",StringComparison.Ordinal)||Name=="GameSystem.Loop.g.cs")).OrderBy(static Tree=>Path.GetFileName(Tree.FilePath),StringComparer.Ordinal));
        return [..Result.Diagnostics.Where(static Diagnostic=>Diagnostic.Severity>=DiagnosticSeverity.Warning).OrderBy(static Diagnostic=>Diagnostic.Location.SourceSpan.Start)];
        IEnumerable<Diagnostic>Errors(SyntaxTree Tree)=>Complete.GetSemanticModel(Tree).GetDiagnostics().Where(static Diagnostic=>Diagnostic.Severity==DiagnosticSeverity.Error);
    }
}
