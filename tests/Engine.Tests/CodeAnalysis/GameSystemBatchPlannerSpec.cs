using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AIGameEngine.CodeAnalysis.Tests;

/// <summary>関係のないシステムだけが、同じ組にまとまるか。</summary>
public sealed class GameSystemBatchPlannerSpec{
    private const string Shapes="public struct Shapes:ISystem { public void Spawn(ref A A,ref B B){} public void Spawn(ref A A,ref B B,ref Inner Inner){} public void Spawn(ref A A,ref Parent Parent){} public void Spawn(ref Inner Inner,ref Parent Parent){} }";

    [Theory,Trait("Category","Unit")]
    [InlineData("部品が重ならない","P+Q","P|ref A A|A.Value++","Q|ref B B|B.Value++")]
    [InlineData("どちらも読むだけ","P+Q","P|ref A A,in Inner I|A.Value=I.Value","Q|ref B B,in Inner I|B.Value=I.Value")]
    [InlineData("前が書いて後が読む","P,Q","P|ref A A|A.Value++","Q|ref B B,in A A|B.Value=A.Value")]
    [InlineData("前が読んで後が書く。読まれない構成の分は待たない","P+Q,Q","P|ref B B,in A A|B.Value=A.Value","Q|ref A A|A.Value++")]
    [InlineData("どちらも書く","P,Q","P|ref A A|A.Value++","Q|ref A A|A.Value*=2")]
    [InlineData("間のシステムを待つものと待たないもの","P+R,Q","P|ref A A|A.Value++","Q|ref A A|A.Value*=2","R|ref B B|B.Value++")]
    [InlineData("続けて待つ。A も B も持つ構成だけが待つ","P+R,Q,R","P|ref A A|A.Value++","Q|ref B B,in A A|B.Value=A.Value","R|ref Inner I,in B B|I.Value=B.Value")]
    [InlineData("順番の指定は、部品が重ならなくても守る","Q,P","P|ref A A|A.Value++|RunsAfter(typeof(Q))","Q|ref B B|B.Value++")]
    [InlineData("1 本で動くシステムはまたがない","P,Q,R","P|ref A A|A.Value++","Q|in Inner I,ref State State|State.World.GetHashCode()","R|ref B B|B.Value++")]
    [InlineData("親から読む部品を書く","P,Q","P|ref Inner I,in Parent<A> Up|I.Value=Up.Value.Value","Q|ref A A|A.Value++")]
    [InlineData("親から読む部品と関係がない","P+Q","P|ref Inner I,in Parent<A> Up|I.Value=Up.Value.Value","Q|ref B B|B.Value++")]
    [InlineData("ほかの Entity から読む部品を、前が書く","P,Q","P|ref A A|A.Value++","Q|Entity E,ref B B,in State State|B.Value=State.World.TryGetComponent(E,out A Other)?Other.Value:0")]
    [InlineData("ほかの Entity から読む部品を、後が書く","P,Q","P|Entity E,ref Inner I,in State State|I.Value=State.World.TryGetComponent(E,out A Other)?Other.Value:0","Q|ref A A|A.Value++")]
    [InlineData("ほかの Entity から読む部品と関係がない","P+Q","P|ref Inner I|I.Value++","Q|Entity E,ref B B,in State State|B.Value=State.World.TryGetComponent(E,out A Other)?Other.Value:0")]
    [InlineData("時刻だけを読む","P+Q","P|ref A A|A.Value++","Q|ref B B,in State State|B.Value=(int)State.FixedTick")]
    [InlineData("イベントは追い越さない","P,Q+R","P|ref A A|A.Value++","Q|ref A A,in EventWriter<Hit> H|H.Send(new Hit(A.Value))","R|ref B B,in EventWriter<Hit> H|H.Send(new Hit(B.Value))")]
    public void Plan(string Name,string Expected,params string[]Systems){
        var (Loop,_)=GameSystemParallelAnalyzerSpec.GenerateSystems(Declare(Systems)+"public struct Zero:ISystem { public void Update(in Hit Hit,ref State State){} }");
        var Actual=string.Join(",",GameSystemParallelAnalyzerSpec.OwnEntries(Loop).Select(static Names=>string.Join("+",Names).Replace("Sample.",string.Empty)).Where(static Entry=>Entry!="Zero"));
        Assert.True(Expected==Actual,Name+": "+Actual);
    }

