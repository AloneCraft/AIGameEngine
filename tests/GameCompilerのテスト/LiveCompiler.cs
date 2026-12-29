using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using AIGameEngine.Authoring;
using Target=AIGameEngine.Authoring.LiveCompiler;

namespace AIGameEngine.Compiler.Tests;

/// <summary>小さなプロジェクトで、引数の取り出しから、別のプロセスとのやり取りまでを通す。</summary>
public sealed class LiveCompiler:IDisposable {
    private const string Game="小さな ゲーム";
    private readonly string Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-live-"+Guid.NewGuid().ToString("N"))).FullName;
    private readonly AIGameEngine.Authoring.GameWorkspace Workspace;
    private string Folder=>Path.Combine(this.Root,"Games",Game);
    public LiveCompiler(){
        File.WriteAllText(Path.Combine(this.Root,"AIGameEngine.slnx"),"");
        Directory.CreateDirectory(this.Folder);
        File.WriteAllText(Path.Combine(this.Folder,"game.json"),"""{"template":"Own"}""");
        File.WriteAllText(Path.Combine(this.Folder,Game+".csproj"),"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><AssemblyName>Small</AssemblyName></PropertyGroup></Project>""");
        File.WriteAllText(Path.Combine(this.Folder,"値.cs"),Source(1));
        this.Workspace=new(this.Root,Path.Combine(this.Root,"Games"),null);
        using var Restore=Process.Start(new ProcessStartInfo("dotnet",["restore","--nologo","-v:q","--disable-build-servers"]){WorkingDirectory=this.Folder,CreateNoWindow=true})!;
        Restore.WaitForExit();
        Assert.Equal(0,Restore.ExitCode);
    }
    public void Dispose()=>Directory.Delete(this.Root,true);
    private static string Source(int Value)=>$"public static class Holder{{public static int Value=>{Value};}}";
    private static Target Create(AIGameEngine.Authoring.GameWorkspace Workspace)=>new(typeof(global::AIGameEngine.Compiler.KitWriter).Assembly.Location,Workspace,Game);
    private static int Value(LiveCompilation Result){
        Assert.True(Result.Built!=null,Result.Output);
        var Context=new AssemblyLoadContext(null,isCollectible:true);
        try{return (int)Context.LoadFromStream(new MemoryStream(Result.Built!.Assembly),new MemoryStream(Result.Built.Symbols)).GetType("Holder")!.GetProperty("Value",BindingFlags.Public|BindingFlags.Static)!.GetValue(null)!;}
        finally{Context.Unload();}
    }
    /// <summary>動かすときと同じように、違いを当ててから読む。</summary>
    private static int Run(LiveAssembly Made){
        var Game=new AssemblyLoadContext("動かす版").LoadFromStream(new MemoryStream(Made.Assembly),new MemoryStream(Made.Symbols));
        if(Made.Delta is { } Delta){System.Reflection.Metadata.MetadataUpdater.ApplyUpdate(Game,Delta.Metadata,Delta.Code,Delta.Symbols);}
        return (int)Game.GetType("Holder")!.GetProperty("Value",BindingFlags.Public|BindingFlags.Static)!.GetValue(null)!;
    }
    private readonly Dictionary<string,string> None=[];

