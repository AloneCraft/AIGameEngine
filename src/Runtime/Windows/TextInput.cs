namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 文字の入力（日本語などの変換を含む）。System の引数の <c>EngineHost Host</c> から <c>Host.TextInput</c> で使う。
/// <see cref="Enabled"/> の間だけ、押した文字と変換して決めた文字が <see cref="Take"/> に届く。普段は、変換が W・A・S・D などの操作を奪わないように切っておく。
/// 有効な間も、キーを押したことは操作の入力に届く。文字の入力中に動かしたくない操作は、ゲームの側で止める。
/// </summary>
public sealed class TextInput {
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
    /// <summary>前に呼んでから入力された文字。改行は <c>\r</c>、後ろを消すキーは <c>\b</c>、Escape は <c>\u001b</c>。</summary>
    public string Take(){
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        return this.Host.Window?.TakeText()??string.Empty;
#else
        return string.Empty;
#endif
    }
}
