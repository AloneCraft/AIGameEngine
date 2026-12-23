using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineHarness.Tests;

public sealed class FeatureHarness{
    private const string Name=SmallRepository.Name;

    [Fact]
    public async Task New(){
        using var Repository=new SmallRepository();
        {
            //作った機能票は読めるが、空欄があるので固定できない
            Assert.Equal(0,(await Repository.Run("new","other.feature")).Code);
            var (Code,Json)=await Repository.Run("freeze","other.feature");
            Assert.Equal(2,Code);
            Assert.Contains("purpose",(string)Json["message"]!);
        }
        {
            //既にある機能票を上書きしない
            Assert.Equal(2,(await Repository.Run("new",Name)).Code);
        }
        {
            //リポジトリの外を指す名前を受け付けない
            Assert.Equal(2,(await Repository.Run("new","../outside")).Code);
        }
    }

    [Fact]
    public async Task Context(){
        using var Repository=new SmallRepository();
        Repository.Save(Repository.Ticket() with{Sources=["src","src/new.cs"],Frozen=["tests/new-spec.txt"]});
        {
            //まだ作っていないファイルは、足りないものとして返す
            var (Code,Json)=await Repository.Run("context",Name);
            Assert.True(Code==0,Json.ToJsonString());
            Assert.Equal(["src/new.cs","tests/new-spec.txt"],Json["result"]!["notCreated"]!.AsArray().Select(Item=>(string)Item!));
            Assert.Equal("src/value.json",(string)Json["result"]!["sources"]![0]!["path"]!);
        }
        {
            //足りないままでは固定しない
            var (Code,Json)=await Repository.Run("freeze",Name);
            Assert.Equal(2,Code);
            Assert.Contains("tests/new-spec.txt",(string)Json["message"]!);
        }
    }

    [Fact]
    public void Validate(){
        using var Repository=new SmallRepository();
        {
            //終了コードしか見ない検査は、何も調べない場合と区別できないので拒む
            var Ticket=Repository.Ticket(SmallRepository.Build(),new("empty",2,"何も調べない",["git","--version"]));
            Assert.Contains("minTests か expect",Assert.Throws<HarnessException>(()=>FeatureFiles.Validate(Ticket,Name)).Message);
        }
        {
            //必要なビルドの名前を間違えたまま、古い成果物で試さない
            var Ticket=Repository.Ticket(SmallRepository.Build(),SmallRepository.Height() with{Needs=["biuld"]});
            Assert.Contains("needs",Assert.Throws<HarnessException>(()=>FeatureFiles.Validate(Ticket,Name)).Message);
        }
        {
            //検査のファイルを壊して合格を装う壊し方を拒む
            var Mutant=SmallRepository.Lower() with{File="tests/spec.txt"};
            Assert.Contains("検査のファイル",Assert.Throws<HarnessException>(()=>FeatureFiles.Validate([Mutant],Repository.Ticket(),["tests/spec.txt"])).Message);
        }
        {
            //リポジトリの外のファイルを対象にしない
            Assert.Throws<HarnessException>(()=>Repository.Paths.Resolve("../secret.txt"));
        }
    }

    [Fact]
    public async Task Freeze(){
        {
            //実装前に不合格になることを確かめて固定する。変え直すには理由が要る
            using var Repository=new SmallRepository();
            Assert.Equal(0,(await Repository.Run("freeze",Name)).Code);
            Assert.Equal(2,(await Repository.Run("freeze",Name)).Code);
            Repository.Write("tests/spec.txt","高さは 2 以上");
            Assert.Equal(0,(await Repository.Run("freeze",Name,"--reason","作者が高さを変えた")).Code);
            var Record=FeatureFiles.Read<FreezeRecord>(Repository.Paths.FreezePath(Name));
            Assert.Equal(["最初の固定","作者が高さを変えた"],Record.History.Select(Item=>Item.Reason));
            Assert.Equal(["tests/spec.txt"],Record.History[1].ChangedFiles);
        }
        {
            //実装前から合格する検査は固定しない
            using var Repository=new SmallRepository();
            Repository.Implement();
            Assert.Equal(1,(await Repository.Run("freeze",Name)).Code);
            Assert.False(File.Exists(Repository.Paths.FreezePath(Name)));
        }
        {
            //測定まで進まない失敗を、不合格の証拠にしない
            using var Repository=new SmallRepository();
            Repository.Save(Repository.Ticket(SmallRepository.Build(),SmallRepository.Height() with{Expect=[new("missing",JsonElement.Parse("3"),"ge")]}));
            Assert.Equal(1,(await Repository.Run("freeze",Name)).Code);
            Assert.False(File.Exists(Repository.Paths.FreezePath(Name)));
        }
        {
            //作者の答えがなければ固定しない
            using var Repository=new SmallRepository();
            Repository.Save(Repository.Ticket() with{NeedsAuthor=[new("最初の高さは")]});
            var (Code,Json)=await Repository.Run("freeze",Name);
            Assert.Equal(2,Code);
            Assert.Contains("最初の高さは",(string)Json["message"]!);
        }
        {
            //既にある機能は、壊した実装を見つけられる場合だけ固定する
            using var Repository=new SmallRepository();
            Repository.Implement();
            Repository.Save([]);
            Assert.Equal(1,(await Repository.Run("freeze",Name,"--existing")).Code);
            Repository.Save([SmallRepository.Lower()]);
            Assert.Equal(0,(await Repository.Run("freeze",Name,"--existing")).Code);
        }
    }

