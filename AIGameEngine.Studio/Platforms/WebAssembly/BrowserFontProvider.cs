using Uno.UI.Composition.Drawing;
using Windows.Storage;
using Windows.UI.Text;

namespace AIGameEngine.Studio;

internal sealed class BrowserFontProvider(IFontProvider Inner):IFontProvider{
    private const string Family="Noto Sans JP";
    private readonly Lazy<Task<IFontFile?>> JapaneseFile=new(()=>LoadJapaneseFile(Inner));
    private readonly Dictionary<(FontWeight,FontStretch,FontStyle,float),IFont?> JapaneseFonts=[];

    public IFont? CreateFont(byte[] Data,string? FamilyNameHint,FontWeight Weight,FontStretch Stretch,FontStyle Style,float Size)=>
        Inner.CreateFont(Data,FamilyNameHint,Weight,Stretch,Style,Size);

    public IFontFile LoadFontFile(Stream Stream)=>Inner.LoadFontFile(Stream);

    public IFont? MatchFamily(string Name,FontWeight Weight,FontStretch Stretch,FontStyle Style,float Size)=>
        Inner.MatchFamily(Name,Weight,Stretch,Style,Size);

    public ValueTask<IFont?> MatchFamilyAsync(string Name,FontWeight Weight,FontStretch Stretch,FontStyle Style,float Size)=>
        Inner.MatchFamilyAsync(Name,Weight,Stretch,Style,Size);

    public IFont GetDefaultFont(FontWeight Weight,FontStretch Stretch,FontStyle Style,float Size)=>
        Inner.GetDefaultFont(Weight,Stretch,Style,Size);

    public async ValueTask<IFont?> MatchCharacterAsync(int Codepoint,FontWeight Weight,FontStretch Stretch,FontStyle Style,float Size){
        // Japanese punctuation, kana, Han ideographs and CJK compatibility forms.
        if(Codepoint is >=0x3000 and <=0x30ff or >=0x31f0 and <=0x31ff
            or >=0x3400 and <=0x9fff or >=0xf900 and <=0xfaff or >=0xff00 and <=0xffef
            or >=0x1b000 and <=0x1b16f or >=0x20000 and <=0x323af){
            if(await this.JapaneseFile.Value is { } File){
                var Key=(Weight,Stretch,Style,Size);
                IFont? Font;
                lock(this.JapaneseFonts){
                    if(!this.JapaneseFonts.TryGetValue(Key,out Font)){
                        Font=File.CreateFont(Family,Weight,Stretch,Style,Size);
                        this.JapaneseFonts.Add(Key,Font);
                    }
                }
                if(Font?.ContainsGlyph(Codepoint)==true){return Font;}
            }
        }
        return await Inner.MatchCharacterAsync(Codepoint,Weight,Stretch,Style,Size);
    }

    private static async Task<IFontFile?> LoadJapaneseFile(IFontProvider Provider){
        try{
            var File=await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/Fonts/NotoSansJP.ttf"));
            using var Stream=await File.OpenStreamForReadAsync();
            return Provider.LoadFontFile(Stream);
        }catch(IOException Error){
            System.Diagnostics.Trace.TraceWarning("Noto Sans JP: "+Error.Message);
            return null;
        }
    }
}
