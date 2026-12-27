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
}

public struct 家 {
    public Entity 先頭の人;
    public int 番号;
    public int 人数;
    public short 町;
    public bool 施設;
}

/// <summary>街に 1 つ。</summary>
public struct 市 {
    public ulong 種;
    public int 人口;
    public int 次の番号;
    /// <summary>おとながいなくなり、施設に移したとみなした家の数。</summary>
    public int 子だけになった家;
    public Entity 最後の記録;
    public Entity 最後の故人;
}

/// <summary>亡くなった人の、家系の記録。</summary>
public struct 故人 {
    public 身元 身元;
    public int 亡くなった月;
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
    public Entity 前;
}

public readonly record struct 生まれる(Entity 母):IEvent;

public readonly record struct 亡くなる(Entity 人):IEvent;
