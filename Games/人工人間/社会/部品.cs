using CSharpGameEngine.Entities;

namespace 人工人間.社会;

/// <summary>変わらない素性。月は 2020 年 10 月を 0 とする。年齢は保存せず、生まれた月から計算する。</summary>
public struct 身元 {
    /// <summary>1 人に 1 つで、亡くなっても使い回さない。くじは、この番号と月から決まる。</summary>
    public int 番号;
    /// <summary>生みの父。分からなければ -1。</summary>
    public int 父;
    public int 母;
    public int 生まれた月;
    /// <summary>0 が男、1 が女。</summary>
    public byte 性;

    /// <summary>その月の 1 日の年齢。生まれた月に誕生日が来るのは、1 日より後と見なす。</summary>
    internal readonly int 年齢(int 月)=>(月-1-this.生まれた月)/12;
}

/// <summary>だれと暮らしているか。同じ家の人は、鎖のように次の人を指す。</summary>
public struct 暮らし {
    public Entity 家;
    public Entity 次の人;
    /// <summary>同じ家にいる夫か妻。</summary>
    public Entity 相手;
    public byte 役;
    public byte 配偶;
    public bool 世帯主;
    public bool 別居;
}

public struct 出産 {
    internal const int なし=-1000;
    /// <summary>最後に産んだ月。</summary>
    public int 最後の月;
    /// <summary>産んだ子の数。</summary>
    public int 子の数;
    /// <summary>今の相手と結婚した月。始めの日の夫婦は 0 以下。結婚していない人の値は使わない。</summary>
    public int 結婚した月;
}

public struct 家 {
    public Entity 先頭の人;
    public int 番号;
    public int 人数;
    public short 町;
    public bool 施設;
    /// <summary>始めの日より後にできた家どうしのつながり。</summary>
    public Entity 前の家;
}

/// <summary>何をして過ごしているか。</summary>
internal enum 仕事の状態:byte { 子ども,学校,働く,探す,家にいる }

internal enum 学校:byte { なし,高校,短大,大学,大学院 }

/// <summary>働き方と収入。金額は円。</summary>
public struct 仕事 {
    /// <summary>働く人と、学校に通いながら働く人の給料。ほかの人は 0。</summary>
    public int 月の収入;
    public int 月の年金;
    /// <summary>働いていた最後の月の収入。年金の計算に使う。</summary>
    public int 最後の収入;
    /// <summary>今の状態になった月。</summary>
    public int 始めた月;
    public byte 状態;
    /// <summary>今か、最後に働いた産業。なければ 255。</summary>
    public byte 産業;
    /// <summary>主に仕事をしている。偽なら、家事や学校のかたわらに働く。</summary>
    public bool 主に仕事;
    /// <summary>起訴されたことがある。就職で不利になる。</summary>
    public bool 前科;
}

public struct 学び {
    public int 卒業の月;
    /// <summary>卒業した学校。学歴の型の番号。</summary>
    public byte 学歴;
    public byte 学校;
}

/// <summary>
/// 入ってくる家族の予定。新しい家と同じ実体に付け、次の月の初めに、元の人の家族を写して人を作る。
/// 家と人は互いを指すので、同じ区切りの中では両方を作れない。
/// </summary>
public struct 転入の予定 {
    /// <summary>写す家族の大人の 1 人。</summary>
    public Entity 元の人;
    /// <summary>戻る先の親。いなければ、新しい家に入る。</summary>
    public Entity 親;
    public bool 済み;
    /// <summary>夫婦がまだ互いを指していない。人を作った次の区切りで結ぶ。</summary>
    public bool 結ぶ;
}

/// <summary>世帯のお金。家の部品と同じ実体に付ける。</summary>
public struct 財布 {
    public long 残高;
    public long 借り入れ;
}

/// <summary>産業ごとの席。会社のまとまりとして、働く人の数の目標を持つ［推奨、Economy］。目標は、人手の合計が始めの日と同じ時の数で、毎月、全国の産業の流れで動かし、働く人と探す人の合計に比例させて使う。</summary>
public struct 産業の席 {
    public int 目標;
    public byte 産業;
}

