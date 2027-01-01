using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;

namespace AIGameEngine.Studio;

/// <summary>
/// ボタンや一覧の行に、アイコン・文字・補助の文字を同じ並びで入れる。
/// XAML では <c>ui:Ui.Icon</c> と <c>ui:Ui.Label</c> を付け、コードでは <see cref="Button"/> などを使う。
/// </summary>
public static class Ui{
    public static readonly DependencyProperty IconProperty=Register("Icon");
    public static readonly DependencyProperty LabelProperty=Register("Label");
    /// <summary>右端に薄く出す文字。キー操作や種類を書く。</summary>
    public static readonly DependencyProperty NoteProperty=Register("Note");

    /// <summary>窓のタブや「送信」のように、目立たせる文字の形。指定しなければ本文の大きさにする。</summary>
    public static readonly DependencyProperty LabelStyleProperty=DependencyProperty.RegisterAttached(
        "LabelStyle",typeof(Style),typeof(Ui),new PropertyMetadata(null,(Target,_)=>Compose((ContentControl)Target)));
    public static Style? GetLabelStyle(DependencyObject Target)=>(Style?)Target.GetValue(LabelStyleProperty);
    public static void SetLabelStyle(DependencyObject Target,Style? Value)=>Target.SetValue(LabelStyleProperty,Value);

    private static DependencyProperty Register(string Name)=>DependencyProperty.RegisterAttached(
        Name,typeof(string),typeof(Ui),new PropertyMetadata(null,(Target,_)=>Compose((ContentControl)Target)));

    public static string? GetIcon(DependencyObject Target)=>(string?)Target.GetValue(IconProperty);
    public static void SetIcon(DependencyObject Target,string? Value)=>Target.SetValue(IconProperty,Value);
    public static string? GetLabel(DependencyObject Target)=>(string?)Target.GetValue(LabelProperty);
    public static void SetLabel(DependencyObject Target,string? Value)=>Target.SetValue(LabelProperty,Value);
    public static string? GetNote(DependencyObject Target)=>(string?)Target.GetValue(NoteProperty);
    public static void SetNote(DependencyObject Target,string? Value)=>Target.SetValue(NoteProperty,Value);

    private static void Compose(ContentControl Target){
        var Label=GetLabel(Target);
        //形を付けただけの、アイコンも文字もない部品は中身を替えない。
        if(Label==null&&GetIcon(Target)==null){return;}
        if(!string.IsNullOrEmpty(Label)){AutomationProperties.SetName(Target,Label);}
        var Row=Line(GetIcon(Target),Label,GetNote(Target));
        //TextBlock の既定の形が部品の文字の大きさを上書きするため、ここで形を替える。
        if(GetLabelStyle(Target) is {} Shape){
            Enlarge(Row,Shape);
        }
        Target.Content=Row;
    }

    /// <summary>アイコン、文字、右端の補助の文字を、見やすい間隔で並べる。</summary>
    internal static Grid Line(string? Icon,string? Label,string? Note=null,Brush? IconBrush=null){
        var Row=new Grid{ColumnSpacing=UiScale.InlineGap};
        if(!string.IsNullOrEmpty(Icon)){
            var Picture=new UiIcon(Icon);
            if(IconBrush!=null){Picture.Foreground=IconBrush;}
            Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Row.Children.Add(Picture);
        }
        if(!string.IsNullOrEmpty(Label)){
            Add(new TextBlock{Text=Label,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center},
                new GridLength(1,GridUnitType.Star));
        }
        if(!string.IsNullOrEmpty(Note)){
            Add(new TextBlock{Text=Note,Opacity=.7,FontSize=UiScale.Small,Margin=new Thickness(10,0,0,0),VerticalAlignment=VerticalAlignment.Center},GridLength.Auto);
        }
        return Row;
        void Add(TextBlock Text,GridLength Width){
            Grid.SetColumn(Text,Row.ColumnDefinitions.Count);
            Row.ColumnDefinitions.Add(new(){Width=Width});
            Row.Children.Add(Text);
        }
    }

    /// <summary>並びの中の文字を、指定した形にする。指定しなければタブの大きさにする。</summary>
    internal static Grid Enlarge(Grid Row,Style? Shape=null){
        foreach(var Text in Row.Children.OfType<TextBlock>()){Text.Style=Shape??Style("UiTabLabel");}
        return Row;
    }

    internal static Button Button(string Icon,string Label,Action? Click=null){
        var Made=new Button();
        SetIcon(Made,Icon);
        SetLabel(Made,Label);
        if(Click!=null){Made.Click+=(_,_)=>Click();}
        return Made;
    }

    internal static Button PrimaryButton(string Icon,string Label,Action? Click=null){
        var Made=Button(Icon,Label,Click);
        Made.Style=Style("UiPrimary");
        return Made;
    }

    /// <summary>文字を出さず、アイコンだけにするボタン。名前は読み上げとポインターの説明に使う。</summary>
    internal static Button IconButton(string Icon,string Name,Action? Click=null){
        var Made=new Button{Style=Style("UiCompactIcon")};
        SetIcon(Made,Icon);
        AutomationProperties.SetName(Made,Name);
        ToolTipService.SetToolTip(Made,Name);
        if(Click!=null){Made.Click+=(_,_)=>Click();}
        return Made;
    }

    /// <summary>メニュー内のグループを区切る 1px の線。</summary>
    internal static Border Divider()=>new(){Style=Style("UiMenuDivider")};

    /// <summary>画面と同じフラットな枠で出すポップアップ。</summary>
    internal static Flyout Flyout(UIElement Content)=>new(){Content=Content,FlyoutPresenterStyle=Style("UiFlyoutPresenter")};

    internal static TextBlock Text(string Value,bool Quiet=false){
        var Made=new TextBlock{Text=Value,TextWrapping=TextWrapping.Wrap};
        if(Quiet){Made.Foreground=Brush("UiSub");}
        return Made;
    }

    /// <summary>ゲームの素材のパスなら、ファイル名だけにする。それ以外の文字はそのまま返す。</summary>
    internal static string ShortPath(string Value){
        if(!Value.StartsWith("Assets/",StringComparison.Ordinal)){return Value;}
        return Value[(Value.LastIndexOf('/')+1)..];
    }
    private static readonly Dictionary<string,Brush> Tints=new(StringComparer.Ordinal);
    /// <summary>「#RRGGBB」の色。同じ色は、同じ物を使い回す。</summary>
    internal static Brush Tint(string Code){
        if(!Tints.TryGetValue(Code,out var Found)){
            var Value=Convert.ToUInt32(Code[1..],16);
            Tints[Code]=Found=new SolidColorBrush(Windows.UI.Color.FromArgb(255,(byte)(Value>>16),(byte)(Value>>8),(byte)Value));
        }
        return Found;
    }
    internal static Brush Brush(string Key)=>(Brush)StudioTheme.Shared[Key];
    internal static Style Style(string Key)=>(Style)StudioTheme.Shared[Key];
}
