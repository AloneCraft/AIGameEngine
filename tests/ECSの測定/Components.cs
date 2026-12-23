namespace CSharpGameEngine.Entities.Measurement;

public struct Position {
    public LogicalScalar R;
    public LogicalScalar U;
    public LogicalScalar F;
}

public struct Velocity {
    public LogicalScalar R;
    public LogicalScalar U;
    public LogicalScalar F;
}

public struct Age {
    public int Ticks;
}

/// <summary>構成の違う小さな集まりを作るための部品。組み合わせで構成の数を増やす。</summary>
public struct Heat {
    public LogicalScalar Value;
}

public struct Charge {
    public LogicalScalar Value;
}

public struct Hunger {
    public int Value;
}

public struct Score {
    public long Value;
}

/// <summary>生まれて消える物。残りのティックが 0 になると消え、代わりが生まれる。</summary>
public struct Life {
    public int Remaining;
    public int Births;
}

public struct Stunned {
    public int Remaining;
}

/// <summary>親の位置から求める、子の位置。</summary>
public struct Offset {
    public LogicalScalar R;
    public LogicalScalar U;
    public LogicalScalar F;
}

/// <summary>ほかの Entity の位置を追いかける物。</summary>
public struct Chase {
    public Entity Target;
    public LogicalScalar R;
    public LogicalScalar U;
    public LogicalScalar F;
}

public readonly record struct Expired(Entity Entity,int Births):IEvent;
