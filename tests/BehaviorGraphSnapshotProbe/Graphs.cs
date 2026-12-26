using CSharpGameEngine.Runtime.Behaviour;
using static CSharpGameEngine.Runtime.Behaviour.BehaviorNodes;
namespace BehaviorGraphSnapshotProbe;
// どの版でも同じグラフ。ノードの種類を全部使う。
public partial struct 見回り:IBehaviorGraph {
    static ref 値 W=>ref Write<値>();
    public static BehaviorNode Root=>Sequence(東へ,一息,数える,西へ);
    static BehaviorNode 東へ=>Do(new 甲{長さ=4});
    static BehaviorNode 一息=>Wait(0.1f);
    static BehaviorNode 数える=>Set(ref W.数,W.数+1);
    static BehaviorNode 西へ=>Do(new 乙{長さ=3});
}
/// <summary>守る枝は失敗する。離れてまた近づくまで、試し直さない。</summary>
public partial struct 守り:IBehaviorGraph {
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Selector(守る,巡る);
    static BehaviorNode 守る=>Sequence(構える,打つ).When(B.距離<5);
    static BehaviorNode 構える=>Do(new 甲{長さ=2});
    static BehaviorNode 打つ=>Do(new 乙{長さ=2,失敗=true});
    static BehaviorNode 巡る=>Sequence(歩く,休む);
    static BehaviorNode 歩く=>Do(new 丙{長さ=5});
    static BehaviorNode 休む=>Wait(0.05f);
}
public partial struct 同時:IBehaviorGraph {
    public static BehaviorNode Root=>Parallel(早い,遅れて,長い);
    static BehaviorNode 早い=>Do(new 甲{長さ=2});
    static BehaviorNode 遅れて=>Sequence(待ち,次に);
    static BehaviorNode 待ち=>Wait(0.05f);
    static BehaviorNode 次に=>Do(new 乙{長さ=4});
    static BehaviorNode 長い=>Do(new 丙{長さ=13});
}
public partial struct 繰り返し:IBehaviorGraph {
    static ref 値 W=>ref Write<値>();
    public static BehaviorNode Root=>Sequence(三回,終わり);
    static BehaviorNode 三回=>Repeat(一組,3);
    static BehaviorNode 一組=>Sequence(打つ,数える);
    static BehaviorNode 打つ=>Do(new 甲{長さ=2});
    static BehaviorNode 数える=>Set(ref W.数,W.数+1);
    static BehaviorNode 終わり=>Do(new 乙{長さ=3});
}
public partial struct 間を空ける:IBehaviorGraph {
    public static BehaviorNode Root=>Selector(大技,小技);
    static BehaviorNode 大技=>Cooldown(大きく,0.2f);
    static BehaviorNode 大きく=>Do(new 甲{長さ=3});
    static BehaviorNode 小技=>Do(new 乙{長さ=2});
}
public partial struct 時間切れ:IBehaviorGraph {
    public static BehaviorNode Root=>Selector(急ぐ,あきらめる);
    static BehaviorNode 急ぐ=>Timeout(探す,0.1f);
    static BehaviorNode 探す=>Do(new 甲{長さ=100});
    static BehaviorNode あきらめる=>Invert(座る);
    static BehaviorNode 座る=>Do(new 乙{長さ=3});
}
public partial struct 中のグラフ:IBehaviorGraph {
    public static BehaviorNode Root=>Sequence(打つ,間);
    static BehaviorNode 打つ=>Do(new 甲{長さ=2});
    static BehaviorNode 間=>Wait(0.05f);
}
public partial struct 外のグラフ:IBehaviorGraph {
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Sequence(一度目,二度目,近いか);
    static BehaviorNode 一度目=>Graph<中のグラフ>();
    static BehaviorNode 二度目=>Graph<中のグラフ>();
    static BehaviorNode 近いか=>Condition(B.距離<5);
}