    [Fact]
    public async Task Check(){
        {
            //前の段が不合格なら、後の段は未実行にする
            using var Repository=new SmallRepository();
            Repository.Save(Repository.Ticket(SmallRepository.Build(),SmallRepository.Height(),SmallRepository.Height() with{Id="later",Stage=3}));
            var (Code,Json)=await Repository.Run("check",Name);
            Assert.Equal(1,Code);
            Assert.Equal(["Passed","Failed","NotRun"],States(Json));
            Assert.Equal(["Passed"],States((await Repository.Run("check",Name,"--stage","1")).Json));
        }
        {
            //必要なプログラムがない場合は、合格にも不合格にも数えない
            using var Repository=new SmallRepository();
            Repository.Save(Repository.Ticket(SmallRepository.Build() with{Requires=["no-such-program-for-harness"]},SmallRepository.Height()));
            var (Code,Json)=await Repository.Run("check",Name);
            Assert.Equal(1,Code);
            Assert.Equal(["Blocked","NotRun"],States(Json));
        }
        {
            //固定した検査が変わっていれば行わない
            using var Repository=new SmallRepository();
            Assert.Equal(0,(await Repository.Run("freeze",Name)).Code);
            Repository.Implement();
            Assert.Equal(0,(await Repository.Run("check",Name)).Code);
            Repository.Save(Repository.Ticket(SmallRepository.Build(),SmallRepository.Height() with{Expect=[new("height",JsonElement.Parse("0"),"ge")]}));
            var (Code,Json)=await Repository.Run("check",Name);
            Assert.Equal(1,Code);
            Assert.Equal(["NotRun","NotRun"],States(Json));
            Assert.Contains("feature.json",(string)Json["result"]!["reason"]!);
        }
        {
            //続けて不合格になった回数を数え、3 回目に方法を変えるよう伝える
            using var Repository=new SmallRepository();
            await Repository.Run("check",Name);
            Assert.Null((await Repository.Run("check",Name)).Json["result"]!["checks"]![1]!["advice"]);
            var Third=(await Repository.Run("check",Name)).Json["result"]!["checks"]![1]!;
            Assert.Equal(3,(int)Third["failuresInRow"]!);
            Assert.NotNull(Third["advice"]);
        }
        {
            //終わらない検査を止める
            using var Repository=new SmallRepository();
            Repository.Save(Repository.Ticket(SmallRepository.Build() with{Run=SmallRepository.Wait(),TimeoutSeconds=1},SmallRepository.Height()));
            var (_,Json)=await Repository.Run("check",Name);
            Assert.Contains("1 秒で終わらなかった",(string)Json["result"]!["checks"]![0]!["reason"]!);
        }
        {
            //ビルドのエラーは、重複を除いて場所と理由を返す
            using var Repository=new SmallRepository();
            Repository.Write("src/build.txt","src/A.cs(3,5): error CS0117: 定義がありません [src/A.csproj]\nsrc/A.cs(3,5): error CS0117: 定義がありません [src/A.csproj]\n");
            Repository.Save(Repository.Ticket(SmallRepository.Build() with{Run=SmallRepository.PrintAndFail("src/build.txt")},SmallRepository.Height()));
            var Build=(await Repository.Run("check",Name)).Json["result"]!["checks"]![0]!;
            Assert.Equal("src/A.cs(3,5): error CS0117: 定義がありません",(string)Assert.Single(Build["failures"]!.AsArray())!);
        }
        {
            //試験が 0 件なら、終了コードが 0 でも合格にしない
            using var Repository=new SmallRepository();
            Repository.Write("src/tests.trx",Trx(0,0,""));
            var Tests=new FeatureCheck("tests",2,"試験",SmallRepository.CopyTo("src/tests.trx","{trx}"),30,1);
            Repository.Save(Repository.Ticket(SmallRepository.Build(),Tests));
            Assert.Equal(["Passed","Failed"],States((await Repository.Run("check",Name)).Json));
            Repository.Write("src/tests.trx",Trx(2,1,"3 のはずが 2"));
            var (_,Json)=await Repository.Run("check",Name);
            Assert.Equal("跳ぶ高さ: 3 のはずが 2",(string)Json["result"]!["checks"]![1]!["failures"]![0]!);
            Repository.Write("src/tests.trx",Trx(2,0,""));
            Assert.Equal(["Passed","Passed"],States((await Repository.Run("check",Name)).Json));
        }
    }

