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
    private static Target Create(AIGameEngine.Authoring.GameWorkspace Workspace)=>new(typeof(GameCompileResult).Assembly.Location,Workspace,Game);
    private static int Value(LiveCompilation Result){
        Assert.True(Result.Built!=null,Result.Output);
        var Context=new AssemblyLoadContext(null,isCollectible:true);
        try{return (int)Context.LoadFromStream(new MemoryStream(Result.Built!.Assembly),new MemoryStream(Result.Built.Symbols)).GetType("Holder")!.GetProperty("Value",BindingFlags.Public|BindingFlags.Static)!.GetValue(null)!;}
        finally{Context.Unload();}
    }
    private readonly Dictionary<string,string> None=[];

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
    [Fact,Trait("Category","Integration")]public async Task Dispose_(){
        var Compiler=Create(this.Workspace);
        await Compiler.Compile(this.None,default);
        using var Child=Process.GetProcessById(Compiler.ProcessId!.Value);
        Compiler.Dispose();
        //残ったプロセスがフォルダーやメモリを持ち続けない
        await Child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }
}
