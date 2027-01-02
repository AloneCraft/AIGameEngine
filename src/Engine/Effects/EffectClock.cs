using AIGameEngine.Entities;
using AIGameEngine.Numerics;

namespace AIGameEngine.Effects;

/// <summary>
/// 同じ物に付けた効果の時刻を、ほかから決める。シーケンサー（<c>effect</c> のトラック）や自分の System が書く。
/// 1 度通った時刻へは、戻しても進めても、初めに通ったときと同じ絵になる。止めておけば、絵も止まる。まだ通っていない時刻へは、今の場面の値で進める。
/// 戻せるように計算の写しを取るので、付けた物 1 つごとに、最大 256 MB の GPU のメモリーを余分に使う。
/// </summary>
/// <name ja="効果の時刻" en="Effect clock" es="Reloj de efecto" zh="效果时钟" ko="이펙트 시계"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,35)]
public struct EffectClock(){
    /// <summary>効果が始まってからの秒。0 以下では、何も出ない。</summary>
    /// <name ja="時刻" en="Time" es="Tiempo" zh="时间" ko="시간"/>
    /// <summary xml:lang="en">Seconds since the effect started. At 0 or less, nothing appears.</summary>
    /// <summary xml:lang="es">Segundos desde que empezó el efecto. Con 0 o menos no aparece nada.</summary>
    /// <summary xml:lang="zh">效果开始后的秒数。0 以下时不显示任何内容。</summary>
    /// <summary xml:lang="ko">효과가 시작된 뒤의 초. 0 이하이면 아무것도 나오지 않습니다.</summary>
    public LogicalScalar Time=LogicalScalar.Zero;
    /// <summary>撮り直しの番号。変えると、通った時刻の記録を捨て、始めから今の値で進め直す。</summary>
    /// <name ja="テイク番号" en="Take" es="Toma" zh="镜次" ko="테이크"/>
    /// <summary xml:lang="en">Take number. Changing it discards the record of the times passed and runs again from the start with the current values.</summary>
    /// <summary xml:lang="es">Número de toma. Al cambiarlo se descarta el registro de los tiempos ya recorridos y se avanza de nuevo desde el principio con los valores actuales.</summary>
    /// <summary xml:lang="zh">重拍编号。更改后会丢弃已经过时刻的记录，用当前值从头重新推进。</summary>
    /// <summary xml:lang="ko">다시 찍는 번호. 바꾸면 지나온 시각의 기록을 버리고 처음부터 지금 값으로 다시 진행합니다.</summary>
    public uint Take=0u;
}

/// <summary>決めた時刻を、値を集める前に伝える。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(EffectSceneBegin))]
[RunsBefore(typeof(EffectSceneReady))]
public struct EffectClockGather:ISystem{
    public void Update(Entity Entity,in EffectClock Clock,EffectServer Effects,in State State)=>Effects.SetClock(Entity,in Clock,State.FixedTickRate);
}
