using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineHarness.Tests;

public sealed class TrialHarness{
    private const string Skill="# 手順\n1. 調べる。\n2. 記録を取る。\n3. 直す。\n";

    /// <summary>src/value.json の高さを 3 以上にする依頼。手順は「記録を取る」。</summary>
    private sealed class Sample:IDisposable{
        internal readonly SmallRepository Repository=new();
        internal readonly string Work=Path.Combine(Path.GetTempPath(),"aige-trial-tests",Guid.NewGuid().ToString("N"));
        internal Sample(){
            this.Repository.Write("SKILL.md",Skill);
            this.Repository.Write("docs/plan.md","比べる計画");
            this.Repository.Write("src/other.txt","ほか");
            this.Repository.Write("trials/settings.json","""
                {"runs":2,"hide":["trials","docs/plan.md"],"procedures":[
                {"id":"record","covers":"整理で動きを変える","requests":["raise"],"remove":[{"file":"SKILL.md","find":"2. 記録を取る。\n","replace":""}]}]}
                """);
            this.Define();
            this.Repository.Write("trials/raise/start/value.json","{\"measures\":{\"height\":2,\"speed\":5}}");
            this.Repository.Write("trials/raise/grading/limit.txt","3");
            this.Samples(("right",[],"\"height\":4","src/value.json"),("low",["height"],"\"height\":1","src/value.json"),("slow",["speed"],"\"height\":3,\"speed\":1,\"was\":0","src/value.json"));
        }
        internal void Define(string Allowed="src/value.json")=>this.Repository.Write("trials/raise/trial.json",new JsonObject{
            ["id"]="raise",["purpose"]="頼んだとおりに変えられるか",["request"]=new JsonArray("高さを 3 以上にして。","ほかは変えない。"),
            ["start"]=JsonNode.Parse("""{"files":[{"file":"src/value.json","from":"start/value.json"}],"edits":[{"file":"src/other.txt","find":"ほか","replace":"ほかの物"}]}"""),
            ["allowed"]=new JsonArray(Allowed,"notes/"),
            ["grading"]=JsonNode.Parse("""[{"file":"hidden/limit.txt","from":"grading/limit.txt"}]"""),
            ["checks"]=new JsonArray(Check("height",3),Check("speed",5))
        }.ToJsonString());
        private static JsonObject Check(string Name,int Least)=>new(){
            ["id"]=Name,["stage"]=2,["purpose"]=Name,["run"]=new JsonArray([..SmallRepository.CopyTo("src/value.json","{measure}").Select(Part=>JsonValue.Create(Part))]),
            ["expect"]=JsonNode.Parse($$"""[{"measure":"{{Name}}","value":{{Least}},"op":"ge"}]""")
        };
        /// <summary>見本は、高さの所だけを書き換える。Fails が空なら正解。</summary>
        internal void Samples(params (string Id,string[] Fails,string Height,string File)[] Items)=>this.Repository.Write("trials/raise/samples.json",new JsonArray([..Items.Select(Item=>new JsonObject{
            ["id"]=Item.Id,["note"]=Item.Id,["fails"]=new JsonArray([..Item.Fails.Select(Name=>JsonValue.Create(Name))]),
            ["change"]=new JsonObject{["files"]=new JsonArray(),["edits"]=new JsonArray(Edit(Item))}
        })]).ToJsonString());
        private static JsonObject Edit((string Id,string[] Fails,string Height,string File) Item){
            if(Item.File!="src/value.json"){return new(){["file"]=Item.File,["find"]="ほかの物",["replace"]=Item.Height};}
            if(Item.Id=="slow"){return new(){["file"]=Item.File,["find"]="\"height\":2,\"speed\":5",["replace"]="\"height\":3,\"speed\":1"};}
            return new(){["file"]=Item.File,["find"]="\"height\":2",["replace"]=Item.Height};
        }
        internal async Task<(string Id,string Copy)> Start(string Ai="甲"){
            var (Code,Json)=await this.Repository.Run("trial","start","raise","record","--ai",Ai,"--work",this.Work);
            Assert.True(Code==0,Json.ToJsonString());
            return ((string)Json["result"]!["id"]!,(string)Json["result"]!["work"]!);
        }
        internal static bool With(string Copy)=>File.ReadAllText(Path.Combine(Copy,"SKILL.md"))==Skill;
        /// <summary>渡された複製で高さを変え、採点と作者の記録まで済ませる。</summary>
        internal async Task<bool> Run(Func<bool,int> Height,Func<bool,int?> Fixes,string Ai="甲"){
            var (Id,Copy)=await this.Start(Ai);
            var With=Sample.With(Copy);
            File.WriteAllText(Path.Combine(Copy,"src/value.json"),$$$"""{"measures":{"height":{{{Height(With)}}},"speed":5}}""");
            Assert.Equal(0,(await this.Repository.Run("trial","finish",Id)).Code);
            if(Fixes(With) is { } Count){Assert.Equal(0,(await this.Repository.Run("trial","note",Id,"--fixes",Count.ToString())).Code);}
            return With;
        }
        internal async Task<JsonNode> Report(){
            var (Code,Json)=await this.Repository.Run("trial","report","record");
            Assert.True(Code==0,Json.ToJsonString());
            return Json["result"]!;
        }
        internal JsonObject Record(string Id)=>JsonNode.Parse(this.Repository.Read($"trials/records/raise/{Id}.json"))!.AsObject();
        public void Dispose(){
            this.Repository.Dispose();
            if(!Directory.Exists(this.Work)){return;}
            foreach(var Item in Directory.EnumerateFiles(this.Work,"*",SearchOption.AllDirectories)){File.SetAttributes(Item,FileAttributes.Normal);}
            Directory.Delete(this.Work,true);
        }
    }

