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
/// <summary>集めた効果を描画器へ渡す。表示の後に渡すと、絵が 1 フレーム遅れ、まだ描いていない仕事が、いつも次の仕事に置き換わる。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(EffectShowBegin))]
[RunsBefore(typeof(Present))]
internal struct EffectShowCommit:IWorldSystem {
    public void Update(EffectServer Effects,EngineHost Host,ref State State){
        if(Effects.Submit(State.InterpolationAlpha) is not { } Works){ return; }
        // 描く側がまだ進めていない刻みは、次のフレームへ引き継ぐ。
        var Batch=Effects.Pack(Works);
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
        Host.PortableScene.SetEffects(Batch);
#else
        Host.Renderer?.SetEffects(Batch);
#endif
    }
}
