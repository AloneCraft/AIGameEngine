namespace AIGameEngine.Runtime.Components.Input;

/// <summary>Entity が有効な間、指定した入力マップの状態を上書きする。</summary>
public struct InputContext {
    /// <summary><c>InputActions</c> を宣言した構造体の完全修飾名。</summary>
    public string? Name;
    public bool Active;
}