    [Fact,Trait("Category","Unit")]
    public void UnorderedConflicts(){
        {
            //書く部品が重なるのに指定がなければ、情報として出す。組は分けるので動きは変わらない
            var Notice=Assert.Single(Notices("P|ref A A|A.Value++","Q|ref B B,in A A|B.Value=A.Value"));
            Assert.Equal(DiagnosticSeverity.Info,Notice.Severity);
            Assert.StartsWith("'Sample.Q' ",Notice.GetMessage());
            Assert.Contains("runs after 'Sample.P' ('Sample.A').",Notice.GetMessage());
        }
        {
            //相手が多いシステムは、1 件にまとめる
            var Notice=Assert.Single(Notices("P|ref B B,in A A|B.Value=A.Value","Q|ref A A|A.Value++","R|ref Inner I,in A A|I.Value=A.Value"));
            Assert.Contains("runs after 'Sample.P' ('Sample.A'), before 'Sample.R' ('Sample.A').",Notice.GetMessage());
        }
        {
            //指定があれば出さない。間のシステムを通した指定でもよい
            Assert.Empty(Notices("P|ref A A|A.Value++","Q|ref B B,in A A|B.Value=A.Value|RunsAfter(typeof(P))"));
            Assert.Empty(Notices("P|ref A A|A.Value++","Q|ref B B|B.Value++|RunsAfter(typeof(P))","R|ref A A|A.Value++|RunsAfter(typeof(Q))"));
        }
        {
            //重ならないとき、読むだけのときも出さない
            Assert.Empty(Notices("P|ref A A|A.Value++","Q|ref B B|B.Value++"));
            Assert.Empty(Notices("P|ref B B,in A A|B.Value=A.Value","Q|ref Inner I,in A A|I.Value=A.Value"));
        }
        {
            //生成した System はゲームから名指しできないので、代わりに書ける名前を案内する
            const string Source="""
                using AIGameEngine.Entities;
                namespace Sample { public struct A { public int Value; } [SystemPhase(SystemPhase.Presentation)] public struct P:ISystem { public void Update(ref A A)=>A.Value++; } }
                namespace AIGameEngine.Runtime.Windows { [SystemPhase(SystemPhase.Presentation)] public struct UiValuesForDraw:ISystem { public void Update(in Sample.A A){} } }
                """;
            var Compilation=CSharpCompilation.Create("Sample",[CSharpSyntaxTree.ParseText(Source,GameSystemParallelAnalyzerSpec.Options),..GameSystemParallelAnalyzerSpec.Engine.Value],GameSystemParallelAnalyzerSpec.References.Value,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable));
            var Driver=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],parseOptions:GameSystemParallelAnalyzerSpec.Options).RunGenerators(Compilation);
            var Notice=Assert.Single(Driver.GetRunResult().Diagnostics,static Diagnostic=>IsOwn(Diagnostic));
            Assert.StartsWith("'Sample.P' ",Notice.GetMessage());
            Assert.Contains("RunsBefore(typeof(AIGameEngine.Runtime.Windows.UiScreenGather))",Notice.GetMessage());
        }
    }

    private static Diagnostic[]Notices(params string[]Systems)=>
        [..GameSystemParallelAnalyzerSpec.GenerateSystems(Declare(Systems)).Diagnostics.Where(static Diagnostic=>IsOwn(Diagnostic))];
    /// <summary>試験のシステムについての知らせか。標準のシステムどうしの知らせは、ここでは見ない。</summary>
    private static bool IsOwn(Diagnostic Diagnostic)=>Diagnostic.Id=="SYSGEN047"&&Diagnostic.GetMessage().StartsWith("'Sample.",StringComparison.Ordinal);

    /// <summary>「名前|引数|中身|属性」からシステムを作る。属性がなければ名前順に動く。</summary>
    private static string Declare(string[]Systems)=>Shapes+"\n"+string.Concat(Systems.Select(static System=>{
        var Parts=System.Split('|');
        return $"[SystemPhase(SystemPhase.FixedSimulation){(Parts.Length>3?","+Parts[3]:string.Empty)}]\npublic struct {Parts[0]}:ISystem {{ public void Update({Parts[1]}){{ {Parts[2]}; }} }}\n";
    }));
}