    [Fact]public async Task List(){
        {
            //依頼と手順を並べる
            using var Sample=new Sample();
            var (Code,Json)=await Sample.Repository.Run("trial","list");
            Assert.True(Code==0,Json.ToJsonString());
            Assert.Equal("raise",(string)Json["result"]!["requests"]![0]!["id"]!);
            Assert.Equal("record",(string)Json["result"]!["procedures"]![0]!["id"]!);
        }
        {
            //手順の文章が変わって、外す場所が決まらないときは知らせる
            foreach(var Text in new[]{Skill.Replace("記録を取る","記録する"),Skill+Skill}){
                using var Sample=new Sample();
                Sample.Repository.Write("SKILL.md",Text);
                var (Code,Json)=await Sample.Repository.Run("trial","list");
                Assert.Equal(2,Code);
                Assert.Contains("SKILL.md",(string)Json["message"]!);
            }
        }
        {
            //終了コードしか見ない検査、id の重なり、ない依頼、リポジトリの外を拒む
            foreach(var (File,Find,Replace) in new[]{
                ("trials/raise/trial.json","\"id\":\"speed\"","\"id\":\"height\""),("trials/raise/trial.json","\"id\":\"speed\"","\"id\":\"scope\""),
                ("trials/raise/trial.json","\"expect\"","\"requires\":[\"git\"],\"needs\""),
                ("trials/raise/trial.json","hidden/limit.txt","../limit.txt"),("trials/settings.json","[\"raise\"]","[\"lower\"]"),("trials/settings.json","\"runs\":2","\"runs\":0")}){
                using var Sample=new Sample();
                var Text=Sample.Repository.Read(File);
                Assert.Contains(Find,Text);
                Sample.Repository.Write(File,Text.Replace(Find,Replace));
                Assert.Equal(2,(await Sample.Repository.Run("trial","list")).Code);
            }
        }
        {
            //このリポジトリにある本物の定義を読める
            var Real=EngineHarness.Repository.Find(AppContext.BaseDirectory).Root;
            using var Output=new StringWriter();
            Assert.True(await Program.Run(["trial","list","--engine",Real],Output,CancellationToken.None)==0,Output.ToString());
            Assert.True(JsonNode.Parse(Output.ToString())!["result"]!["requests"]!.AsArray().Count>=4);
        }
    }

