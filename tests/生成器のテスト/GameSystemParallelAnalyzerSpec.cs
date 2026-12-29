using System.Collections.Immutable;
using CSharpGameEngine.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CSharpGameEngine.CodeAnalysis.Tests;

/// <summary>並列にしてよいシステムだけが並列のループになり、ほかは理由が出るか。</summary>
public sealed class GameSystemParallelAnalyzerSpec {
    private const string Shared="""
        using System;
        using System.Collections.Generic;
        using CSharpGameEngine.Contracts;
        using CSharpGameEngine.Core;
        using CSharpGameEngine.Entities;
        using CSharpGameEngine.Numerics;
        namespace Sample;
        public struct A { public int Value; public float Other; public Inner Nested; public int[]? Items; public DeterministicRandom Random; public DeterministicRandom[]? Randoms; }
        public struct Inner { public int Value; public void Add(int Amount)=>this.Value+=Amount; }
        public struct B { public int Value; }
        public struct Link { public Entity Value; }
        public readonly record struct Hit(int Value):IEvent;
        public interface IShape { int Size(); }
        public static class Tools {
            public static int Total;
            public static readonly int[]Table=[1,2,3];
            public static int Twice(int Value)=>Value*2;
            public static void Raise(ref A A)=>A.Value++;
            public static int Count(int Value){ Total+=Value; return Total; }
            public static int Deep(int Value)=>Count(Value);
            public static int Loop(int Value)=>Value<=0?0:Loop(Value-1)+1;
            public static ref int Shared()=>ref Total;
        }
        public sealed class Box { public int Value; public DeterministicRandom Random; }
        public struct Dice(ulong Seed) { private DeterministicRandom Source=new(Mix(Seed)); private static ulong Mix(ulong Value)=>Value*3; public int Roll(int Limit)=>this.Source.Next(Limit); }
        public static class Shuffled { public static DeterministicRandom Random; public static readonly DeterministicRandom Fixed=new(1); public static ref DeterministicRandom Get()=>ref Random; }
        """;

