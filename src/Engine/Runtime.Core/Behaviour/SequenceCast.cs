using AIGameEngine.Entities;
using AIGameEngine.Numerics;
namespace AIGameEngine.Runtime.Behaviour;
/// <summary>このティックに、時間割が決めた値と、役の相手。</summary>
[Authoring.EngineService]
public sealed class SequenceStage{
    /// <summary>相手を探している役。<see cref="Steps"/> は、演出から見た近さ。</summary>
    private struct Search{
        internal Entity Role,Player,Found;
        internal string Name;
        internal int Steps;
    }
    private readonly record struct Actor(Entity Entity,bool FromStart,SequencePose Start);
    private readonly Dictionary<(string,SequenceProperty),SequenceValue>Named=[];
    private readonly Dictionary<(Entity,SequenceProperty),SequenceValue>Chosen=[];
    private readonly Dictionary<Entity,LogicalQuaternion>Turns=[];
    private readonly Dictionary<(Entity,string),Actor>Actors=[];
    private readonly List<Search>Searches=[];
    private readonly Action<string,SequenceProperty,SequenceValue>Write;
    private ulong Tick=ulong.MaxValue;
    private Entity Player;
    private SequenceAsset?Asset;
    private (Entity Entity,string?Name)?Cut;
    public SequenceStage()=>this.Write=this.Set;
    internal void Begin(ulong Now){
        if(this.Tick==Now){return;}
        this.Tick=Now;
        this.Named.Clear();
        this.Chosen.Clear();
        this.Turns.Clear();
        this.Actors.Clear();
        this.Searches.Clear();
        this.Cut=null;
    }

    // ---- 役の相手 ----

    internal void Seek(Entity Role,Entity Player,string Name)=>this.Searches.Add(new(){Role=Role,Player=Player,Name=Name,Steps=int.MaxValue});
    /// <summary>探している名前の物なら、今までに見つけた物と近さを比べる。</summary>
    internal void Offer(ulong Now,Entities.World World,Entity Entity,string?Name){
        if(this.Tick!=Now){return;}
        foreach(ref var Search in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(this.Searches)){
            if(!string.Equals(Search.Name,Name,StringComparison.Ordinal)){continue;}
            var Steps=StepsTo(World,Search.Player,Entity);
            var Known=World.IsAlive(Search.Found);
            if(Known&&(Steps>Search.Steps||Steps==Search.Steps&&Entity.Index>Search.Found.Index)){continue;}
            (Search.Found,Search.Steps)=(Entity,Steps);
        }
    }
    /// <returns>このティックに探した役か。</returns>
    internal bool TryTake(Entity Role,out Entity Found){
        foreach(var Search in this.Searches){
            if(Search.Role!=Role){continue;}
            Found=Search.Found;
            return true;
        }
        Found=default;
        return false;
    }
    internal void Cast(Entity Player,string Role,Entity Entity,bool FromStart,in SequencePose Start)=>this.Actors[(Player,Role)]=new(Entity,FromStart,Start);
    /// <summary>演出から上へ何回たどれば、相手を含む枝になるか。つながっていなければ最大の数。</summary>
    private static int StepsTo(Entities.World World,Entity From,Entity To){
        for(var Steps=0;;Steps++){
            for(var Below=To;;){
                if(Below==From){return Steps;}
                if(!TryParent(World,ref Below)){break;}
            }
            if(!TryParent(World,ref From)){return int.MaxValue;}
        }
    }
    private static bool TryParent(Entities.World World,ref Entity Entity){
        if(!World.TryGetComponent(Entity,out Parent Parent)||!World.IsAlive(Parent.Value)){return false;}
        Entity=Parent.Value;
        return true;
    }

    // ---- 値 ----

