using System.Numerics;
using CSharpGameEngine.Audio;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 数値から音を作る。同じ Entity の <see cref="AudioSource"/> が、作った音を鳴らす（音量・場所・繰り返しはそちらで決める）。
/// 値を変えると、すぐ作り直す。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Audio,10)]
public struct SynthSource() {
    public SynthWave Wave=SynthWave.Sine;
    /// <summary>
    /// 鳴らす音の並び。空白で区切り、<c>C4</c>・<c>F#3</c>・<c>Bb5</c> のように書く。<c>-</c> は休み、<c>_</c> は前の音を伸ばす、<c>C4+E4+G4</c> は和音。
    /// </summary>
    public string Notes="A4";
    /// <summary>並びの 1 つ分の長さ（秒）。</summary>
    public float NoteSeconds=0.5f;
    /// <summary>別の波で高さを揺らす強さと、揺らす波の高さの倍率（周波数変調）。鐘や金属の音になる。</summary>
    public float Modulation=0f;
    public float ModulationRatio=2f;
    /// <summary>立ち上がり、減り、鳴り続ける大きさ（0～1）、消えるまで。</summary>
    public float Attack=0.01f;
    public float Decay=0.1f;
    public float Sustain=0.7f;
    public float Release=0.15f;
    /// <summary>この高さ（Hz）より上を弱める。0 なら弱めない。</summary>
    public float Cutoff=0f;
    /// <summary>少しずらした音を重ねて厚くする（0～1）。</summary>
    public float Detune=0f;
}
public struct SynthSourceRuntime:IRuntimeComponent<SynthSource> {
    internal SynthSource Built;
    internal string?Name;
}
/// <summary>
/// 響きのある場所。耳がこの箱（Entity から見た大きさ）の中にあると、鳴る音に残響が付く。入れ子なら、いちばん強い所が効く。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Audio,11)]
public struct ReverbZone() {
    public float Width=10f;
    public float Height=5f;
    public float Length=10f;
    /// <summary>響きが消えるまでの長さ（秒）。広い部屋ほど長い。</summary>
    public float Seconds=2f;
    /// <summary>元の音に混ぜる大きさ（0～1）。</summary>
    public float Amount=0.5f;
    /// <summary>高い音が早く消える強さ（0～1）。柔らかい壁ほど大きい。</summary>
    public float Damping=0.4f;
    /// <summary>箱の縁から、この距離（m）で弱まる。</summary>
    public float Fade=1f;
}
/// <summary>耳のある所の響き。</summary>
internal readonly record struct ReverbSetting(float Seconds,float Damping,float Amount);
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(AudioListenerSync))]
[RunsBefore(typeof(AudioSourceSync))]
internal struct SynthBuild:ISystem {
    public void Update(Entity Entity,in SynthSource Synth,ref SynthSourceRuntime Runtime,ref AudioSource Source,EngineHost Host){
        if(Runtime.Name is null||!Runtime.Built.Equals(Synth)){
            var Settings=new SynthSettings(Synth.Wave,Synth.Notes??"",Synth.NoteSeconds,Synth.Modulation,Synth.ModulationRatio,Synth.Attack,Synth.Decay,Synth.Sustain,Synth.Release,Synth.Cutoff,Synth.Detune,Source.Loop);
            Runtime.Built=Synth;
            Runtime.Name=Host.Sound.Synthesize(in Settings);
        }
        Source.Sound=Runtime.Name;
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(AudioListenerSync))]
[RunsBefore(typeof(AudioSourceSync))]
internal struct ReverbZoneCollect:ISystem {
    public void Update(Entity Entity,in Transform Transform,in ReverbZone Zone,EngineHost Host,ref State State){
        if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out var Frame)!=FixedTransformResolveStatus.Success||!Host.TryListenerFrom(in World,Frame,out var Ear)){ return; }
        var Inside=MathF.Min(Zone.Width*0.5f-MathF.Abs(Ear.X),MathF.Min(Zone.Height*0.5f-MathF.Abs(Ear.Y),Zone.Length*0.5f-MathF.Abs(Ear.Z)));
        if(!(Inside>0f)){ return; }
        var Amount=Math.Clamp(Zone.Amount,0f,1f);
        if(Zone.Fade>0f){ Amount*=Math.Clamp(Inside/Zone.Fade,0f,1f); }
        Host.Sound.Offer(new(Math.Clamp(Zone.Seconds,0.1f,8f),Math.Clamp(Zone.Damping,0f,1f),Amount));
    }
}
