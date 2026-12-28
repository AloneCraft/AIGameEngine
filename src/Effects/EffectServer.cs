using System.Numerics;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.World;
using EcsWorld=CSharpGameEngine.Entities.World;

namespace CSharpGameEngine.Effects;

/// <summary>置いてある効果の全部。生成した System が値を書き、環境ごとの System が <see cref="Submit"/> で描画の側へ渡す。</summary>
[EngineService]
public sealed class EffectServer {
    private readonly Dictionary<EffectProgram,EffectGroup>Groups=[];
    private readonly List<EffectWork>Works=[];
    private Logical.Vector3 Camera;
    private bool WasSubmitted;
    private EffectBatch?Last;
    /// <summary>時刻を外から決める物の、時刻（始めからの刻みの数）と、撮り直しの番号。</summary>
    private readonly Dictionary<Entity,(ulong Tick,uint Take)>Clocks=[];
    /// <summary>時刻を外から決める物の組。ほかの物の粒を戻さないように、置き場を分ける。</summary>
    private readonly Dictionary<(EffectProgram Program,Entity Entity),(EffectGroup Group,bool IsSeen)>Clocked=[];
    /// <summary>新しい順でない、使っている組の一覧。診断に使う。</summary>
    public IReadOnlyCollection<EffectGroup>All=>[..this.Groups.Values,..this.Clocked.Values.Select(static Item=>Item.Group)];

    public EffectGroup Group(EffectProgram Program,int BirthKinds,int TickRate){
        if(!this.Groups.TryGetValue(Program,out var Group)){
            Group=new(Program,BirthKinds,TickRate);
            this.Groups.Add(Program,Group);
        }
        return Group;
    }
    /// <summary>この刻みの、効果の時刻を決める。値を集める System より前に呼ぶ。</summary>
    internal void SetClock(Entity Entity,in EffectClock Clock,int TickRate){
        // 固定小数点では、1/60 秒を 60 回足しても 1 秒に少し足りない。
        const long Slack=1024;
        var Ticks=LogicalNumeric.FloorQuotientClamped(Clock.Time*LogicalScalar.FromInt64(TickRate*Slack)+LogicalScalar.One,LogicalScalar.FromInt64(Slack));
        this.Clocks[Entity]=((ulong)Math.Max(Ticks,0L),Clock.Take);
    }
    /// <summary>この刻みの値を集める組。<see cref="EffectGroup.Turns"/> 回集めて、1 回ごとに <see cref="EffectGroup.EndTurn"/> を呼ぶ。</summary>
    public EffectGroup Open(Entity Entity,EffectProgram Program,int BirthKinds,int TickRate){
        if(!this.Clocks.TryGetValue(Entity,out var Time)){ return this.Group(Program,BirthKinds,TickRate); }
        if(!this.Clocked.TryGetValue((Program,Entity),out var Found)){ Found.Group=new(Program,BirthKinds,TickRate,HasClock:true); }
        this.Clocked[(Program,Entity)]=(Found.Group,true);
        Found.Group.Aim(Time.Tick,Time.Take);
        return Found.Group;
    }
    /// <summary>描く値を書く組。まだ刻みを進めていなければ null。</summary>
    public EffectGroup?Find(Entity Entity,EffectProgram Program){
        if(this.Clocked.TryGetValue((Program,Entity),out var Found)){ return Found.Group; }
        return this.Groups.GetValueOrDefault(Program);
    }
    /// <summary>出来事を、同じ種類の効果の全部に伝える。</summary>
    public void Hear<T>(EffectProgram Program,int BirthKinds,int TickRate,int Kind,in T Event) where T:struct {
        this.Group(Program,BirthKinds,TickRate).Hear(Kind,in Event);
        foreach(var (Key,Item) in this.Clocked){
            if(ReferenceEquals(Key.Program,Program)){ Item.Group.Hear(Kind,in Event); }
        }
    }
    public bool TryPose(Entity Entity,EcsWorld World,out EffectPose Pose){
        Pose=default;
        if(WorldTransform.TryResolveWorld(Entity,World,out FixedAffineTransform Found,out _)!=FixedTransformResolveStatus.Success){ return false; }
        static Vector3 Axis(LogicalScalar R,LogicalScalar U,LogicalScalar F){
            if(new Logical.Vector3(R,U,F).TryToSingle(out var Value)&&Value.LengthSquared()>1e-12f){ return Vector3.Normalize(Value); }
            return Vector3.Zero;
        }
        Pose=new(new(Found.M41,Found.M42,Found.M43),Axis(Found.M11,Found.M12,Found.M13),Axis(Found.M21,Found.M22,Found.M23),Axis(Found.M31,Found.M32,Found.M33));
        return true;
    }

