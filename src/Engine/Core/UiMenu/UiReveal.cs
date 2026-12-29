using System.Globalization;
using System.Text;
namespace AIGameEngine.Ui;
/// <summary>1 字ずつ出す文の計算。字は、見た目の 1 字ずつに数える。改行は数えない。</summary>
internal static class UiReveal {
    /// <summary>小数の足し算の誤差で、1 字遅れないための幅。</summary>
    private const float Tolerance=0.001f;
    internal static int Count(string Text){
        var Result=0;
        for(var At=0;At<Text.Length;){
            var Length=StringInfo.GetNextTextElementLength(Text,At);
            if(!IsBreak(Text[At])){ Result++; }
            At+=Length;
        }
        return Result;
    }
    /// <summary>先頭から <paramref name="Letters"/> 字まで。</summary>
    internal static string Cut(string Text,int Letters){
        var At=0;
        while(At<Text.Length){
            if(!IsBreak(Text[At])&&Letters--<=0){ break; }
            At+=StringInfo.GetNextTextElementLength(Text,At);
        }
        return Text[..At];
    }
    private static bool IsBreak(char Letter)=>Letter is '\n' or '\r';
    internal static int LettersAt(float Seconds,float PerLetter)=>UiMath.Whole(Seconds/PerLetter+Tolerance);
    /// <summary>文を見分ける数。UTF-8 から FNV-1a の 64 ビットで作るので、どの環境でも、何回動かしても同じになる。0 は「文が無い」に使う。</summary>
    internal static ulong Mark(string Text){
        var Result=global::AIGameEngine.Contracts.Fnv1aHash64.OffsetBasis;
        Span<byte>Bytes=stackalloc byte[4];
        foreach(var Letter in Text.EnumerateRunes()){
            foreach(var Byte in Bytes[..Letter.EncodeToUtf8(Bytes)]){ Result=unchecked((Result^Byte)*global::AIGameEngine.Contracts.Fnv1aHash64.Prime); }
        }
        return Math.Max(Result,1UL);
    }
}
