using System.Numerics;

namespace AIGameEngine.Import;

/// <summary>glTF / FBX のインポート結果を共通形式で表現する単一メッシュデータ。</summary>
public sealed class ImportedMesh {
    public required IReadOnlyList<Vector3>Positions { get; init; }

    public required IReadOnlyList<Vector3>Normals { get; init; }

    public required IReadOnlyList<Vector2>Uvs { get; init; }

    /// <summary>未デコードの、エンコード済みベースカラー画像データ（PNG / JPEG 等）。埋め込みテクスチャがない場合は null。</summary>
    public byte[]?BaseColorTextureBytes { get; init; }

    /// <summary>ベースカラーの色合い。マテリアルがない場合は (1, 1, 1, 1)。</summary>
    public required Vector4 BaseColorFactor { get; init; }

    /// <summary>三角形リスト。要素数は常に 3 の倍数。</summary>
    public required IReadOnlyList<uint>Indices { get; init; }

    public required BoundingBox Bounds { get; init; }
}
