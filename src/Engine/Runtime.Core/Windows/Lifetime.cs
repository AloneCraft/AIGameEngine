using AIGameEngine.Entities;
using AIGameEngine.Numerics;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 短時間で自身を終了するEntity（ADR-0078/M0105）。残り時間を固定ティックごとに1ティック分減らし、0になるとEntityを破棄する。
/// Sceneのルートに置いた場合は子も含めてScene全体を終了させるため、生成したマーカーやバーストの後片付けに使える。
/// それ以外のEntityに置いた場合は、そのEntityだけを終了する。固定ティック数で管理するため、シミュレーションのほかの処理と同様に決定的。
/// </summary>
/// <name ja="寿命" en="Lifetime" es="Vida útil" zh="生命周期" ko="수명"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,20)]
public struct Lifetime{
    /// <summary>残り時間（秒）。0以下なら次の固定ティックでEntityを破棄する。</summary>
    /// <summary xml:lang="en">Remaining time (seconds). At 0 or less, the entity is destroyed on the next fixed tick.</summary>
    /// <summary xml:lang="es">Tiempo restante (segundos). Si es 0 o menos, la entidad se destruye en el siguiente tick fijo.</summary>
    /// <summary xml:lang="zh">剩余时间（秒）。小于等于 0 时，在下一个固定 Tick 销毁 Entity。</summary>
    /// <summary xml:lang="ko">남은 시간(초). 0 이하면 다음 고정 틱에서 Entity를 파괴합니다.</summary>
    /// <name ja="残り時間" en="Remaining time" es="Tiempo restante" zh="剩余时间" ko="남은 시간"/>
    public LogicalScalar Seconds;
}
/// <summary>ADR-0078/M0105：すべての<see cref="Lifetime"/>を減算し、時間切れになったEntityを破棄する。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
public struct LifetimeExpire:ISystem{
    public void Update(Entity Entity,ref Lifetime Lifetime,ref State State){
        if(ParticleSimulation.CountDown(ref Lifetime.Seconds,ParticleSimulation.TickStep(State.FixedTickRate))){
            return;
        }
        var Scene=State.World.GetOwningScene(Entity);
        if(!Scene.IsNone&&State.World.GetSceneRoot(Scene)==Entity){
            State.World.UnloadSceneDeferred(Scene);
        }else{
            State.World.DestroyDeferred(Entity);
        }
    }
}
