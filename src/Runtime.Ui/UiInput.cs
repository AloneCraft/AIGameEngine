using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 画面の部品に渡す入力。ゲームの System が、自分の入力の割り当てから毎フレーム書く。どの Entity に付けてもよい。付いた物が無ければ、部品は見えるだけになる。
/// <see cref="UiScreen"/> は <see cref="SystemPhase.FrameInput"/> で読む。書く System にも同じ時期を付け、<c>[RunsBefore(typeof(UiScreenBegin))]</c> と書くと、押した同じフレームに効く。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Gameplay,30)]
public struct UiInput() {
    /// <summary>カーソルで指す。視点をマウスで動かしている間は false にする。</summary>
    public bool UsePointer=true;
    /// <summary>カーソルのボタンが押されているか。</summary>
    public bool Held;
    /// <summary>選ぶ物を動かす向き（右と下が正、-1～1）。押し続けると、間をあけて繰り返す。</summary>
    public float MoveX;
    public float MoveY;
    /// <summary>選んだ物を決めるボタンが押されているか。</summary>
    public bool Submit;
    /// <summary>1 つ戻るボタンが押されているか。<see cref="UiScreen"/> だけが使う。</summary>
    public bool Cancel;
    /// <summary>このフレームに一覧を送る行の数（下が正）。<see cref="UiScreen"/> だけが使う。</summary>
    public float Scroll;
    /// <summary>このフレームに押された 1 文字。画面ファイルの <c>access</c> と比べる。<see cref="UiScreen"/> だけが使う。</summary>
    public string Access="";
}