    /// <summary>この刻みの、場面の値。</summary>
    public EffectScene Scene { get; }=new();
    /// <summary>段が読む場面の値を集める。</summary>
    public uint[]Gather<T>(Entity Entity,EffectPlacement Placed,int Anchor,in EffectFrame Frame,float Reach) where T:struct,IEffectSource {
        var Key=(typeof(T),Placed.Anchors[Anchor].Row);
        var Found=T.Gather(this.Scene,new(Entity,Frame,Reach),Placed.Gathered.GetValueOrDefault(Key)??[]);
        Placed.Gathered[Key]=Found;
        return Found;
    }
    /// <summary>最後の刻みで集めた値。描くときに使う。</summary>
    public uint[]Kept<T>(EffectPlacement Placed,int Anchor) where T:struct,IEffectSource=>Placed.Gathered.GetValueOrDefault((typeof(T),Placed.Anchors[Anchor].Row))??[];

    /// <summary>集めた値を 1 刻みにまとめる。</summary>
    internal void CommitTick(){
        foreach(var Group in this.Groups.Values){ Group.CommitTick(); }
        this.Clocks.Clear();
        foreach(var (Key,Item) in this.Clocked.ToArray()){
            Item.Group.ForgetEvents();
            if(Item.IsSeen){
                this.Clocked[Key]=(Item.Group,false);
            }else{
                this.Clocked.Remove(Key);
            }
        }
    }
    /// <summary>このフレームの、描画空間の原点。</summary>
    public void LookFrom(Logical.Vector3 Camera)=>this.Camera=Camera;
    public Vector3 CenterOf(EffectPlacement Placed){
        if((Placed.Pose.Place-this.Camera).TryToSingle(out var Center)){ return Center; }
        return Vector3.Zero;
    }
    /// <summary>描画の側へ渡す仕事を集める。渡す物も、消す物もなければ null。</summary>
    public EffectWork[]?Submit(float Alpha){
        this.Works.Clear();
        foreach(var Group in this.All){
            this.FindShapes(Group);
            if(Group.Submit(Alpha) is { } Work){ this.Works.Add(Work); }
        }
        if(this.Works.Count==0&&!this.WasSubmitted){ return null; }
        this.WasSubmitted=this.Works.Count>0;
        return [..this.Works];
    }
    /// <summary>形を置く段の形を、初めて描く前に読む。読めない形の粒は出ない。</summary>
    private void FindShapes(EffectGroup Group){
        if(Group.Shapes.Length>0||!Group.Program.Drawings.Any(static Item=>Item.Mesh is not null)){ return; }
        Group.Shapes=[..Group.Program.Drawings.Select(this.ShapeOf)];
    }
    private EffectShape?ShapeOf(EffectDrawing Drawing){
        if(Drawing.Mesh is null){ return null; }
        return EffectShapes.Of(Drawing.Mesh,this.Scene.Surroundings);
    }
    /// <summary>このフレームのカメラ原点を提供するフック（未設定時は LookFrom の値を維持）。</summary>
    public Action<EffectServer>?OnShowBegin { get;set; }
    /// <summary>確定した描画仕事を受け取るフック。</summary>
    public Action<EffectServer,EffectWork[]>?OnShowCommit { get;set; }
    /// <summary>描く側へ渡す形にする。描く側が前の仕事をまだ進めていなければ、その刻みも入れる。効果が 1 つもなければ null。</summary>
    public EffectBatch?Pack(EffectWork[]Works){
        if(Works.Length==0){
            this.Last=null;
        }else{
            this.Last=new(Works,this.Last);
        }
        return this.Last;
    }
}

/// <summary>固定ティックの終わりに、集めた値を 1 刻みにする。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
public struct EffectTickCommit:IWorldSystem {
    public void Update(EffectServer Effects)=>Effects.CommitTick();
}

/// <summary>このフレームの描画空間を決める。効果ごとの生成した System が、この後に描く値を書く。</summary>
[SystemPhase(SystemPhase.Presentation)]
public struct EffectShowBegin:IWorldSystem {
    public void Update(EffectServer Effects)=>Effects.OnShowBegin?.Invoke(Effects);
}

/// <summary>集めた効果を描画器へ渡す。効果ごとの生成した System の後ろで 1 回だけ動く。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(EffectShowBegin))]
public struct EffectShowCommit:IWorldSystem {
    public void Update(EffectServer Effects,in State State){
        if(Effects.Submit(State.InterpolationAlpha) is { } Works){
            Effects.OnShowCommit?.Invoke(Effects,Works);
        }
    }
}
