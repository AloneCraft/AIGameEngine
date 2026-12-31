using System.Collections.Concurrent;
using Target=AIGameEngine.Authoring.AssetSourceWatcher;

namespace AIGameEngine.Authoring.Tests;

[Collection(AIGameEngine.Tests.RealTimeCollection.Name)]
public sealed class AssetSourceWatcher{
    private static readonly TimeSpan Quiet=TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan Settle=TimeSpan.FromMilliseconds(900);

    [Fact,Trait("Category","Unit")]public async Task Watch(){
        using var Folder=new TempFolder();
        {
            //Blender と同じく一時ファイルへ書いて元の名前へ置き換える保存を、1回の依頼として検知する
            var Source=Folder.CreateSource("hero.blend","v1");
            using var Log=new CallLog();
            using var Watcher=Log.Create();
            Assert.Empty(Watcher.Watch([Source]));
            SaveLikeBlender(Source,"version 2");
            await Log.WaitFor(1);
            await Task.Delay(Settle);
            Assert.Equal(new[]{Source},Log.Calls);
        }
        {
            //続けて何度も書き込んだ場合は、落ち着いてから1回だけ依頼する
            var Source=Folder.CreateSource("burst.blend","v1");
            using var Log=new CallLog();
            using var Watcher=Log.Create();
            Watcher.Watch([Source]);
            for(var Index=0;Index<5;Index++){
                File.WriteAllText(Source,new string('x',10+Index));
                await Task.Delay(20);
            }
            await Log.WaitFor(1);
            await Task.Delay(Settle);
            Assert.Single(Log.Calls);
        }
        {
            //監視対象に加えた時点の内容は取り込み済みとみなし、同じフォルダーの別ファイルにも反応しない
            var Source=Folder.CreateSource("quiet.blend","v1");
            var Other=Folder.CreateSource("other.blend","v1");
            using var Log=new CallLog();
            using var Watcher=Log.Create();
            Watcher.Watch([Source]);
            File.WriteAllText(Other,"changed other");
            File.WriteAllText(Source+"1","Blender のバックアップ");
            await Task.Delay(Settle);
            Assert.Empty(Log.Calls);
        }
        {
            //取り込み中の保存は、終わってから1回にまとめて依頼する
            var Source=Folder.CreateSource("running.blend","v1");
            var Release=new TaskCompletionSource();
            using var Log=new CallLog(async ()=>{
                await Release.Task;
            });
            using var Watcher=Log.Create();
            Watcher.Watch([Source]);
            File.WriteAllText(Source,"version 2");
            await Log.WaitFor(1);
            File.WriteAllText(Source,"version 3!");
            await Task.Delay(Settle);
            File.WriteAllText(Source,"version 4!!");
            await Task.Delay(Settle);
            Assert.Single(Log.Calls);
            Release.SetResult();
            await Log.WaitFor(2);
            await Task.Delay(Settle);
            Assert.Equal(2,Log.Calls.Length);
        }
        {
            //監視から外したファイルの保存は依頼しない
            var Source=Folder.CreateSource("removed.blend","v1");
            using var Log=new CallLog();
            using var Watcher=Log.Create();
            Watcher.Watch([Source]);
            Watcher.Watch([]);
            File.WriteAllText(Source,"version 2");
            await Task.Delay(Settle);
            Assert.Empty(Log.Calls);
        }
        {
            //フォルダーがないファイルは監視できないものとして返す
            var Missing=Path.Combine(Folder.Root,"missing","lost.blend");
            using var Log=new CallLog();
            using var Watcher=Log.Create();
            Assert.Equal(new[]{Missing},Watcher.Watch([Missing]));
        }
        {
            //取り込みの失敗を報告し、その後の保存も引き続き依頼する
            var Source=Folder.CreateSource("broken.blend","v1");
            var Attempt=0;
            using var Log=new CallLog(()=>{
                if(Interlocked.Increment(ref Attempt)==1){
                    throw new InvalidDataException("壊れたファイル");
                }
                return Task.CompletedTask;
            });
            using var Watcher=Log.Create();
            Watcher.Watch([Source]);
            File.WriteAllText(Source,"version 2");
            await Log.WaitFor(1);
            await Task.Delay(Settle);
            Assert.IsType<InvalidDataException>(Assert.Single(Log.Errors));
            File.WriteAllText(Source,"version 3!");
            await Log.WaitFor(2);
            Assert.Single(Log.Errors);
        }
    }