    [Fact]public async Task Start(){
        using var Sample=new Sample();
        var Before=await Tree(Sample.Repository.Root);
        var (Code,Json)=await Sample.Repository.Run("trial","start","raise","record","--ai","甲","--work",Sample.Work);
        Assert.True(Code==0,Json.ToJsonString());
        var Copy=(string)Json["result"]!["work"]!;
        {
            //始めの状態にそろえ、採点、正解、隠すと決めた文書は入れない
            Assert.StartsWith(Sample.Work,Copy);
            Assert.Contains("\"height\":2",File.ReadAllText(Path.Combine(Copy,"src/value.json")));
            Assert.Equal("ほかの物",File.ReadAllText(Path.Combine(Copy,"src/other.txt")));
            Assert.False(Directory.Exists(Path.Combine(Copy,"trials")));
            Assert.False(Directory.Exists(Path.Combine(Copy,"hidden")));
            Assert.False(File.Exists(Path.Combine(Copy,"docs/plan.md")));
        }
        {
            //履歴は、渡した状態の 1 件だけ。変更はまだない
            Assert.Single((await Git(Copy,"log","--format=%h")).Split('\n',StringSplitOptions.RemoveEmptyEntries));
            Assert.Equal("",await Git(Copy,"status","--porcelain"));
        }
        {
            //頼む文だけを示し、ありとなしのどちらかは示さない。場所の名前からも分からない
            Assert.Equal("高さを 3 以上にして。\nほかは変えない。\n",File.ReadAllText((string)Json["result"]!["request"]!));
            Assert.DoesNotContain("with",Json.ToJsonString());
            Assert.DoesNotContain("record",Copy[Sample.Work.Length..]);
        }
        {
            //作業ツリーは変えない
            Assert.Equal(Before,await Tree(Sample.Repository.Root));
        }
        {
            //ありとなしが、同じ数ずつになる
            var Conditions=new List<bool>{Tests.TrialHarness.Sample.With(Copy)};
            for(var Time=0;Time<5;Time++){Conditions.Add(Tests.TrialHarness.Sample.With((await Sample.Start()).Copy));}
            for(var At=0;At<6;At+=2){Assert.NotEqual(Conditions[At],Conditions[At+1]);}
            //別の AI は、別に数える。前の AI がありに偏っていても、影響しない
            foreach(var Item in Directory.EnumerateFiles(Path.Combine(Sample.Repository.Root,".artifacts/trials"),"run.json",SearchOption.AllDirectories)){
                var Run=JsonNode.Parse(File.ReadAllText(Item))!;
                Run["with"]=true;
                File.WriteAllText(Item,Run.ToJsonString());
            }
            Assert.NotEqual(Tests.TrialHarness.Sample.With((await Sample.Start("乙")).Copy),Tests.TrialHarness.Sample.With((await Sample.Start("乙")).Copy));
        }
        {
            //なしの複製では、手順だけが消える
            var Text=new HashSet<string>();
            for(var Time=0;Time<2;Time++){Text.Add(File.ReadAllText(Path.Combine((await Sample.Start("丙")).Copy,"SKILL.md")));}
            Assert.Equal([Skill,Skill.Replace("2. 記録を取る。\n","")],Text.OrderByDescending(Item=>Item.Length));
        }
        {
            //AI の名前がない、リポジトリの中に作る、関係のない依頼は、始めない
            Assert.Equal(2,(await Sample.Repository.Run("trial","start","raise","record","--work",Sample.Work)).Code);
            Assert.Equal(2,(await Sample.Repository.Run("trial","start","raise","record","--ai","甲","--work",Path.Combine(Sample.Repository.Root,"work"))).Code);
            Assert.Equal(2,(await Sample.Repository.Run("trial","start","lower","record","--ai","甲","--work",Sample.Work)).Code);
        }
    }

