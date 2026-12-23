using System.Numerics;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Animation;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 煙と炎の箱。箱の中を細かいマスに分け、空気の流れを GPU で計算する。中に置いた <see cref="GasEmitter"/> が煙と熱を足し、<see cref="SoftCollider"/> が押しのける。
/// 箱の中心は Entity の場所。底は床として空気を通さず、ほかの面からは外へ抜ける。見た目だけで、ゲームの状態には影響しない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,33)]
public struct GasVolume() {
    /// <summary>箱の大きさ（m）。</summary>
    public Vector3 Size=new(3f,5f,3f);
    /// <summary>いちばん長い辺のマスの数。計算の重さは、この 3 乗で増える。</summary>
    public int Resolution=112;
    /// <summary>熱い空気が浮き上がる強さと、煙が沈む強さ（m/s²）。</summary>
    public float Buoyancy=9f;
    public float SmokeWeight=0.4f;
    /// <summary>細かい渦を戻す強さ。</summary>
    public float Swirl=1.2f;
    /// <summary>煙が消える速さと、冷める速さ（1 秒あたり）。</summary>
    public float Fading=0.35f;
    public float Cooling=1.3f;
    /// <summary>煙の色と濃さ（1 m あたり）。</summary>
    public Vector3 Color=new(0.35f,0.34f,0.33f);
    public float Thickness=7f;
    /// <summary>炎の明るさ。0 なら光らない。</summary>
    public float FireBrightness=30000f;
    /// <summary>箱の中を吹く風（箱から見た R と F、m/s）。</summary>
    public float WindR=0f;
    public float WindF=0f;
}
public struct GasVolumeRuntime:IRuntimeComponent<GasVolume> {
    internal ulong Serial;
}
/// <summary>煙と熱が出る所。いちばん近い <see cref="GasVolume"/> でなく、場所が中に入っている箱のすべてに効く。</summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,34)]
public struct GasEmitter() {
    public bool Emitting=true;
    public float Radius=0.25f;
    /// <summary>1 秒に足す煙と熱の量。</summary>
    public float Smoke=4f;
    public float Heat=6f;
    /// <summary>+U の向きへ吹き出す速さ（m/s）。</summary>
    public float Speed=1.5f;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(GpuEffectsBegin))]
[RunsAfter(typeof(CameraOriginSync))]
[RunsAfter(typeof(JointAttachmentUpdate))]
internal struct GasEmitterCollect:ISystem {
    public void Update(Entity Entity,in GasEmitter Emitter,GpuEffectCollector Collector,EngineHost Host,ref State State){
        if(!Emitter.Emitting||!(Emitter.Radius>0f)||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success){ return; }
        var Up=new Vector3(View.M21,View.M22,View.M23);
        Collector.GasEmitters.Add((View,Emitter,Up.LengthSquared()>1e-12f?Vector3.Normalize(Up)*Emitter.Speed:Vector3.Zero));
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(GasEmitterCollect))]
[RunsAfter(typeof(SoftBodiesCollect))]
internal struct GasVolumeUpdate:ISystem {
    public void Update(Entity Entity,in GasVolume Volume,ref GasVolumeRuntime Runtime,GpuEffectCollector Collector,SoftBodies Bodies,EngineHost Host,ref State State){
        if(Host.Renderer is null||!(Volume.Size.X>0f)||!(Volume.Size.Y>0f)||!(Volume.Size.Z>0f)
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success
            ||!Matrix4x4.Invert(View,out var ToVolume)){ return; }
        var Size=Volume.Size;
        var Cell=MathF.Max(Size.X,MathF.Max(Size.Y,Size.Z))/Math.Clamp(Volume.Resolution,8,256);
        // マスの数の上限を超える箱は、全体を粗くする。
        var Wanted=Size.X*Size.Y*Size.Z/(Cell*Cell*Cell);
        if(Wanted>StageGasVolume.MaximumCells*0.9f){ Cell*=MathF.Cbrt(Wanted/(StageGasVolume.MaximumCells*0.9f)); }
        int Cells(float Length)=>Math.Max((int)(Length/Cell),4);
        List<StageGasSource>Sources=[];
        void Add(Vector3 Local,float Radius,Vector4 Amounts,Vector3 Velocity){
            var Reach=Vector3.Abs(Local)-Size*0.5f;
            if(Sources.Count<StageGasVolume.MaximumSources&&Reach.X<Radius&&Reach.Y<Radius&&Reach.Z<Radius){
                Sources.Add(new(){ PositionAndRadius=new(Local/Size+new Vector3(0.5f),Radius/Size.Y),Amounts=Amounts,Velocity=new(Velocity,0f) });
            }
        }
        foreach(var (Place,Emitter,Velocity) in Collector.GasEmitters){
            Add(Vector3.Transform(Place.Translation,ToVolume),Emitter.Radius,new(Emitter.Smoke,Emitter.Heat,0f,0f),Vector3.TransformNormal(Velocity,ToVolume));
        }
        foreach(var Body in Bodies.Bodies){
            // カプセルは、並べた球で表す。
            var Length=Vector3.Distance(Body.Start,Body.End);
            var Balls=Math.Clamp((int)MathF.Ceiling(Length/MathF.Max(Body.Radius,1e-3f)),0,3);
            for(var Ball=0;Ball<=Balls;Ball++){
                var Center=Balls==0?Body.Start:Vector3.Lerp(Body.Start,Body.End,Ball/(float)Balls);
                Add(Vector3.Transform(Center,ToVolume),Body.Radius,new(0f,0f,1f,0f),Vector3.TransformNormal(Body.Velocity,ToVolume));
            }
        }
        Runtime.Serial++;
        Collector.Add(new StageGasVolume(GpuEffectCollector.KeyOf(Entity,1u),Cells(Size.X),Cells(Size.Y),Cells(Size.Z),Runtime.Serial,Matrix4x4.CreateScale(Size)*View,Size,Math.Clamp(State.FrameDeltaSeconds,0f,1f/30f),
            new(Volume.Buoyancy,Volume.SmokeWeight,Volume.Swirl,MathF.Max(Volume.Fading,0f)),new(Volume.Color,MathF.Max(Volume.Thickness,0f)),
            new(MathF.Max(Volume.FireBrightness,0f),MathF.Max(Volume.Cooling,0f),Volume.WindR,Volume.WindF),[.. Sources]));
    }
}
