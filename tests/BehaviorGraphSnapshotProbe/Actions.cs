using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Behaviour;
using CSharpGameEngine.Runtime.Simulation;
namespace BehaviorGraphSnapshotProbe;
/// <summary>グラフの条件が読む値。時刻だけで決まるので、同じ所から続ければ同じになる。</summary>
public struct 値 {
    public int 時;
    public int 距離;
    public int 数;
}
/// <summary>決めた長さだけ動いて終わる行動。</summary>
public struct 甲:IBehaviorAction { public int 長さ;public bool 失敗;public int 進み;public BehaviorResult Result{get;set;} }
public struct 乙:IBehaviorAction { public int 長さ;public bool 失敗;public int 進み;public BehaviorResult Result{get;set;} }
public struct 丙:IBehaviorAction { public int 長さ;public bool 失敗;public int 進み;public BehaviorResult Result{get;set;} }
/// <summary>行動ごとの、始めた数、System が動いた数、やめさせられた数。</summary>
public struct 数え { public int 始め;public int 動き;public int やめ; }
public struct 記録 { public 数え 甲;public 数え 乙;public 数え 丙; }
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct 見る:ISystem {
    /// <summary>11 ティックごとに、近づいたり離れたりする。</summary>
    public void Update(ref 値 Values){ Values.時++;Values.距離=Values.時/11%3==1?3:10; }
}
internal struct 甲を行う:ISystem {
    public void Update(ref 甲 Action,ref 記録 Record){ if(Action.進み++==0){ Record.甲.始め++; } Record.甲.動き++;if(Action.進み>=Action.長さ){ Action.Result=Action.失敗?BehaviorResult.Failure:BehaviorResult.Success; } }
}
internal struct 乙を行う:ISystem {
    public void Update(ref 乙 Action,ref 記録 Record){ if(Action.進み++==0){ Record.乙.始め++; } Record.乙.動き++;if(Action.進み>=Action.長さ){ Action.Result=Action.失敗?BehaviorResult.Failure:BehaviorResult.Success; } }
}
internal struct 丙を行う:ISystem {
    public void Update(ref 丙 Action,ref 記録 Record){ if(Action.進み++==0){ Record.丙.始め++; } Record.丙.動き++;if(Action.進み>=Action.長さ){ Action.Result=Action.失敗?BehaviorResult.Failure:BehaviorResult.Success; } }
}
internal struct 甲をやめた:ISystem {
    public void Update(in BehaviorStopped<甲> Stopped,ref State State){ if(State.World.TryGetComponent(Stopped.Entity,out 記録 Record)){ Record.甲.やめ++;State.World.TrySetComponent(Stopped.Entity,in Record); } }
}
internal struct 乙をやめた:ISystem {
    public void Update(in BehaviorStopped<乙> Stopped,ref State State){ if(State.World.TryGetComponent(Stopped.Entity,out 記録 Record)){ Record.乙.やめ++;State.World.TrySetComponent(Stopped.Entity,in Record); } }
}
internal struct 丙をやめた:ISystem {
    public void Update(in BehaviorStopped<丙> Stopped,ref State State){ if(State.World.TryGetComponent(Stopped.Entity,out 記録 Record)){ Record.丙.やめ++;State.World.TrySetComponent(Stopped.Entity,in Record); } }
}
