using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Reflection;

namespace CSharpGameEngine.EditorPreview.Host;

/// <summary>
/// 「実行」のために、先に起動して待つプロセス。待つ間に、作ってある版を画面に出さずに数コマ描く。
/// .NET がエンジンのコードを機械語にする時間と、描画装置や基本の形を用意する時間が、ここで済む。
/// 標準入力からゲームを受け取ったら、その入口を呼ぶ。1 つのゲームを動かしたら終わる。
/// 呼び出し側は <c>Authoring/PreparedGame.cs</c>。
/// </summary>
internal static class GameRunner {
    /// <param name="Folder">ビルドしたゲームのフォルダー。</param>
    internal static int Run(string Folder,string AssemblyName){
        var Path=System.IO.Path.Combine(Folder,AssemblyName);
        // 日本語の理由を、Studio が読める形で返す。
        Console.SetError(new StreamWriter(Console.OpenStandardError(),new System.Text.UTF8Encoding(false)) { AutoFlush=true });
        // ゲームは、自分のフォルダーから起動されたつもりで素材を探す。
        AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY",System.IO.Path.EndsInDirectorySeparator(Folder)?Folder:Folder+System.IO.Path.DirectorySeparatorChar);
        Environment.CurrentDirectory=Folder;
        GameAssemblies.Prepare(Path);
        if(Environment.GetEnvironmentVariable("CGE_GRAPHICS_ADAPTER") is null or "" or "hardware"){
            // 用意できなくても、ゲームの側で同じことを試して、理由を出す。
            try { GraphicsKeeper.Keep(UseWarp:false); } catch(Exception Error){ Console.Error.WriteLine(Error.Message); }
        }
        using var From=Console.OpenStandardInput();
        var Length=new byte[8];
        var Asked=Task.Run(()=>From.ReadAtLeast(Length,Length.Length,throwOnEndOfStream:false));
        try { Warm(Path,Folder,Asked); }
        catch(Exception Error)when(Error is not OutOfMemoryException){ Console.Error.WriteLine($"The game was not warmed up: {Error.Message}"); }
        // 使われないまま Studio が閉じた。
        if(Asked.GetAwaiter().GetResult()<Length.Length){ return 0; }
        var Assembly=new byte[BinaryPrimitives.ReadInt32LittleEndian(Length)];
        var Symbols=new byte[BinaryPrimitives.ReadInt32LittleEndian(Length.AsSpan(4))];
        From.ReadExactly(Assembly);
        From.ReadExactly(Symbols);
        if(Assembly.Length==0){ (Assembly,Symbols)=GameAssemblies.ReadFiles(Path); }
        var Entry=GameAssemblies.Load(Path,Assembly,Symbols).Game.EntryPoint??throw new InvalidOperationException("The game has no entry point.");
        try {
            var Result=Entry.Invoke(null,BindingFlags.DoNotWrapExceptions,null,Entry.GetParameters().Length==0?[]:[Array.Empty<string>()],null);
            if(Result is Task Running){ Running.GetAwaiter().GetResult(); }
            return Result is int Code?Code:Result is Task<int> { Result:var Later }?Later:Environment.ExitCode;
        } catch(Exception Error)when(!System.Diagnostics.Debugger.IsAttached){
            Console.Error.WriteLine(Error);
            return 1;
        } finally { Console.Out.Flush(); }
    }
    private static void Warm(string Path,string Folder,Task Asked){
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
