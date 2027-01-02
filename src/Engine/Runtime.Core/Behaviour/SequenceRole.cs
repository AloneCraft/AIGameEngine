using AIGameEngine.Entities;
using AIGameEngine.Numerics;
namespace AIGameEngine.Runtime.Behaviour;
/// <summary>時間割の位置、向き、大きさを、どこから数えるか。</summary>
public enum SequenceFrom:byte{
    /// <summary>時間割に書いてある値のまま。</summary>
    /// <name ja="キーの値" en="Keys" es="Claves" zh="关键帧值" ko="키 값"/>
    Keys,
    /// <summary>流し始めたときの、相手の姿から。0 秒の値からの変化だけを重ねるので、別の場所の別の向きの物にも使える。</summary>
    /// <name ja="開始時の姿" en="Start pose" es="Pose inicial" zh="起始姿态" ko="시작 자세"/>
    Start,
}
/// <summary>
/// 置いた演出での、1 つの役の相手。<see cref="Sequence"/> の物の、すぐ下の子に付ける。同じ時間割を何度置いても、置いた所ごとに別の相手を選べる。
/// 子のない役は、<see cref="SequenceTarget"/> の名前が役の名前と同じ物を、全部動かす。
/// </summary>
/// <name ja="演出の役" en="Sequence role" es="Rol de secuencia" zh="序列角色" ko="시퀀스 배역"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,43)]
public struct SequenceRole(){
    /// <summary>時間割での名前。</summary>
    /// <name ja="役の名前" en="Role name" es="Nombre del rol" zh="角色名" ko="배역 이름"/>
    public string Role="";
    /// <summary>相手の <see cref="SequenceTarget"/> の名前。同じ名前の物がいくつもあれば、この演出に一番近い枝にいる 1 つを選ぶ。空なら、だれも動かさない。</summary>
    /// <name ja="相手の名前" en="Target name" es="Nombre del objetivo" zh="目标名称" ko="대상 이름"/>
    public string Target="";
    /// <name ja="始まりの位置" en="Start from" es="Empezar desde" zh="起始位置" ko="시작 위치"/>
    public SequenceFrom From=SequenceFrom.Keys;
}
/// <summary>親から見た、物の姿。</summary>
public readonly record struct SequencePose(Logical.Vector3 Position,LogicalQuaternion Rotation,Logical.Vector3 Scale);
/// <summary>選んだ相手と、その始まりの姿。消えると途中の姿から動き直してしまうので、保存と復元に含める。</summary>
[EcsSnapshotSaved]
public struct SequenceRoleRuntime:IRuntimeComponent<SequenceRole>{
    /// <summary>今の相手。いなければ、生きていない <see cref="Entity"/>。</summary>
    public Entity Actor;
    /// <summary><see cref="Start"/> を覚えたか。</summary>
    public bool Started;
    /// <summary>流し始めたときの、相手の姿。</summary>
    public SequencePose Start;
}
/// <summary>手本の姿からの変化を、別の姿に重ねる。<c>Own</c> と <c>Model</c> を入れ替えると、見えている姿を手本の値へ戻せる。</summary>
internal static class SequencePlacement{
    internal static bool TryMove(in SequencePose Own,in SequencePose Model,Logical.Vector3 Value,out Logical.Vector3 Result){
        Result=default;
        // 違いを手本の向きから見た形に直し、相手の向きで足す。
        return Model.Rotation.Conjugate().TryRotate(Value-Model.Position,out var Way)&&Own.Rotation.TryRotate(Way,out Way)&&Logical.Vector3.TryAdd(Own.Position,Way,out Result);
    }
    internal static bool TryTurn(in SequencePose Own,in SequencePose Model,LogicalQuaternion Value,out LogicalQuaternion Result){
        Result=Own.Rotation;
        // 始まりの姿とぴったり同じにする。
        if(Value==Model.Rotation){return true;}
        return LogicalQuaternion.TryMultiply(Own.Rotation,Model.Rotation.Conjugate(),out var Carry)&&LogicalQuaternion.TryMultiply(Carry,Value,out Result)&&Result.TryNormalize(out Result);
    }
    /// <summary>大きさは、0 秒との比で重ねる。0 から大きくなる軸は比を作れないので、値をそのまま掛ける。</summary>
    internal static Logical.Vector3 Grow(Logical.Vector3 Own,Logical.Vector3 Model,Logical.Vector3 Value)=>
        new(Grow(Own.R,Model.R,Value.R),Grow(Own.U,Model.U,Value.U),Grow(Own.F,Model.F,Value.F));
    private static LogicalScalar Grow(LogicalScalar Own,LogicalScalar Model,LogicalScalar Value){
        if(Model.IsZero){return Own*Value;}
        return Own*(Value/Model);
    }
    /// <summary><see cref="Grow(Logical.Vector3,Logical.Vector3,Logical.Vector3)"/> の逆。相手の大きさが 0 の軸は決められないので、手本の値にする。</summary>
    internal static Logical.Vector3 Shrink(Logical.Vector3 Own,Logical.Vector3 Model,Logical.Vector3 Seen)=>
        new(Shrink(Own.R,Model.R,Seen.R),Shrink(Own.U,Model.U,Seen.U),Shrink(Own.F,Model.F,Seen.F));
    private static LogicalScalar Shrink(LogicalScalar Own,LogicalScalar Model,LogicalScalar Seen){
        if(Own.IsZero){return Model;}
        if(Model.IsZero){return Seen/Own;}
        return Seen/Own*Model;
    }
}
