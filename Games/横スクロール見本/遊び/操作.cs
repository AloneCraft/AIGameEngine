using CSharpGameEngine.Input;
namespace 横スクロール見本;
/// <summary>左右に走る操作と、跳ぶ操作。</summary>
[InputActions]
public partial struct 操作 {
    [Keys(Up:Key.W,Down:Key.S,Left:Key.A,Right:Key.D)]
    [Keys(Up:Key.Up,Down:Key.Down,Left:Key.Left,Right:Key.Right)]
    [Gamepad(Pad.LeftStick)]
    public Stick 走る;
    [Keys(Key.Space)]
    [Gamepad(Pad.South)]
    public Button 跳ぶ;
}
