namespace CSharpGameEngine.Entities;

/// <summary>
/// <see cref="IRuntimeComponent"/> に付ける。エンジンが作る状態のうち、他の値から作り直せない正本であることを示す。
/// ふつうの実行時の部品と違い、World の保存と復元に含める。
/// </summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class EcsSnapshotSavedAttribute:Attribute {
}
