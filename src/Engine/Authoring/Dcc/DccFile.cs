using System.Text;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 道具のコードで <c>File</c> と書くと、<see cref="System.IO.File"/> の代わりにこちらが使われる。
/// 書く直前の中身を <see cref="DccFileLog"/> に控えるので、どの道具が書いたファイルも、履歴から戻せる。
/// 道具ごとに履歴を気にする必要はない。控えを取らずに書くときだけ、<c>System.IO.File</c> と書く。
/// </summary>
internal static class File{
    public static bool Exists(string? Path_)=>System.IO.File.Exists(Path_);
    public static string ReadAllText(string Path_)=>System.IO.File.ReadAllText(Path_);
    public static string ReadAllText(string Path_,Encoding Encoding_)=>System.IO.File.ReadAllText(Path_,Encoding_);
    public static byte[] ReadAllBytes(string Path_)=>System.IO.File.ReadAllBytes(Path_);
    public static string[] ReadAllLines(string Path_)=>System.IO.File.ReadAllLines(Path_);
    public static string[] ReadAllLines(string Path_,Encoding Encoding_)=>System.IO.File.ReadAllLines(Path_,Encoding_);
    public static IEnumerable<string> ReadLines(string Path_)=>System.IO.File.ReadLines(Path_);
    public static IEnumerable<string> ReadLines(string Path_,Encoding Encoding_)=>System.IO.File.ReadLines(Path_,Encoding_);
    public static Task<string> ReadAllTextAsync(string Path_,CancellationToken Token=default)=>System.IO.File.ReadAllTextAsync(Path_,Token);
    public static Task<byte[]> ReadAllBytesAsync(string Path_,CancellationToken Token=default)=>System.IO.File.ReadAllBytesAsync(Path_,Token);
    public static FileStream OpenRead(string Path_)=>System.IO.File.OpenRead(Path_);
    public static StreamReader OpenText(string Path_)=>System.IO.File.OpenText(Path_);
    public static FileAttributes GetAttributes(string Path_)=>System.IO.File.GetAttributes(Path_);
    public static DateTime GetLastWriteTime(string Path_)=>System.IO.File.GetLastWriteTime(Path_);
    public static DateTime GetLastWriteTimeUtc(string Path_)=>System.IO.File.GetLastWriteTimeUtc(Path_);

    public static void WriteAllText(string Path_,string? Text){DccFileLog.BeforeWrite(Path_);System.IO.File.WriteAllText(Path_,Text);}
    public static void WriteAllText(string Path_,string? Text,Encoding Encoding_){DccFileLog.BeforeWrite(Path_);System.IO.File.WriteAllText(Path_,Text,Encoding_);}
    public static void WriteAllBytes(string Path_,byte[] Bytes){DccFileLog.BeforeWrite(Path_);System.IO.File.WriteAllBytes(Path_,Bytes);}
    public static void WriteAllLines(string Path_,IEnumerable<string> Lines){DccFileLog.BeforeWrite(Path_);System.IO.File.WriteAllLines(Path_,Lines);}
    public static void WriteAllLines(string Path_,IEnumerable<string> Lines,Encoding Encoding_){DccFileLog.BeforeWrite(Path_);System.IO.File.WriteAllLines(Path_,Lines,Encoding_);}
    public static void AppendAllText(string Path_,string? Text){DccFileLog.BeforeWrite(Path_);System.IO.File.AppendAllText(Path_,Text);}
    public static Task WriteAllTextAsync(string Path_,string? Text,CancellationToken Token=default){DccFileLog.BeforeWrite(Path_);return System.IO.File.WriteAllTextAsync(Path_,Text,Token);}
    public static Task WriteAllBytesAsync(string Path_,byte[] Bytes,CancellationToken Token=default){DccFileLog.BeforeWrite(Path_);return System.IO.File.WriteAllBytesAsync(Path_,Bytes,Token);}
    public static FileStream Create(string Path_){DccFileLog.BeforeWrite(Path_);return System.IO.File.Create(Path_);}
    public static FileStream OpenWrite(string Path_){DccFileLog.BeforeWrite(Path_);return System.IO.File.OpenWrite(Path_);}
    public static StreamWriter CreateText(string Path_){DccFileLog.BeforeWrite(Path_);return System.IO.File.CreateText(Path_);}
    public static FileStream Open(string Path_,FileMode Mode,FileAccess Access=FileAccess.ReadWrite,FileShare Share=FileShare.None){
        if(Access!=FileAccess.Read){DccFileLog.BeforeWrite(Path_);}
        return System.IO.File.Open(Path_,Mode,Access,Share);
    }
    public static void Copy(string From,string To,bool overwrite=false){DccFileLog.BeforeWrite(To);System.IO.File.Copy(From,To,overwrite);}
    public static void Move(string From,string To,bool overwrite=false){
        DccFileLog.BeforeWrite(From);
        DccFileLog.BeforeWrite(To);
        System.IO.File.Move(From,To,overwrite);
    }
    public static void Replace(string From,string To,string? Backup){
        DccFileLog.BeforeWrite(From);
        DccFileLog.BeforeWrite(To);
        System.IO.File.Replace(From,To,Backup);
    }
    public static void Delete(string Path_){DccFileLog.BeforeWrite(Path_);System.IO.File.Delete(Path_);}
    public static void SetLastWriteTimeUtc(string Path_,DateTime Time)=>System.IO.File.SetLastWriteTimeUtc(Path_,Time);
}
