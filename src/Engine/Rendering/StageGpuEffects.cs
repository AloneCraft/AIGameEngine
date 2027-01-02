using System.Numerics;
using System.Runtime.InteropServices;
namespace AIGameEngine.Rendering;
/// <summary>GPU の粒子の描き方。</summary>
public enum StageParticleLook:uint{
    /// <summary>光を足す（火花、炎、魔法）。重なる順番によらない。</summary>
    /// <name ja="発光" en="Glow" es="Brillo" zh="发光" ko="발광"/>
    Glow,
    /// <summary>光を受けて、後ろを隠す（煙、ほこり、雪）。奥から順に描く。</summary>
    /// <name ja="煙" en="Smoke" es="Humo" zh="烟雾" ko="연기"/>
    Smoke,
}
/// <summary>粒子が、元になる粒子からどう生まれるか。</summary>
public enum StageParticleHandoff:uint{
    /// <summary>自分で出る。</summary>
    /// <name ja="なし" en="None" es="Ninguno" zh="无" ko="없음"/>
    None,
    /// <summary>元の粒子が消えた所で、まとめて出る（花火）。</summary>
    /// <name ja="消滅時" en="On death" es="Al morir" zh="消亡时" ko="소멸 시"/>
    OnDeath,
    /// <summary>元の粒子が生きている間、通った所に出続ける（尾）。</summary>
    /// <name ja="尾（トレイル）" en="Trail" es="Estela" zh="拖尾" ko="트레일"/>
    Trail,
}
/// <summary>
/// 1 組の粒子を 1 フレーム進める値。GpuParticles.hlsl の定数と同じ並び（<see cref="Vector4"/> の列）。
/// 場所は、組ごとに決めた固定点（<see cref="AnchorAndCollide"/>）から測る。描画空間の原点が動いても、粒子の値を書き直さずに済む。
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct StageParticleSettings{
    /// <summary>x＝進める秒、y＝時刻、z＝固定点が動いた後の最初の計算なら 1、w＝1 つの元から出る数。</summary>
    public Vector4 Clock;
    /// <summary>放出元の右・上・前の向き。w は、球の範囲から出るなら 1、速さ、速さのばらつき。</summary>
    public Vector4 RightAndShape;
    public Vector4 UpAndSpeed;
    public Vector4 ForwardAndSpeedJitter;
    /// <summary>放出元の場所（固定点から）。w＝広がり。</summary>
    public Vector4 OriginAndSpread;
    /// <summary>出る範囲の半分の大きさ。w＝寿命（秒）。</summary>
    public Vector4 AreaAndLifetime;
    /// <summary>寿命のばらつき、下へ引く加速度、空気の抵抗、元の粒子から受け継ぐ速さの割合。</summary>
    public Vector4 LifeJitterGravityDragInherit;
    /// <summary>風。w＝乱れの強さ。</summary>
    public Vector4 WindAndTurbulence;
    /// <summary>乱れの細かさ、乱れの変わる速さ、渦の強さ、引き寄せる強さ。</summary>
    public Vector4 TurbulenceVortexAttract;
    /// <summary>引き寄せる点（固定点から）。w＝ぶつかったときに残る、面に沿った速さの割合。</summary>
    public Vector4 AttractAndSlide;
    /// <summary>描画空間での固定点。w＝景色にぶつかったときのはね返り（負なら、ぶつからない）。</summary>
    public Vector4 AnchorAndCollide;
    /// <summary>出た直後と消える直前の大きさ、速さで伸ばす割合（秒）、薄く始まる長さ（寿命に対する割合）。</summary>
    public Vector4 SizesStretchFade;
    /// <summary>色（光る粒子は輝度、煙は反射率）。w＝濃さ。</summary>
    public Vector4 StartColor;
    public Vector4 EndColor;
    /// <summary>固定点を動かしたとき、前の値に足す量。w＝出る向きが四方へ散る割合。</summary>
    public Vector4 Shift;
}
/// <summary>1 組の GPU の粒子。<see cref="Key"/> が同じ間、粒子は GPU の中で生き続ける。</summary>
/// <param name="Capacity">同時に生きていられる数。</param>
/// <param name="Source">元になる組。先に進めるので、この組より前に並べる。0 なら無し。</param>
/// <param name="Serial">計算を進めた回数。同じ値を 2 度渡しても、進むのは 1 度だけ。</param>
/// <param name="FirstBorn">このフレームに生まれる粒子の、最初の番号と数。<see cref="StageParticleHandoff.Trail"/> では、元ごとの番号。</param>
public readonly record struct StageParticleField(ulong Key,int Capacity,StageParticleLook Look,StageParticleHandoff Handoff,ulong Source,ulong Serial,uint FirstBorn,uint BornCount,uint Seed,StageParticleSettings Settings){
    public const int MaximumCapacity=1<<20;
    /// <summary>奥から順に並べる組の上限。</summary>
    public const int MaximumSortedCapacity=1<<16;
}
/// <summary>煙の箱の中へ、煙と熱を足す球。値は箱の座標（0～1）。<see cref="PositionAndRadius"/> の w は、箱の高さに対する半径。</summary>
[StructLayout(LayoutKind.Sequential)]
public struct StageGasSource{
    public Vector4 PositionAndRadius;
    /// <summary>x＝1 秒に足す煙、y＝1 秒に足す熱、z＝1 なら煙を足さずに押しのける物。</summary>
    public Vector4 Amounts;
    /// <summary>吹き出す速さ（箱の座標、m/s）。</summary>
    public Vector4 Velocity;
}
/// <summary>煙と炎の箱（格子の流体）。</summary>
/// <param name="World">箱（-0.5～0.5）から描画空間への行列。</param>
/// <param name="StepSeconds">このフレームに進める秒。</param>
/// <param name="Motion">浮き上がる力、煙の重さ、渦を戻す強さ、煙が消える速さ（1 秒の割合）。</param>
/// <param name="Look">煙の色と、1 m あたりの濃さ。</param>
/// <param name="Fire">炎の明るさ（nit）、冷める速さ（1 秒の割合）、風（箱の座標の R と F、m/s）。</param>
public readonly record struct StageGasVolume(ulong Key,int CellsR,int CellsU,int CellsF,ulong Serial,Matrix4x4 World,Vector3 SizeMeters,float StepSeconds,Vector4 Motion,Vector4 Look,Vector4 Fire,StageGasSource[]Sources){
    public const int MaximumSources=16;
    public const int MaximumCells=2_000_000;
}
