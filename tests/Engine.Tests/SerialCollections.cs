using AIGameEngine.Entities;

namespace AIGameEngine.Tests;

/// <summary>試験の中で作ったゲームを読み込むと、World の既定の実装がそのゲームの物に替わる。ほかの試験と同時に動かさず、終わったら元へ戻す。</summary>
[CollectionDefinition("GeneratedWorldBackend",DisableParallelization=true)]
public sealed class GeneratedWorldBackendCollection:ICollectionFixture<OwnWorldBackend>;

/// <summary>この試験のプロジェクトの World の実装へ戻す。</summary>
public sealed class OwnWorldBackend:IDisposable{
    public void Dispose()=>GeneratedWorldBackend.RegisterDefault();
}

/// <summary>書き込みの間隔など、実際の時間で決まる動きの試験。ほかの試験で PC が混んでいると、試験の側が間隔を守れない。</summary>
[CollectionDefinition(Name,DisableParallelization=true)]
public sealed class RealTimeCollection{
    internal const string Name="RealTime";
}
