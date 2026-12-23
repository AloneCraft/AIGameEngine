using CSharpGameEngine.Input;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 文字の入力（日本語などの変換を含む）。System の引数の <c>EngineHost Host</c> から <c>Host.TextInput</c> で使う。
/// <see cref="Enabled"/> の間だけ、押した文字、変換して決めた文字、編集のキーが <see cref="TakeEvents"/> に届く。普段は、変換が W・A・S・D などの操作を奪わないように切っておく。
/// 文字の欄を作るなら、届いた物を <see cref="TextField.Apply"/> に渡す。貼り付けとコピーの相手には、この物をそのまま渡せる。
/// 有効な間も、キーを押したことは操作の入力に届く。文字の入力中に動かしたくない操作は、ゲームの側で止める。
/// </summary>
public sealed class TextInput:ITextClipboard {
    private readonly EngineHost Host;
    internal TextInput(EngineHost Host){
        this.Host=Host;
    }
    public bool Enabled { get;private set; }
    /// <summary>入力を始めるか、位置を変える。変換中の文字の窓を、クライアント領域の左上からのピクセル位置に出す。</summary>
    public void Begin(int X,int Y){
        this.Enabled=true;
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        this.Host.Window?.SetTextInput(true,X,Y);
#endif
    }
    /// <summary>入力をやめる。変換の途中の文字と、まだ受け取っていない文字は捨てる。</summary>
    public void End(){
        this.Enabled=false;
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        this.Host.Window?.SetTextInput(false,0,0);
#endif
    }
    /// <summary>前に受け取ってから入力された文字と編集のキー。入力された順。</summary>
    public IReadOnlyList<TextInputEvent>TakeEvents(){
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        return this.Host.Window?.TakeTextInput()??[];
#else
        return [];
#endif
    }
    /// <summary>前に受け取ってから入力された文字だけ。改行は <c>\r</c>、後ろを消すキーは <c>\b</c>、Escape は <c>\u001b</c>。編集のキーは捨てる。</summary>
    public string Take()=>string.Concat(this.TakeEvents().Where(static Input=>Input.Key==TextEditKey.None).Select(static Input=>Input.Character));
    /// <summary>クリップボードの文字。自動実行では、利用者のクリップボードの代わりに、このゲームの中だけの物を使う。</summary>
    public string ReadText(){
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        return this.Host.Window?.ReadClipboardText()??string.Empty;
#else
        return this.LocalClipboard;
#endif
    }
    public void WriteText(string Text){
        ArgumentNullException.ThrowIfNull(Text);
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        this.Host.Window?.WriteClipboardText(Text);
#else
        this.LocalClipboard=Text;
#endif
    }
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
    private string LocalClipboard=string.Empty;
#endif
}