    /// <summary>自分の行とローカル変数だけに書く。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("計算","public void Update(ref A A,in B B)=>A.Value+=B.Value*2;")]
    [InlineData("分岐と繰り返し","public void Update(ref A A){ var Sum=0; for(var I=0;I<4;I++){ if(I%2==0){ Sum+=I; }else{ Sum--; } } while(Sum>100){ Sum/=2; } A.Value=Sum switch{ >3=>1,_=>Sum }; }")]
    [InlineData("入れ子の値を書く","public void Update(ref A A)=>A.Nested.Value=3;")]
    [InlineData("自分の行の値のメソッド","public void Update(ref A A)=>A.Nested.Add(2);")]
    [InlineData("ローカル変数の値のメソッド","public void Update(ref A A){ var Copy=A.Nested; Copy.Add(1); A.Nested=Copy; }")]
    [InlineData("読み取り専用の引数は写しに書く","public void Update(ref A A,in Inner Inner){ Inner.Add(1); A.Value=Inner.Value; }")]
    [InlineData("補助のメソッド","public void Update(ref A A)=>A.Value=Tools.Twice(A.Value);")]
    [InlineData("ref で渡す","public void Update(ref A A)=>Tools.Raise(ref A);")]
    [InlineData("自分を呼ぶメソッド","public void Update(ref A A)=>A.Value=Tools.Loop(3);")]
    [InlineData("ref のローカル変数","public void Update(ref A A){ ref var Value=ref A.Nested.Value; Value++; }")]
    [InlineData("変わらない表を読む","public void Update(ref A A)=>A.Value=Tools.Table[A.Value%3];")]
    [InlineData("標準の計算","public void Update(ref A A)=>A.Other=MathF.Sqrt(Math.Max(A.Other,1f));")]
    [InlineData("番号を読む","public void Update(Entity Entity,ref A A)=>A.Value=Entity.Index;")]
    [InlineData("イベントを送る","public void Update(ref A A,in EventWriter<Hit>Hits){ if(A.Value>3){ Hits.Send(new Hit(A.Value)); } }\npublic void Update(in Hit Hit,ref State State){}")]
    [InlineData("例外を投げる","public void Update(ref A A){ if(A.Value<0){ throw new InvalidOperationException($\"bad {A.Value}\"); } ArgumentOutOfRangeException.ThrowIfNegative(A.Value); }")]
    [InlineData("ローカル関数","public void Update(ref A A){ A.Value=Add(A.Value); static int Add(int Value)=>Value+1; }")]
    [InlineData("組の分解","public void Update(ref A A){ var (Left,Right)=(A.Value,2); (A.Value,A.Nested.Value)=(Right,Left); }")]
    [InlineData("システムの値を読む","private int Speed;\npublic void Update(ref A A)=>A.Value+=this.Speed;")]
    [InlineData("時刻を読む","public void Update(ref A A,in State State)=>A.Value=(int)State.FixedTick+State.FixedTickRate;")]
    [InlineData("State を値で受ける","public void Update(ref A A,State State)=>A.Other+=State.FrameDeltaSeconds;")]
    [InlineData("ほかの Entity を読む","public void Update(ref A A,in Link Link,in State State){ if(State.World.TryGetComponent(Link.Value,out B Other)){ A.Value=Other.Value; } }")]
    [InlineData("生きているかを調べる","public void Update(ref A A,in Link Link,in State State)=>A.Value=State.World.IsAlive(Link.Value)?1:0;")]
    [InlineData("補助へ World を渡す","public void Update(Entity Entity,ref A A,in State State)=>A.Value=Read(Entity,State.World);\nprivate static int Read(Entity Entity,in World World)=>World.TryGetComponent(Entity,out B Other)?Other.Value:0;")]
    [InlineData("補助へ State を渡す","public void Update(Entity Entity,ref A A,in State State)=>A.Value=Read(Entity,State);\nprivate static int Read(Entity Entity,in State State)=>State.World.TryGetComponent(Entity,out B Other)?Other.Value:0;")]
    [InlineData("ローカルの乱数","public void Update(Entity Entity,ref A A){ var Random=new DeterministicRandom((ulong)Entity.Index); A.Value=Random.Next(10)+Random.Next(10); }")]
    [InlineData("自分の行の乱数","public void Update(ref A A)=>A.Value=A.Random.Next(10);")]
    [InlineData("乱数を ref で渡す","public void Update(ref A A)=>A.Value=Roll(ref A.Random);\nprivate static int Roll(ref DeterministicRandom Random)=>Random.Next(10);")]
    [InlineData("乱数を包んだ型","public void Update(Entity Entity,ref A A){ var Dice=new Dice((ulong)Entity.Index); A.Value=Dice.Roll(10); }")]
    [InlineData("読み取り専用の乱数は写しで引く","public void Update(ref A A)=>A.Value=Shuffled.Fixed.Next(10);")]
    public void Parallel(string Name,string Members){
        var (Loop,Notices)=Generate(Members);
        Assert.True(Notices.IsEmpty,Name+": "+string.Join("\n",Notices));
        Assert.Contains(": global::CSharpGameEngine.Execution.RowLoop",Loop);
    }

