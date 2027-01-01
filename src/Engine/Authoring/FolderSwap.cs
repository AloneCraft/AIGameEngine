using System.Diagnostics;

namespace AIGameEngine.Authoring;

/// <summary>道具が作るフォルダーを、新しい中身がそろってから入れ替える。途中で失敗しても、前の中身が残る。</summary>
public sealed class FolderSwap(string Place){
    private readonly string Old=Place+"-old";
    /// <summary>新しい中身を作る場所。</summary>
    public string Next{get;}=Place+"-next";

    /// <summary>作り始める前に呼ぶ。前に途中で止まっていたら、前の中身を元の場所へ戻す。</summary>
    public void Begin(){
        if(Directory.Exists(this.Old)){
            if(Directory.Exists(Place)){Directory.Delete(this.Old,recursive:true);}
            else{FolderMove.Run(this.Old,Place);}
        }
        if(Directory.Exists(this.Next)){Directory.Delete(this.Next,recursive:true);}
    }
    /// <summary>新しい中身に替える。ほかのプログラムがファイルを使っていて替えられなければ、前の中身のまま失敗する。</summary>
    public void Finish(){
        var Had=Directory.Exists(Place);
        if(Had){FolderMove.Run(Place,this.Old);}
        try{FolderMove.Run(this.Next,Place);}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
            if(Had){FolderMove.Run(this.Old,Place);}
            throw new IOException("新しい中身に入れ替えられません。前の版を残しました。ほかのプログラムが使っていないか確かめて、もう一度行ってください。\n"+this.Next,Error);
        }
        // 替わった後なので、前の中身を消せなくても失敗ではない。次の Begin が消す。
        try{if(Had){Directory.Delete(this.Old,recursive:true);}}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){Trace.WriteLine(Error.Message);}
    }
}
