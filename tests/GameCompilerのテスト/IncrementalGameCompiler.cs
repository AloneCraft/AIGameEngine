using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Target=AIGameEngine.Compiler.IncrementalGameCompiler;

namespace AIGameEngine.Compiler.Tests;

public sealed class IncrementalGameCompiler {
    private readonly Dictionary<string,string> Sources=new(){["A.cs"]="public static class A{public static int Value=>1;}",["B.cs"]="public static class B{public static string Text=>A.Value+Scenes.All;}"};
    private readonly Dictionary<string,string> Scenes=new(){["Scenes/One.json"]="one"};

    private static Target Create(params ImmutableArray<DiagnosticAnalyzer> Analyzers){
        var References=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(File=>Path.GetFileName(File) is "System.Private.CoreLib.dll" or "System.Runtime.dll")
            .Select(MetadataReference (File)=>MetadataReference.CreateFromFile(File)).ToImmutableArray();
        return new(new("Game",CSharpParseOptions.Default,new(OutputKind.DynamicallyLinkedLibrary,nullableContextOptions:NullableContextOptions.Enable,deterministic:true),
            new EmitOptions(debugInformationFormat:DebugInformationFormat.PortablePdb,pdbFilePath:"Game.pdb"),References,
            [new SceneNames().AsSourceGenerator()],Analyzers,AnalyzerConfigSet.Create(new List<AnalyzerConfig>()),[]));
    }
    private static SourceText Text(string Value)=>SourceText.From(Value,Encoding.UTF8);
    private void Fill(Target Compiler)=>Compiler.SetFiles([..this.Sources.Keys],[..this.Scenes.Keys],Path=>Text(this.Sources.TryGetValue(Path,out var Code)?Code:this.Scenes[Path]));
    private static string Run(GameCompileResult Result){
        Assert.True(Result.Succeeded,string.Join('\n',Result.Diagnostics));
        var Context=new AssemblyLoadContext(null,isCollectible:true);
        try{return (string)Context.LoadFromStream(new MemoryStream(Result.Assembly)).GetType("B")!.GetProperty("Text",BindingFlags.Public|BindingFlags.Static)!.GetValue(null)!;}
        finally{Context.Unload();}
    }