    [Fact]public async Task Finish(){
        using var Sample=new Sample();
        {
            //合格。変えたファイルを残し、複製は片付ける
            var (Id,Copy)=await Sample.Start();
            File.WriteAllText(Path.Combine(Copy,"src/value.json"),"{\"measures\":{\"height\":3,\"speed\":5}}");
            Directory.CreateDirectory(Path.Combine(Copy,"notes/obj"));
            File.WriteAllText(Path.Combine(Copy,"notes/memo.md"),"覚え書き");
            File.WriteAllText(Path.Combine(Copy,"notes/obj/built.txt"),"生成物");
            await Git(Copy,"add","-A");
            await Git(Copy,"-c","user.name=a","-c","user.email=a@example.invalid","commit","-qm","直した");
            var Kept=Path.Combine(Sample.Work,"kept");
            CopyTree(Copy,Kept);
            var (Code,Json)=await Sample.Repository.Run("trial","finish",Id);
            Assert.True(Code==0,Json.ToJsonString());
            Assert.True((bool)Json["result"]!["passed"]!);
            Assert.DoesNotContain("\"with\"",Json.ToJsonString());
            var Record=Sample.Record(Id);
            Assert.Equal(["notes/memo.md","src/value.json"],Record["changed"]!.AsArray().Select(Item=>(string)Item!));
            Assert.Equal(["height","speed","scope"],Record["checks"]!.AsArray().Select(Item=>(string)Item!["id"]!));
            Assert.Equal("覚え書き",File.ReadAllText(Path.Combine((string)Json["result"]!["evidence"]!,"changed/notes/memo.md")));
            Assert.False(Directory.Exists(Copy));
            //複製が残っていても、同じ試しをもう一度採点しない
            CopyTree(Kept,Copy);
            File.WriteAllText(Path.Combine(Copy,"src/value.json"),"{\"measures\":{\"height\":1,\"speed\":5}}");
            Assert.Equal(2,(await Sample.Repository.Run("trial","finish",Id)).Code);
            Assert.True((bool)Sample.Record(Id)["passed"]!);
        }
        {
            //一つ落ちても、残りの検査を行う。範囲の外の変更と削除も不合格にする
            var (Id,Copy)=await Sample.Start();
            File.WriteAllText(Path.Combine(Copy,"src/value.json"),"{\"measures\":{\"height\":1,\"speed\":9}}");
            File.Delete(Path.Combine(Copy,"src/other.txt"));
            File.WriteAllText(Path.Combine(Copy,"src/value.json.bak"),"残り");
            var (Code,Json)=await Sample.Repository.Run("trial","finish",Id);
            Assert.Equal(0,Code);
            Assert.False((bool)Json["result"]!["passed"]!);
            var Record=Sample.Record(Id);
            Assert.Equal([false,true,false],Record["checks"]!.AsArray().Select(Item=>(bool)Item!["passed"]!));
            Assert.Equal(["src/other.txt","src/value.json.bak"],Record["outside"]!.AsArray().Select(Item=>(string)Item!));
        }
        {
            //必要なプログラムがなくて採点できないときは、記録を残さず、複製も残す
            var Tool=Path.Combine(Sample.Work,"tool.txt");
            File.WriteAllText(Tool,"");
            var Text=Sample.Repository.Read("trials/raise/trial.json").Replace("\"expect\"","\"requires\":["+JsonSerializer.Serialize(Tool)+"],\"expect\"");
            Sample.Repository.Write("trials/raise/trial.json",Text);
            var (Id,Copy)=await Sample.Start();
            File.Delete(Tool);
            Assert.Equal(2,(await Sample.Repository.Run("trial","finish",Id)).Code);
            Assert.False(File.Exists(Path.Combine(Sample.Repository.Root,$"trials/records/raise/{Id}.json")));
            Assert.True(Directory.Exists(Copy));
            Assert.False(File.Exists(Path.Combine(Copy,"hidden/limit.txt")));
            File.WriteAllText(Tool,"");
            //始めた後に採点の中身が変わったら、比べられないので採点しない
            Sample.Repository.Write("trials/raise/trial.json",Text.Replace("\"value\":3","\"value\":1"));
            Assert.Equal(2,(await Sample.Repository.Run("trial","finish",Id)).Code);
            Sample.Repository.Write("trials/raise/trial.json",Text);
            Assert.Equal(0,(await Sample.Repository.Run("trial","finish",Id)).Code);
        }
        {
            Assert.Equal(2,(await Sample.Repository.Run("trial","finish","../raise")).Code);
            Assert.Equal(2,(await Sample.Repository.Run("trial","finish","00000000")).Code);
        }
    }

    [Fact]public async Task Note(){
        using var Sample=new Sample();
        var (Id,_)=await Sample.Start();
        {
            //採点の前には書けない
            Assert.Equal(2,(await Sample.Repository.Run("trial","note",Id,"--fixes","1")).Code);
        }
        Assert.Equal(0,(await Sample.Repository.Run("trial","finish",Id)).Code);
        {
            //渡した項目だけを書き換える
            Assert.Equal(0,(await Sample.Repository.Run("trial","note",Id,"--fixes","1","--minutes","12.5","--cost","0.8","--text","名前を直した")).Code);
            Assert.Equal(0,(await Sample.Repository.Run("trial","note",Id,"--defects","2")).Code);
            var Record=Sample.Record(Id);
            Assert.Equal((1,2,12.5,0.8,"名前を直した"),((int)Record["fixes"]!,(int)Record["defects"]!,(double)Record["minutes"]!,(double)Record["cost"]!,(string)Record["note"]!));
        }
        {
            //負の数、数でないもの、何も渡さない場合は受け付けない
            foreach(var Bad in new[]{new[]{"--fixes","-1"},["--minutes","早い"],["--cost","NaN"],[]}){Assert.Equal(2,(await Sample.Repository.Run(["trial","note",Id,..Bad])).Code);}
            Assert.Equal(1,(int)Sample.Record(Id)["fixes"]!);
        }
    }

