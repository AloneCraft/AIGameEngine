using CSharpGameEngine.Input;
namespace 水門の荷運び;
/// <summary>水門を上げる操作。</summary>
[InputActions]
public partial struct 操作{
    [Keys(Key.Space)]
    [Gamepad(Pad.South)]
    public Button 門を上げる;
}
