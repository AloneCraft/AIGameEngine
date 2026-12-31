using Microsoft.UI.Xaml.Media;

namespace AIGameEngine.Studio;

/// <summary>Studio の色、間隔、部品の形。大きさの値は <see cref="UiScale"/> から入れる。</summary>
public sealed partial class StudioTheme:ResourceDictionary{
    private static StudioTheme? Instance;
    /// <summary>コードから色を取り出すための共有の 1 つ。</summary>
    internal static StudioTheme Shared=>Instance??=new StudioTheme();

    public StudioTheme(){
        this.ApplyScale();
        this.InitializeComponent();
    }

    internal void ApplyScale(){
        this["UiText"]=UiScale.Text;
        this["UiSmall"]=UiScale.Small;
        this["UiCode"]=UiScale.Code;
        this["UiTitle"]=UiScale.Title;
        this["UiTitleLine"]=UiScale.Size(22);
        this["UiTabText"]=UiScale.TabText;
        this["UiTabHeight"]=UiScale.Tab;
        this["UiTabLine"]=UiScale.Tab-2;
        this["UiLine"]=UiScale.Line;
        this["UiListRow"]=UiScale.ListRow;
        this["UiRow"]=UiScale.Row;
        // ダイアログは情報を詰める場所ではないので、ボタンを高く、幅を抑える。
        this["UiDialogRow"]=UiScale.Size(42);
        this["UiDialogWidth"]=UiScale.Size(176);
        // ボタンを 2px の間隔で中央にまとめるときの、並び全体の幅。
        this["UiDialogTwo"]=UiScale.Size(176)*2+UiScale.Gap;
        this["UiDialogThree"]=UiScale.Size(176)*3+UiScale.Gap*2;
        this["UiIcon"]=UiScale.Icon;
        this["UiPopup"]=UiScale.ListRow*12;
        this["UiFont"]=Font;
        this["UiCodeFont"]=CodeFont;
    }

    private static readonly FontFamily Font=new(FindFont());
    private static readonly FontFamily CodeFont=new(FindCodeFont());

    /// <summary>OS にある等幅のフォントを使う。名前を並べても先頭しか見られないため、1 つに決める。</summary>
    private static string FindCodeFont(){
        if(OperatingSystem.IsWindows()){
            var Folder=Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            if(File.Exists(Path.Combine(Folder,"CascadiaMono.ttf"))){return "Cascadia Mono";}
            return "Consolas";
        }
        if(OperatingSystem.IsMacOS()){return "Menlo";}
        return "monospace";
    }

    /// <summary>同梱した Noto Sans JP を使う。別の実行ファイルから参照されたときは、置き場所の名前が 1 段増える。</summary>
    private static string FindFont(){
        const string Local="Assets/Fonts/NotoSansJP.ttf";
        foreach(var Name in new[]{Local,"Studio.Desktop/"+Local}){
            if(File.Exists(Path.Combine(AppContext.BaseDirectory,Name))){return "ms-appx:///"+Name+"#Noto Sans JP";}
        }
        return "Noto Sans JP, Yu Gothic UI";
    }
}
