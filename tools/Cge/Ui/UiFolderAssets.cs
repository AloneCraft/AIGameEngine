using CSharpGameEngine.Core;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Ui.Cli;
/// <summary>ディスクの上の素材。</summary>
/// <param name="Find"><c>Assets/</c> から始まる道から、ファイルの場所を探す。無ければ <see langword="null"/>。</param>
internal sealed class UiFolderAssets(Func<string,string?>Find):IUiAssets {
    private readonly Dictionary<string,UiFontFacts?>Fonts=new(StringComparer.Ordinal);
    public bool Exists(string Path)=>File.Exists(Find(Path));
    public UiFontFacts?Font(string Path){
        if(this.Fonts.TryGetValue(Path,out var Known)){ return Known; }
        UiFontFacts?Facts=null;
        if(Find(Path) is { }File&&UiCommand.ReadFile(File) is { }Bytes){
            try {
                var Atlas=FontAtlas.Parse(Bytes.Span);
                Facts=new(Atlas.SpreadEm,Letter=>Atlas.TryGetGlyph(Letter,out _));
            } catch(Exception Failure) when(Failure is ArgumentException or FormatException){
                // null を返すと、検査が「読めない字体」として知らせる。
            }
        }
        this.Fonts.Add(Path,Facts);
        return Facts;
    }
}
