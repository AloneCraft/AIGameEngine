using System.Numerics;
using TerraFX.Interop.DirectX;

namespace AIGameEngine.Graphics.D3D12;

/// <summary>遅延解放キューへ D3D12 リソースを引き渡すコールバック。</summary>
internal unsafe delegate void RetireResource(ID3D12Resource*Resource);

/// <summary>
/// GPU 粒子・気体・C# 記述エフェクトが共通して <see cref="StageRenderer"/> の半透明合成パスへ渡す描画項目。
/// <paramref name="Args"/> が非ゼロのときは、頂点数を GPU バッファの <paramref name="ArgsAt"/> バイト位置から間接描画で読み取る。
/// </summary>
internal readonly record struct StageEffectDrawItem(
    bool Gas,
    uint VertexCount,
    Vector3 Center,
    ulong Values,
    ulong Data,
    nint Args=0,
    ulong ArgsAt=0,
    bool Liquid=false);