    [Fact]
    public async Task Accept(){
        {
            //固定、実装、合格まで通す。壊した実装は複製だけに書き、元のファイルを変えない
            using var Repository=new SmallRepository();
            Assert.Equal(2,(await Repository.Run("accept",Name)).Code);
            Assert.Equal(0,(await Repository.Run("freeze",Name)).Code);
            Assert.Equal(1,(await Repository.Run("accept",Name)).Code);
            Repository.Implement();
            var Before=Repository.Read("src/value.json");
            var (Code,Json)=await Repository.Run("accept",Name);
            Assert.True(Code==0,Json.ToJsonString());
            Assert.True((bool)Json["result"]!["mutants"]![0]!["caught"]!);
            Assert.Equal(Before,Repository.Read("src/value.json"));
            Assert.Equal(Before,File.ReadAllText(Path.Combine(Repository.Paths.CopyDirectory(Name),"repo","src","value.json")));
            Assert.Equal("合格",await State(Repository));
            //合格後に実装を変えたら、合格のままにしない
            Repository.Write("src/value.json","{\"measures\":{\"height\":4,\"speed\":5}}");
            Assert.Equal("合格後に変更あり",await State(Repository));
        }
        {
            //壊した実装を見つけられない検査があれば合格にしない
            using var Repository=new SmallRepository();
            Assert.Equal(0,(await Repository.Run("freeze",Name)).Code);
            Repository.Implement();
            Repository.Save([SmallRepository.Lower() with{Find="\"speed\":5",Replace="\"speed\":9"}]);
            var (Code,Json)=await Repository.Run("accept",Name);
            Assert.Equal(1,Code);
            Assert.False((bool)Json["result"]!["mutants"]![0]!["caught"]!);
            Assert.False(File.Exists(Repository.Paths.AcceptedPath(Name)));
        }
        {
            //途中で止まり、壊れたまま残った複製を、次の実行で直す
            using var Repository=new SmallRepository();
            Assert.Equal(0,(await Repository.Run("freeze",Name)).Code);
            Repository.Implement();
            var Copy=new WorkspaceCopy(Repository.Paths,Name);
            await Copy.Synchronize(CancellationToken.None);
            var Manifest=Path.Combine(Repository.Paths.CopyDirectory(Name),"copied.json");
            var Entries=JsonNode.Parse(File.ReadAllText(Manifest))!.AsObject();
            Entries.Remove("src/value.json");
            File.WriteAllText(Manifest,Entries.ToJsonString());
            File.WriteAllText(Path.Combine(Copy.Root,"src","value.json"),"壊れた内容");
            var (Code,Json)=await Repository.Run("accept",Name);
            Assert.True(Code==0,Json.ToJsonString());
        }
    }

    private static string[] States(JsonObject Json)=>Json["result"]!["checks"]!.AsArray().Select(Item=>(string)Item!["state"]!).ToArray();
    private static async Task<string> State(SmallRepository Repository)=>(string)(await Repository.Run("list")).Json["result"]![0]!["state"]!;
    private static string Trx(int Executed,int Failed,string Message){
        var Result="";
        if(Failed>0){Result="<Results><UnitTestResult testName=\"跳ぶ高さ\" outcome=\"Failed\"><Output><ErrorInfo><Message>"+Message+"</Message></ErrorInfo></Output></UnitTestResult></Results>";}
        return "<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\">"+Result
            +"<ResultSummary><Counters executed=\""+Executed+"\" passed=\""+(Executed-Failed)+"\" failed=\""+Failed+"\" /></ResultSummary></TestRun>";
    }
}
