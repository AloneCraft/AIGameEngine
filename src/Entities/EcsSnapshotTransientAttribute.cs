namespace CSharpGameEngine.Entities;

/// <summary>
/// ECSコンポーネントに付ける。ランタイムで導出される状態をWorldスナップショットに永続化してはならないことを示す。
/// 区画に属さない Entity でだけ保存する部品には、<see cref="EcsSnapshotOutsideCellsAttribute"/> も付ける。
/// 宣言コントラクトがシリアライズやランタイム依存関係に依存しないよう、スナップショットコーデックとは分離している。
/// </summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class EcsSnapshotTransientAttribute:Attribute {
}
