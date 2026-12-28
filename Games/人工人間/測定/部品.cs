using CSharpGameEngine.Entities;

namespace 人工人間.測定;

/// <summary>変わらない素性。年齢は、生まれた月から計算する。</summary>
public struct 素性 {
    public int 番号;
    public int 生まれた月;
    public byte 性;
}

/// <summary>家族とのつながり。</summary>
public struct 続柄 {
    public Entity 家;
    public Entity 相手;
    public Entity 父;
    public Entity 母;
}

public struct 仕事 {
    public int 年収;
    public byte 産業;
    public byte 働き;
    public byte 学歴;
}

public struct 財布 {
    public long 円;
}

/// <summary>8 つの望みの満ち具合。行動はまだ無いので、毎月少し減って、くじの分だけ戻る。</summary>
public struct 望み {
    public short 甲;
    public short 乙;
    public short 丙;
    public short 丁;
    public short 戊;
    public short 己;
    public short 庚;
    public short 辛;
}

public struct 家 {
    public int 家賃;
    public short 町;
}

/// <summary>亡くなった人の代わりに、同じ家で 1 人が生まれる。人の数を保ち、作ると消すの重さを測る。</summary>
public readonly record struct 亡くなった(Entity 人,Entity 家,int 番号):IEvent;
