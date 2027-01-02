using System.Security.Cryptography;
using System.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 履歴が戻すファイルの中身の置き場。同じ中身は 1 つだけ持ち、名前は中身の SHA-256 にする。
/// 大きいモデルや音も、履歴の JSON には入れずにここへ置く。
/// </summary>
internal sealed class DccHistoryStore(string Folder){
    /// <summary>これより大きいファイルは控えない。戻すときに「控えがない」と知らせる。</summary>
    internal long MaxFileBytes{get;set;}=256L<<20;
    /// <summary>置いてある量。最初に使うときに数える。</summary>
    private long? Total;
    private readonly Lock Gate=new();

    internal long TotalBytes{
        get{
            lock(this.Gate){return this.Total??=this.Files().Sum(static Item=>Item.Length);}
        }
    }

    /// <summary>別のプログラムも置き場に書いたので、数え直す。</summary>
    internal void Recount(){
        lock(this.Gate){this.Total=null;}
    }

    private string PathOf(string Stamp)=>Path.Combine(Folder,Stamp[..2],Stamp);
    private IEnumerable<FileInfo> Files(){
        var Root=new DirectoryInfo(Folder);
        if(!Root.Exists){return [];}
        return Root.EnumerateFiles("*",SearchOption.AllDirectories);
    }
    private static bool IsStamp(string Stamp)=>Stamp.Length==64&&Stamp.All(char.IsAsciiHexDigitLower);

    /// <summary>その中身の控えがあるか。</summary>
    internal bool Has(string Stamp)=>IsStamp(Stamp)&&System.IO.File.Exists(this.PathOf(Stamp));

    internal string PutText(string Text)=>this.Put(Encoding.UTF8.GetBytes(Text));

    internal string Put(byte[] Bytes){
        var Stamp=Convert.ToHexStringLower(SHA256.HashData(Bytes));
        if(Bytes.LongLength<=this.MaxFileBytes&&!this.Has(Stamp)){this.Keep(Stamp,Target=>System.IO.File.WriteAllBytes(Target,Bytes),Bytes.LongLength);}
        return Stamp;
    }

    /// <summary>ファイルの中身を控えて、印を返す。ファイルがなければ null。大きすぎる物は、印だけを返して控えない。</summary>
    internal string? PutFile(string FullPath){
        if(!System.IO.File.Exists(FullPath)){return null;}
        if(new FileInfo(FullPath).Length<=this.MaxFileBytes){return this.Put(System.IO.File.ReadAllBytes(FullPath));}
        return StampOf(FullPath);
    }

    /// <summary>ファイルの中身の印。ファイルがなければ null。</summary>
    internal static string? StampOf(string FullPath){
        if(!System.IO.File.Exists(FullPath)){return null;}
        using var Stream=System.IO.File.OpenRead(FullPath);
        return Convert.ToHexStringLower(SHA256.HashData(Stream));
    }

    private void Keep(string Stamp,Action<string> Write,long Length){
        var Target=this.PathOf(Stamp);
        Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        var Temporary=Target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            Write(Temporary);
            System.IO.File.Move(Temporary,Target,overwrite:true);
        }finally{System.IO.File.Delete(Temporary);}
        lock(this.Gate){
            if(this.Total!=null){this.Total+=Length;}
        }
    }

    /// <summary>控えた中身。なければ null。壊れていれば、戻すのに使えないので例外にする。</summary>
    internal byte[]? Read(string Stamp){
        if(!this.Has(Stamp)){return null;}
        var Bytes=System.IO.File.ReadAllBytes(this.PathOf(Stamp));
        if(Convert.ToHexStringLower(SHA256.HashData(Bytes))!=Stamp){throw new InvalidDataException(T("履歴の控えが壊れています。","The history backup is corrupted.","La copia del historial está dañada.","历史备份已损坏。","기록 백업이 손상되었습니다."));}
        return Bytes;
    }

    internal string? ReadText(string Stamp){
        if(this.Read(Stamp) is not {} Bytes){return null;}
        using var Reader=new StreamReader(new MemoryStream(Bytes),Encoding.UTF8,true);
        return Reader.ReadToEnd();
    }

    /// <summary>使っている物だけを残し、ほかを消す。</summary>
    internal void KeepOnly(IReadOnlySet<string> Used){
        long Left=0;
        foreach(var Item in this.Files().ToArray()){
            if(Used.Contains(Item.Name)){
                Left+=Item.Length;
                continue;
            }
            try{Item.Delete();}
            catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){Left+=Item.Length;}
        }
        lock(this.Gate){this.Total=Left;}
    }
}
