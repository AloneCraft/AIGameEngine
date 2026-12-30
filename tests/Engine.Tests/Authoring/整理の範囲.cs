using Target=AIGameEngine.Authoring.整理の範囲;

namespace AIGameEngine.Authoring.Tests;

public sealed class 整理の範囲{
    private const string Rules="ルール/成長.cs";
    /// <summary>置き換えの目印に改行を使うので、取り出し方によらず改行をそろえる。</summary>
    private static readonly string Old="""
        class 成長{
            const int 上限=20;
            //合計の経験
            static int 経験(int L){
                return 10*L;
            }
            static int 体力(int L){
                return 30+L;
            }
        }
        """.ReplaceLineEndings("\n");
    /// <summary>経験は一度も呼ばず、体力は呼ぶ試験の記録。</summary>
    private static readonly 通った行 Lines=new([7,8,9],[4,5,6]);

    private static string[] Show(string? Before,string? After,通った行? OldLines,通った行? NewLines){
        static Dictionary<string,T> One<T>(T? Value)where T:class{
            if(Value==null){return [];}
            return new(){[Rules]=Value};
        }
        return [..Target.調べる(One(Before),One(After),One(OldLines),One(NewLines)).Select(Item=>{
            Assert.Equal(Rules,Item.Path);
            return $"{Item.Side} {Item.Line}-{Item.LastLine} {Item.Text}";
        })];
    }

