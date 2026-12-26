using System.Diagnostics;

namespace AIGameEngine.Authoring;

/// <summary>
/// 前の版の道具がゲームの <c>.cge</c> に残した、もう使わない生成物を片付ける。
/// 消すのは、ここに名前がある、道具が自分で作ったフォルダーだけ。作者のファイルと、試遊の記録には触れない。
/// </summary>
public static class GameLeftovers {
    /// <summary>
    /// <c>game-view</c> は 3D 画面用のゲーム全体の写し。今はメモリから渡す。
    /// <c>browser-preview</c> はブラウザーでの「実行」のたびに発行したもの。今は <c>browser-live</c> を使い回す。
    /// </summary>
    private static readonly string[] Unused=["game-view","browser-preview"];
    private const string Removing="removing-";

    /// <summary>消せた分の大きさ（バイト）を返す。使用中のものは残し、次の機会に試す。</summary>
    public static long Remove(GameWorkspace Workspace,string Name){
        var Folder=new DirectoryInfo(Path.Combine(Workspace.GameDirectory(Name),".cge"));
        if(!Folder.Exists){return 0;}
        var Freed=0L;
        // 前に消している途中で終わったものも片付ける。
        foreach(var Item in Folder.EnumerateDirectories().ToArray()){
            var Started=Item.Name.StartsWith(Removing,StringComparison.Ordinal);
            // リンクの先は、ほかの人のフォルダーかもしれない。
            if((!Started&&!Unused.Contains(Item.Name,StringComparer.OrdinalIgnoreCase))||Item.LinkTarget!=null){continue;}
            try{
                // 中のファイルを使っているプロセスがあると、名前を変えられない。一部だけ消して壊すことがない。
                if(!Started){Item.MoveTo(Path.Combine(Folder.FullName,Removing+Guid.NewGuid().ToString("N")));}
                var Size=Item.EnumerateFiles("*",SearchOption.AllDirectories).Sum(File=>File.Length);
                Item.Delete(recursive:true);
                Freed+=Size;
            }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){Trace.WriteLine(Error.Message);}
        }
        return Freed;
    }
}
