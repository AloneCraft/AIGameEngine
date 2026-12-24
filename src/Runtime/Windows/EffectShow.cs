using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Effects;
/// <summary>このフレームの描画空間を決める。効果ごとの生成した System が、この後に描く値を書く。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsAfter(typeof(JointAttachmentUpdate))]
internal struct EffectShowBegin:IWorldSystem {
    public void Update(EffectServer Effects,EngineHost Host,ref State State){
        if(Host.TryGetCameraPose(out var Origin,out _)){ Effects.LookFrom(new(Origin.M41,Origin.M42,Origin.M43)); }
    }
}
/// <summary>集めた効果を描画器へ渡す。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(EffectShowBegin))]
internal struct EffectShowCommit:IWorldSystem {
    public void Update(EffectServer Effects,EngineHost Host,ref State State){
        if(Effects.Submit(State.InterpolationAlpha) is { } Works&&Host.Renderer is { } Renderer){ Renderer.SetEffects(Works); }
    }
}
