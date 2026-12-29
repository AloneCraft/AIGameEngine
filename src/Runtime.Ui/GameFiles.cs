using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Runtime.Windows;

/// <summary>
/// ゲームと一緒に配る、音、画面用の絵、字体、画面と見た目のファイルを読む。道は <c>Assets/…</c> か <c>Fonts/…</c> で、どの環境でも同じ。
/// Windows はゲームの隣のファイルを読む。Android とブラウザーは、ビルドで DLL に埋め込んだ物（<c>CSharpGameEngine.PortableContent.targets</c>）を先に探す。
/// </summary>
internal static class GameFiles {
    /// <summary>無ければ null。</summary>
    internal static byte[]?Read(string Path){
        if(Path.Length==0){ return null; }
        using var Embedded=Open(Path);
        if(Embedded is not null){
            var Bytes=new byte[Embedded.Length];
            Embedded.ReadExactly(Bytes);
            return Bytes;
        }
        var Full=ContentRoot.Resolve(Path);
        if(!File.Exists(Full)){ return null; }
        return File.ReadAllBytes(Full);
    }
    /// <summary>書き変わったかを調べるための印。無いファイルと、書き変わらないファイルは、いつも同じ印になる。</summary>
    internal static (DateTime Time,long Length)StampOf(string Path){
        if(Path.Length==0){ return default; }
        using var Embedded=Open(Path);
        if(Embedded is not null){ return (default,Embedded.Length); }
        var File=new FileInfo(ContentRoot.Resolve(Path));
        if(!File.Exists){ return default; }
        return (File.LastWriteTimeUtc,File.Length);
    }
    private static Stream?Open(string Path)=>RuntimeResourceLoader.OpenEmbedded("Cge.Files/"+Path.Replace('\\','/'));
}
