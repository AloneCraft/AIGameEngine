namespace AIGameEngine.Authoring;

/// <summary>
/// 取り込み済みの元ファイルの保存を検知し、書き込みが落ち着いてから再取り込みを依頼する。
/// Blender は一時ファイルへ書いてから元の名前へ置き換えるため、作成・変更・改名のどれも保存として扱う。
/// 同じファイルの依頼は1件ずつ実行し、実行中に届いた保存は終了後に1回へまとめる。
/// 内容の指紋（長さと更新時刻）が最後に依頼した時点と同じなら、通知が来ても依頼しない。
/// </summary>
public sealed class AssetSourceWatcher:IDisposable{
    private static readonly StringComparer PathComparer=CreatePathComparer();
    private readonly object Gate=new();
    private readonly Dictionary<string,FileSystemWatcher> Folders=new(PathComparer);
    private readonly Dictionary<string,Entry> Sources=new(PathComparer);
    private readonly Func<string,CancellationToken,Task> Changed;
    private readonly Action<string,Exception> Failed;
    private readonly TimeSpan Quiet;
    private readonly CancellationTokenSource Lifetime=new();
    private bool Disposed;

    /// <param name="Changed">再取り込みの処理。完了するまで同じファイルの次の依頼を待たせる。</param>
    /// <param name="Failed"><paramref name="Changed"/> が投げた例外の報告先。</param>
    /// <param name="Quiet">最後の通知からこの時間だけ変更がなければ保存の完了とみなす。</param>
    public AssetSourceWatcher(Func<string,CancellationToken,Task> Changed,Action<string,Exception> Failed,TimeSpan Quiet){
        if(Quiet<=TimeSpan.Zero){throw new ArgumentOutOfRangeException(nameof(Quiet));}
        this.Changed=Changed;
        this.Failed=Failed;
        this.Quiet=Quiet;
    }

    /// <summary>
    /// 監視するファイルを置き換える。新しく加えたファイルは現在の内容を取り込み済みとみなす。
    /// フォルダーが存在しない、または監視を開始できないファイルを返す。
    /// </summary>
    public IReadOnlyList<string> Watch(IEnumerable<string> Paths){
        var Wanted=Paths.Select(Path.GetFullPath).ToHashSet(PathComparer);
        var Unwatched=new List<string>();
        lock(this.Gate){
            ObjectDisposedException.ThrowIf(this.Disposed,this);
            foreach(var Removed in this.Sources.Keys.Where(Key=>!Wanted.Contains(Key)).ToArray()){
                this.Sources[Removed].Timer.Dispose();
                this.Sources.Remove(Removed);
            }
            foreach(var Source in Wanted){
                if(!this.Sources.ContainsKey(Source)){
                    var Added=new Entry(Source);
                    Added.Timer=new Timer(this.Elapsed,Added,Timeout.Infinite,Timeout.Infinite);
                    Added.Done=ReadFingerprint(Source);
                    this.Sources.Add(Source,Added);
                }
            }
            var Needed=this.Sources.Keys.Select(Key=>Path.GetDirectoryName(Key)!).ToHashSet(PathComparer);
            foreach(var Folder in this.Folders.Keys.Where(Key=>!Needed.Contains(Key)).ToArray()){
                this.Folders[Folder].Dispose();
                this.Folders.Remove(Folder);
            }
            foreach(var Folder in Needed){
                if(this.Folders.ContainsKey(Folder)){continue;}
                var Watcher=this.StartFolder(Folder);
                if(Watcher==null){
                    Unwatched.AddRange(this.Sources.Keys.Where(Key=>PathComparer.Equals(Path.GetDirectoryName(Key),Folder)));
                }else{
                    this.Folders.Add(Folder,Watcher);
                }
            }
        }
        return Unwatched.Order(PathComparer).ToArray();
    }

    /// <summary>内容が変わっていなくても再取り込みを依頼する。手動の再取り込みに使う。</summary>
    public void Request(string PathName)=>this.Schedule(Path.GetFullPath(PathName),Force:true,Delay:TimeSpan.Zero);

    /// <summary>
    /// 保存したかもしれない時点を知らせる。Blender の終了時など、通知を受け取れない環境への補助に使う。
    /// 内容が変わっていなければ依頼しない。
    /// </summary>
    public void Notify(string PathName)=>this.Schedule(Path.GetFullPath(PathName),Force:false,Delay:this.Quiet);

