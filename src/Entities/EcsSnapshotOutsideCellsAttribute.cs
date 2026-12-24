namespace CSharpGameEngine.Entities;

/// <summary>
/// ふだんは保存しない ECS コンポーネントに付ける。区画に属さない Entity では値を保存することを示す。
/// 区画の Entity では、読み直す前に区画の場面が同じ値を作る。区画に属さない Entity は、読み直す先に無いことがあり、値を作り直す元が無い。
/// </summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class EcsSnapshotOutsideCellsAttribute:Attribute {
}
