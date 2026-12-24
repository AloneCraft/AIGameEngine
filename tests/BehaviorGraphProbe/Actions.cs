using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Behaviour;
using CSharpGameEngine.Runtime.Simulation;
namespace BehaviorGraphProbe;
public enum 色 { 白,赤 }
public struct 箱 { public int 深さ; }
/// <summary>グラフの条件が読む値。</summary>
public struct 値 {
    public LogicalScalar 距離;
    public LogicalScalar 限り;
    public LogicalScalar 間;
    public bool 旗;
    public bool 怖い;
    public int 数;
    public 色 色;
    public 箱 箱;
    public Logical.Vector3 家;
    public Entity 友;
}
public struct 甲:IBehaviorAction { public bool 始め;public BehaviorResult Result{get;set;} }
public struct 乙:IBehaviorAction { public bool 始め;public BehaviorResult Result{get;set;} }
public struct 丙:IBehaviorAction { public bool 始め;public BehaviorResult Result{get;set;} }
public struct 行く:IBehaviorAction {
    public LogicalScalar 速さ;
    public Logical.Vector3 先;
    public Entity 誰;
    public int 段;
    public bool 急ぐ;
    public int 動いた;
    public BehaviorResult Result{get;set;}
}
/// <summary>行動ごとの、始めた数、System が動いた数、やめさせられた数。</summary>
public struct 数え { public int 始め;public int 動き;public int やめ; }
public struct 記録 { public 数え 甲;public 数え 乙;public 数え 丙; }
// 順番は書かない。グラフの後に動くように、自動で並ぶはず。
internal struct 甲を行う:ISystem {
    public void Update(ref 甲 Action,ref 記録 Record){ if(Action.始め){ Action.始め=false;Record.甲.始め++; } Record.甲.動き++; }
}
internal struct 乙を行う:ISystem {
    public void Update(ref 乙 Action,ref 記録 Record){ if(Action.始め){ Action.始め=false;Record.乙.始め++; } Record.乙.動き++; }
}
internal struct 丙を行う:ISystem {
    public void Update(ref 丙 Action,ref 記録 Record){ if(Action.始め){ Action.始め=false;Record.丙.始め++; } Record.丙.動き++; }
}
internal struct 行くを行う:ISystem {
    public void Update(ref 行く Action)=>Action.動いた++;
}
/// <summary>送り手が 1 つも無い知らせを受け取るとビルドが止まるので、送り手をここに置く。実際には送らない。</summary>
internal struct 送らない:ISystem {
    public void Update(ref 記録 Record,in EventWriter<BehaviorStopped<甲>> First,in EventWriter<BehaviorStopped<乙>> Second,in EventWriter<BehaviorStopped<丙>> Third){}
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
/// <summary>見本の見張りが、何を見ているか。</summary>
public struct 視界() {
    /// <summary>探す相手。</summary>
    public Entity 泥棒;
    /// <summary>今見えている相手。</summary>
    public Entity 相手;
    public Logical.Vector3 東=new(4,0,0);
    public Logical.Vector3 西=new(-4,0,0);
}
public struct 歩く:IBehaviorAction { public Logical.Vector3 行き先;public LogicalScalar 速さ;public BehaviorResult Result{get;set;} }
public struct 追う:IBehaviorAction { public LogicalScalar 速さ;public BehaviorResult Result{get;set;} }
[SystemPhase(SystemPhase.FrameInput)]
internal struct 見る:ISystem {
    public void Update(in Transform Transform,ref 視界 Sight,in State State)=>
        Sight.相手=State.World.TryGetComponent(Sight.泥棒,out Transform Thief)&&(Thief.Position-Transform.Position).LengthSquared<LogicalScalar.FromInt64(25)?Sight.泥棒:default;
}
[SystemPhase(SystemPhase.PostPhysics)]
internal struct 歩くを行う:ISystem {
    public void Update(ref Transform Transform,ref 歩く Walk,in State State){ if(Steps.Toward(ref Transform,Walk.行き先.R,Walk.速さ,State.FixedTickRate)){ Walk.Result=BehaviorResult.Success; } }
}
[SystemPhase(SystemPhase.PostPhysics)]
internal struct 追うを行う:ISystem {
    public void Update(ref Transform Transform,ref 追う Chase,in 視界 Sight,in State State){
        if(!State.World.TryGetComponent(Sight.相手,out Transform Thief)){ Chase.Result=BehaviorResult.Failure; }
        else if(Steps.Toward(ref Transform,Thief.Position.R,Chase.速さ,State.FixedTickRate)){ Chase.Result=BehaviorResult.Success; }
    }
}
internal static class Steps {
    /// <summary>1 ティック分進む。着いたら <see langword="true"/>。</summary>
    internal static bool Toward(ref Transform Transform,LogicalScalar Goal,LogicalScalar Speed,int Rate){
        var Step=Speed/LogicalScalar.FromInt64(Rate);
        var Way=Goal-Transform.Position.R;
        if(Way*Way<=Step*Step){
            Transform.Position=new(Goal,Transform.Position.U,Transform.Position.F);
            return true;
        }
        Transform.Position+=new Logical.Vector3(Way>LogicalScalar.Zero?Step:-Step,0,0);
        return false;
    }
}
