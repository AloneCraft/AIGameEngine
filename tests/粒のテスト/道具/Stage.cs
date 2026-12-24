using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Simulation;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>生成した ECS とメインループで、効果を置いて動かす。時計だけを、試験が決めた間隔で進める。</summary>
internal sealed partial class Stage {
    /// <summary>30、60、120 のどれでも割り切れる、1 秒の数。</summary>
    private const int Second=240;
    private readonly WorldOwner Owner=new();
    private State State;
    private GeneratedSystemSet Systems;
    private FixedTickScheduler Scheduler=new();
    internal ref Entities.World World=>ref this.Owner.World;
    /// <summary>このフレームに描画の側へ渡された仕事。</summary>
    internal List<EffectWork>Works { get; }=[];
    internal Logical.Vector3 Camera { get; set; }=Logical.Vector3.Zero;

    internal Stage(){
        this.State=this.Owner.CreateState();
        this.State.Enabled=true;
    }
    /// <summary>この速さの 1 フレームを進める。</summary>
    internal List<EffectWork>Frame(int FramesPerSecond=60){
        this.Works.Clear();
        EffectInbox.Works=this.Works;
        EffectInbox.Camera=this.Camera;
        GeneratedGameLoop.RunFrame(ref this.State,ref this.Systems,ref this.Scheduler,Second/FramesPerSecond,Second);
        return this.Works;
    }
    internal Entity Add(in Transform Transform,in Fountain Fountain)=>this.World.Create(Transform,Fountain);
    internal Entity Add(in Transform Transform,in Puff Puff,in Breeze Breeze)=>this.World.Create(Transform,Puff,Breeze);
    internal Entity Add(in Striker Striker)=>this.World.Create(Striker);
    internal void Move(Entity Entity,Logical.Vector3 Place)=>Assert.True(this.World.TrySetComponent(Entity,new Transform{ Position=Place }));
    internal void Remove(Entity Entity)=>this.World.Destroy(Entity);
}