    internal void Show(Entity Player,SequenceAsset Asset,LogicalScalar Time){
        (this.Player,this.Asset)=(Player,Asset);
        Asset.Evaluate(Time,this.Write);
    }
    private void Set(string Node,SequenceProperty Property,SequenceValue Value){
        if(Property==SequenceProperty.Camera){
            if(!this.Actors.TryGetValue((this.Player,Value.Text!),out var Eye)){this.Cut=(default,Value.Text);}
            else if(Eye.Entity!=default){this.Cut=(Eye.Entity,null);}
            return;
        }
        if(!this.Actors.TryGetValue((this.Player,Node),out var Actor)){
            this.Named[(Node,Property)]=Value;
            return;
        }
        if(Actor.Entity==default){return;}
        if(!Actor.FromStart||Property is not (SequenceProperty.Position or SequenceProperty.Rotation or SequenceProperty.Scale)){
            this.Chosen[(Actor.Entity,Property)]=Value;
            return;
        }
        var Model=this.Asset!.OpeningOf(Node,Actor.Start);
        if(Property==SequenceProperty.Rotation){
            if(SequenceAsset.TryTurn(Value.Number,out var Turn)&&SequencePlacement.TryTurn(Actor.Start,Model,Turn,out Turn)){this.Turns[Actor.Entity]=Turn;}
        }else if(Property==SequenceProperty.Scale){
            this.Chosen[(Actor.Entity,Property)]=new(SequencePlacement.Grow(Actor.Start.Scale,Model.Scale,Value.Number),null);
        }else if(SequencePlacement.TryMove(Actor.Start,Model,Value.Number,out var Place)){
            this.Chosen[(Actor.Entity,Property)]=new(Place,null);
        }
    }
    /// <summary>役の相手に決まった値を先に、なければ名前で決まった値を読む。</summary>
    internal bool TryGet(ulong Now,Entity Entity,string?Name,SequenceProperty Property,out SequenceValue Value){
        Value=default;
        return this.Tick==Now&&(this.Chosen.TryGetValue((Entity,Property),out Value)||this.Named.TryGetValue((Name??string.Empty,Property),out Value));
    }
    internal bool TryGetTurn(ulong Now,Entity Entity,string?Name,out LogicalQuaternion Turn){
        Turn=default;
        return this.Tick==Now&&(this.Turns.TryGetValue(Entity,out Turn)
            ||this.TryGet(Now,Entity,Name,SequenceProperty.Rotation,out var Value)&&SequenceAsset.TryTurn(Value.Number,out Turn));
    }
    /// <param name="Active">このカメラが、今のカットか。</param>
    internal bool TryGetCamera(ulong Now,Entity Entity,string?Name,out bool Active){
        Active=false;
        if(this.Tick!=Now||this.Cut is not {} Cut){return false;}
        if(Cut.Name is null){Active=Cut.Entity==Entity;}
        else{Active=string.Equals(Cut.Name,Name,StringComparison.Ordinal);}
        return true;
    }
}
/// <summary>値を出す演出の役のうち、相手が決まっていない物を探すように頼む。初めから流し始めたときは、選び直す。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SequenceStep))]
public struct SequenceSeek:ISystem{
    public void Update(Entity Entity,in SequenceRole Role,in SequenceRoleRuntime Runtime,in Parent<SequenceRuntime> Player,SequenceStage Stage,in State State){
        if(!Player.Value.Shows){return;}
        Stage.Begin(State.FixedTick);
        if(string.IsNullOrEmpty(Role.Target)){return;}
        if(!Player.Value.Began&&State.World.TryGetComponent(Runtime.Actor,out SequenceTarget Now)&&string.Equals(Now.Name,Role.Target,StringComparison.Ordinal)){return;}
        Stage.Seek(Entity,Player.Entity,Role.Target);
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SequenceSeek))]
public struct SequenceFind:ISystem{
    public void Update(Entity Entity,in SequenceTarget Target,SequenceStage Stage,in State State)=>Stage.Offer(State.FixedTick,State.World,Entity,Target.Name);
}
/// <summary>役の相手を決め、始まりの姿を覚える。まだこのティックの値を書いていないので、相手は流す前の姿のまま。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SequenceFind))]
public struct SequenceCast:ISystem{
    public void Update(Entity Entity,in SequenceRole Role,ref SequenceRoleRuntime Runtime,in Parent<SequenceRuntime> Player,SequenceStage Stage,in State State){
        if(!Player.Value.Shows){return;}
        var Before=Runtime.Actor;
        if(string.IsNullOrEmpty(Role.Target)){Runtime.Actor=default;}
        else if(Stage.TryTake(Entity,out var Found)){Runtime.Actor=Found;}
        if(Role.From!=SequenceFrom.Start){Runtime.Started=false;}
        else if((Player.Value.Began||!Runtime.Started||Runtime.Actor!=Before)&&State.World.TryGetComponent(Runtime.Actor,out Transform Now)){
            Runtime.Started=true;
            Runtime.Start=new(Now.Position,Now.Rotation,Now.Scale);
        }
        Stage.Cast(Player.Entity,Role.Role??string.Empty,Runtime.Actor,Runtime.Started,in Runtime.Start);
    }
}
/// <summary>その時刻の値を、役の相手と、名前の同じ物に配る。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SequenceCast))]
public struct SequenceShow:ISystem{
    public void Update(Entity Entity,in Sequence Sequence,in SequenceRuntime Runtime,SequenceStage Stage,in State State){
        if(!Runtime.Shows||Runtime.Asset is not {} Asset){return;}
        Stage.Begin(State.FixedTick);
        Stage.Show(Entity,Asset,Sequence.Time);
    }
}
