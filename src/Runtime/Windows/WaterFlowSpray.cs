using System.Numerics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>落ちる水のしぶき。となり合う落ちる水を 1 つの滝にまとめ、勢いの強い滝の下から、水の粒と細かい霧を出す。見た目だけで、水の量は変わらない。</summary>
internal sealed class WaterFlowSpray {
    /// <summary>しぶきを出す滝の数の上限。</summary>
    private const int Most=8;
    private const float DropLifetime=0.7f;
    private const float MistLifetime=1.6f;
    /// <summary>1 つの滝。となり合うマスの並び。</summary>
    internal readonly record struct Group(int Side,int Line,int From,int To,float Height,float Flow,Vector3 Landing);
    private struct Slot {
        internal bool Used;
        internal Group Fall;
        /// <summary>滝が止まってからの秒。出た粒が消えるまで、置き場を残す。</summary>
        internal float Quiet;
        internal GpuParticlesRuntime Drops;
        internal GpuParticlesRuntime Mist;
    }
    private readonly Slot[]Slots=new Slot[Most];
    /// <summary>落ちる水を、同じ段差でとなり合う物ごとにまとめる。勢いの強い順に並べる。</summary>
    internal static List<Group>Gather(List<WaterFall>Falls){
        List<Group>Groups=[];
        foreach(var Fall in Falls.OrderBy(static Fall=>(Fall.Side,Fall.Line,Fall.Along))){
            if(Groups.Count>0&&Groups[^1] is var Last&&Last.Side==Fall.Side&&Last.Line==Fall.Line&&Last.To+1==Fall.Along&&MathF.Abs(Last.Height-Fall.Height)<0.5f){
                var Count=Last.To-Last.From+1f;
                Groups[^1]=Last with{ To=Fall.Along,Height=(Last.Height*Count+Fall.Height)/(Count+1f),Flow=Last.Flow+Fall.Flow,Landing=(Last.Landing*Count+Fall.Landing)/(Count+1f) };
            }else{ Groups.Add(new(Fall.Side,Fall.Line,Fall.Along,Fall.Along,Fall.Height,Fall.Flow,Fall.Landing)); }
        }
        return [..Groups.OrderByDescending(static Group=>Group.Flow*Group.Height).Take(Most)];
    }
    internal void Update(Entity Entity,List<WaterFall>Falls,float CellSize,GpuEffectCollector Effects,EngineHost Host,ref State State){
        var Any=false;
        foreach(ref var Slot in this.Slots.AsSpan()){ Any|=Slot.Used; }
        if(Falls.Count==0&&!Any||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success){ return; }
        var Groups=Gather(Falls);
        foreach(ref var Slot in this.Slots.AsSpan()){
            if(!Slot.Used){ continue; }
            Slot.Quiet+=State.FrameDeltaSeconds;
            for(var Index=0;Index<Groups.Count;Index++){
                var Group=Groups[Index];
                if(Group.Side!=Slot.Fall.Side||Group.Line!=Slot.Fall.Line||Group.From>Slot.Fall.To||Group.To<Slot.Fall.From){ continue; }
                (Slot.Fall,Slot.Quiet)=(Group,0f);
                Groups.RemoveAt(Index);
                break;
            }
            if(Slot.Quiet>MistLifetime){ Slot=default; }
        }
        foreach(var Group in Groups){
            var Free=Array.FindIndex(this.Slots,static Slot=>!Slot.Used);
            if(Free<0){ break; }
            this.Slots[Free]=new(){ Used=true,Fall=Group };
        }
        for(var Index=0;Index<Most;Index++){
            ref var Slot=ref this.Slots[Index];
            if(!Slot.Used){ continue; }
            var (Drops,Mist)=Look(in Slot.Fall,CellSize,Slot.Quiet==0f);
            var Local=Matrix4x4.CreateTranslation(Slot.Fall.Landing)*View;
            // 固定点は範囲の中心に置く。滝は範囲から 1 km も離れない。
            var Place=new Logical.Vector3(World.M41,World.M42,World.M43);
            GpuParticlesUpdate.Emit(GpuEffectCollector.KeyOf(Entity,(uint)(Index*2+2)),in Drops,ref Slot.Drops,Place,View.Translation,in Local,Effects,State.FrameDeltaSeconds);
            GpuParticlesUpdate.Emit(GpuEffectCollector.KeyOf(Entity,(uint)(Index*2+3)),in Mist,ref Slot.Mist,Place,View.Translation,in Local,Effects,State.FrameDeltaSeconds);
        }
    }
    /// <summary>滝の幅、高さ、流れる量から、粒の出方を決める。</summary>
    internal static (GpuParticles Drops,GpuParticles Mist)Look(in Group Fall,float CellSize,bool Emitting){
        var Width=(Fall.To-Fall.From+1)*CellSize*0.5f;
        var Area=new Vector3(Width,0.02f,0.08f);
        if(Fall.Side<2){ Area=new(0.08f,0.02f,Width); }
        // 落ちてきた水の、1 秒あたりの勢い（m⁴/s）。
        var Power=Fall.Flow*Fall.Height;
        // 落ちた速さの一部で、はね上がる。
        var Hit=MathF.Sqrt(-2f*GravityQuery.Visual.Y*MathF.Max(Fall.Height,0f));
        return (new(){
            Look=StageParticleLook.Smoke,Emitting=Emitting,Capacity=4096,Rate=Math.Clamp(Power*4000f,0f,5000f),Area=Area,Lifetime=DropLifetime,Speed=Math.Clamp(Hit*0.4f,0.6f,3.5f),SpeedJitter=0.6f,Spread=0.7f,Gravity=-GravityQuery.Visual.Y,Drag=0.4f,
            StartSize=0.03f,EndSize=0.015f,Stretch=0.03f,FadeIn=0.02f,StartColor=new(0.92f,0.95f,0.97f),EndColor=new(0.92f,0.95f,0.97f),StartOpacity=0.75f,EndOpacity=0.3f,Collides=true,Bounce=0.1f,
        },new(){
            Look=StageParticleLook.Smoke,Emitting=Emitting,Capacity=1024,Rate=Math.Clamp(Power*400f,0f,500f),Area=Area,Lifetime=MistLifetime,Speed=Math.Clamp(Hit*0.12f,0.1f,1f),SpeedJitter=0.5f,Spread=0.9f,Gravity=0.3f,Drag=1.5f,
            Turbulence=0.3f,StartSize=0.15f,EndSize=0.6f,FadeIn=0.2f,StartColor=new(0.93f,0.95f,0.97f),EndColor=new(0.93f,0.95f,0.97f),StartOpacity=0.12f,EndOpacity=0f,
        });
    }
}
