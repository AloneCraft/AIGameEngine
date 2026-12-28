namespace AIGameEngine.CodeAnalysis;

/// <summary>
/// <c>AIGameEngine.Entities.SystemPhase</c> 列挙値のコンパイル時定数正本。
/// 生成器・アナライザー間でフェーズ番号のマジックナンバーが重複しないよう集約する。
/// </summary>
internal static class SystemPhaseConstants {
    internal const int FrameInput=0;
    internal const int FixedSimulation=1;
    internal const int PhysicsSimulation=2;
    internal const int PostPhysics=3;
    internal const int Presentation=4;
}
