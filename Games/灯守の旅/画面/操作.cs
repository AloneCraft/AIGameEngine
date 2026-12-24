using CSharpGameEngine.Input;
namespace 灯守の旅;
[InputActions]
public partial struct 操作 {
    [Keys(Up:Key.W,Down:Key.S,Left:Key.A,Right:Key.D)]
    [Keys(Up:Key.Up,Down:Key.Down,Left:Key.Left,Right:Key.Right)]
    [Gamepad(Pad.LeftStick)]
    public Stick 動く;
    [Keys(Key.Space,Key.Enter,Key.Z)]
    [Gamepad(Pad.South)]
    public Button 決定;
    [Keys(Key.X,Key.Escape,Key.Backspace)]
    [Gamepad(Pad.East)]
    public Button 戻る;
}
