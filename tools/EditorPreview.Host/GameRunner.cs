using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Reflection;

namespace AIGameEngine.EditorPreview.Host;

/// <summary>
/// 「実行」のために、先に起動して待つプロセス。待つ間に、作ってある版を画面に出さずに数コマ描く。
/// .NET がエンジンのコードを機械語にする時間と、描画装置や基本の形を用意する時間が、ここで済む。
/// 標準入力からゲームを受け取ったら、その入口を呼ぶ。1 つのゲームを動かしたら終わる。
/// 呼び出し側は <c>Authoring/PreparedGame.cs</c>。
/// </summary>
internal static class GameRunner {
    /// <summary>準備の描画が終わらないので、ゲームを始めずに終わった。<c>PreparedGame.NeverReady</c> と同じ値。</summary>
    private const int NeverReady=3071;
    /// <summary>違いだけの版を当てられない。<c>PreparedGame.NeedsWhole</c> と同じ値。</summary>
    private const int NeedsWhole=3072;
    /// <summary>ゲームを受け取ってから、準備の描画が終わるのを待つ時間。</summary>
    private static readonly TimeSpan WarmLimit=TimeSpan.FromSeconds(15);
    /// <param name="Folder">ビルドしたゲームのフォルダー。</param>
    /// <param name="Warm">待つ間に、作ってある版を描いておく。</param>
    internal static int Run(string Folder,string AssemblyName,bool Warm){
        var Path=System.IO.Path.Combine(Folder,AssemblyName);
        // 日本語の理由を、Studio が読める形で返す。
        var Errors=new StreamWriter(Console.OpenStandardError(),new System.Text.UTF8Encoding(false)) { AutoFlush=true };
        // 準備で描くのは前の版なので、その誤りを、渡されたゲームのものとして見せない。
        Console.SetError(TextWriter.Null);
        // ゲームは、自分のフォルダーから起動されたつもりで素材を探す。
        AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY",System.IO.Path.EndsInDirectorySeparator(Folder)?Folder:Folder+System.IO.Path.DirectorySeparatorChar);
        Environment.CurrentDirectory=Folder;
        // 渡す側を待たせないように、準備と並んで受け取る。
        var Asked=Task.Run(ReadGame);
        GameAssemblies.Prepare(Path);
        // 描画の検査を使うときは、ゲームが検査付きの装置を作る。先に普通の装置を作ると、それができなくなる。
        if(Environment.GetEnvironmentVariable("CGE_GRAPHICS_ADAPTER") is null or "" or "hardware"&&Environment.GetEnvironmentVariable("CGE_D3D12_DEBUG_LAYER")!="1"){
            // 用意できなくても、ゲームの側で同じことを試して、理由を出す。
            try { GraphicsKeeper.Keep(UseWarp:false); } catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){ System.Diagnostics.Trace.WriteLine(Error.Message); }
            if(Warm){
                var Warming=Task.Factory.StartNew(()=>{
                    try { WarmUp(Path,Folder,Asked); }
                    catch(Exception Error)when(Error is not OutOfMemoryException){ System.Diagnostics.Trace.WriteLine($"The game was not warmed up: {Error.Message}"); }
                },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
                Task.WaitAny(Warming,Asked);
                // 作ってある版に終わらない処理があっても、直した版を始められるようにする。
                if(Asked.IsCompleted&&!Warming.Wait(WarmLimit)){ Environment.Exit(NeverReady); }
            }
        }
        // 使われないまま Studio が閉じた。
        if(Asked.GetAwaiter().GetResult() is not [var Assembly,var Symbols,var Metadata,var Bodies,var Lines]){ return 0; }
        Console.SetError(Errors);
        if(Assembly.Length==0){ (Assembly,Symbols)=GameAssemblies.ReadFiles(Path); }
        // 解放できる枠に入れた dll には、違いを当てられない。ここで動かすのは 1 つだけなので、解放しない。
        var Game=GameAssemblies.Load(Path,Assembly,Symbols,Collectible:false).Game;
        Func<Exception,string>Describe=static Error=>Error.ToString();
        if(Metadata.Length>0){
            try { System.Reflection.Metadata.MetadataUpdater.ApplyUpdate(Game,Metadata,Bodies,Lines); }
            catch(Exception Error)when(Error is InvalidOperationException or NotSupportedException){
                Console.Error.WriteLine(Error);
                return NeedsWhole;
            }
            var Lost=new DeltaLines(Game.ManifestModule,Lines);
            Describe=Lost.Describe;
            // 入口のほかのスレッドで止まると、.NET が元の文字を書く。その前に、欠けた行を書く。
            AppDomain.CurrentDomain.UnhandledException+=(_,Args)=>{ if(Args.ExceptionObject is Exception Error){ Console.Error.WriteLine(Describe(Error)); } };
        }
        var Entry=Game.EntryPoint??throw new InvalidOperationException("The game has no entry point.");
        try {
            var Result=Entry.Invoke(null,BindingFlags.DoNotWrapExceptions,null,Entry.GetParameters().Length==0?[]:[Array.Empty<string>()],null);
            if(Result is Task Running){ Running.GetAwaiter().GetResult(); }
            return Result is int Code?Code:Result is Task<int> { Result:var Later }?Later:Environment.ExitCode;
        } catch(Exception Error)when(!System.Diagnostics.Debugger.IsAttached){
            Console.Error.WriteLine(Describe(Error));
            return 1;
        } finally { Console.Out.Flush(); }
    }
    /// <summary>標準入力から、dll、pdb と、それに当てる違い（型の情報、コード、行）を受け取る。相手が閉じたら null。</summary>
    private static byte[][]?ReadGame(){
        using var From=Console.OpenStandardInput();
        var Lengths=new byte[5*sizeof(int)];
        if(From.ReadAtLeast(Lengths,Lengths.Length,throwOnEndOfStream:false)<Lengths.Length){ return null; }
        var Parts=new byte[Lengths.Length/sizeof(int)][];
        for(var Index=0;Index<Parts.Length;Index++){
            Parts[Index]=new byte[BinaryPrimitives.ReadInt32LittleEndian(Lengths.AsSpan(Index*sizeof(int)))];
            From.ReadExactly(Parts[Index]);
        }
        return Parts;
    }
    private static void WarmUp(string Path,string Folder,Task Asked){
        const int Width=640,Height=360,Frames=4;
        if(Asked.IsCompleted){ return; }
        // 自動の試験の設定は、本番の 1 回だけに効かせる。
        var Hidden=Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(static Key=>Key.StartsWith("CGE_AUTOMATION_",StringComparison.Ordinal))
            .ToDictionary(static Key=>Key,Environment.GetEnvironmentVariable);
        foreach(var Key in Hidden.Keys){ Environment.SetEnvironmentVariable(Key,null); }
        try { Draw(); }
        finally { foreach(var (Key,Value) in Hidden){ Environment.SetEnvironmentVariable(Key,Value); } }
        if(!Asked.IsCompleted){ GC.Collect(2,GCCollectionMode.Aggressive,blocking:true,compacting:true); }
        void Draw(){
            var Name="AIGameEngine.Warm."+Guid.NewGuid().ToString("N");
            using(MemoryMappedFile.CreateNew(Name,RenderPreviewImage.Capacity))
            using(var Session=RenderPreviewRuntimeSession.OpenUnchecked(new() {
                Width=Width,Height=Height,Scene=new() { Camera=new() { Rotation=[0,0,0,1],FovYRadians=1,NearZ=.1f,FarZ=1000 } },
                RuntimeView=new() { AssemblyPath=Path,ContentDirectory=Folder,ImageName=Name },
            })){
                for(var Frame=0;Frame<Frames&&!Asked.IsCompleted;Frame++){ Session.Render(CaptureForVerification:false); }
            }
        }
    }
}
