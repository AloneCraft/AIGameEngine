using System.Buffers.Binary;
using System.Security.Cryptography;
namespace CSharpGameEngine.Core;
/// <summary>
/// ゲームの記録を番号の付いた枠に書く。書きかけで止まっても前の記録が残り、壊れた記録や版の違う記録は読めたことにしない。
/// 中身の形はゲームが決め、<see cref="Version"/> で区別する。
/// </summary>
public sealed class SaveSlots {
    public const int Slots=100;
    public const int MaximumBytes=64*1024*1024;
    private const int HeaderSize=4+4+4+32;
    private static ReadOnlySpan<byte>Magic=>"CGSV"u8;
    public SaveSlots(string Folder,int Version){
        ArgumentException.ThrowIfNullOrWhiteSpace(Folder);
        this.Folder=Folder;
        this.Version=Version;
    }
    public string Folder { get; }
    public int Version { get; }
    /// <summary>利用者ごとの保存場所の下に、ゲームの名前の付いた場所を作る。</summary>
    public static SaveSlots ForGame(string Game,int Version){
        ArgumentException.ThrowIfNullOrWhiteSpace(Game);
        return new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CgeSaves",Game),Version);
    }
    public string PathOf(int Slot){
        ArgumentOutOfRangeException.ThrowIfNegative(Slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(Slot,Slots);
        return Path.Combine(this.Folder,$"slot{Slot:D2}.sav");
    }
    public bool Exists(int Slot)=>this.TryRead(Slot,out _);
    /// <summary>書けなければ false。前の記録は残る。</summary>
    public bool TryWrite(int Slot,ReadOnlySpan<byte>Content){
        var Target=this.PathOf(Slot);
        if(Content.Length>MaximumBytes){ return false; }
        var Bytes=new byte[HeaderSize+Content.Length];
        Magic.CopyTo(Bytes);
        BinaryPrimitives.WriteInt32LittleEndian(Bytes.AsSpan(4),this.Version);
        BinaryPrimitives.WriteInt32LittleEndian(Bytes.AsSpan(8),Content.Length);
        SHA256.HashData(Content,Bytes.AsSpan(12,32));
        Content.CopyTo(Bytes.AsSpan(HeaderSize));
        var Temporary=Target+".tmp";
        try {
            Directory.CreateDirectory(this.Folder);
            File.WriteAllBytes(Temporary,Bytes);
            File.Move(Temporary,Target,true);
            return true;
        } catch(Exception Error) when(Error is IOException or UnauthorizedAccessException){
            return false;
        }
    }
    public bool TryRead(int Slot,out byte[]Content){
        Content=[];
        var Source=this.PathOf(Slot);
        byte[]Bytes;
        try {
            var Info=new FileInfo(Source);
            if(!Info.Exists||Info.Length<HeaderSize||Info.Length>MaximumBytes+HeaderSize){ return false; }
            Bytes=File.ReadAllBytes(Source);
        } catch(Exception Error) when(Error is IOException or UnauthorizedAccessException){
            return false;
        }
        if(!Bytes.AsSpan(0,4).SequenceEqual(Magic)||BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(4))!=this.Version
            ||BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(8))!=Bytes.Length-HeaderSize){ return false; }
        Span<byte>Hash=stackalloc byte[32];
        SHA256.HashData(Bytes.AsSpan(HeaderSize),Hash);
        if(!Hash.SequenceEqual(Bytes.AsSpan(12,32))){ return false; }
        Content=Bytes[HeaderSize..];
        return true;
    }
}
