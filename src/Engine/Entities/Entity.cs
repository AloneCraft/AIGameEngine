namespace AIGameEngine.Entities;

public interface ISystem{
}

/// <summary><see cref="State"/>インスタンスを所有する実行ホストを制御する。</summary>
public enum EngineExecutionMode{
    Runtime,
    EditorPreview,
}

public interface IArchetype{
}

/// <name ja="エンティティ" en="Entity" es="Entidad" zh="实体" ko="엔티티"/>
/// <name of="Index" ja="番号" en="Index" es="Índice" zh="索引" ko="인덱스"/>
/// <name of="Generation" ja="世代" en="Generation" es="Generación" zh="代次" ko="세대"/>
public readonly record struct Entity(int Index,uint Generation){
    public Entity(int Index):this(Index,1){}
    public int Id=>this.Index;
}

/// <summary>生成されたコンポーネント変更クエリを呼び出し側から参照するトークン。</summary>
public readonly record struct ChangeVersion(uint Value){
    public bool IsNewerThan(ChangeVersion Baseline){
        var Difference=unchecked(this.Value-Baseline.Value);
        return Difference!=0&&Difference<0x80000000u;
    }
}

public readonly record struct WorldStatistics(int AliveEntityCount,int EntitySlotCount,int PendingDestroyCount,int PendingSceneUnloadCount,int PendingCellUnloadCount=0);
