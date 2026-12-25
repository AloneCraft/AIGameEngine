using System.Text;
using CSharpGameEngine.ContentCompiler;
using CSharpGameEngine.Contracts;

namespace CSharpGameEngine.ContentCompiler.Tests;

/// <summary>同じ出力先を使うビルドが重なったときの、順番待ちを確かめる。どの OS でも同じになる。</summary>
public sealed class ModelProjectCompilerSpec:IDisposable {
    private readonly string Folder=Directory.CreateTempSubdirectory("cge-models-").FullName;
    private string Output=>Path.Combine(this.Folder,"out");
    public void Dispose()=>Directory.Delete(this.Folder,true);

    /// <summary>ほかのビルドの代わりに、出力先の順番を取るスレッド。</summary>
    private sealed class OtherBuild {
        private readonly ManualResetEventSlim Taken=new();
        private readonly ManualResetEventSlim Leaving=new();
        private readonly Thread Thread;
        /// <param name="Falls">順番を返さずに終わる。</param>
        internal OtherBuild(string Output,bool Falls=false){
            var Place=Path.GetFullPath(Output);
            if(OperatingSystem.IsWindows()){ Place=Place.ToUpperInvariant(); }
            var Name="CSharpGameEngine.Models."+Hash256.Compute(Encoding.UTF8.GetBytes(Place));
            this.Thread=new(()=>{
                var Gate=new Mutex(false,Name);
                Gate.WaitOne();
                this.Taken.Set();
                this.Leaving.Wait();
                if(!Falls){ Gate.ReleaseMutex(); }
            });
            this.Thread.Start();
            this.Taken.Wait();
        }
        internal void Leave(){
            this.Leaving.Set();
            this.Thread.Join();
        }
    }
    private Task<ModelContentCompileResult>Compile(CancellationToken Token=default)=>
        new ModelProjectCompiler(this.Folder,"Cook.Cli.dll",[],this.Output).CompileAsync([],CancellationToken:Token);

    [Fact]public async Task CompileAsync(){
        var Limit=TimeSpan.FromSeconds(30);
        {
            //だれも使っていなければ、すぐに始まる
            Assert.True((await this.Compile().WaitAsync(Limit)).Succeeded);
        }
        {
            //ほかのビルドが終わるまで待ち、終わったら始まる
            var Other=new OtherBuild(this.Output);
            var Waiting=this.Compile();
            await Task.Delay(500);
            Assert.False(Waiting.IsCompleted);
            Other.Leave();
            Assert.True((await Waiting.WaitAsync(Limit)).Succeeded);
        }
        {
            //待っている間に取り消すと、ほかのビルドが終わらなくても止まる。順番は取らないままになる
            var Other=new OtherBuild(this.Output);
            using var Cancel=new CancellationTokenSource();
            var Waiting=this.Compile(Cancel.Token);
            await Task.Delay(300);
            Cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Waiting.WaitAsync(Limit));
            Other.Leave();
            Assert.True((await this.Compile().WaitAsync(Limit)).Succeeded);
        }
        {
            //前のビルドが順番を返さずに落ちていても、始まる
            var Other=new OtherBuild(this.Output,Falls:true);
            Other.Leave();
            Assert.True((await this.Compile().WaitAsync(Limit)).Succeeded);
        }
    }
}