    [Fact]public async Task Report(){
        async Task<JsonNode> Of(Func<bool,int> Height,Func<bool,int?> Fixes,int Runs=4){
            using var Sample=new Sample();
            for(var Time=0;Time<Runs;Time++){await Sample.Run(Height,Fixes);}
            return (await Sample.Report())["results"]![0]!;
        }
        {
            //同じ成績なら、外す候補にする
            var Result=await Of(_=>3,_=>0);
            Assert.Equal(("甲","外す候補","低下なし"),((string)Result["ai"]!,(string)Result["verdict"]!,(string)Result["requests"]![0]!["verdict"]!));
            Assert.Equal((2,2),((int)Result["requests"]![0]!["without"]!["runs"]!,(int)Result["requests"]![0]!["without"]!["passed"]!));
        }
        {
            //なしだけが落ちる。ありだけが落ちるなら、低下ではない
            var Worse=await Of(With=>{if(With){return 3;}return 1;},_=>0);
            Assert.Equal(("残す","低下"),((string)Worse["verdict"]!,(string)Worse["requests"]![0]!["verdict"]!));
            Assert.Equal(2,(int)Worse["requests"]![0]!["without"]!["failed"]!["height"]!);
            var Better=await Of(With=>{if(With){return 1;}return 3;},_=>0);
            Assert.NotEqual("残す",(string)Better["verdict"]!);
        }
        {
            //採点は同じでも、作者の手直しが増えたら残す
            Assert.Equal("残す",(string)(await Of(_=>3,With=>{if(With){return 0;}return 1;}))["verdict"]!);
        }
        {
            //どちらも合格しない依頼では、差が分からない
            var None=await Of(_=>1,_=>0);
            Assert.Equal(("足りない","判定できない"),((string)None["verdict"]!,(string)None["requests"]![0]!["verdict"]!));
        }
        {
            //回数が足りない、作者の記録がない
            Assert.Equal("足りない",(string)(await Of(_=>3,_=>0,3))["verdict"]!);
            var Pending=await Of(_=>3,_=>null);
            Assert.Equal(("足りない",4),((string)Pending["verdict"]!,(int)Pending["requests"]![0]!["pending"]!));
        }
        {
            //片方の AI の記録を、もう片方の判定に使わない
            using var Sample=new Sample();
            for(var Time=0;Time<4;Time++){await Sample.Run(_=>3,_=>0);}
            for(var Time=0;Time<2;Time++){await Sample.Run(_=>3,_=>0,"乙");}
            var Results=(await Sample.Report())["results"]!.AsArray().ToDictionary(Item=>(string)Item!["ai"]!,Item=>(string)Item!["verdict"]!);
            Assert.Equal(("外す候補","足りない"),(Results["甲"],Results["乙"]));
            {
                //ファイルが変わった後は、前の記録を数えない
                Sample.Repository.Write("src/other.txt","ほかの話");
                Sample.Repository.Write("trials/raise/trial.json",Sample.Repository.Read("trials/raise/trial.json").Replace("ほかの物","べつの物"));
                await Sample.Run(_=>3,_=>0);
                var Result=(await Sample.Report())["results"]!.AsArray().Single(Item=>(string?)Item!["ai"]=="甲")!;
                Assert.Equal(("足りない",4),((string)Result["verdict"]!,(int)Result["requests"]![0]!["excluded"]!));
            }
        }
        {
            //比べた記録や文書だけの変更では、条件は変わらない
            using var Sample=new Sample();
            for(var Time=0;Time<4;Time++){
                Sample.Repository.Write("docs/plan.md","計画 "+Time);
                await Sample.Run(_=>3,_=>0);
            }
            Assert.Equal("外す候補",(string)(await Sample.Report())["results"]![0]!["verdict"]!);
        }
    }

