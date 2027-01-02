using System.Diagnostics;
using static AIGameEngine.Contracts.UiText;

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
            throw new IOException(T("新しい中身に入れ替えられません。前の版を残しました。ほかのプログラムが使っていないか確かめて、もう一度行ってください。\n","Cannot swap in the new contents. The previous version was kept. Make sure no other program is using them and try again.\n","No se pudo sustituir por el contenido nuevo. Se conservó la versión anterior. Compruebe que ningún otro programa lo use e inténtelo de nuevo.\n","无法替换为新内容。已保留旧版本。请确认没有其他程序在使用，然后重试。\n","새 내용으로 바꿀 수 없습니다. 이전 버전을 남겼습니다. 다른 프로그램이 사용 중인지 확인하고 다시 해 주세요.\n")+this.Next,Error);
        }
        // 替わった後なので、前の中身を消せなくても失敗ではない。次の Begin が消す。
        try{if(Had){Directory.Delete(this.Old,recursive:true);}}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){Trace.WriteLine(Error.Message);}
    }
}
