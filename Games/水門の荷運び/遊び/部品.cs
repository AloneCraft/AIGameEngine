using CSharpGameEngine.Entities;
namespace 水門の荷運び;
/// <summary>押している間だけ上がる門。離すと下りる。</summary>
public struct 水門(){
    /// <summary>上がりきるまでの高さ[m]。</summary>
    public LogicalScalar 上がる高さ=LogicalScalar.One;
    /// <summary>上がる速さと下りる速さ[m/s]。</summary>
    public LogicalScalar 速さ=LogicalScalar.FromRatio(3,5);
    /// <summary>今、始めの高さからどれだけ上がっているか[m]。</summary>
    public LogicalScalar 上がった高さ=LogicalScalar.Zero;
    public bool 上げている;
}
/// <summary>遊びの進み具合。門に付ける。</summary>
public struct 進行{
    public int 経過;
    public int 届いた数;
    public int 荷物の数;
    public bool 終了;
}
/// <summary>水に浮かべて運ぶ荷物。</summary>
public struct 荷物;
/// <summary>この位置（R）より下流へ来た荷物を、届いたと数える。</summary>
public struct 届け先;
/// <summary>届いた数を出す文字の印。</summary>
public struct 数の欄;
