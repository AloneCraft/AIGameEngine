namespace CSharpGameEngine.Ui;
/// <summary>部品の種類。<see cref="Title"/> から後は、エンジンが作る部品。</summary>
public enum UiKind:byte {
    /// <summary>書き間違いで、種類が分からない部品。</summary>
    Unknown,
    Screen,Menu,Item,Toggle,Slider,Group,Text,Value,Gauge,Image,
    Title,HelpLine,Back,Cursor,
}
/// <summary>見た目を変える状態。値が大きいほど、重ねる時に強い。</summary>
[Flags]
public enum UiStates:byte {
    None=0,Low=1,On=2,Open=4,Hover=8,Selected=16,Pressed=32,Disabled=64,Closed=128,
}
/// <summary>種類と状態の名前。どちらもファイルには、先頭を小文字にして書く。</summary>
internal static class UiNames {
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