    [Fact,Trait("Category","Unit")]public void 読む(){
        var Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-lines-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            string Report(string Name,params (string File,int Line,int Hits)[] Found){
                var PathName=Path.Combine(Root,Name);
                File.WriteAllText(PathName,"<coverage><packages><package><classes>"+string.Concat(Found.Select(Item=>
                    $"""<class name="A" filename="{Item.File}"><methods><method><lines><line number="{Item.Line}" hits="{Item.Hits}" /></lines></method></methods><lines><line number="{Item.Line}" hits="{Item.Hits}" /></lines></class>"""))+"</classes></package></packages></coverage>");
                return PathName;
            }
            var Inside=Path.Combine(Root,"ルール","成長.cs");
            {
                //どれか一つの記録で通っていれば、通った行。ゲームの外のファイルは入れない
                var Found=Target.読む(Root,[Report("a.xml",(Inside,5,0),(Inside,6,0),(Inside,8,2),("/engine/a.cs",1,1)),Report("b.xml",(Inside,5,3),(Inside,8,0))])!;
                Assert.Equal([Rules],Found.Keys);
                Assert.Equal([5,8],Found[Rules].Hit);
                Assert.Equal([6],Found[Rules].Missed);
            }
            {
                var PathName=Path.Combine(Root,"branches.xml");
                File.WriteAllText(PathName,$"""
                    <class filename="{Inside}"><lines>
                    <line number="5" hits="1" branch="true" condition-coverage="50% (1/2)"/>
                    <line number="6" hits="1" branch="true" condition-coverage="25% (1/4)"/>
                    <line number="7" hits="1" branch="true" condition-coverage="100% (4/4)"/>
                    <line number="8" hits="1" branch="true"/>
                    <line number="9" hits="1" branch="true" condition-coverage="100% (999/1000)"/>
                    </lines></class>
                    """);
                var Partial=Target.読む(Root,[PathName,Report("plain.xml",(Inside,5,1))])!;
                Assert.Equal([7],Partial[Rules].Hit);
                Assert.Equal([5,6,8,9],Partial[Rules].Missed);
                File.WriteAllText(PathName,File.ReadAllText(PathName).Replace("50% (1/2)","100% (2/2)"));
                var Full=Target.読む(Root,[PathName])!;
                var Combined=Target.合わせる([Partial,Partial,Full,Target.読む(Root,[Report("other.xml",(Inside,6,1))])!]);
                Assert.Equal([5,7],Combined[Rules].Hit);
                Assert.Equal([6,8,9],Combined[Rules].Missed);
            }
            {
                //記録がない、またはゲームのファイルが一つもなければ、記録できなかったとする
                Assert.Null(Target.読む(Root,[]));
                Assert.Null(Target.読む(Root,[Report("c.xml",("/engine/a.cs",1,1))]));
            }
        }finally{Directory.Delete(Root,true);}
    }

    [Fact,Trait("Category","Unit")]public void 調べる(){
        {
            //変えた行のうち、通っていないものだけを示す。書き換えは、整理の後の行だけで示す
            Assert.Equal(["after 5-5 return L*10;"],Show(Old,Old.Replace("10*L","L*10").Replace("30+L","L+30"),Lines,Lines));
            Assert.Empty(Show(Old,Old.Replace("30+L","L+30"),Lines,Lines));
            Assert.Empty(Show(Old,Old,Lines,Lines));
        }
        {
            //空白、空行、コメントだけの変更は示さない
            Assert.Empty(Show(Old,Old.Replace("return 10*L;","return   10 * L; //倍").Replace("//合計の経験","//経験"),Lines,Lines));
            Assert.Empty(Show(Old,Old.Replace("    //合計の経験\n","\n\n    //合計の\n    //経験\n"),Lines,new([9,10,11],[6,7,8])));
        }
        {
            //続く行は一つにまとめ、括弧だけの行は数えない
            var After=Old.Replace("        return 10*L;\n","        var A=10;\n        A*=L;\n        if(A>0){\n            return A;\n        }\n        return 0;\n");
            Assert.Equal(["after 5-8 var A=10;","after 10-10 return 0;"],Show(Old,After,Lines,new([12,13,14],[4,5,6,7,8,9,10,11])));
        }
        {
            //消しただけの行は、整理の前の記録で調べる
            Assert.Equal(["before 4-5 static int 経験(int L){"],Show(Old,Old.Replace("    static int 経験(int L){\n        return 10*L;\n    }\n",""),Lines,new([4,5,6],[])));
            Assert.Empty(Show(Old,Old.Replace("    static int 体力(int L){\n        return 30+L;\n    }\n",""),Lines,new([],[4,5,6])));
        }
        {
            //通っていない行を、通る行に置き換えた。前の動きは確かめていないので、消した行として示す
            Assert.Equal(["before 5-5 return 10*L;"],Show(Old,Old.Replace("10*L","L*10"),Lines,new([4,5,6,7,8,9],[])));
        }
        {
            //試験のビルドに入っていないファイルは、動く行だけを示す
            Assert.Equal(["after 5-5 return L*10;"],Show(Old,Old.Replace("10*L","L*10").Replace("class 成長","class 育ち"),null,null));
            Assert.Equal(["after 5-5 return 10*L;","after 8-8 return 30+L;"],Show(null,Old.Replace("    const int 上限=20;","    int 値;"),null,null));
            Assert.Equal(["after 1-1 class A{int B()=>1;}"],Show(null,"class A{int B()=>1;}\n",null,null));
            Assert.Equal(["before 5-5 return 10*L;","before 8-8 return 30+L;"],Show(Old.Replace("    const int 上限=20;","    int 値;"),null,null,null));
        }
        {
            //同じ行が何度も出ても、離れた変更を取り違えない
            var Many=string.Concat(Enumerable.Range(0,40).Select(At=>$"class C{At}{{\n    int A(){{\n        return 0;\n    }}\n}}\n"));
            var Changed=Many.Split('\n');
            Changed[2]="        return 1;";
            Changed[197]="        return 2;";
            Assert.Equal(["after 3-3 return 1;","after 198-198 return 2;"],Show(Many,string.Join('\n',Changed),null,null));
        }
    }

    [Fact,Trait("Category","Unit")]public async Task 比べる(){
        const string Game="灯台",Code=Rules;
        var Games=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-lines-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            void Put(string Relative,string Text){
                var PathName=Path.Combine(Games,Game,Relative);
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                File.WriteAllText(PathName,Text);
            }
            foreach(var Project in new[]{"試験","追試"}){Put($"{Project}/{Project}.csproj","""<Project><PackageReference Include="Microsoft.NET.Test.Sdk" /></Project>""");}
            Put("game.json","""{"template":"Own"}""");
            Put("試験/進行.cs","class B{int C()=>1;}");
            Put(Code,Old);
            var Workspace=new Authoring.GameWorkspace(ComponentForms.RepositoryRoot(),Games,null);
            //二つの試験のプロジェクトは、別の行を通る
            動かし方 Tools(通った行? First,通った行? Second)=>new(_=>throw new InvalidOperationException(),Project=>{
                var Found=First;
                if(Project.StartsWith("追試",StringComparison.Ordinal)){Found=Second;}
                Dictionary<string,通った行>? Map=null;
                if(Found!=null){Map=new(){[Code]=Found};}
                return Task.FromResult(new 試験結果(["進む\tPassed"],null,Map));
            },_=>throw new InvalidOperationException());
            var (Partial,Rest)=(new 通った行([7,8,9],[4,5,6]),new 通った行([],[4,5,6,7,8,9]));
            Assert.True((await Authoring.整理の確認.始める(Workspace,Game,new("none"),Tools(Partial,Rest))).Ready);
            Put(Code,Old.Replace("10*L","L*10").Replace("30+L","L+30"));
            {
                //同じ結果でも、通っていない行を知らせる。試験の結果が同じかどうかは変えない
                var Result=await Authoring.整理の確認.比べる(Workspace,Game,Tools(Partial,Rest));
                Assert.True(Result.Same);
                Assert.True(Result.Coverage.Measured);
                Assert.Equal((Code,5),(Assert.Single(Result.Coverage.Untested).Path,Result.Coverage.Untested[0].Line));
            }
            {
                //どれか一つの試験が通っていれば、後の行は示さない。残るのは、整理の前に通っていなかった行だけ
                var Result=await Authoring.整理の確認.比べる(Workspace,Game,Tools(Partial,new([4,5,6],[7,8,9])));
                Assert.Equal(("before",5),(Assert.Single(Result.Coverage.Untested).Side,Result.Coverage.Untested[0].Line));
            }
            {
                //一つでも記録できない試験があれば、通っていないとは言えない
                var Result=await Authoring.整理の確認.比べる(Workspace,Game,Tools(Partial,null));
                Assert.False(Result.Coverage.Measured);
                Assert.Empty(Result.Coverage.Untested);
            }
            {
                //試験の側の行は示さない
                Put("試験/進行.cs","class B{int C()=>2;}");
                Assert.Single((await Authoring.整理の確認.比べる(Workspace,Game,Tools(Partial,Rest))).Coverage.Untested);
            }
            {
                //多いときは、省いた数を示す
                Put("ルール/多い.cs",string.Concat(Enumerable.Range(0,300).Select(At=>$"class C{At}{{\n    int A()=>{At};\n}}\n")));
                var Result=(await Authoring.整理の確認.比べる(Workspace,Game,Tools(Partial,Rest))).Coverage;
                Assert.Equal(301,Result.Untested.Length+Result.Omitted);
                Assert.InRange(Result.Omitted,1,300);
            }
            {
                //整理の前に記録できていなければ、後だけでは判断しない
                Assert.True((await Authoring.整理の確認.始める(Workspace,Game,new("none"),Tools(null,null))).Ready);
                Put(Code,Old);
                Assert.False((await Authoring.整理の確認.比べる(Workspace,Game,Tools(Partial,Rest))).Coverage.Measured);
            }
            {
                //読めない記録（前の版の形など）は、取り直すように止まる
                Put(".cge/refactor/before.json","{}");
                await Assert.ThrowsAsync<InvalidOperationException>(()=>Authoring.整理の確認.比べる(Workspace,Game,Tools(Partial,Rest)));
            }
        }finally{Directory.Delete(Games,true);}
    }
}
