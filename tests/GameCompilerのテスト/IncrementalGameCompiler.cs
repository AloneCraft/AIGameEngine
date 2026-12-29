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
    /// <summary>名前、変える前、変えた後、違いだけで作れるか。どれも、最初から作った版と同じ文字を返さなければならない。</summary>
    public static TheoryData<string,string,string,bool> Edits=>new(){
        {"中身","static int F()=>1;public static string Run()=>F().ToString();","static int F()=>2;public static string Run()=>F().ToString();",true},
        {"文と変数","public static string Run(){return \"a\";}","public static string Run(){var Text=\"\";for(var I=0;I<3;I++){Text+=I;}return Text;}",true},
        {"読み取りの式","static int F=>1;public static string Run()=>F.ToString();","static int F=>2;public static string Run()=>F.ToString();",true},
        {"読み書きの中身","static int X;static int F{get=>X;set=>X=value;}public static string Run(){F=3;return F.ToString();}","static int X;static int F{get{return X+1;}set{X=value*2;}}public static string Run(){F=3;return F.ToString();}",true},
        {"コンストラクター","int X;T(){this.X=1;}public static string Run()=>new T().X.ToString();","int X;T(){this.X=2;}public static string Run()=>new T().X.ToString();",true},
        {"型の初期化","static int X;static T(){X=1;}public static string Run()=>X.ToString();","static int X;static T(){X=2;}public static string Run()=>X.ToString();",true},
        {"演算子","public static T operator+(T A,T B)=>null!;public static string Run()=>(new T()+new T()==null).ToString();","public static T operator+(T A,T B)=>A;public static string Run()=>(new T()+new T()==null).ToString();",true},
        {"ラムダを増やす","public static string Run(){System.Func<int,int> A=X=>X+1;return A(1).ToString();}","public static string Run(){var Add=5;System.Func<int,int> A=X=>X+Add;System.Func<int,int> B=X=>X*3;return A(B(1)).ToString();}",true},
        {"中の関数","public static string Run(){return \"a\";}","public static string Run(){var N=4;return F(2);string F(int X)=>(X*N).ToString();}",true},
        {"待つ処理","static async System.Threading.Tasks.Task<int> F(){await System.Threading.Tasks.Task.Yield();return 1;}public static string Run()=>F().Result.ToString();","static async System.Threading.Tasks.Task<int> F(){var A=3;await System.Threading.Tasks.Task.Yield();A++;await System.Threading.Tasks.Task.Yield();return A;}public static string Run()=>F().Result.ToString();",true},
        {"順に返す処理","static System.Collections.Generic.IEnumerable<int> F(){yield return 1;}public static string Run()=>string.Join(',',F());","static System.Collections.Generic.IEnumerable<int> F(){for(var I=0;I<4;I++){yield return I;}}public static string Run()=>string.Join(',',F());",true},
        {"型を引数に取る処理","static string F<X>(X A)=>typeof(X).Name;public static string Run()=>F(1)+F(\"a\");","static string F<X>(X A)=>typeof(X).Name+A;public static string Run()=>F(1)+F(\"a\");",true},
        {"型を引数に取る型","sealed class G<X>{public string F(X A)=>\"a\";}public static string Run()=>new G<int>().F(1);","sealed class G<X>{public string F(X A)=>\"b\"+A;}public static string Run()=>new G<int>().F(1);",true},
        {"大きな配列","public static string Run()=>\"\";","public static string Run(){int[] A=[1,2,3,4,5,6,7,8,9,10,11,12];System.ReadOnlySpan<int> B=[7,6,5,4,3];return A[11]+\",\"+B[1];}",true},
        {"文字の振り分け","static int F(string A)=>A switch{\"a\"=>1,_=>0};public static string Run()=>F(\"c\").ToString();","static int F(string A)=>A switch{\"a\"=>1,\"b\"=>2,\"c\"=>3,\"d\"=>4,\"e\"=>5,\"f\"=>6,\"g\"=>7,\"h\"=>8,_=>0};public static string Run()=>F(\"c\").ToString();",true},
        {"名前のない型","public static string Run()=>\"\";","public static string Run(){var A=new{X=1,Y=\"b\"};return A.ToString()!;}",true},
        {"値の写し","record struct R(int X,int Y);public static string Run()=>new R(1,2).ToString();","record struct R(int X,int Y);public static string Run()=>(new R(1,2) with {Y=5}).ToString();",true},
        {"非公開の処理を足す","public static string Run()=>\"a\";","public static string Run()=>New(3);static string New(int X)=>\"n\"+X;",false},
        {"非公開の処理を消す","static string Old()=>\"a\";public static string Run()=>Old();","public static string Run()=>\"b\";",false},
        {"並びを替える","static int F()=>1;static int G()=>2;public static string Run()=>F()+\",\"+G();","static int G()=>3;static int F()=>1;public static string Run()=>F()+\",\"+G();",false},
        {"説明だけ","public static string Run()=>\"a\";","/*説明*/public static string Run()=>\"a\";",true},
        {"呼んだ行","static int L([System.Runtime.CompilerServices.CallerLineNumber]int X=0)=>X;public static string Run()=>L().ToString();","static int L([System.Runtime.CompilerServices.CallerLineNumber]int X=0)=>X;\n\npublic static string Run()=>L().ToString();",true},
        {"初めの値の行がずれる","static int L([System.Runtime.CompilerServices.CallerLineNumber]int X=0)=>X;int A=L();static int B=L();int C{get;}=L();public static string Run()=>new T().A+\",\"+B+\",\"+new T().C;","static int L([System.Runtime.CompilerServices.CallerLineNumber]int X=0)=>X;\n\nint A=L();static int B=L();int C{get;}=L();public static string Run()=>new T().A+\",\"+B+\",\"+new T().C;",true},
        {"初めの値の行がずれ、書いたコンストラクターもある","static int L([System.Runtime.CompilerServices.CallerLineNumber]int X=0)=>X;int A=L();T(int X){this.A+=X;}T():this(100){}public static string Run()=>new T().A.ToString();","static int L([System.Runtime.CompilerServices.CallerLineNumber]int X=0)=>X;\n\nint A=L();T(int X){this.A+=X*2;}T():this(100){}public static string Run()=>new T().A.ToString();",true},
        {"作られない初期化の行がずれる","static int A=0;public static string Run()=>A.ToString();","\nstatic int A=0;public static string Run()=>A.ToString();",false},
        {"値の写しの、初めの値の行がずれる","record R{public int A{get;init;}=3;}public static string Run()=>(new R() with {}).A.ToString();","\nrecord R{public int A{get;init;}=3;}public static string Run()=>(new R() with {}).A.ToString();",false},
        {"型の引数を、中身から使い始める","class N(int X){public int F()=>1;public int G()=>X;}class M(int X){public int F()=>1;}public static string Run()=>new N(5).F()+\",\"+new M(5).F();","class N(int X){public int F()=>1;public int G()=>X;}class M(int X){public int F()=>X;}public static string Run()=>new N(5).F()+\",\"+new M(5).F();",false},
        {"型の引数と同じ名前を、前から使っている","class N(int X){public int F(System.Drawing.P A)=>A.X;}public static string Run()=>new N(5).F(new(){X=1}).ToString();}namespace System.Drawing{public class P{public int X;}","class N(int X){public int F(System.Drawing.P A)=>A.X+X;}public static string Run()=>new N(5).F(new(){X=1}).ToString();}namespace System.Drawing{public class P{public int X;}",false},
        {"初めの値の途中の行がずれる","static int L([System.Runtime.CompilerServices.CallerLineNumber]int X=0)=>X;System.Func<int> A=()=>{\nreturn L();};int B=1,\nC=L();public static string Run()=>new T().A()+\",\"+new T().C;","static int L([System.Runtime.CompilerServices.CallerLineNumber]int X=0)=>X;System.Func<int> A=()=>{\n//説明\nreturn L();};int B=1,\n//説明\nC=L();public static string Run()=>new T().A()+\",\"+new T().C;",true},
        {"元になる型へ渡す式の行がずれる","static int L([System.Runtime.CompilerServices.CallerLineNumber]int X=0)=>X;class A(int X){public int Y=>X;}class B(int Z):A(L()+Z){}public static string Run()=>new B(100).Y.ToString();","static int L([System.Runtime.CompilerServices.CallerLineNumber]int X=0)=>X;class A(int X){public int Y=>X;}\n\nclass B(int Z):A(L()+Z){}public static string Run()=>new B(100).Y.ToString();",false},
        {"行を受け取る属性","class M([System.Runtime.CompilerServices.CallerLineNumber]int X=0):System.Attribute{public int Y=>X;}[M]class B{}public static string Run()=>((M)typeof(B).GetCustomAttributes(false)[0]).Y.ToString();","class M([System.Runtime.CompilerServices.CallerLineNumber]int X=0):System.Attribute{public int Y=>X;}\n[M]class B{}public static string Run()=>((M)typeof(B).GetCustomAttributes(false)[0]).Y.ToString();",false},
        {"型の引数を使う中身","class N(int X){public int F()=>X;}public static string Run()=>new N(5).F().ToString();","class N(int X){public int F()=>X+1;}public static string Run()=>new N(5).F().ToString();",true},
        {"field を使い始める","record R{public int A{get{return 0;}set{}}}public static string Run(){var X=new R{A=4};return (X with {}).A.ToString();}","record R{public int A{get{return field;}set{field=value;}}}public static string Run(){var X=new R{A=4};return (X with {}).A.ToString();}",false},
        {"足した型の処理（extension）","public static string Run()=>5.Twice().ToString();}static class E{extension(int A){public int Twice()=>A*2;}","public static string Run()=>5.Twice().ToString();}static class E{extension(int A){public int Twice()=>A*3;}",false},
        {"文字にする処理を消す","record struct R(int X){private bool PrintMembers(System.Text.StringBuilder B){B.Append(\"独自\");return true;}}public static string Run()=>new R(1).ToString();","record struct R(int X){}public static string Run()=>new R(1).ToString();",false},
        {"最初に呼ばれる処理の並び","static string A=\"\";[System.Runtime.CompilerServices.ModuleInitializer]internal static void F()=>A+=1;[System.Runtime.CompilerServices.ModuleInitializer]internal static void G()=>A+=2;public static string Run()=>A;","static string A=\"\";[System.Runtime.CompilerServices.ModuleInitializer]internal static void G()=>A+=2;[System.Runtime.CompilerServices.ModuleInitializer]internal static void F()=>A+=1;public static string Run()=>A;",false},
        {"呼ぶ相手が変わる処理を足す","static string F(object A)=>\"物\";static string G()=>F(1);public static string Run()=>G();","static string F(object A)=>\"物\";static string F(int A)=>\"数\";static string G()=>F(1);public static string Run()=>G();",false},
        {"値の置き場を足す","static int A=1;public static string Run()=>A.ToString();","static int A=1;static int B=2;public static string Run()=>(A+B).ToString();",false},
        {"置き場の初めの値","static int A=1;public static string Run()=>A.ToString();","static int A=2;public static string Run()=>A.ToString();",false},
        {"定数","const int A=1;static string F()=>A.ToString();public static string Run()=>F();","const int A=2;static string F()=>A.ToString();public static string Run()=>F();",false},
        {"引数の既定値","static string F(int A=1)=>A.ToString();public static string Run()=>F();","static string F(int A=2)=>A.ToString();public static string Run()=>F();",false},
        {"属性","[System.Obsolete(\"a\")]static void F(){}public static string Run()=>System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.ObsoleteAttribute>(typeof(T).GetMethod(\"F\",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!)!.Message!;","[System.Obsolete(\"b\")]static void F(){}public static string Run()=>System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.ObsoleteAttribute>(typeof(T).GetMethod(\"F\",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!)!.Message!;",false},
        {"公開の処理を足す","public static string Run()=>typeof(T).GetMethods().Length.ToString();","public static void F(){}public static string Run()=>typeof(T).GetMethods().Length.ToString();",false},
        {"型を足す","public static string Run()=>\"a\";","sealed class N{}public static string Run()=>new N().GetType().Name;",false},
        {"自動の値に替える","static int F{get=>1;}public static string Run()=>F.ToString();","static int F{get;}public static string Run()=>F.ToString();",false},
        {"列挙の値","enum E{A,B}public static string Run()=>((int)E.B).ToString();","enum E{X,A,B}public static string Run()=>((int)E.B).ToString();",false},
    };
    private int Loaded;
    /// <summary>「実行」と同じように、解放しない枠へ読み、何も動かす前に違いを当てる。</summary>
    private string RunWithDelta(GameCompileResult Result){
        Assert.True(Result.Succeeded,string.Join('\n',Result.Diagnostics));
        var Context=new AssemblyLoadContext("版 "+this.Loaded++);
        var Game=Context.LoadFromStream(new MemoryStream(Result.Assembly),new MemoryStream(Result.Symbols));
        if(Result.Delta is { } Delta){System.Reflection.Metadata.MetadataUpdater.ApplyUpdate(Game,Delta.Metadata,Delta.Code,Delta.Symbols);}
        return (string)Game.GetType("T")!.GetMethod("Run")!.Invoke(null,null)!;
    }
    private static Target Create(string Body){
        var References=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(File=>Path.GetFileName(File) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or "System.Collections.dll" or "System.Linq.dll")
            .Select(MetadataReference (File)=>MetadataReference.CreateFromFile(File)).ToImmutableArray();
        var Made=new Target(new("Game",CSharpParseOptions.Default,new(OutputKind.DynamicallyLinkedLibrary,deterministic:true),
            new EmitOptions(debugInformationFormat:DebugInformationFormat.PortablePdb,pdbFilePath:"Game.pdb"),References,[],[],AnalyzerConfigSet.Create(new List<AnalyzerConfig>()),[]));
        Made.SetFiles(["C:/T.cs"],[],_=>Whole(Body));
        return Made;
    }
    private static SourceText Whole(string Body)=>Text("public class T{"+Body+"}");
    [Theory,Trait("Category","Unit"),MemberData(nameof(Edits))]public void Compile_Quick(string Name,string Before,string After,bool Small){
        var Compiler=Create(Before);
        {
            //全体を一度も作っていなければ、全体を作る
            Assert.Null(Compiler.Compile(Quick:true).Delta);
        }
        var First=this.RunWithDelta(Compiler.Compile());
        var Expected=this.RunWithDelta(Create(After).Compile());
        Compiler.SetSource("C:/T.cs",Whole(After));
        for(var Again=0;Again<2;Again++){
            var Made=Compiler.Compile(Quick:true);
            Assert.True(Small==(Made.Delta!=null),Name);
            Assert.Equal(Expected,this.RunWithDelta(Made));
            if(!Small){return;}
        }
        {
            //違いだけの版を作った後も、全体の版は、最初から作ったものと 1 バイトも違わない
            Assert.Equal(Create(After).Compile().Assembly,Compiler.Compile().Assembly);
        }
        {
            //元に戻しても、比べる元が替わっていても、正しい
            Compiler.SetSource("C:/T.cs",Whole(Before));
            Assert.Equal(First,this.RunWithDelta(Compiler.Compile(Quick:true)));
        }
    }
    [Fact,Trait("Category","Unit")]public void Compile_Quick_Lines(){
        const string Before="public static void Run(){Bad(1);}static void Bad(int X){\nthrow new System.Exception(\"だめ\");}";
        var Compiler=Create(Before);
        Compiler.Compile();
        //中身は同じで、行だけがずれる。古い行を見せてはならない
        Compiler.SetSource("C:/T.cs",Whole(Before.Replace("static void Bad","\n\n\nstatic void Bad")));
        var Made=Compiler.Compile(Quick:true);
        Assert.NotNull(Made.Delta);
        var Game=new AssemblyLoadContext("行").LoadFromStream(new MemoryStream(Made.Assembly),new MemoryStream(Made.Symbols));
        System.Reflection.Metadata.MetadataUpdater.ApplyUpdate(Game,Made.Delta.Metadata,Made.Delta.Code,Made.Delta.Symbols);
        var Error=Assert.Throws<Exception>(()=>Game.GetType("T")!.GetMethod("Run")!.Invoke(null,BindingFlags.DoNotWrapExceptions,null,null,null));
        Assert.DoesNotContain("T.cs:line",Error.ToString());
        var Shown=new CSharpGameEngine.EditorPreview.Host.DeltaLines(Game.ManifestModule,Made.Delta.Symbols).Describe(Error);
        Assert.Contains("T.Bad — C:/T.cs:line 5",Shown);
    }
    [Fact,Trait("Category","Unit")]public void Compile_Quick_Symbols(){
        //離れた所の #define が変わると、変わっていない処理の中の呼び出しの有無が変わる
        const string Body="public class T{static string A=\"\";[System.Diagnostics.Conditional(\"LOG\")]static void F()=>A+=1;public static string Run(){F();return A+G();}static int G()=>0;}";
        var Compiler=Create("");
        Compiler.SetSource("C:/T.cs",Text("//#define LOG\n"+Body));
        Assert.Equal("0",this.RunWithDelta(Compiler.Compile()));
        Compiler.SetSource("C:/T.cs",Text("#define LOG\n"+Body.Replace("G()=>0","G()=>5")));
        Assert.Equal("15",this.RunWithDelta(Compiler.Compile(Quick:true)));
        //#define の行は同じで、読まれるかどうかだけが変わる
        Compiler.SetSource("C:/T.cs",Text("#if false\n#define LOG\n#endif\n"+Body));
        Assert.Equal("0",this.RunWithDelta(Compiler.Compile()));
        Compiler.SetSource("C:/T.cs",Text("#if true\n#define LOG\n#endif\n"+Body));
        Assert.Equal("10",this.RunWithDelta(Compiler.Compile(Quick:true)));
    }
    [Fact,Trait("Category","Unit")]public void Compile_Quick_Broken(){
        var Compiler=Create("static int F()=>1;public static string Run()=>F().ToString();");
        Compiler.Compile();
        {
            //中身の誤りは、普通の版と同じように場所つきで返す
            Compiler.SetSource("C:/T.cs",Whole("static int F()=>Missing;public static string Run()=>F().ToString();"));
            var Made=Compiler.Compile(Quick:true);
            Assert.False(Made.Succeeded);
            Assert.Contains(Made.Diagnostics,Item=>Item is {IsError:true,Id:"CS0103",Line:1});
        }
        {
            //離れた所の誤りも、全体を作ったときと同じだけ知らせる
            var Bad=Whole("static int F()=>Missing;public static string Run(){\nint X=\"字\";return F().ToString();}");
            Compiler.SetSource("C:/T.cs",Bad);
            var Made=Compiler.Compile(Quick:true).Diagnostics.Where(Item=>Item.IsError).ToHashSet();
            Assert.Equal(2,Made.Count);
            Assert.Equal(Compiler.Compile().Diagnostics.Where(Item=>Item.IsError).ToHashSet(),Made);
        }
        {
            Compiler.SetSource("C:/T.cs",Whole("static int F()=>7;public static string Run()=>F().ToString();"));
            var Made=Compiler.Compile(Quick:true);
            Assert.NotNull(Made.Delta);
            Assert.Equal("7",this.RunWithDelta(Made));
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