/// <summary>街に 1 つ。</summary>
public struct 市 {
    /// <summary>0 の月が、この年の 10 月である。</summary>
    public int 始めの年;
    /// <summary>この世界の、変わらない決まりの番号。</summary>
    public int 版;
    /// <summary>市の中の会社のまとまりの残高。</summary>
    public long 会社;
    /// <summary>市の外（国、ほかの地域）の残高。市へ入ったお金だけ減る。</summary>
    public long 外;
    public ulong 種;
    public int 人口;
    public int 次の番号;
    /// <summary>おとながいなくなり、施設に移したとみなした家の数。</summary>
    public int 子だけになった家;
    public Entity 最後の記録;
    public Entity 最後の故人;
    public Entity 最後の新しい家;
    public Entity 最後の犯罪;
    /// <summary>始めの月の、全員の犯罪のしやすさの和。0 はまだ数えていない。件数は、この和との比で決まる。</summary>
    public double 犯罪の基準;
}

/// <summary>1 件の犯罪の記録。</summary>
public struct 犯罪の記録 {
    public int 番号;
    public int 月;
    public bool 検挙;
    public bool 起訴;
    public bool 解雇;
    public Entity 前;
}

/// <summary>亡くなった人の、家系の記録。</summary>
public struct 故人 {
    public 身元 身元;
    /// <summary>亡くなったか、市の外へ出た月。</summary>
    public int 亡くなった月;
    /// <summary>真なら、亡くなったのではなく、市の外へ出た。</summary>
    public bool 転出;
    public Entity 前;
}

/// <summary>1 か月の出入り。人口は、その月の終わりの数。</summary>
public struct 月の記録 {
    public int 月;
    public int 人口;
    public int 出生;
    public int 死亡;
    public int 有配偶でない母の出生;
    public int 父の分からない出生;
    public int 転入;
    public int 転出;
    public int 犯罪;
    public int 検挙;
    public int 起訴;
    public int 解雇;
    /// <summary>転入の見込みがあったが、18 歳未満の 1 人だけの転入は、まだ表せないので入れなかった数。</summary>
    public int 入れなかった転入;
    public int 交際;
    public int アプリで交際;
    public int 結婚;
    public int アプリで結婚;
    /// <summary>月の初めの、18〜59 歳の、結婚していない人、そのうちアプリを使う人と、20〜59 歳の一度も結婚していない人。</summary>
    public int 相手のない人;
    public int アプリを使う;
    public int 未婚の人;
    /// <summary>20〜49 歳の、結婚も交際もしていない人と、そのうちアプリを使ったことがある人。</summary>
    public int 恋人のない人;
    public int アプリの経験;
    public int 離婚;
    /// <summary>結婚しないで親の家を出た人。</summary>
    public int 独立;
    /// <summary>離婚して、または市の外から、親の家に戻った人。</summary>
    public int 離婚して戻った;
    public int 転入して戻った;
    public int 施設に入った人;
    /// <summary>結婚すると決めたが、子を連れて出ると、後におとなの残らない家ができるため、成り立たなかった数。</summary>
    public int 住めなかった結婚;
    /// <summary>4 月だけ書く。15 歳以上の、伝統と家族の値の平均と散らばり（標準偏差）。</summary>
    public int 伝統の平均;
    public int 伝統の散らばり;
    public int 家族の平均;
    public int 家族の散らばり;
    /// <summary>6 歳未満の子と暮らす妻と、そのうち働く人。</summary>
    public int 小さい子の母;
    public int 働く小さい子の母;
    /// <summary>月の初めにあった、動的な番号の属性の値と、そのうち不明の数。</summary>
    public int 属性の値;
    public int 属性の不明;
    public int 働く;
    public int 探す;
    public int 家にいる;
    public int 学校;
    public int 雇われた;
    public int 辞めた;
    public long 仕事の収入;
    public long 年金;
    public long 使った;
    public long 税と保険;
    public long 相続先のない残高;
    public Entity 前;
}

public readonly record struct 生まれる(Entity 母):IEvent;

public readonly record struct 亡くなる(Entity 人):IEvent;

/// <summary>市の外へ出る。世帯主か、家にいる夫婦の片方か、18 歳未満なら、家ごと出る。</summary>
public readonly record struct 出ていく(Entity 人):IEvent;

/// <summary>この人の家族に似た家族が、市の外から入ってくる。</summary>
public readonly record struct 入ってくる(Entity 元の人):IEvent;