    /// <summary>ほかの行へ届く書き方と、確かめられない書き方。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("ref State","'ref State'","public void Update(ref A A,ref State State)=>A.Value=(int)State.FixedTick;")]
    [InlineData("書く部品をほかの行から読む","also reads it","public void Update(ref A A,in Link Link,in State State){ if(State.World.TryGetComponent(Link.Value,out A Other)){ A.Value=Other.Value; } }")]
    [InlineData("書く部品を補助がほかの行から読む","also reads it","public void Update(Entity Entity,ref A A,in State State)=>A.Value=Read(Entity,State.World);\nprivate static int Read(Entity Entity,in World World)=>World.TryGetComponent(Entity,out A Other)?Other.Value:0;")]
    [InlineData("in State から作る","CreateDeferred","public void Update(ref A A,in State State){ if(A.Value<0){ State.World.CreateDeferred(new A(),new Link()); } }")]
    [InlineData("値の State から有効を変える","SetEntityEnabled","public void Update(Entity Entity,ref A A,State State)=>State.World.SetEntityEnabled(Entity,A.Value>0);")]
    [InlineData("値の State を書き換える","State","public void Update(ref A A,State State){ State.Enabled=false; A.Value=1; }")]
    [InlineData("World を変数に置く","State.World","public void Update(Entity Entity,ref A A,in State State){ var World=State.World; A.Value=World.IsAlive(Entity)?1:0; }")]
    [InlineData("静的な変数","Tools.Total","public void Update(ref A A)=>Tools.Total+=A.Value;")]
    [InlineData("静的な変数への ref","Tools.Total","public void Update(ref A A){ ref var Total=ref Tools.Total; Total++; }")]
    [InlineData("静的な変数を ref で渡す","Tools.Total","public void Update(ref A A)=>Set(ref Tools.Total);\nprivate static void Set(ref int Value)=>Value=1;")]
    [InlineData("ref を返すメソッド","Tools.Shared()","public void Update(ref A A)=>Tools.Shared()=A.Value;")]
    [InlineData("呼び出し先の静的な変数","Tools.Count","public void Update(ref A A)=>A.Value=Tools.Deep(A.Value);")]
    [InlineData("システムの値へ書く","this.Sum","private int Sum;\npublic void Update(ref A A)=>this.Sum+=A.Value;")]
    [InlineData("システムの値のメソッド","this.Value","private Inner Sum;\npublic void Update(ref A A)=>this.Sum.Add(A.Value);")]
    [InlineData("システムの値を補助で書く","this.Sum","private int Sum;\npublic void Update(ref A A)=>this.Keep(A.Value);\nprivate void Keep(int Value)=>this.Sum=Value;")]
    [InlineData("配列の要素","A.Items![0]","public void Update(ref A A)=>A.Items![0]=1;")]
    [InlineData("表の要素","Tools.Table[0]","public void Update(ref A A)=>Tools.Table[0]=A.Value;")]
    [InlineData("配列の要素への ref","A.Items![0]","public void Update(ref A A){ ref var Item=ref A.Items![0]; Item=1; }")]
    [InlineData("クラスの値","Box.Value","private static readonly Box Box=new();\npublic void Update(ref A A)=>Box.Value=A.Value;")]
    [InlineData("外部のメソッド","Random","public void Update(ref A A)=>A.Value=Random.Shared.Next();")]
    [InlineData("時刻","DateTime","public void Update(ref A A)=>A.Value=DateTime.Now.Second;")]
    [InlineData("デリゲート","Func","private static readonly Func<int,int>Convert=static Value=>Value;\npublic void Update(ref A A)=>A.Value=Convert(A.Value);")]
    [InlineData("ラムダ","=>","public void Update(ref A A){ Func<int>Read=static ()=>1; }")]
    [InlineData("インターフェイス","IShape","private static IShape? Shape=null;\npublic void Update(ref A A)=>A.Value=Shape!.Size();")]
    [InlineData("クラスを作る","new Box()","public void Update(ref A A){ var Box=new Box(); A.Value=Box.Value; }")]
    [InlineData("文字にする","culture","public void Update(ref A A)=>A.Value=$\"{A.Other}\".Length;")]
    [InlineData("文字につなぐ","culture","public void Update(ref A A)=>A.Value=(\"\"+A.Other).Length;")]
    [InlineData("ロック","lock","private static readonly object Gate=new();\npublic void Update(ref A A){ lock(Gate){ A.Value++; } }")]
    [InlineData("リストに足す","List","private static readonly List<int>Items=[];\npublic void Update(ref A A)=>Items.Add(A.Value);")]
    [InlineData("作った口で送る","EventWriter","private static readonly List<Hit>Items=[];\npublic void Update(ref A A)=>new EventWriter<Hit>(Items).Send(new Hit(1));")]
    [InlineData("口を写してから送る","Copy.Send","public void Update(ref A A,in EventWriter<Hit>Hits){ var Copy=Hits; Copy.Send(new Hit(1)); }\npublic void Update(in Hit Hit,ref State State){}")]
    [InlineData("静的な乱数","Shuffled.Random","public void Update(ref A A)=>A.Value=Shuffled.Random.Next(10);")]
    [InlineData("静的な乱数への ref","Shuffled.Random","public void Update(ref A A){ ref var Random=ref Shuffled.Random; A.Value=Random.Next(10); }")]
    [InlineData("静的な乱数を ref で渡す","Shuffled.Random","public void Update(ref A A)=>A.Value=Roll(ref Shuffled.Random);\nprivate static int Roll(ref DeterministicRandom Random)=>Random.Next(10);")]
    [InlineData("ref で返る乱数","Shuffled.Get()","public void Update(ref A A)=>A.Value=Shuffled.Get().Next(10);")]
    [InlineData("システムの乱数","this.Random","private DeterministicRandom Random;\npublic void Update(ref A A)=>A.Value=this.Random.Next(10);")]
    [InlineData("システムの乱数を補助で引く","this.Random","private DeterministicRandom Random;\npublic void Update(ref A A)=>A.Value=this.Roll();\nprivate int Roll()=>this.Random.Next(10);")]
    [InlineData("システムの包んだ乱数","this.Source","private Dice Dice;\npublic void Update(ref A A)=>A.Value=this.Dice.Roll(10);")]
    [InlineData("配列の乱数","A.Randoms![0]","public void Update(ref A A)=>A.Value=A.Randoms![0].Next(10);")]
    [InlineData("クラスの乱数","Box.Random","private static readonly Box Box=new();\npublic void Update(ref A A)=>A.Value=Box.Random.Next(10);")]
    public void Serial(string Name,string Reason,string Members){
        var (Loop,Notices)=Generate(Members);
        var Notice=Assert.Single(Notices);
        Assert.Equal(DiagnosticSeverity.Info,Notice.Severity);
        Assert.True(Notice.GetMessage().Contains(Reason,StringComparison.Ordinal),Name+": "+Notice.GetMessage());
        Assert.StartsWith("'Subject' runs on one thread because ",Notice.GetMessage());
        Assert.DoesNotContain(": global::CSharpGameEngine.Execution.RowLoop",Loop);
        Assert.Contains("Systems.Subject.Update(",Loop);
    }