    [Fact,Trait("Category","Unit")]public async Task Request(){
        using var Folder=new TempFolder();
        {
            //内容が変わっていなくても依頼する
            var Source=Folder.CreateSource("manual.blend","v1");
            using var Log=new CallLog();
            using var Watcher=Log.Create();
            Watcher.Watch([Source]);
            Watcher.Request(Source);
            await Log.WaitFor(1);
            Assert.Equal(new[]{Source},Log.Calls);
        }
        {
            //監視していないファイルは依頼しない
            var Source=Folder.CreateSource("unknown.blend","v1");
            using var Log=new CallLog();
            using var Watcher=Log.Create();
            Watcher.Request(Source);
            await Task.Delay(Settle);
            Assert.Empty(Log.Calls);
        }
    }

    [Fact,Trait("Category","Unit")]public async Task Notify(){
        using var Folder=new TempFolder();
        {
            //内容が変わっていなければ依頼しない
            var Source=Folder.CreateSource("same.blend","v1");
            using var Log=new CallLog();
            using var Watcher=Log.Create();
            Watcher.Watch([Source]);
            Watcher.Notify(Source);
            await Task.Delay(Settle);
            Assert.Empty(Log.Calls);
        }
        {
            //変更後に知らせた場合は、保存の通知と合わせて1回だけ依頼する
            var Source=Folder.CreateSource("missed.blend","v1");
            using var Log=new CallLog();
            using var Watcher=Log.Create();
            Watcher.Watch([Source]);
            File.WriteAllText(Source,"version 2");
            Watcher.Notify(Source);
            await Log.WaitFor(1);
            await Task.Delay(Settle);
            Assert.Equal(new[]{Source},Log.Calls);
        }
    }

    [Fact,Trait("Category","Unit")]public async Task Dispose(){
        using var Folder=new TempFolder();
        {
            //破棄した後の保存は依頼しない
            var Source=Folder.CreateSource("disposed.blend","v1");
            using var Log=new CallLog();
            var Watcher=Log.Create();
            Watcher.Watch([Source]);
            Watcher.Dispose();
            Watcher.Dispose();
            File.WriteAllText(Source,"version 2");
            await Task.Delay(Settle);
            Assert.Empty(Log.Calls);
            Assert.Throws<ObjectDisposedException>(()=>Watcher.Watch([Source]));
        }
    }

    private static void SaveLikeBlender(string PathName,string Text){
        var Temporary=PathName+"@";
        File.WriteAllText(Temporary,Text);
        File.Move(PathName,PathName+"1",overwrite:true);
        File.Move(Temporary,PathName);
    }

    private sealed class TempFolder:IDisposable{
        public readonly string Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-watch-"+Guid.NewGuid().ToString("N"))).FullName;

        public string CreateSource(string Name,string Text){
            var PathName=Path.Combine(this.Root,Name);
            File.WriteAllText(PathName,Text);
            File.SetLastWriteTimeUtc(PathName,DateTime.UtcNow.AddMinutes(-5));
            return PathName;
        }

        public void Dispose(){
            Directory.Delete(this.Root,true);
        }
    }

    private sealed class CallLog(Func<Task>? Work=null):IDisposable{
        private readonly ConcurrentQueue<string> Seen=new();
        private readonly ConcurrentQueue<Exception> Reported=new();
        private readonly SemaphoreSlim Signal=new(0);
        public string[] Calls=>this.Seen.ToArray();
        public Exception[] Errors=>this.Reported.ToArray();

        public Target Create()=>new(async (PathName,_)=>{
            this.Seen.Enqueue(PathName);
            this.Signal.Release();
            if(Work!=null){await Work();}
        },(_,Error)=>this.Reported.Enqueue(Error),Quiet);

        public async Task WaitFor(int Count){
            using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while(this.Seen.Count<Count){
                await this.Signal.WaitAsync(Timeout.Token);
            }
        }

        public void Dispose(){
            this.Signal.Dispose();
        }
    }
}
