using System.Numerics;
using System.Runtime.InteropServices;
namespace CSharpGameEngine.Rendering;
/// <summary>
/// <c>SetMeshVertices</c> で渡す 1 頂点。GPU の頂点と同じ並び（48 バイト）なので、そのまま写す。位置と向きはメッシュの座標。
/// 布・髪・リボン・モーフのように、頂点が毎フレーム変わる形に使う。骨つきのメッシュでは、骨で動かす前の形になる。
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public record struct StageDynamicVertex(Vector3 Position,Vector3 Normal,Vector4 Tangent,Vector2 Uv);
