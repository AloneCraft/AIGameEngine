using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Behaviour;
using static CSharpGameEngine.Runtime.Behaviour.BehaviorNodes;
namespace BehaviorGraphWatchProbe;
public struct 覚え { public int 回数;public bool 急ぐ; }
public struct 働く:IBehaviorAction { public int 残り;public BehaviorResult Result{get;set;} }
public partial struct 仕事:IBehaviorGraph {
    static ref 覚え M=>ref Write<覚え>();
    public static BehaviorNode Root=>Selector(急ぎ,ふだん);
    static BehaviorNode 急ぎ=>Sequence(走る).When(M.急ぐ);
    static BehaviorNode 走る=>Wait(1);
    static BehaviorNode ふだん=>Sequence(仕上げ,一息,数える);
    static BehaviorNode 仕上げ=>Do(new 働く{残り=3});
    static BehaviorNode 一息=>Wait(0.1f);
    static BehaviorNode 数える=>Set(ref M.回数,M.回数+1);
}
public partial struct 失敗:IBehaviorGraph {
    public static BehaviorNode Root=>Condition(1>2);
}
internal struct 働くを行う:ISystem {
    public void Update(ref 働く Work){ if(--Work.残り<=0){ Work.Result=BehaviorResult.Success; } }
}
[SystemPhase(SystemPhase.FrameInput)]
internal struct Kinds:ISystem {
    public void Spawn(ref 仕事 Graph,ref BehaviorGraphRuntime<仕事> Runtime,ref 覚え Memory,ref 働く Work){}
    public void Spawn(ref 失敗 Graph,ref BehaviorGraphRuntime<失敗> Runtime){}
}
