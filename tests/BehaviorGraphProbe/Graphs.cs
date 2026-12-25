using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Behaviour;
using static CSharpGameEngine.Runtime.Behaviour.BehaviorNodes;
namespace BehaviorGraphProbe;
public partial struct 順番:IBehaviorGraph {
    public static BehaviorNode Root=>Sequence(あ,い);
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
}
public partial struct 選択:IBehaviorGraph {
    public static BehaviorNode Root=>Selector(あ,い);
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
}
/// <summary>全部成功で成功。1 つ失敗で失敗する。</summary>
public partial struct 同時:IBehaviorGraph {
    public static BehaviorNode Root=>Parallel(あ,い,う);
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
    static BehaviorNode う=>Do(new 丙{始め=true});
}
/// <summary>1 つ成功で成功。全部失敗で失敗する。</summary>
public partial struct 早い者勝ち:IBehaviorGraph {
    public static BehaviorNode Root=>Parallel(BehaviorCount.Any,BehaviorCount.All,あ,い,う);
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
    static BehaviorNode う=>Do(new 丙{始め=true});
}
public partial struct 待つ:IBehaviorGraph {
    public static BehaviorNode Root=>Sequence(あ,間,い);
    static BehaviorNode 間=>Wait(0.1f);
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
}
public partial struct 値だけ待つ:IBehaviorGraph {
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Sequence(間,あ);
    static BehaviorNode 間=>Wait(B.間);
    static BehaviorNode あ=>Do(new 甲{始め=true});
}
public partial struct 三回:IBehaviorGraph {
    public static BehaviorNode Root=>Repeat(あ,3);
    static BehaviorNode あ=>Do(new 甲{始め=true});
}
public partial struct 成功するまで:IBehaviorGraph {
    public static BehaviorNode Root=>Repeat(あ,Until:BehaviorResult.Success);
    static BehaviorNode あ=>Do(new 甲{始め=true});
}
public partial struct 二回のうちに失敗:IBehaviorGraph {
    public static BehaviorNode Root=>Repeat(あ,2,BehaviorResult.Failure);
    static BehaviorNode あ=>Do(new 甲{始め=true});
}
public partial struct すぐ終わる子:IBehaviorGraph {
    static ref 値 W=>ref Write<値>();
    public static BehaviorNode Root=>Sequence(回す,あ);
    static BehaviorNode 回す=>Repeat(数える,4);
    static BehaviorNode 数える=>Set(ref W.数,W.数+1);
    static BehaviorNode あ=>Do(new 甲{始め=true});
}
public partial struct 逆:IBehaviorGraph {
    public static BehaviorNode Root=>Invert(あ);
    static BehaviorNode あ=>Do(new 甲{始め=true});
}
public partial struct 休む:IBehaviorGraph {
    public static BehaviorNode Root=>Selector(間を空ける,い);
    static BehaviorNode 間を空ける=>Cooldown(あ,0.1f);
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
}
public partial struct 時間切れ:IBehaviorGraph {
    public static BehaviorNode Root=>Timeout(あ,0.1f);
    static BehaviorNode あ=>Do(new 甲{始め=true});
}
public partial struct 守る:IBehaviorGraph {
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Selector(守り,巡り);
    static BehaviorNode 守り=>Sequence(あ).When(B.距離<5);
    static BehaviorNode 巡り=>Sequence(い,う);
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
    static BehaviorNode う=>Do(new 丙{始め=true});
}
public partial struct 守る両方:IBehaviorGraph {
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Selector(守り,巡り);
    static BehaviorNode 守り=>Sequence(あ).When(B.距離<5,BehaviorAbort.Both);
    static BehaviorNode 巡り=>Sequence(い,う);
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
    static BehaviorNode う=>Do(new 丙{始め=true});
}
public partial struct 守る下だけ:IBehaviorGraph {
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Selector(守り,巡り);
    static BehaviorNode 守り=>Sequence(あ).When(B.距離<5,BehaviorAbort.Lower);
    static BehaviorNode 巡り=>Sequence(い,う);
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
    static BehaviorNode う=>Do(new 丙{始め=true});
}
public partial struct 守る自分だけ:IBehaviorGraph {
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Selector(守り,巡り);
    static BehaviorNode 守り=>Sequence(あ).When(B.距離<5,BehaviorAbort.Self);
    static BehaviorNode 巡り=>Sequence(い,う);
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
    static BehaviorNode う=>Do(new 丙{始め=true});
}
public partial struct 守るやめない:IBehaviorGraph {
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Selector(守り,巡り);
    static BehaviorNode 守り=>Sequence(あ).When(B.距離<5,BehaviorAbort.None);
    static BehaviorNode 巡り=>Sequence(い,う);
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
    static BehaviorNode う=>Do(new 丙{始め=true});
}
public partial struct 深い所まで:IBehaviorGraph {
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Selector(逃げる,戦う);
    static BehaviorNode 逃げる=>Wait(0.05f).When(B.怖い);
    static BehaviorNode 戦う=>Timeout(両方,5);
    static BehaviorNode 両方=>Parallel(あ,続ける);
    static BehaviorNode 続ける=>Repeat(順に);
    static BehaviorNode 順に=>Sequence(い,う);
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
    static BehaviorNode う=>Do(new 丙{始め=true});
}
/// <summary>移る先もやめる方も、同じ行動を使う。</summary>
public partial struct 同じ行動へ移る:IBehaviorGraph {
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Selector(急ぎ,あ);
    static BehaviorNode 急ぎ=>Sequence(二つ目).When(B.怖い);
    static BehaviorNode 二つ目=>Do(new 甲{始め=true});
    static BehaviorNode あ=>Do(new 甲{始め=true});
}
/// <summary>どれか 1 つでも違えば、甲まで進まない。</summary>
public partial struct 条件の式:IBehaviorGraph {
    private const int 下限=2;
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Sequence(小数,並べて,否定,余り,計算,選ぶ,列挙,場所の中,定数,場所,相手,相手がある,負,変換,入れ子,割合,あ);
    static BehaviorNode 小数=>Condition(B.距離==2.5f);
    static BehaviorNode 並べて=>Condition(B.距離<B.限り&&B.限り>B.距離);
    static BehaviorNode 否定=>Condition(!(B.距離>=B.限り)||false);
    static BehaviorNode 余り=>Condition(B.数%3==1);
    static BehaviorNode 計算=>Condition(B.数*2-1==7);
    static BehaviorNode 選ぶ=>Condition((B.旗?1:2)==1);
    static BehaviorNode 列挙=>Condition(B.色==色.赤);
    static BehaviorNode 場所の中=>Condition(B.家.R==1);
    static BehaviorNode 定数=>Condition(B.距離>=下限);
    static BehaviorNode 場所=>Condition(B.家==new Logical.Vector3(1,2.5f,-3));
    static BehaviorNode 相手=>Condition(Exists(B.友));
    static BehaviorNode 相手がある=>Condition(B.友!=default);
    static BehaviorNode 負=>Condition(B.距離>-LogicalScalar.One);
    static BehaviorNode 変換=>Condition((long)B.数==4L);
    static BehaviorNode 入れ子=>Condition(B.箱.深さ==9);
    static BehaviorNode 割合=>Condition(LogicalScalar.FromRatio(5,2)==B.距離);
    static BehaviorNode あ=>Do(new 甲{始め=true});
}
public partial struct 話す:IBehaviorGraph {
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Selector(話し,い);
    static BehaviorNode 話し=>Sequence(あ).When(Exists(B.友));
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
}
public partial struct 中のグラフ:IBehaviorGraph {
    static ref 値 W=>ref Write<値>();
    public static BehaviorNode Root=>Sequence(い,足す);
    static BehaviorNode 足す=>Set(ref W.数,W.数+10);
    static BehaviorNode い=>Do(new 乙{始め=true});
}
public partial struct 外のグラフ:IBehaviorGraph {
    public static BehaviorNode Root=>Sequence(呼ぶ,あ);
    static BehaviorNode 呼ぶ=>Graph<中のグラフ>();
    static BehaviorNode あ=>Do(new 甲{始め=true});
}
public partial struct 二度呼ぶ:IBehaviorGraph {
    public static BehaviorNode Root=>Sequence(一度目,二度目);
    static BehaviorNode 一度目=>Graph<中のグラフ>();
    static BehaviorNode 二度目=>Graph<中のグラフ>();
}
/// <summary>毎ティック、値を書き、待ち、選び直す。</summary>
public partial struct 休まない:IBehaviorGraph {
    static ref readonly 値 B=>ref Read<値>();
    static ref 値 W=>ref Write<値>();
    public static BehaviorNode Root=>Selector(来ない,回し);
    static BehaviorNode 来ない=>Sequence(あ).When(B.距離<-100);
    static BehaviorNode 回し=>Repeat(一周,5);
    static BehaviorNode 一周=>Sequence(足す,間);
    static BehaviorNode 足す=>Set(ref W.数,W.数+1);
    static BehaviorNode 間=>Wait(0.05f);
    static BehaviorNode あ=>Do(new 甲{始め=true});
}
public partial struct 大勢:IBehaviorGraph {
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Selector(守り,巡り);
    static BehaviorNode 守り=>Sequence(あ).When(B.距離<5);
    static BehaviorNode 巡り=>Sequence(間,い);
    static BehaviorNode 間=>Wait(B.間);
    static BehaviorNode あ=>Do(new 甲{始め=true});
    static BehaviorNode い=>Do(new 乙{始め=true});
}
/// <summary>値を書いてから、書いた値で行動を始める。</summary>
public partial struct 書いて行く:IBehaviorGraph {
    static ref 値 W=>ref Write<値>();
    static ref readonly 値 B=>ref Read<値>();
    public static BehaviorNode Root=>Sequence(数を書く,写す,旗を立てる,場所を写す,出かける);
    static BehaviorNode 数を書く=>Set(ref W.数,7);
    static BehaviorNode 写す=>Set(ref W.距離,W.数+0.5f);
    static BehaviorNode 旗を立てる=>Set(ref W.旗,!B.旗);
    static BehaviorNode 場所を写す=>Set(ref W.家,new Logical.Vector3(B.距離,2,3));
    static BehaviorNode 出かける=>Do(new 行く{速さ=B.距離,先=B.家,誰=B.友,段=B.数,急ぐ=B.旗});
}
/// <summary>行動の部品の値を、そのまま使う。</summary>
public partial struct そのまま行く:IBehaviorGraph {
    public static BehaviorNode Root=>Do<行く>();
}
/// <summary>見本。東と西を見回り、相手を見つけたら追い、見失ったら見回りに戻る。</summary>
public partial struct 見張り:IBehaviorGraph {
    static ref readonly 視界 B=>ref Read<視界>();
    public static BehaviorNode Root=>Selector(追跡,巡回);
    static BehaviorNode 追跡=>Do(new 追う{速さ=3}).When(Exists(B.相手));
    static BehaviorNode 巡回=>Sequence(東へ,一息,西へ,もう一息);
    static BehaviorNode 東へ=>Do(new 歩く{行き先=B.東,速さ=2});
    static BehaviorNode 一息=>Wait(0.5f);
    static BehaviorNode 西へ=>Do(new 歩く{行き先=B.西,速さ=2});
    static BehaviorNode もう一息=>Wait(0.5f);
}
