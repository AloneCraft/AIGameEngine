using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;
using Target=AIGameEngine.Authoring.標準ルール;

namespace AIGameEngine.Authoring.Tests;

public sealed class 標準ルール{
    private const string Game="灯台",Code="規則.cs";

    private static void WithGame(Action<Authoring.GameWorkspace,Action<string,string>> Test){
        var Games=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-lint-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var Root=Directory.CreateDirectory(Path.Combine(Games,Game)).FullName;
            void Put(string Relative,string Text){
                var PathName=Path.Combine(Root,Relative);
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                File.WriteAllText(PathName,Text);
            }
            Put("game.json","""{"template":"Own"}""");
            Test(new(ComponentForms.RepositoryRoot(),Games,null),Put);
        }finally{Directory.Delete(Games,true);}
    }
    /// <summary>直した後の文と、見つけた場所。直した後にもう一度調べて、直せるものが残らないことも確かめる。</summary>
    private static (string Text,(string Rule,int Line)[] Found) Fix(string Text){
        var Fixed=Text;
        (string,int)[] Found=[];
        WithGame((Workspace,Put)=>{
            Put(Code,Text);
            var (Result,Plan)=Target.実行(Workspace,Game);
            Found=[..Result.Violations.Select(Item=>(Item.Rule,Item.Line))];
            Assert.Equal(Found.Length==0,Result.Clean);
            Assert.Equal(Result.Violations.Any(Item=>Item.Fixable),Plan.Changes.Length>0);
            if(Plan.Changes.Length>0){
                Fixed=Assert.Single(Plan.Changes).Text;
                Put(Code,Fixed);
                var (Again,Rest)=Target.実行(Workspace,Game);
                Assert.Empty(Rest.Changes);
                Assert.DoesNotContain(Again.Violations,Item=>Item.Fixable);
            }
        });
        return (Fixed,Found);
    }
    private static void Unchanged(string Text){
        var Result=Fix(Text);
        Assert.Empty(Result.Found);
        Assert.Equal(Text,Result.Text);
    }

    [Fact,Trait("Category","Unit")]public void 空白(){
        {
            //決まりにある余分な空白を詰める
            var (Text,Found)=Fix("""
                class A : IDisposable {
                    int[] F = [ 1 , 2 ];
                    int P { get; set; }
                    public void M ( int a , int b ) {
                        if (a > b) {
                            Do ((int) a + b , c : 1);
                        } else {
                            for (var i = 0; i < 3; i ++) { }
                        }
                        Func<int , int> f = x => x * 2;
                    }
                }

                """);
            Assert.Equal("""
                class A:IDisposable{
                    int[] F=[1,2];
                    int P{get;set;}
                    public void M(int a,int b){
                        if(a>b){
                            Do((int)a+b,c:1);
                        }else{
                            for(var i=0;i<3;i++){}
                        }
                        Func<int,int> f=x=>x*2;
                    }
                }

                """,Text);
            Assert.All(Found,Item=>Assert.Equal("space",Item.Rule));
            Assert.Equal([1,2,3,4,5,6,7,8,10],Found.Select(Item=>Item.Line).Distinct());
        }
        {
            //詰めると意味が変わるか、読めなくなる空白は残す
            Unchanged("""
                class B{
                    List<int> N;int[] R;int? Q;(int,int) T;
                    object M(object o,int a,int b){
                        if(o is {} x&&o is not (1 or 2)){return -a;}
                        var c=a- -b+ +a;
                        return new[]{a} is [1,..] and var e;
                    }
                }

                """);
        }
        {
            //続く空白は一つにする。文字列、埋め込み、コメント、無効な部分の中は触らない
            var Text="class C{\n    int  X;\n    string S=\"a , b\";\n    string T=$\"{ X } , { (X) }\";\n    // a , b  c\n#if NONE\n    int  Y = 1;  \n#endif\n}\n";
            var Result=Fix(Text);
            Assert.Equal(Text.Replace("int  X","int X"),Result.Text);
            Assert.Equal([("space",2)],Result.Found);
        }
        {
            //行の終わりの空白、字下げのタブ、末尾の改行。改行の種類は元のまま
            var Result=Fix("class D{ \r\n\tint X;\t\r\n    // 説明  \r\n    string S=@\"a  \r\n\tb\";\r\n}");
            Assert.Equal("class D{\r\n    int X;\r\n    // 説明\r\n    string S=@\"a  \r\n\tb\";\r\n}\r\n",Result.Text);
            Assert.Equal([("trailing-space",1),("tab",2),("trailing-space",2),("trailing-space",3),("final-newline",6)],Result.Found);
        }
    }

    [Fact,Trait("Category","Unit")]public void 空行(){
        {
            //続く空行、波括弧の内側の端、ファイルの先頭と末尾を詰め、まとまりを分ける 1 行は残す
            var Result=Fix("\n\nclass A{\n\n    int X;\n\n\n    int Y;\n\n    void M(){\n  \n        X=1;\n\n    }\n\n}\n\n\n");
            Assert.Equal("class A{\n    int X;\n\n    int Y;\n\n    void M(){\n        this.X=1;\n    }\n}\n",Result.Text);
            Assert.Equal([1,4,6,11,13,15,17],Result.Found.Where(Item=>Item.Rule=="blank-line").Select(Item=>Item.Line));
        }
        {
            //文字列、コメント、無効な部分の中の空行は触らない。文字の { も波括弧と間違えない
            Unchanged("class A{\n    string S=\"\"\"\n        {\n\n\n        }\n        \"\"\";\n    string T=@\"\n\n\n\";\n    /* a\n\n\n       b */\n    // 終わり {\n\n    int X;\n#if NONE\n\n\n    int Y;\n#endif\n}\n");
        }
    }

    [Fact,Trait("Category","Unit")]public void メンバー(){
        {
            //インスタンスのメンバーだけに付ける
            var Result=Fix("""
                using System;
                partial class A{
                    int X;static int S;int P{get;set;}event Action E;
                    A(int X){this.X=X;P=X;S=X;}
                    int M(int P){
                        Func<int,int> f=X=>X+P;
                        int Local()=>X;
                        N(Unknown.Value);
                        E?.Invoke();
                        var o=new A(1){P=X};
                        var t=new{X,P};
                        if(o is {P:1}&&nameof(X)=="X"){return Local()+f(S)+Later;}
                        return o.X+this.X;
                    }
                    void N(int a){}
                    void N(string a){}
                    static void Q(A a){a.X=1;S=2;Q(a);}
                }

                """);
            Assert.Equal("""
                using System;
                partial class A{
                    int X;static int S;int P{get;set;}event Action E;
                    A(int X){this.X=X;this.P=X;S=X;}
                    int M(int P){
                        Func<int,int> f=X=>X+P;
                        int Local()=>this.X;
                        this.N(Unknown.Value);
                        this.E?.Invoke();
                        var o=new A(1){P=this.X};
                        var t=new{this.X,P};
                        if(o is {P:1}&&nameof(X)=="X"){return Local()+f(S)+Later;}
                        return o.X+this.X;
                    }
                    void N(int a){}
                    void N(string a){}
                    static void Q(A a){a.X=1;S=2;Q(a);}
                }

                """,Result.Text);
            Assert.Equal([4,7,8,9,10,11],Result.Found.Select(Item=>Item.Line));
        }
        {
            //別のファイルに書いたメンバーと、継いだメンバーも見つける
            WithGame((Workspace,Put)=>{
                Put("一.cs","class Base{\n    protected int X;\n}\npartial class A:Base{\n    int Y;\n}\n");
                Put("二.cs","partial class A{\n    int M()=>X+Y;\n}\n");
                var Change=Assert.Single(Target.実行(Workspace,Game).Plan.Changes);
                Assert.Equal("二.cs",Change.Path);
                Assert.Equal("partial class A{\n    int M()=>this.X+this.Y;\n}\n",Change.Text);
            });
        }
    }

    [Fact,Trait("Category","Unit")]public void 変更案(){
        {
            //分岐の通過は試験記録で確認する。構文の誤りは直さない
            var Text="class A{\n    int M(bool b)=>b?1:2;\n    int N(int n)=>n switch{0=>1,_=>2};\n}\n";
            var Result=Fix(Text);
            Assert.Empty(Result.Found);
            Assert.Equal(Text,Result.Text);
            Text="class A{\n    int X = ;\n}\n";
            Result=Fix(Text);
            Assert.Equal([("syntax",2)],Result.Found);
            Assert.Equal(Text,Result.Text);
        }
        {
            //dotnet run --file で動かす道具も読める
            var Result=Fix("// 道具\n#:project ../a.csproj\nvar x = 1;\n");
            Assert.Equal([("space",3)],Result.Found);
            Assert.Equal("// 道具\n#:project ../a.csproj\nvar x=1;\n",Result.Text);
        }
        WithGame((Workspace,Put)=>{
            Put("よい.cs","class G{\n}\n");
            Put("悪い.cs","class  B{\n}\n");
            Put("企画/物語.md","# 物語\n\n\n文  章\n");
            Put("作.g.cs","class  C{\n}\n");
            Put("作った.cs","// <auto-generated/>\nclass  D{\n}\n");
            var (Result,Plan)=Target.実行(Workspace,Game);
            {
                //合わないファイルだけを案にし、生成したコードは飛ばしたと知らせる。調べるだけでは変えない
                Assert.Equal(new[]{"作.g.cs","作った.cs"}.Order(StringComparer.Ordinal),Result.Skipped);
                Assert.Equal(1,Result.Counts["space"]);
                Assert.Equal("悪い.cs",Assert.Single(Plan.Changes).Path);
                Assert.Equal("class  B{\n}\n",Workspace.Read(Game,"悪い.cs").Text);
            }
            var Request=JsonSerializer.SerializeToElement(Plan);
            {
                //ほかの変更と同じ確認で反映できる
                Authoring.GameDevelopment.Edit(Workspace,Game,Request,true);
                Assert.Equal("class B{\n}\n",Workspace.Read(Game,"悪い.cs").Text);
                Assert.Equal("# 物語\n\n\n文  章\n",Workspace.Read(Game,"企画/物語.md").Text);
                Assert.True(Target.実行(Workspace,Game).Result.Clean);
            }
            {
                //作者が先に直していたら、上書きしない
                Assert.Throws<IOException>(()=>Authoring.GameDevelopment.Edit(Workspace,Game,Request,true));
            }
            {
                //多すぎるときは、省いた数を示す
                Put("悪い.cs","class B{\n"+string.Concat(Enumerable.Repeat("    int  X;\n",500))+"}\n");
                var Many=Target.実行(Workspace,Game).Result;
                Assert.Equal(500,Many.Counts["space"]);
                Assert.Equal(500,Many.Violations.Length+Many.Omitted);
                Assert.InRange(Many.Omitted,1,499);
            }
        });
    }

    [Fact,Trait("Category","Unit")]public void 実際のコード(){
        //この製品のソースを直しても、this. を除いた語の並びと構文の誤りの数は変わらない
        var Root=ComponentForms.RepositoryRoot();
        WithGame((Workspace,Put)=>{
            foreach(var File_ in Directory.EnumerateFiles(Path.Combine(Root,"src","Engine","Authoring"),"*.cs").Concat(Directory.EnumerateFiles(Path.Combine(Root,"src","CodeAnalysis"),"*.cs"))){
                //製品のソースはルールに合っていて直す所がないので、this. を除き空白を足した写しを直させる
                Put(Path.Combine(Path.GetFileName(Path.GetDirectoryName(File_))!,Path.GetFileName(File_)),File.ReadAllText(File_).Replace("this.","").Replace("){",") {"));
            }
            static string[] Words(string Text){
                var Tokens=CSharpSyntaxTree.ParseText(Text,new CSharpParseOptions(LanguageVersion.Preview)).GetRoot().DescendantTokens().Select(Token=>Token.Text).ToArray();
                return [..Tokens.Where((Word,At)=>!(Word=="this"&&At+1<Tokens.Length&&Tokens[At+1]=="."||Word=="."&&At>0&&Tokens[At-1]=="this"))];
            }
            var Plan=Target.実行(Workspace,Game).Plan;
            Assert.NotEmpty(Plan.Changes);
            foreach(var Change in Plan.Changes){
                Assert.Equal(Words(Workspace.Read(Game,Change.Path).Text),Words(Change.Text));
            }
        });
    }
}
