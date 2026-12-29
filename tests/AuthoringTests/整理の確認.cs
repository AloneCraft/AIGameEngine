using System.Text.Json;
using System.Text.Json.Nodes;
using Target=AIGameEngine.Authoring.整理の確認;

namespace AIGameEngine.Authoring.Tests;

public sealed class 整理の確認{
    private const string Game="灯台",Test="試験/試験.csproj",Case="試験/進行.cs",Code="ルール/進行.cs";
    private const string TestProject="""<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" /></ItemGroup></Project>""";
    private static readonly 試遊条件 Scenario=new(8,"",[new("frames",JsonSerializer.SerializeToElement(8))]);

    /// <summary>動かした結果を手で決める。呼ばれた順に、記録と画像を一つずつ使い、最後のものを使い続ける。</summary>
    private sealed class Fake{
        public BuildResult Built=new(0,"");
        public string[] Cases=["進む\tPassed","戻る\tPassed"];
        public string? Failure;
        public bool PlayPassed=true;
        public List<(string Report,string Image)> Plays=[("""{"frames":8}""","絵")];
        public List<string> Called=[];
        public Action? DuringTest;
        public 動かし方 Tools=>new(
            Name=>{this.Called.Add("build "+Name);return Task.FromResult(this.Built);},
            Project=>{this.Called.Add("test "+Project);this.DuringTest?.Invoke();return Task.FromResult(new 試験結果(this.Cases,this.Failure));},
            _=>{
                this.Called.Add("play");
                var Now=this.Plays[0];
                if(this.Plays.Count>1){this.Plays.RemoveAt(0);}
                return Task.FromResult(new 試遊結果(this.PlayPassed,JsonNode.Parse(Now.Report)!,Now.Image));
            });
    }
    private static async Task WithGame(Func<Authoring.GameWorkspace,Action<string,string?>,Task> Run){
        var Games=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-refactor-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var Root=Directory.CreateDirectory(Path.Combine(Games,Game)).FullName;
            void Put(string Relative,string? Text){
                var PathName=Path.Combine(Root,Relative);
                if(Text==null){File.Delete(PathName);return;}
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                File.WriteAllText(PathName,Text);
            }
            Put("game.json","""{"template":"Own"}""");
            Put(Game+".csproj","<Project/>");
            Put(Code,"class A{}");
            Put(Test,TestProject);
            Put(Case,"class B{}");
            await Run(new(ComponentForms.RepositoryRoot(),Games,null),Put);
        }finally{Directory.Delete(Games,true);}
    }

    [Fact,Trait("Category","Unit")]public Task 始める()=>WithGame(async(Workspace,Put)=>{
        {
            //試験だけを動かし、比べないものを知らせる
            Put("検査/検査.csproj","<Project/>");
            var Fake=new Fake();
            var Start=await Target.始める(Workspace,Game,new("none"),Fake.Tools);
            Assert.True(Start.Ready);
            Assert.Equal(["test "+Test],Fake.Called);
            Assert.Equal((2,0),(Start.Tests,Start.Scenarios));
            Assert.Equal(3,Start.Unverified.Length);
            Assert.Contains(Start.Unverified,Item=>Item.Contains("検査/検査.csproj"));
            Put("検査/検査.csproj",null);
        }
        {
            //始める前から落ちているもの、動かせないものがあれば、前の記録も消して始めない
            foreach(var Bad in new[]{
                new Fake{Cases=["進む\tFailed"]},new Fake{Cases=["進む\tPassed","戻る\tFailed"]},new Fake{Failure="CS0103"},new Fake{Cases=[]},new Fake{Built=new(1,"error")},new Fake{PlayPassed=false}}){
                Assert.True((await Target.始める(Workspace,Game,new("none"),new Fake().Tools)).Ready);
                var Start=await Target.始める(Workspace,Game,new("Browser",[Scenario]),Bad.Tools);
                Assert.False(Start.Ready);
                Assert.NotEmpty(Start.Problems);
                await Assert.ThrowsAsync<InvalidOperationException>(()=>Target.比べる(Workspace,Game,new Fake().Tools));
            }
        }
        {
            //飛ばした試験があるだけなら始められる
            Assert.True((await Target.始める(Workspace,Game,new("none"),new Fake{Cases=["進む\tPassed","遅い\tNotExecuted"]}.Tools)).Ready);
        }
        {
            //記録を取る間にソースが変わったら、どの版の記録か分からないので始めない
            var Start=await Target.始める(Workspace,Game,new("none"),new Fake{DuringTest=()=>Put(Code,"class A{int X;}")}.Tools);
            Assert.False(Start.Ready);
        }
        {
            //比べるものが一つもなければ始めない
            Put(Test,null);
            var Start=await Target.始める(Workspace,Game,new("none"),new Fake().Tools);
            Assert.False(Start.Ready);
            await Assert.ThrowsAsync<ArgumentException>(()=>Target.始める(Workspace,Game,new("Mac"),new Fake().Tools));
        }
    });

    [Fact,Trait("Category","Unit")]public Task 試験()=>WithGame(async(Workspace,Put)=>{
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Target.比べる(Workspace,Game,new Fake().Tools));
        await Target.始める(Workspace,Game,new("none"),new Fake().Tools);
        {
            //整理しても結果が同じ。順番の違いは数えない
            Put(Code,"class A{int X;}");
            Put("ルール/新しい.cs","class C{}");
            var Result=await Target.比べる(Workspace,Game,new Fake{Cases=["戻る\tPassed","進む\tPassed"]}.Tools);
            Assert.True(Result.Same);
            Assert.Empty(Result.Differences);
            Assert.Equal(new[]{"ルール/新しい.cs",Code}.Order(StringComparer.Ordinal),Result.ChangedSources);
            Assert.Equal(2,Result.Unverified.Length);
        }
        {
            //落ちた試験と、消えた試験
            var Result=await Target.比べる(Workspace,Game,new Fake{Cases=["進む\tFailed"]}.Tools);
            Assert.False(Result.Same);
            Assert.All(Result.Differences,Item=>Assert.Equal(("tests",Test),(Item.Stage,Item.Target[..Test.Length])));
            Assert.Equal([("Passed",(string?)"Failed"),("Passed",null)],Result.Differences.Select(Item=>(Item.Before!,Item.After)));
        }
        {
            //試験が動かない
            var Result=await Target.比べる(Workspace,Game,new Fake{Cases=[],Failure="CS0103: 名前がない"}.Tools);
            Assert.False(Result.Same);
            Assert.Contains("CS0103",Assert.Single(Result.Differences).Message);
        }
        {
            //試験の側を直した場合は、結果が合格でも同じとは言わない。足した場合と消した場合も同じ
            Put(Case,"class B{int X;}");
            Assert.Equal([("test-files",Case)],(await Target.比べる(Workspace,Game,new Fake().Tools)).Differences.Select(Item=>(Item.Stage,Item.Target)));
            Put(Case,null);
            Assert.Equal([("test-files",Case)],(await Target.比べる(Workspace,Game,new Fake().Tools)).Differences.Select(Item=>(Item.Stage,Item.Target)));
            Put(Case,"class B{}");
            Put("試験/追加.cs","class D{}");
            Assert.Equal([("test-files","試験/追加.cs")],(await Target.比べる(Workspace,Game,new Fake().Tools)).Differences.Select(Item=>(Item.Stage,Item.Target)));
            Put("試験/追加.cs",null);
            //ビルドの途中のファイルは数えない
            Put("試験/obj/a.cs","");
            Assert.True((await Target.比べる(Workspace,Game,new Fake().Tools)).Same);
        }
        {
            //比べる間にソースが変わったら、結果を使わない
            await Assert.ThrowsAsync<IOException>(()=>Target.比べる(Workspace,Game,new Fake{DuringTest=()=>Put(Code,"class A{int Z;}")}.Tools));
        }
    });

    [Fact,Trait("Category","Unit")]public Task ビルド()=>WithGame(async(Workspace,Put)=>{
        BuildResult Warn(params string[] Lines)=>new(0,string.Join('\n',Lines.Select(Line=>Path.Combine(Workspace.GameDirectory(Game),"ルール","進行.cs")+Line)));
        var Known="(3,5): warning CS0169: フィールド A.X は使われていません";
        var Start=await Target.始める(Workspace,Game,new("Browser"),new Fake{Built=Warn(Known)}.Tools);
        Assert.True(Start.Ready);
        {
            //同じ種類の警告は、場所と名前が変わっても増えなければ違いにしない。減るのもよい
            Assert.True((await Target.比べる(Workspace,Game,new Fake{Built=Warn("(9,1): warning CS0169: フィールド A.Y は使われていません")}.Tools)).Same);
            Assert.True((await Target.比べる(Workspace,Game,new Fake().Tools)).Same);
            //同じ警告を 2 回書き出しても 1 件
            Assert.True((await Target.比べる(Workspace,Game,new Fake{Built=Warn(Known,Known)}.Tools)).Same);
        }
        {
            //警告が増えた
            var Result=await Target.比べる(Workspace,Game,new Fake{Built=Warn(Known,"(4,5): warning CS0168: 変数 x は使われていません")}.Tools);
            Assert.Equal([("build","CS0168")],Result.Differences.Select(Item=>(Item.Stage,Item.Target)));
        }
        {
            //ゲームの外（エンジン）の警告は数えない
            Assert.True((await Target.比べる(Workspace,Game,new Fake{Built=new(0,"/engine/a.cs(1,1): warning CS9999: x")}.Tools)).Same);
        }
        {
            //ビルドが通らなければ、その後は動かさない
            var Fake=new Fake{Built=new(1,Warn("(1,1): error CS1002: ; が必要です").Output)};
            var Result=await Target.比べる(Workspace,Game,Fake.Tools);
            Assert.False(Result.Same);
            Assert.Contains("CS1002",Assert.Single(Result.Differences).Message);
            Assert.Equal(["build Browser"],Fake.Called);
        }
    });

    [Fact,Trait("Category","Unit")]public Task 試遊()=>WithGame(async(Workspace,Put)=>{
        static string Report(string Position,int Time,string More="")=>$$"""{"frames":8,"focus":["{{Position}}","2"],"timing":{"ms":{{Time}}}{{More}}}""";
        async Task Start(params (string,string)[] Plays)=>Assert.True((await Target.始める(Workspace,Game,new("none",[Scenario]),new Fake{Plays=[..Plays]}.Tools)).Ready);
        Task<RefactorResult> Compare(params (string,string)[] Plays)=>Target.比べる(Workspace,Game,new Fake{Plays=[..Plays]}.Tools);
        await Start((Report("1",10),"絵"),(Report("1",11),"絵"));
        {
            //毎回変わる項目は比べず、比べなかったことを知らせる
            var Result=await Compare((Report("1",90),"絵"),(Report("1",91),"絵"));
            Assert.True(Result.Same);
            Assert.Equal(1,Result.Scenarios);
            Assert.Equal("timing.ms",Assert.Single(Result.Unstable)[^9..]);
        }
        {
            //位置、画像、増えた項目、消えた項目の違いを見つける
            var Moved=Assert.Single((await Compare((Report("3",10),"絵"))).Differences);
            Assert.Equal(("playtest","\"1\"","\"3\""),(Moved.Stage,Moved.Before,Moved.After));
            Assert.EndsWith("focus.0",Moved.Target);
            Assert.EndsWith("image",Assert.Single((await Compare((Report("1",10),"違う絵"))).Differences).Target);
            Assert.EndsWith("deaths",Assert.Single((await Compare((Report("1",10,",\"deaths\":1"),"絵"))).Differences).Target);
            Assert.EndsWith("frames",Assert.Single((await Compare((Report("1",10).Replace("\"frames\":8,",""),"絵"))).Differences).Target);
        }
        {
            //整理の後に毎回変わるようになった項目も、違いとして示す
            var Result=await Compare((Report("1",10),"絵"),(Report("4",10),"絵"));
            Assert.False(Result.Same);
            Assert.EndsWith("focus.0",Assert.Single(Result.Differences).Target);
        }
        {
            //決めた条件に合わなくなった
            var Result=await Target.比べる(Workspace,Game,new Fake{PlayPassed=false,Plays=[(Report("1",10),"絵")]}.Tools);
            Assert.False(Result.Same);
        }
        {
            //画像が毎回変わるゲームでは、画像を比べない
            await Start((Report("1",10),"絵"),(Report("1",10),"揺れた絵"));
            Assert.True((await Compare((Report("1",10),"別の絵"))).Same);
        }
        {
            //違いが多いときは、省いた数を示す
            var Many="{"+string.Join(',',Enumerable.Range(0,300).Select(At=>$"\"v{At}\":0"))+"}";
            await Start((Many,"絵"));
            var Result=await Compare((Many.Replace(":0",":1"),"絵"));
            Assert.Equal(300,Result.Differences.Length+Result.Omitted);
            Assert.InRange(Result.Omitted,1,299);
        }
    });
}