    [Fact]public async Task Verify(){
        async Task<(int Code,JsonObject Json)> Of(Action<Sample>? Change=null){
            using var Sample=new Sample();
            Sample.Samples(("right",[],"\"height\":4","src/value.json"),("low",["height"],"\"height\":1","src/value.json"),("slow",["speed"],"","src/value.json"),("wide",["scope","height"],"物","src/other.txt"));
            Change?.Invoke(Sample);
            var Before=await Tree(Sample.Repository.Root);
            var First=await Sample.Repository.Run("trial","verify","raise");
            //続けて行っても、前の見本が残らない
            Assert.Equal(First.Code,(await Sample.Repository.Run("trial","verify","raise")).Code);
            Assert.Equal(Before,await Tree(Sample.Repository.Root));
            return First;
        }
        {
            var (Code,Json)=await Of();
            Assert.True(Code==0,Json.ToJsonString());
        }
        {
            //何もしなくても合格する依頼
            Assert.Equal(1,(await Of(Sample=>{
                Sample.Repository.Write("trials/raise/start/value.json","{\"measures\":{\"height\":3,\"speed\":5}}");
                Sample.Repository.Write("trials/raise/samples.json",Sample.Repository.Read("trials/raise/samples.json").Replace("\\u0022height\\u0022:2","\\u0022height\\u0022:3").Replace("[\"scope\",\"height\"]","[\"scope\"]"));
            })).Code);
        }
        {
            //正解の見本が落ちる、間違いの見本が合格する、落ちる検査が違う
            Assert.Equal(1,(await Of(Sample=>Sample.Samples(("right",[],"\"height\":2.5","src/value.json"),("low",["height"],"\"height\":1","src/value.json"),("slow",["speed"],"","src/value.json"),("wide",["scope","height"],"物","src/other.txt")))).Code);
            Assert.Equal(1,(await Of(Sample=>Sample.Samples(("right",[],"\"height\":4","src/value.json"),("low",["height"],"\"height\":3","src/value.json"),("slow",["speed"],"","src/value.json"),("wide",["scope","height"],"物","src/other.txt")))).Code);
            Assert.Equal(1,(await Of(Sample=>Sample.Samples(("right",[],"\"height\":4","src/value.json"),("low",["height"],"\"height\":1","src/value.json"),("slow",["height","speed"],"","src/value.json"),("wide",["scope","height"],"物","src/other.txt")))).Code);
        }
        {
            //正解の見本がない、どの見本でも落ちない検査がある
            Assert.Equal(1,(await Of(Sample=>Sample.Samples(("low",["height"],"\"height\":1","src/value.json"),("slow",["speed"],"","src/value.json"),("wide",["scope","height"],"物","src/other.txt")))).Code);
            Assert.Equal(1,(await Of(Sample=>Sample.Samples(("right",[],"\"height\":4","src/value.json"),("low",["height"],"\"height\":1","src/value.json"),("wide",["scope","height"],"物","src/other.txt")))).Code);
        }
    }

    private static void CopyTree(string From,string To){
        foreach(var Item in Directory.EnumerateFiles(From,"*",SearchOption.AllDirectories)){
            var Target=Path.Combine(To,Path.GetRelativePath(From,Item));
            Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
            File.Copy(Item,Target);
        }
    }

    private static async Task<string> Git(string Folder,params string[] Args){
        var Result=await ProcessRunner.Run(["git","-c","commit.gpgsign=false",..Args],Folder,TimeSpan.FromSeconds(30),CancellationToken.None);
        Assert.True(Result.ExitCode==0,Result.Output);
        return Result.Output;
    }

    /// <summary>道具が書いてよい場所を除いた、ファイルの一覧と中身。</summary>
    private static async Task<string> Tree(string Root){
        var Lines=new List<string>();
        foreach(var Item in Directory.EnumerateFiles(Root,"*",SearchOption.AllDirectories).Order(StringComparer.Ordinal)){
            var Relative=Path.GetRelativePath(Root,Item).Replace('\\','/');
            if(!Relative.StartsWith(".git/")&&!Relative.StartsWith(".artifacts/")&&!Relative.StartsWith("trials/records/")){Lines.Add(Relative+"\n"+await File.ReadAllTextAsync(Item));}
        }
        return string.Join('\n',Lines);
    }
}
