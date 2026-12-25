using System.Globalization;
using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Windows;
namespace EffectProbe;
/// <summary>効果を置く場所。</summary>
public struct ProbeOrigin { }
public struct ProbeRuntime:IRuntimeComponent<ProbeOrigin> {
    public bool Done;
}
public struct ShiftRuntime:IRuntimeComponent<Transform> {
    public bool Done;
}
/// <summary>
/// 環境変数 <c>EFFECT_PROBE</c> の語を、すべて行う。<c>glow</c>、<c>smoke</c> は置く物、<c>old</c> は <see cref="GpuParticles"/> を、書かなければ新しい効果を使う。
/// <c>calm</c> は空気の乱れを止め、<c>many</c> は 100 か所に分けて置き、<c>far</c> は場面の全部を原点から遠くへ移す。<c>EFFECT_PROBE_RATE</c> は、生まれる数に掛ける。<c>EFFECT_PROBE_SEED</c> は乱数の種。
/// </summary>
internal static class ProbeMode {
    private static readonly string[]Words=(Environment.GetEnvironmentVariable("EFFECT_PROBE")??"glow smoke").Split(' ');
    internal static readonly float Rate=float.Parse(Environment.GetEnvironmentVariable("EFFECT_PROBE_RATE")??"1",CultureInfo.InvariantCulture);
    internal static readonly uint Seed=uint.Parse(Environment.GetEnvironmentVariable("EFFECT_PROBE_SEED")??"1",CultureInfo.InvariantCulture);
    internal static bool Has(string Word)=>Words.Contains(Word);
}
internal struct ProbeShift:ISystem {
    public void Update(ref Transform Transform,ref ShiftRuntime Runtime){
        if(Runtime.Done){ return; }
        Runtime.Done=true;
        if(!ProbeMode.Has("far")){ return; }
        var Distance=LogicalScalar.FromInt64(1_000_000_000_000L);
        Transform.Position+=new Logical.Vector3(Distance,Distance,-Distance);
    }
}
[RunsAfter(typeof(ProbeShift))]
internal struct ProbeSetup:ISystem {
    public void Spawn(ref Transform Transform,ref GpuParticles Particles,ref GpuParticlesRuntime Runtime){ }
    public void Spawn(ref Transform Transform,ref Sparks Sparks){ }
    public void Spawn(ref Transform Transform,ref Smoke Smoke){ }
    public void Update(in Transform Transform,in ProbeOrigin Origin,ref ProbeRuntime Runtime,ref State State){
        if(Runtime.Done){ return; }
        Runtime.Done=true;
        var Count=1;
        if(ProbeMode.Has("many")){ Count=100; }
        for(var Index=0;Index<Count;Index++){
            var Place=Transform;
            if(Count>1){ Place.Position+=new Logical.Vector3((Index%10-4.5f)*1.5f,0f,Index/10*1.5f); }
            this.Place(in Place,ProbeMode.Rate/Count,ProbeMode.Seed*1000u+(uint)Index,ref State);
        }
    }
    private void Place(in Transform Transform,float Rate,uint Seed,ref State State){
        var Old=ProbeMode.Has("old");
        var Unrest=1f;
        if(ProbeMode.Has("calm")){ Unrest=0f; }
        if(ProbeMode.Has("glow")){
            if(Old){
                State.World.CreateDeferred(Transform,new GpuParticles{
                    Capacity=(int)(16384*Rate),Rate=8000f*Rate,Lifetime=2f,Speed=4f,Area=new(0.2f,0f,0.2f),Gravity=3f,Turbulence=Unrest,Stretch=0.02f,Seed=Seed
                },default(GpuParticlesRuntime));
            }else{
                State.World.CreateDeferred(Transform,new Sparks{ Rate=8000f*Rate,Turbulence=Unrest,Seed=Seed });
            }
        }
        if(ProbeMode.Has("smoke")){
            if(Old){
                State.World.CreateDeferred(Transform,new GpuParticles{
                    Look=StageParticleLook.Smoke,Capacity=(int)(512*Rate),Rate=250f*Rate,Lifetime=2f,Speed=1f,Area=new(0.3f,0f,0.3f),Gravity=-0.8f,Drag=1f,Turbulence=0.6f*Unrest,
                    StartSize=0.3f,EndSize=1f,StartColor=new(0.5f),EndColor=new(0.5f),StartOpacity=0.5f,EndOpacity=0.5f,Seed=Seed
                },default(GpuParticlesRuntime));
            }else{
                State.World.CreateDeferred(Transform,new Smoke{ Rate=250f*Rate,Turbulence=0.6f*Unrest,Seed=Seed });
            }
        }
    }
}
