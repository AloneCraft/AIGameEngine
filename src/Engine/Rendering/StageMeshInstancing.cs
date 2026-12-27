using System.Numerics;
using System.Runtime.InteropServices;
namespace CSharpGameEngine.Rendering;
/// <summary>
/// 同じメッシュを大勢まとめて描くための設定。<see cref="StageMeshCreateInfo.Instancing"/> に付けると、そのメッシュは 1 つの物体のまま、
/// <c>SetMeshInstances</c> で渡した数だけ描かれる。毎フレームの最初に GPU が全員分の頂点を書き出すので、主パスも影も、普通のメッシュと同じ描き方のままになる。
/// </summary>
public sealed class StageInstancingCreateInfo {
    /// <summary>1 つのメッシュに置ける数の上限。</summary>
    public const int InstanceLimit=65535;
    /// <summary>同時に描く数の最大（1～<see cref="InstanceLimit"/>）。この数の分の置き場を最初に作る。</summary>
    public required int MaximumInstances { get; init;}
    /// <summary>
    /// 姿勢の表。骨のあるメッシュ（<see cref="StageMeshCreateInfo.Skin"/>）だけが使い、姿勢 0 の全部の骨、姿勢 1 の全部の骨…の順に並べる。
    /// 行列は <c>SetSkinPalette</c> と同じ（逆バインド×骨の行列、行ベクトル）。骨の無いメッシュでは空。
    /// </summary>
    public IReadOnlyList<Matrix4x4>Poses { get; init;}=[];
    /// <summary>1 つずつの値（<see cref="StageMeshPiece"/>）も渡すか。材質の計算だけが読む。</summary>
    public bool HasPieces { get; init;}
}
/// <summary>まとめて描くうちの 1 つ分の値。材質の計算の <c>PieceColor</c>、<c>PieceValues</c>、<c>PieceRandom</c> になる。</summary>
public record struct StageMeshPiece(Vector4 Color,Vector4 Values,float Random) {
    /// <summary>値の 2～4 組目。材質の計算の <c>PieceMore</c> になる。</summary>
    public Vector4 SecondValues { get;set; }
    public Vector4 ThirdValues { get;set; }
    public Vector4 FourthValues { get;set; }
}
/// <summary>まとめて描くうちの 1 つ分の置き方。位置と向きは、メッシュを付けた物体から見た値（メートル）。GPU にそのまま渡す（64 バイト）。</summary>
[StructLayout(LayoutKind.Sequential)]
public struct StageMeshInstance {
    public Vector3 Position;
    /// <summary><see cref="Pose"/> から <see cref="NextPose"/> へ移る割合（0～1）。</summary>
    public float PoseBlend;
    /// <summary>向き。長さ 1 であること。</summary>
    public Quaternion Rotation;
    public Vector3 Scale;
    /// <summary>姿勢の表の番号。骨の無いメッシュでは使わない。</summary>
    public uint Pose;
    /// <summary>UV に足す値。色を並べた画像を使うと、1 つの材質のまま 1 つずつ色を変えられる。</summary>
    public Vector2 UvOffset;
    public uint NextPose;
    private readonly uint Padding;
    public StageMeshInstance(Vector3 Position){
        this.Position=Position;
        this.Rotation=Quaternion.Identity;
        this.Scale=Vector3.One;
    }
}