    private static (string Loop,ImmutableArray<Diagnostic>Notices) Generate(string Members){
        var (Loop,Diagnostics)=GenerateSystems("[SystemPhase(SystemPhase.FixedSimulation)]\npublic struct Subject:ISystem {\n"+Members+"\n}\n"
            +"public struct Shapes:ISystem { public void Spawn(ref A A,ref B B,ref Inner Inner){} public void Spawn(ref A A,ref Parent Parent){} public void Spawn(ref A A,ref Link Link){} }\n");
        return (Loop,[..Diagnostics.Where(static Diagnostic=>Diagnostic.Id=="SYSGEN046")]);
    }

    /// <summary>共通の部品に、渡したシステムを足して生成する。</summary>
    internal static (string Loop,ImmutableArray<Diagnostic>Diagnostics) GenerateSystems(string Systems){
        var Source=Shared+"\n"+Systems;
        var Compilation=CSharpCompilation.Create("Sample",[CSharpSyntaxTree.ParseText(Source,Options),..Engine.Value],References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable));
        var Driver=CSharpGeneratorDriver.Create([new GameSystemGenerator().AsSourceGenerator()],parseOptions:Options).RunGenerators(Compilation);
        var Result=Driver.GetRunResult();
        // 渡したソース自体が間違っていると、「確かめられない」と判定されて試験の意味がなくなる。
        var Tree=Compilation.SyntaxTrees[0];
        var Complete=Compilation.AddSyntaxTrees(Result.GeneratedTrees);
        Assert.Empty(Complete.GetSemanticModel(Tree).GetDiagnostics().Where(static Diagnostic=>Diagnostic.Severity==DiagnosticSeverity.Error));
        Assert.Empty(Result.Diagnostics.Where(static Diagnostic=>Diagnostic.Severity==DiagnosticSeverity.Error));
        var Loop=Result.GeneratedTrees.Single(static Tree=>Path.GetFileName(Tree.FilePath)=="GameSystem.Loop.g.cs");
        Assert.Empty(Complete.GetSemanticModel(Loop).GetDiagnostics().Where(static Diagnostic=>Diagnostic.Severity==DiagnosticSeverity.Error&&!IsMissingRuntime(Diagnostic)));
        return (Loop.ToString(),Result.Diagnostics);
    }

    /// <summary>ゲームの実行部（src/Runtime）は渡していない。</summary>
    private static bool IsMissingRuntime(Diagnostic Diagnostic)=>Diagnostic.GetMessage().Contains("Runtime",StringComparison.Ordinal)||Diagnostic.GetMessage().Contains("Simulation",StringComparison.Ordinal);

    internal static readonly CSharpParseOptions Options=new(LanguageVersion.Preview);

    internal static readonly Lazy<SyntaxTree[]>Engine=new(static ()=>{
        var Assembly=typeof(GameSystemParallelAnalyzerSpec).Assembly;
        return [..Assembly.GetManifestResourceNames().Where(static Name=>Name.StartsWith("Entities/",StringComparison.Ordinal)).Select(Name=>{
            using StreamReader Reader=new(Assembly.GetManifestResourceStream(Name)!);
            return CSharpSyntaxTree.ParseText(Reader.ReadToEnd(),Options);
        }),CSharpSyntaxTree.ParseText("global using System; global using System.IO; global using System.Linq; global using System.Collections.Generic; global using System.Threading; global using System.Threading.Tasks; global using CSharpGameEngine.Numerics;",Options)];
    });

    internal static readonly Lazy<MetadataReference[]>References=new(static ()=>[
        ..((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(static Path=>System.IO.Path.GetFileNameWithoutExtension(Path) is { }Name&&(Name.StartsWith("System",StringComparison.Ordinal)||Name is "mscorlib" or "netstandard" or "Contracts" or "Contracts.Shared" or "World" or "Engine" or "Numerics" or "Execution"))
            .Select(static Path=>MetadataReference.CreateFromFile(Path)),
    ]);
}
