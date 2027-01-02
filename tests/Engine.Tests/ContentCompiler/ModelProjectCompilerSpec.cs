using System.Text;
using AIGameEngine.Content;
using AIGameEngine.Content.Models;
using AIGameEngine.ContentCompiler;
using AIGameEngine.Contracts;

namespace AIGameEngine.ContentCompiler.Tests;

/// <summary>同じ出力先を使うビルドが重なったときの、順番待ちを確かめる。どの OS でも同じになる。</summary>
public sealed class ModelProjectCompilerSpec:IDisposable{
    private readonly string Folder=Directory.CreateTempSubdirectory("cge-models-").FullName;
    private string Output=>Path.Combine(this.Folder,"out");
    public void Dispose()=>Directory.Delete(this.Folder,true);

    /// <summary>ほかのビルドの代わりに、出力先の順番を取るスレッド。</summary>
    private sealed class OtherBuild{
        private readonly ManualResetEventSlim Taken=new();
        private readonly ManualResetEventSlim Leaving=new();
        private readonly Thread Thread;
        /// <param name="Falls">順番を返さずに終わる。</param>
        internal OtherBuild(string Output,bool Falls=false){
            var Place=Path.GetFullPath(Output);
            if(OperatingSystem.IsWindows()){Place=Place.ToUpperInvariant();}
            var Name="AIGameEngine.Models."+Hash256.Compute(Encoding.UTF8.GetBytes(Place));
            this.Thread=new(()=>{
                var Gate=new Mutex(false,Name);
                Gate.WaitOne();
                this.Taken.Set();
                this.Leaving.Wait();
                if(!Falls){Gate.ReleaseMutex();}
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
        {
            //使わなくなった中間ファイルを消す。記録にある物、書いたばかりの物、道具が作っていない物は残す
            var Documents=Path.Combine(this.Folder,"obj","cge-content","ir-cache");
            var Old=DateTime.UtcNow.AddDays(-2);
            string Put(string PathValue,DateTime Time,string Text="x"){
                Directory.CreateDirectory(Path.GetDirectoryName(PathValue)!);
                File.WriteAllText(PathValue,Text);
                File.SetLastWriteTimeUtc(PathValue,Time);
                return PathValue;
            }
            string Object(char Name,DateTime Time)=>Put(Path.Combine(this.Output,"objects",new string(Name,2),new string(Name,64)+".cgea"),Time);
            string Document(char Name)=>Put(Path.Combine(Documents,new string(Name,64)+".cgex"),Old);
            string Work(DateTime Time){
                var Place=Path.Combine(Documents,"workers",Guid.NewGuid().ToString("N"));
                Put(Path.Combine(Place,"output.cgex"),Time);
                Directory.SetLastWriteTimeUtc(Place,Time);
                return Place;
            }
            var Unused=new[]{Object('a',Old),Document('a')};
            var Abandoned=Work(Old);
            var Working=Work(DateTime.UtcNow);
            var Kept=new[]{Object('b',Old),Object('c',Old),Object('d',DateTime.UtcNow),Document('b'),Put(Path.Combine(this.Output,"objects","メモ.cgea"),Old)};
            Put(Path.Combine(this.Output,"fbx.json"),Old,"{\"Address\":\""+new string('b',64)+"\"}");
            Put(Path.Combine(this.Folder,"obj","cge-content","prepared-1","x.json"),Old,"{\"Address\":\""+new string('c',64)+"\"}");
            Put(Path.Combine(Documents,"x.import.json"),Old,"{\"IrHash\":\""+new string('b',64)+"\"}");
            //1 つ前の目録が指す物は、重なって動くビルドが写しているかもしれないので残す。どこからも指されない、元のファイルごとの目録は消す
            var Uri=new AssetUri(new AssetKey(AssetId.Parse("00000000-0000-5000-8000-000000000001"),null));
            var Previous=(await ModelContentCatalog.WriteAsync(Path.Combine(this.Output,"content-index.json"),new([new("Assets/前.glb",Uri.Key.AssetId.ToString(),"前",ContentArtifactKind.Model,Uri.ToString(),
                new string('1',64),new string('e',64),1,false)])))[0];
            File.SetLastWriteTimeUtc(Previous,Old);
            Kept=[..Kept,Object('e',Old),Previous];
            Unused=[..Unused,Put(Path.Combine(this.Output,"index",new string('f',64)+".json"),Old,"{}")];
            Assert.True((await this.Compile().WaitAsync(Limit)).Succeeded);
            Assert.DoesNotContain(Unused,File.Exists);
            Assert.False(Directory.Exists(Abandoned));
            Assert.All(Kept,static Item=>Assert.True(File.Exists(Item),Item));
            Assert.True(Directory.Exists(Working));
        }
    }
}