    public void Dispose(){
        lock(this.Gate){
            if(this.Disposed){return;}
            this.Disposed=true;
            foreach(var Watcher in this.Folders.Values){Watcher.Dispose();}
            foreach(var Source in this.Sources.Values){Source.Timer.Dispose();}
            this.Folders.Clear();
            this.Sources.Clear();
        }
        // 実行中の取り込みが参照するため、取消だけ行い破棄しない。
        this.Lifetime.Cancel();
    }

    private static StringComparer CreatePathComparer(){
        if(OperatingSystem.IsWindows()){
            return StringComparer.OrdinalIgnoreCase;
        }
        return StringComparer.Ordinal;
    }

    private FileSystemWatcher? StartFolder(string Folder){
        if(!Directory.Exists(Folder)){return null;}
        try{
            var Watcher=new FileSystemWatcher(Folder){
                IncludeSubdirectories=false,
                NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size
            };
            Watcher.Changed+=(_,Args)=>this.Notify(Args.FullPath);
            Watcher.Created+=(_,Args)=>this.Notify(Args.FullPath);
            Watcher.Renamed+=(_,Args)=>this.Notify(Args.FullPath);
            // 通知があふれた場合は、そのフォルダーの全ファイルを指紋で確かめ直す。
            Watcher.Error+=(_,_)=>{
                foreach(var Source in this.SourcesIn(Folder)){this.Notify(Source);}
            };
            Watcher.EnableRaisingEvents=true;
            return Watcher;
        }catch(Exception Error)when(Error is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException){
            return null;
        }
    }

    private string[] SourcesIn(string Folder){
        lock(this.Gate){
            return this.Sources.Keys.Where(Key=>PathComparer.Equals(Path.GetDirectoryName(Key),Folder)).ToArray();
        }
    }

    private void Schedule(string PathName,bool Force,TimeSpan Delay){
        lock(this.Gate){
            if(this.Disposed||!this.Sources.TryGetValue(PathName,out var Source)){return;}
            Source.Force|=Force;
            if(Source.Running){
                Source.Pending=true;
                return;
            }
            Source.Timer.Change(Delay,Timeout.InfiniteTimeSpan);
        }
    }

    private void Elapsed(object? State){
        var Source=(Entry)State!;
        Fingerprint? Seen;
        bool Force;
        lock(this.Gate){
            if(this.Disposed||!this.Sources.TryGetValue(Source.Path,out var Current)||!ReferenceEquals(Current,Source)||Source.Running){return;}
            if(IsBeingWritten(Source.Path)){
                Source.Timer.Change(this.Quiet,Timeout.InfiniteTimeSpan);
                return;
            }
            Seen=ReadFingerprint(Source.Path);
            Force=Source.Force;
            if(Seen==null||(!Force&&Seen==Source.Done)){return;}
            Source.Force=false;
            Source.Pending=false;
            Source.Running=true;
            // 依頼前の指紋を記録する。取り込み中に保存されれば指紋が変わり、次の通知で再び依頼する。
            Source.Done=Seen;
        }
        _=this.Run(Source);
    }

    private async Task Run(Entry Source){
        try{
            await this.Changed(Source.Path,this.Lifetime.Token).ConfigureAwait(false);
        }catch(OperationCanceledException)when(this.Lifetime.IsCancellationRequested){
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Failed(Source.Path,Error);
        }finally{
            lock(this.Gate){
                Source.Running=false;
                if(Source.Pending&&!this.Disposed&&this.Sources.TryGetValue(Source.Path,out var Current)&&ReferenceEquals(Current,Source)){
                    Source.Pending=false;
                    Source.Timer.Change(this.Quiet,Timeout.InfiniteTimeSpan);
                }
            }
        }
    }

    private static bool IsBeingWritten(string PathName){
        try{
            using var Stream=new FileStream(PathName,FileMode.Open,FileAccess.Read,FileShare.Read);
            return false;
        }catch(FileNotFoundException){
            return false;
        }catch(DirectoryNotFoundException){
            return false;
        }catch(IOException){
            return true;
        }catch(UnauthorizedAccessException){
            return true;
        }
    }

    private static Fingerprint? ReadFingerprint(string PathName){
        var Info=new FileInfo(PathName);
        if(!Info.Exists){return null;}
        return new(Info.Length,Info.LastWriteTimeUtc);
    }

    private readonly record struct Fingerprint(long Length,DateTime WrittenUtc);

    private sealed class Entry(string PathName){
        public readonly string Path=PathName;
        public Timer Timer=null!;
        public Fingerprint? Done;
        public bool Running;
        public bool Pending;
        public bool Force;
    }
}
