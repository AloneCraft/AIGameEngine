using System.Diagnostics;

namespace AIGameEngine.Authoring;

/// <summary>
/// 道具がゲームの <c>.cge</c> に残した、もう使わない生成物を片付ける。
/// 消すのは、ここに名前がある、道具が自分で作ったフォルダーだけ。作者のファイルと、試遊の記録には触れない。
/// </summary>
public static class GameLeftovers {
    /// <summary>
    /// <c>game-view</c> は 3D 画面用のゲーム全体の写し。今はメモリから渡す。
    /// <c>browser-preview</c> はブラウザーでの「実行」のたびに発行したもの。今は <c>browser-live</c> を使い回す。
    /// <c>browser-preview-aot</c> は AOT の「実行」が発行したもの。次の「実行」は最初から作り直すので、配り終えたら要らない。
    /// </summary>
    private static readonly string[] Unused=["game-view","browser-preview","browser-preview-aot"];
    private const string Removing="removing-";

    /// <summary>消せた分の大きさ（バイト）を返す。使用中のものは残し、次の機会に試す。</summary>
    public static long Remove(GameWorkspace Workspace,string Name){
        var Folder=new DirectoryInfo(Path.Combine(Workspace.GameDirectory(Name),".cge"));
        if(!Folder.Exists){return 0;}
        // 発行している途中のものを動かさない。消すのは長くかかるので、名前を変える間だけ鍵を持つ。待っている「実行」を失敗させない。
        using(var Lease=GameWorkspace.TryBuildLock(Folder.FullName)){
            if(Lease==null){return 0;}
            foreach(var Item in Folder.EnumerateDirectories().Where(Item=>Unused.Contains(Item.Name,StringComparer.OrdinalIgnoreCase)&&Item.LinkTarget==null).ToArray()){
                // 中のファイルを使っているプロセスがあると、名前を変えられない。一部だけ消して壊すことがない。
                try{Item.MoveTo(Path.Combine(Folder.FullName,Removing+Guid.NewGuid().ToString("N")));}
                catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){Trace.WriteLine(Error.Message);}
            }
        }
        var Freed=0L;
        // 前に消している途中で終わったものも片付ける。リンクの先は、ほかの人のフォルダーかもしれない。
        foreach(var Item in Folder.EnumerateDirectories(Removing+"*").Where(Item=>Item.LinkTarget==null).ToArray()){
            try{
                var Size=Item.EnumerateFiles("*",SearchOption.AllDirectories).Sum(File=>File.Length);
                Item.Delete(recursive:true);
                Freed+=Size;
            }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){Trace.WriteLine(Error.Message);}
        }
        return Freed;
    }
}
