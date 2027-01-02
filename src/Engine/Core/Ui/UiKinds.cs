namespace AIGameEngine.Ui;
/// <summary>部品の種類。<see cref="Title"/> から後は、エンジンが作る部品。</summary>
public enum UiKind:byte{
    /// <summary>書き間違いで、種類が分からない部品。</summary>
    /// <name ja="不明" en="Unknown" es="Desconocido" zh="未知" ko="알 수 없음"/>
    Unknown,
    /// <name ja="画面" en="Screen" es="Pantalla" zh="画面" ko="화면"/>
    Screen,
    /// <name ja="メニュー" en="Menu" es="Menú" zh="菜单" ko="메뉴"/>
    Menu,
    /// <name ja="項目" en="Item" es="Elemento" zh="项目" ko="항목"/>
    Item,
    /// <name ja="トグル" en="Toggle" es="Conmutador" zh="开关" ko="토글"/>
    Toggle,
    /// <name ja="スライダー" en="Slider" es="Deslizador" zh="滑块" ko="슬라이더"/>
    Slider,
    /// <name ja="グループ" en="Group" es="Grupo" zh="组" ko="그룹"/>
    Group,
    /// <name ja="テキスト" en="Text" es="Texto" zh="文本" ko="텍스트"/>
    Text,
    /// <name ja="値の表示" en="Value" es="Valor" zh="数值" ko="값 표시"/>
    Value,
    /// <name ja="ゲージ" en="Gauge" es="Indicador" zh="计量条" ko="게이지"/>
    Gauge,
    /// <name ja="画像" en="Image" es="Imagen" zh="图像" ko="이미지"/>
    Image,
    /// <name ja="題名" en="Title" es="Título" zh="标题" ko="제목"/>
    Title,
    /// <name ja="操作説明の行" en="Help line" es="Línea de ayuda" zh="帮助行" ko="도움말 줄"/>
    HelpLine,
    /// <name ja="戻る" en="Back" es="Atrás" zh="返回" ko="뒤로"/>
    Back,
    /// <name ja="カーソル" en="Cursor" es="Cursor" zh="光标" ko="커서"/>
    Cursor,
}
/// <summary>見た目を変える状態。値が大きいほど、重ねる時に強い。</summary>
[Flags]
public enum UiStates:byte{
    None=0,Low=1,On=2,Open=4,Hover=8,Selected=16,Pressed=32,Disabled=64,Closed=128,
}
/// <summary>種類と状態の名前。どちらもファイルには、先頭を小文字にして書く。</summary>
internal static class UiNames{
    /// <summary>画面ファイルに書ける種類。</summary>
    internal static readonly string[]ScreenKinds=[.. Enum.GetValues<UiKind>().Where(static Kind=>Kind is >UiKind.Unknown and <UiKind.Title).Select(Of)];
    /// <summary>見た目ファイルの鍵に書ける種類。</summary>
    internal static readonly string[]LookKinds=[.. Enum.GetValues<UiKind>().Where(static Kind=>Kind!=UiKind.Unknown).Select(Of)];
    internal static readonly UiStates[]States=[.. Enum.GetValues<UiStates>().Where(static State=>State!=UiStates.None)];
    internal static string Of(UiKind Kind)=>Lower(Kind.ToString());
    internal static string Of(UiStates State)=>Lower(State.ToString());
    internal static UiKind Kind(string Word)=>Enum.GetValues<UiKind>().FirstOrDefault(Kind=>Kind!=UiKind.Unknown&&Of(Kind)==Word);
    /// <summary>名前に使えない字。選び方（<c>種類#名前:状態</c>）と、階層の区切り（<c>/</c>）に使うため。</summary>
    internal static bool IsUsableName(string Name)=>Name.Length>0&&Name==Name.Trim()&&Name.IndexOfAny(['/',':','#','@'])<0&&!Name.Any(char.IsControl);
    private static string Lower(string Name)=>char.ToLowerInvariant(Name[0])+Name[1..];
}