    [Fact,Trait("Category","Unit")]public void SetFiles(){
        var Compiler=Create();
        this.Fill(Compiler);
        Assert.Equal("1one",Run(Compiler.Compile()));
        {
            //増えたファイルだけを読む
            this.Sources["C.cs"]="public static class C{}";
            this.Scenes["Scenes/Two.json"]="two";
            var Read=new List<string>();
            Compiler.SetFiles([..this.Sources.Keys],[..this.Scenes.Keys],Path=>{lock(Read){Read.Add(Path);}return Text(Path.EndsWith(".cs")?this.Sources[Path]:this.Scenes[Path]);});
            Assert.Equal("1onetwo",Run(Compiler.Compile()));
            Assert.Equal(["C.cs","Scenes/Two.json"],Read.Order());
        }
        {
            //消したファイルは、結果からも消える
            this.Scenes.Remove("Scenes/One.json");
            this.Fill(Compiler);
            Assert.Equal("1two",Run(Compiler.Compile()));
        }
    }
    [Fact,Trait("Category","Unit")]public void SetSource(){
        var Compiler=Create();
        this.Fill(Compiler);
        {
            //同じ中身なら、変わったことにしない
            Assert.False(Compiler.SetSource("A.cs",Text(this.Sources["A.cs"])));
        }
        {
            Assert.True(Compiler.SetSource("A.cs",Text(this.Sources["A.cs"].Replace("1","22"))));
            Assert.Equal("22one",Run(Compiler.Compile()));
        }
    }
    [Fact,Trait("Category","Unit")]public void SetAdditional(){
        var Compiler=Create();
        this.Scenes["絵.png"]="";
        var Reads=0;
        SourceText Picture(){Reads++;return Text("");}
        Compiler.SetFiles([..this.Sources.Keys],[..this.Scenes.Keys],Path=>Path=="絵.png"?Picture():Text(this.Sources.TryGetValue(Path,out var Code)?Code:this.Scenes[Path]));
        Assert.Equal("1one",Run(Compiler.Compile()));
        {
            //生成器が中身を使わないファイルは、替えても読まない
            Assert.False(Compiler.SetAdditional("絵.png",Picture));
            Assert.Equal(0,Reads);
        }
        {
            Assert.False(Compiler.SetAdditional("Scenes/One.json",()=>Text("one")));
            Assert.True(Compiler.SetAdditional("Scenes/One.json",()=>Text("uno")));
            Assert.Equal("1uno",Run(Compiler.Compile()));
        }
    }
    [Fact,Trait("Category","Unit")]public void Compile(){
        var Compiler=Create();
        this.Fill(Compiler);
        {
            //文法、意味、生成器のどの誤りも場所つきで返し、直せばまた作れる
            foreach(var (Path,Bad,Id) in new[]{("A.cs","public static class A{public static int Value=>;}","CS1525"),("A.cs","public static class A{public static int Value=>Missing;}","CS0103"),("Scenes/One.json","bad","TEST1")}){
                var Good=Path=="A.cs"?this.Sources[Path]:this.Scenes[Path];
                bool Set(string Value)=>Path=="A.cs"?Compiler.SetSource(Path,Text(Value)):Compiler.SetAdditional(Path,()=>Text(Value));
                Set(Bad);
                var Result=Compiler.Compile();
                Assert.False(Result.Succeeded);
                Assert.Contains(Result.Diagnostics,Item=>Item.IsError&&Item.Id==Id&&Item.Path==Path&&Item.Line==1);
                Set(Good);
                Assert.Equal("1one",Run(Compiler.Compile()));
            }
        }
        {
            //乱数の編集を重ねた結果が、最初から作った結果と、1 バイトも違わない
            var Random=new Random(12345);
            for(var Step=0;Step<100;Step++){
                switch(Random.Next(5)){
                    case 0:this.Sources["A.cs"]=$"public static class A{{public static int Value=>{Random.Next(100)};}}";break;
                    case 1:this.Scenes["Scenes/One.json"]="s"+Random.Next(100);break;
                    case 2:this.Sources[$"N{Random.Next(5)}.cs"]=$"file class N{{int F()=>{Random.Next(100)};}}";break;
                    case 3:this.Sources.Remove($"N{Random.Next(5)}.cs");break;
                    default:this.Scenes[$"Scenes/{Random.Next(3)}.json"]="t"+Random.Next(100);break;
                }
                this.Fill(Compiler);
                foreach(var (Path,Value) in this.Sources){Compiler.SetSource(Path,Text(Value));}
                foreach(var (Path,Value) in this.Scenes){Compiler.SetAdditional(Path,()=>Text(Value));}
                if(Step%5!=4){
                    if(Step%2==0){Compiler.Compile();}
                    continue;
                }
                var Fresh=Create();
                this.Fill(Fresh);
                Assert.Equal(Fresh.Compile().Assembly,Compiler.Compile().Assembly);
            }
        }
    }
    [Fact,Trait("Category","Unit")]public async Task Analyze(){
        this.Sources["A.cs"]="public static class A{public static int Value=>1;public static string Name=>null;}";
        var Compiler=Create(new NoClassNamedB());
        this.Fill(Compiler);
        {
            //すぐ作る版には出ない null の警告と解析器の結果を、後から普通のビルドと同じように知らせる
            var Result=Compiler.Compile();
            Assert.True(Result.Succeeded);
            Assert.Empty(Result.Diagnostics);
            Assert.Equal(["CS8603","TEST2"],(await Compiler.Analyze()).Select(Item=>Item.Id).Order());
        }
        {
            //同じ版を 2 度は調べない
            Assert.Empty(await Compiler.Analyze());
        }
        {
            Compiler.Compile();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Compiler.Analyze(new(canceled:true)));
        }
    }

    /// <summary>シーンの中身をつなげた定数を作る。中身が bad ならエラーにする。</summary>
    [Generator]private sealed class SceneNames:IIncrementalGenerator {
        public void Initialize(IncrementalGeneratorInitializationContext Context)=>Context.RegisterSourceOutput(
            Context.AdditionalTextsProvider.Where(File=>File.Path.EndsWith(".json")).Select((File,Token)=>(File.Path,Text:File.GetText(Token)!.ToString())).Collect(),
            (Output,Files)=>{
                foreach(var File in Files.Where(File=>File.Text=="bad")){
                    Output.ReportDiagnostic(Diagnostic.Create(new DiagnosticDescriptor("TEST1","悪いシーン","悪いシーン","Test",DiagnosticSeverity.Error,true),Location.Create(File.Path,default,default)));
                }
                Output.AddSource("Scenes.g.cs",$"public static class Scenes{{public const string All=\"{string.Concat(Files.Select(File=>File.Text))}\";}}");
            });
    }
    [DiagnosticAnalyzer(LanguageNames.CSharp)]private sealed class NoClassNamedB:DiagnosticAnalyzer {
        private static readonly DiagnosticDescriptor Rule=new("TEST2","名前","名前","Test",DiagnosticSeverity.Warning,true);
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics=>[Rule];
        public override void Initialize(AnalysisContext Context){
            Context.EnableConcurrentExecution();
            Context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            Context.RegisterSymbolAction(Found=>{
                if(Found.Symbol.Name=="B"){Found.ReportDiagnostic(Diagnostic.Create(Rule,Found.Symbol.Locations[0]));}
            },SymbolKind.NamedType);
        }
    }
}
