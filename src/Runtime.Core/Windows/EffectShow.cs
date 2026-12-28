using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Effects;
/// <summary>実行時のカメラ原点と描画先を <see cref="EffectShowBegin"/> / <see cref="EffectShowCommit"/> へ接続する。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsAfter(typeof(JointAttachmentUpdate))]
[RunsBefore(typeof(EffectShowBegin))]
public struct EffectShowRuntimeSetup:IWorldSystem {
    public void Update(EffectServer Effects,EngineHost Host,ref State State){
        if(Host.TryGetCameraPose(out var Origin,out _)){ Effects.LookFrom(new(Origin.M41,Origin.M42,Origin.M43)); }
        Effects.OnShowCommit=(Server,Works)=>{
            var Batch=Server.Pack(Works);
            if(Host.IsPortable){
                Host.PortableScene.SetEffects(Batch);
            }else{
                Host.Renderer?.SetEffects(Batch);
            }
        };
    }
}
/// <summary><see cref="EffectShowCommit"/> が <see cref="Present"/> より前に終わるよう順序を固定する。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(EffectShowCommit))]
[RunsBefore(typeof(Present))]
public struct EffectShowPresentFence:IWorldSystem {
    public void Update(EffectServer Effects){ }
}
