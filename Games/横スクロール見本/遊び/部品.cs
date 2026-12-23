using CSharpGameEngine.Entities;
namespace 横スクロール見本;
/// <summary>操作する人の印と、跳ぶボタンを押し続けているか。</summary>
public struct 主人公 {
    public bool 跳ぶを押している;
}
/// <summary>遊びの進み具合。主人公に付ける。</summary>
public struct 進行 {
    public int 経過;
    public int 手紙;
    public int 落ちた回数;
    public bool 終了;
    /// <summary>穴に落ちた後に戻る位置。</summary>
    public Logical.Vector3 再開;
}
/// <summary>落ちている手紙。</summary>
public struct 手紙 {
    public bool 集めた;
}
/// <summary>届け先。</summary>
public struct 家 {
}
/// <summary>ここを地面の上で通り過ぎると、戻る位置になる。</summary>
public struct 再開点 {
}
/// <summary>左右に行き来する葉の足場。</summary>
public struct 動く葉 {
    /// <summary>行き来の中心（R）。</summary>
    public float 中心;
    /// <summary>中心から端までの長さ[m]。</summary>
    public float 振れ幅;
    /// <summary>1 往復にかける固定ティックの数。</summary>
    public int 周期;
}
/// <summary>主人公を左右に追うカメラの印。</summary>
public struct 追うカメラ {
    public float 左端;
    public float 右端;
}
/// <summary>集めた手紙の数を出す文字の印。</summary>
public struct 手紙の欄 {
}