    [Fact,Trait("Category","Integration")]public async Task CompileQuick(){
        using var Compiler=Create(this.Workspace);
        {
            //全体を一度も作っていなければ、断る
            Assert.Null(await Compiler.CompileQuick(this.None,default));
        }
        Assert.Equal(1,Value(await Compiler.Compile(this.None,default)));
        {
            //ほかの頼みの途中のどこで割り込んでも、どちらも自分の頼んだ中身を受け取る
            for(var Index=0;Index<12;Index++){
                var (Slow,Fast)=(100+Index,200+Index);
                var Whole=Compiler.Compile(new Dictionary<string,string>{["値.cs"]=Source(Slow)},default,Ahead:Index%2==0);
                await Task.Delay(Index*15);
                var Made=await Compiler.CompileQuick(new Dictionary<string,string>{["値.cs"]=Source(Fast)},default);
                Assert.NotNull(Made!.Built!.Delta);
                Assert.Equal(Fast,Run(Made.Built));
                Assert.Equal(Slow,Value(await Whole));
            }
        }
        {
            //頼んだ人が待つのをやめても、次の頼みに混ざらない
            for(var Index=0;Index<8;Index++){
                using var Stop=new CancellationTokenSource();
                var Left=Compiler.Compile(new Dictionary<string,string>{["値.cs"]=Source(300+Index)},Stop.Token);
                await Task.Delay(Index*5);
                Stop.Cancel();
                //やめる前に終わっていれば、その版を受け取る
                try{Assert.Equal(300+Index,Value(await Left));}
                catch(OperationCanceledException){}
                Assert.Equal(400+Index,Run((await Compiler.CompileQuick(new Dictionary<string,string>{["値.cs"]=Source(400+Index)},default))!.Built!));
                Assert.Equal(500+Index,Value(await Compiler.Compile(new Dictionary<string,string>{["値.cs"]=Source(500+Index)},default)));
            }
        }
        {
            //誤りは、普通の頼みと同じように返す
            var Bad=await Compiler.CompileQuick(new Dictionary<string,string>{["値.cs"]="public static class Holder{public static int Value=>Missing;}"},default);
            Assert.Null(Bad!.Built);
            Assert.Equal("CS0103",Assert.Single(Bad.Diagnostics).Code);
        }
        {
            //ファイルが増えたら、設定を取り直すまで断る
            File.WriteAllText(Path.Combine(this.Folder,"二つ目.cs"),"public static class Second{}");
            Assert.Null(await Compiler.CompileQuick(this.None,default));
        }
        {
            //途中で落ちたら、断る
            await Compiler.Compile(this.None,default);
            using(var Child=Process.GetProcessById(Compiler.ProcessId!.Value)){
                Child.Kill();
                await Child.WaitForExitAsync();
            }
            Assert.Null(await Compiler.CompileQuick(this.None,default));
            Assert.Equal(1,Value(await Compiler.Compile(this.None,default)));
        }
    }
    [Fact,Trait("Category","Integration")]public async Task CompileQuick_FewCores(){
        var Before=Environment.GetEnvironmentVariable("DOTNET_PROCESSOR_COUNT");
        Environment.SetEnvironmentVariable("DOTNET_PROCESSOR_COUNT","2");
        try{
            using var Compiler=Create(this.Workspace);
            Assert.Equal(1,Value(await Compiler.Compile(this.None,default)));
            //動かす版を渡した後の全体は、始まる所のゲームにコアを譲ってから作る
            Assert.Equal(2,Run((await Compiler.CompileQuick(new Dictionary<string,string>{["値.cs"]=Source(2)},default))!.Built!));
            var Clock=Stopwatch.StartNew();
            var Whole=Compiler.Compile(new Dictionary<string,string>{["値.cs"]=Source(3)},default);
            await Task.Delay(1000);
            Assert.False(Whole.IsCompleted);
            //譲っている間も、次の「実行」は待たせない
            Assert.Equal(4,Run((await Compiler.CompileQuick(new Dictionary<string,string>{["値.cs"]=Source(4)},default))!.Built!));
            Assert.False(Whole.IsCompleted);
            Assert.Equal(3,Value(await Whole));
            Assert.True(Clock.Elapsed>TimeSpan.FromSeconds(4),$"譲らずに作りました。 {Clock.Elapsed.TotalSeconds:0.0} 秒");
        }finally{Environment.SetEnvironmentVariable("DOTNET_PROCESSOR_COUNT",Before);}
    }
    [Fact,Trait("Category","Integration")]public async Task Hurry(){
        using var Compiler=Create(this.Workspace);
        Assert.Equal(1,Value(await Compiler.Compile(this.None,default)));
        async Task Reaches(ProcessPriorityClass Level){
            var Clock=Stopwatch.StartNew();
            while(true){
                using var Now=Process.GetProcessById(Compiler.ProcessId!.Value);
                if(Now.PriorityClass==Level){return;}
                Assert.True(Clock.Elapsed<TimeSpan.FromSeconds(20),$"優先度が {Level} になりません。");
                await Task.Delay(20);
            }
        }
        async Task<ProcessPriorityClass[]> During(Task Work){
            var Seen=new HashSet<ProcessPriorityClass>();
            while(!Work.IsCompleted){
                using(var Now=Process.GetProcessById(Compiler.ProcessId!.Value)){Seen.Add(Now.PriorityClass);}
                await Task.Delay(5);
            }
            await Work;
            return [..Seen];
        }
        //裏の検査と先回りでは、優先度を下げる
        await Reaches(ProcessPriorityClass.BelowNormal);
        Assert.Contains(ProcessPriorityClass.BelowNormal,await During(Compiler.Compile(new Dictionary<string,string>{["値.cs"]=Source(2)},default,Ahead:true)));
        await Reaches(ProcessPriorityClass.BelowNormal);
        //人が待ち始めたら、その後に始まる先回りでも下げない
        Compiler.Hurry();
        await Reaches(ProcessPriorityClass.Normal);
        Assert.Equal([ProcessPriorityClass.Normal],await During(Compiler.Compile(new Dictionary<string,string>{["値.cs"]=Source(3)},default,Ahead:true)));
        //人の頼みを送ったら、前の検査で下げた優先度を、相手が読む前に戻す
        await Compiler.Compile(this.None,default);
        await Reaches(ProcessPriorityClass.BelowNormal);
        var Asked=Compiler.Compile(new Dictionary<string,string>{["値.cs"]=Source(4)},default);
        await Reaches(ProcessPriorityClass.Normal);
        await Asked;
        await Reaches(ProcessPriorityClass.BelowNormal);
    }
    [Fact,Trait("Category","Integration")]public async Task Compile(){
        using var Compiler=Create(this.Workspace);
        {
            //保存したファイルから作り、dll をどこにも書かない
            Assert.Equal(1,Value(await Compiler.Compile(this.None,default)));
            Assert.Empty(Directory.EnumerateFiles(this.Folder,"*.dll",SearchOption.AllDirectories));
        }
        var Process=Compiler.ProcessId;
        {
            //保存していない編集を使い、取り消したらファイルに戻る
            Assert.Equal(2,Value(await Compiler.Compile(new Dictionary<string,string>{["値.cs"]=Source(2)},default)));
            Assert.Equal(1,Value(await Compiler.Compile(this.None,default)));
        }
        {
            //外で保存された変更に気づく
            File.WriteAllText(Path.Combine(this.Folder,"値.cs"),Source(33));
            Assert.Equal(33,Value(await Compiler.Compile(this.None,default)));
        }
        {
            //画面の文字の改行が違っても、保存したときと同じ版になる
            var Lines="public static class Holder{public static int Value=>@\"一\r\n二\".Length;}";
            File.WriteAllText(Path.Combine(this.Folder,"値.cs"),Lines);
            foreach(var Break in new[]{"\r","\n"}){Assert.Equal(4,Value(await Compiler.Compile(new Dictionary<string,string>{["値.cs"]=Lines.ReplaceLineEndings(Break)+" "},default)));}
            File.WriteAllText(Path.Combine(this.Folder,"値.cs"),Source(33));
        }
        {
            //ファイルの追加と削除に気づく
            File.WriteAllText(Path.Combine(this.Folder,"二つ目.cs"),"public static class Second{public const int Value=7;}");
            Assert.Equal(7,Value(await Compiler.Compile(new Dictionary<string,string>{["値.cs"]="public static class Holder{public static int Value=>Second.Value;}"},default)));
            File.Delete(Path.Combine(this.Folder,"二つ目.cs"));
            Assert.Equal(33,Value(await Compiler.Compile(this.None,default)));
        }
        {
            //誤りの場所を返し、直せば続けられる
            var Bad=await Compiler.Compile(new Dictionary<string,string>{["値.cs"]="public static class Holder{\npublic static int Value=>Missing;}"},default);
            Assert.Null(Bad.Built);
            var Found=Assert.Single(Bad.Diagnostics);
            Assert.Equal((Path.Combine(this.Folder,"値.cs"),2,"error","CS0103"),(Found.File,Found.Line,Found.Severity,Found.Code));
            Assert.Equal(Found,Assert.Single(new BuildResult(1,Bad.Output).Diagnostics));
            Assert.Equal(33,Value(await Compiler.Compile(this.None,default)));
        }
        {
            //ここまで 1 つのプロセスで済み、落ちても次の頼みで起動し直す
            Assert.Equal(Process,Compiler.ProcessId);
            using(var Child=System.Diagnostics.Process.GetProcessById(Process!.Value)){
                Child.Kill();
                await Child.WaitForExitAsync();
            }
            Assert.Equal(33,Value(await Compiler.Compile(this.None,default)));
            Assert.NotEqual(Process,Compiler.ProcessId);
        }
        {
            //途中でやめても、次の頼みは正しい結果を返す
            using var Stop=new CancellationTokenSource(1);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Compiler.Compile(new Dictionary<string,string>{["値.cs"]=Source(4)},Stop.Token));
            Assert.Equal(5,Value(await Compiler.Compile(new Dictionary<string,string>{["値.cs"]=Source(5)},default)));
        }
    }
    [Fact,Trait("Category","Integration")]public async Task Checked(){
        using var Compiler=Create(this.Workspace);
        var Done=new TaskCompletionSource<LiveCompilation>();
        Compiler.Checked+=Result=>Done.TrySetResult(Result);
        await Compiler.Compile(new Dictionary<string,string>{["値.cs"]="#nullable enable\npublic static class Holder{public static string Value=>null;}"},default);
        var Found=await Done.Task.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal("CS8603",Assert.Single(Found.Diagnostics).Code);
    }
    [Fact,Trait("Category","Integration")]public async Task Checked_同じ頼みを続けたとき(){
        using var Compiler=Create(this.Workspace);
        var Results=new System.Collections.Concurrent.ConcurrentQueue<LiveCompilation>();
        Compiler.Checked+=Results.Enqueue;
        async Task Wait(int Count){
            for(var Clock=Stopwatch.StartNew();Results.Count<Count;){
                Assert.True(Clock.Elapsed<TimeSpan.FromSeconds(60));
                await Task.Delay(50);
            }
        }
        var Edited=new Dictionary<string,string>{["値.cs"]="#nullable enable\npublic static class Holder{public static string Value=>null;}"};
        {
            //検査の前に同じ頼みが来て取り消されても、後の頼みで検査する
            await Compiler.Compile(Edited,default);
            await Compiler.Compile(Edited,default);
            await Wait(1);
        }
        {
            //検査が済んだ後の同じ頼みでも、誤りがあることをもう一度知らせる
            await Compiler.Compile(Edited,default);
            await Wait(2);
            Assert.All(Results,Found=>Assert.Equal("CS8603",Assert.Single(Found.Diagnostics).Code));
        }
    }
    [Fact,Trait("Category","Integration")]public async Task Compile_環境が変わったとき(){
        using var Compiler=Create(this.Workspace);
        Assert.Equal(1,Value(await Compiler.Compile(this.None,default)));
        var Lines=Path.Combine(this.Folder,".cge","live","compiler.rsp");
        {
            //引数にあるファイルがなくなったら、引数を取り直す
            File.WriteAllText(Lines,File.ReadAllText(Lines).Replace("System.Runtime.dll","System.Runtime.なくなった.dll"));
            Assert.Equal(1,Value(await Compiler.Compile(this.None,default)));
            Assert.DoesNotContain("なくなった",File.ReadAllText(Lines));
        }
        {
            //壊れた参照でも落ちずに理由を返し、直れば続けられる
            var Bad=Path.Combine(this.Root,"壊れた.dll");
            File.WriteAllText(Bad,"これは dll ではない");
            var Good=File.ReadAllText(Lines);
            File.WriteAllText(Lines,Good+"\n/analyzer:\""+Bad+"\"");
            var Failed=await Compiler.Compile(this.None,default);
            Assert.Null(Failed.Built);
            Assert.Contains("壊れた.dll",Failed.Output);
            File.WriteAllText(Lines,Good);
            Assert.Equal(1,Value(await Compiler.Compile(this.None,default)));
        }
    }
    [Fact,Trait("Category","Integration")]public async Task TypesWritten(){
        //部品の既定値は、ビルドした dll のあるフォルダーを使って読む
        var Built=Directory.CreateDirectory(Path.Combine(this.Folder,"bin","Debug","net10.0-windows10.0.19041","win-x64")).FullName;
        File.WriteAllText(Path.Combine(Built,Game+".dll"),"");
        static string Part(string Initial)=>"public class Part{public int Speed="+Initial+";}\n"+"namespace CSharpGameEngine.Generated{static class CgeGeneratedSceneSchema{public const string Json=\"\"\"\n"
            +"{\"definitions\":{\"component\":{\"properties\":{\"type\":{\"enum\":[\"Part\"]}}},\"type:Part\":{\"properties\":{\"Speed\":{\"type\":\"integer\"}}}}}\n\"\"\";}}";
        var (Code,Schema)=(Path.Combine(this.Folder,"部品.cs"),Path.Combine(this.Folder,".cge","scene.schema.json"));
        using var Compiler=Create(this.Workspace);
        var Written=new System.Collections.Concurrent.BlockingCollection<bool>();
        var Failed=new TaskCompletionSource<LiveCompilation>();
        Compiler.TypesWritten+=Written.Add;
        Compiler.Checked+=Found=>{if(Found.Diagnostics.Any(Item=>Item.Code=="AIGE010")){Failed.TrySetResult(Found);}};
        bool Next(){
            Assert.True(Written.TryTake(out var Changed,TimeSpan.FromSeconds(60)));
            return Changed;
        }
        {
            //一覧を書いたら知らせ、同じ版をもう一度頼んでも、そろっていると知らせる
            File.WriteAllText(Code,Part("7"));
            await Compiler.Compile(this.None,default);
            Assert.True(Next());
            Assert.Contains("\"default\": 7",File.ReadAllText(Schema));
            await Compiler.Compile(this.None,default);
            Assert.False(Next());
        }
        {
            //保存していない C# の一覧は書かない
            await Compiler.Compile(new Dictionary<string,string>{["部品.cs"]=Part("8")},default);
            Assert.False(Written.TryTake(out _,TimeSpan.FromSeconds(2)));
            Assert.Contains("\"default\": 7",File.ReadAllText(Schema));
        }
        {
            //終わらない初期値があっても、次の頼みに答え、理由を知らせる
            File.WriteAllText(Code,Part("Forever()").Replace("public class Part{","public class Part{static int Forever(){while(true){}}"));
            Assert.Equal(1,Value(await Compiler.Compile(this.None,default)));
            Assert.Equal(6,Value(await Compiler.Compile(new Dictionary<string,string>{["値.cs"]=Source(6)},default).WaitAsync(TimeSpan.FromSeconds(60))));
            await Failed.Task.WaitAsync(TimeSpan.FromSeconds(60));
            var Same=Compiler.ProcessId;
            Assert.Equal(1,Value(await Compiler.Compile(this.None,default)));
            await Task.Delay(500);
            Assert.Equal(Same,Compiler.ProcessId);
        }
        {
            //直したら、また一覧を書く
            File.WriteAllText(Code,Part("9"));
            await Compiler.Compile(this.None,default);
            Assert.True(Next());
            Assert.Contains("\"default\": 9",File.ReadAllText(Schema));
        }
        {
            //終わらない処理を読んでいる間に直したら、直した後の C# の一覧を書く
            File.WriteAllText(Code,Part("Forever2()").Replace("public class Part{","public class Part{static int Forever2(){while(true){}}"));
            await Compiler.Compile(this.None,default);
            await Task.Delay(300);
            File.WriteAllText(Code,Part("11"));
            await Compiler.Compile(this.None,default).WaitAsync(TimeSpan.FromSeconds(60));
            Assert.True(Next());
            Assert.Contains("\"default\": 11",File.ReadAllText(Schema));
        }
    }
    [Fact,Trait("Category","Integration")]public async Task Compile_ファイルの増減(){
        var Mark=Path.Combine(this.Folder,".cge","live","compiler.key");
        var Lines=Path.Combine(Path.GetDirectoryName(Mark)!,"compiler.rsp");
        void Put(string Name,string Text){
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(this.Folder,Name))!);
            File.WriteAllText(Path.Combine(this.Folder,Name),Text);
        }
        const string Sign="/define:KEPT";
        using var Compiler=Create(this.Workspace);
        //一覧を MSBuild で取り直したら、足しておいた印が消える。残っていれば、直しただけ
        async Task<bool> Relisted(int Expected){
            File.WriteAllLines(Lines,[..File.ReadAllLines(Lines),Sign],System.Text.Encoding.UTF8);
            Assert.Equal(Expected,Value(await Compiler.Compile(this.None,default)));
            var Now=File.ReadAllLines(Lines);
            File.WriteAllLines(Lines,Now.Where(Line=>Line!=Sign),System.Text.Encoding.UTF8);
            return Now.Contains(Sign);
        }
        //直した一覧が、MSBuild の作るものと同じ
        async Task SameAsBuild(){
            var Kept=File.ReadAllText(Lines);
            File.Delete(Mark);
            await Compiler.Compile(this.None,default);
            Assert.Equal(File.ReadAllText(Lines),Kept);
        }
        Put("部品/B.cs","internal class B{}");
        Assert.Equal(1,Value(await Compiler.Compile(this.None,default)));
        {
            //足す、消す、名前を変える。名前の順、空白、日本語、大文字と小文字
            Put("値.cs","public static class Holder{public static int Value=>new A().Value;}");
            foreach(var Name in new[]{"部品/a b.cs","部品/_先.cs","部品/C-1.cs","a.cs","Z (1).cs","んん.cs"}){Put(Name,"");}
            Put("部品/A.cs","internal class A{public int Value=>5;}");
            Assert.True(await Relisted(5));
            await SameAsBuild();
            File.Delete(Path.Combine(this.Folder,"部品/B.cs"));
            File.Move(Path.Combine(this.Folder,"部品/A.cs"),Path.Combine(this.Folder,"部品/Y.cs"));
            Assert.True(await Relisted(5));
            await SameAsBuild();
        }
        {
            //シーンの隣に置かれた控えや一時ファイルは、設定に入らない。シーンの増減と、設定が自分で選ぶときは取り直す
            Put("Scenes/A.json","{}");
            Assert.False(await Relisted(5));
            Put("Scenes/A.json.bak","{}");
            Put("Scenes/~A.tmp","");
            Assert.True(await Relisted(5));
            await SameAsBuild();
            Put("Scenes/B.JSON","{}");
            Assert.False(await Relisted(5));
            var Project=Path.Combine(this.Folder,Game+".csproj");
            var Before=File.ReadAllText(Project);
            File.WriteAllText(Project,Before.Replace("</Project>","<ItemGroup><AdditionalFiles Include=\"Scenes/*.txt\" /></ItemGroup></Project>"));
            Assert.False(await Relisted(5));
            Put("Scenes/C.txt","");
            Assert.False(await Relisted(5));
            File.WriteAllText(Project,Before);
            Assert.False(await Relisted(5));
        }
        {
            //並ぶ場所が分からない新しいフォルダーと、設定が C# を選んでいるときは、MSBuild に任せる
            Put("新しい/N.cs","");
            Assert.False(await Relisted(5));
            var Project=Path.Combine(this.Folder,Game+".csproj");
            File.WriteAllText(Project,File.ReadAllText(Project).Replace("</Project>","<ItemGroup><Compile Remove=\"**/*.skip.cs\" /></ItemGroup></Project>"));
            Assert.False(await Relisted(5));
            Put("部品/壊れた.skip.cs","broken");
            Assert.False(await Relisted(5));
        }
    }
    [Fact,Trait("Category","Integration")]public async Task Compile_送っている間に止まったとき(){
        using var Compiler=Create(this.Workspace);
        await Compiler.Compile(this.None,default);
        //頼みの途中でプロセスが落ちても、一度だけ起動し直して答える
        using var Child=Process.GetProcessById(Compiler.ProcessId!.Value);
        var Doing=Compiler.Compile(new Dictionary<string,string>{["値.cs"]=Source(12)},default);
        Child.Kill();
        Assert.Equal(12,Value(await Doing));
        //片付けた後の頼みでは、プロセスを始めない
        Compiler.Dispose();
        await Assert.ThrowsAnyAsync<Exception>(()=>Compiler.Compile(this.None,default));
        Assert.Null(Compiler.ProcessId);
    }
    [Fact,Trait("Category","Integration")]public async Task Dispose_(){
        var Compiler=Create(this.Workspace);
        await Compiler.Compile(this.None,default);
        using var Child=Process.GetProcessById(Compiler.ProcessId!.Value);
        Compiler.Dispose();
        //残ったプロセスがフォルダーやメモリを持ち続けない
        await Child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }
}
