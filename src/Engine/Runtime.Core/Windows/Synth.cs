using System.Numerics;
using AIGameEngine.Audio;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 数値から音を作る。同じ Entity の <see cref="AudioSource"/> が、作った音を鳴らす（音量・場所・繰り返しはそちらで決める）。
/// 値を変えると、すぐ作り直す。
/// </summary>
/// <name ja="シンセ音源" en="Synth source" es="Fuente de sintetizador" zh="合成音源" ko="신스 음원"/>
[SceneComponentOrder(SceneComponentCategory.Audio,10)]
public struct SynthSource(){
    /// <name ja="波形" en="Waveform" es="Forma de onda" zh="波形" ko="파형"/>
    public SynthWave Wave=SynthWave.Sine;
    /// <summary>
    /// 鳴らす音の並び。空白で区切り、<c>C4</c>・<c>F#3</c>・<c>Bb5</c> のように書く。<c>-</c> は休み、<c>_</c> は前の音を伸ばす、<c>C4+E4+G4</c> は和音。
    /// </summary>
    /// <summary xml:lang="en">Sequence of notes to play. Separate with spaces, written as <c>C4</c>, <c>F#3</c>, <c>Bb5</c>. <c>-</c> is a rest, <c>_</c> holds the previous note, <c>C4+E4+G4</c> is a chord.</summary>
    /// <summary xml:lang="es">Secuencia de notas que suenan. Se separan con espacios y se escriben como <c>C4</c>, <c>F#3</c>, <c>Bb5</c>. <c>-</c> es silencio, <c>_</c> prolonga la nota anterior y <c>C4+E4+G4</c> es un acorde.</summary>
    /// <summary xml:lang="zh">要播放的音符序列。用空格分隔，写成 <c>C4</c>、<c>F#3</c>、<c>Bb5</c>。<c>-</c> 表示休止，<c>_</c> 延长前一个音，<c>C4+E4+G4</c> 表示和弦。</summary>
    /// <summary xml:lang="ko">재생할 음의 배열. 공백으로 구분해 <c>C4</c>, <c>F#3</c>, <c>Bb5</c>처럼 쓴다. <c>-</c>는 쉼표, <c>_</c>는 앞 음 늘이기, <c>C4+E4+G4</c>는 화음.</summary>
    /// <name ja="音の並び" en="Notes" es="Notas" zh="音符序列" ko="음표 배열"/>
    public string Notes="A4";
    /// <summary>並びの 1 つ分の長さ（秒）。</summary>
    /// <summary xml:lang="en">Length of one step of the sequence (seconds).</summary>
    /// <summary xml:lang="es">Duración de un paso de la secuencia (segundos).</summary>
    /// <summary xml:lang="zh">序列中一个音的时长（秒）。</summary>
    /// <summary xml:lang="ko">배열 한 칸의 길이(초).</summary>
    /// <name ja="音の長さ（秒）" en="Note length (s)" es="Duración de nota (s)" zh="音符时长（秒）" ko="음 길이(초)"/>
    public float NoteSeconds=0.5f;
    /// <summary>別の波で高さを揺らす強さと、揺らす波の高さの倍率（周波数変調）。鐘や金属の音になる。</summary>
    /// <summary xml:lang="en">Strength with which another wave wobbles the pitch, and the pitch ratio of that wave (frequency modulation). Produces bell or metallic sounds.</summary>
    /// <summary xml:lang="es">Intensidad con la que otra onda hace oscilar el tono, y la proporción de tono de esa onda (modulación de frecuencia). Produce sonidos de campana o metálicos.</summary>
    /// <summary xml:lang="zh">用另一个波使音高抖动的强度，以及该波的音高倍率（频率调制）。可得到钟声或金属声。</summary>
    /// <summary xml:lang="ko">다른 파형으로 음높이를 흔드는 세기와 그 파형의 음높이 배율(주파수 변조). 종이나 금속 소리가 난다.</summary>
    /// <name ja="変調の強さ" en="Modulation amount" es="Intensidad de modulación" zh="调制强度" ko="변조 강도"/>
    public float Modulation=0f;
    /// <name ja="変調の倍率" en="Modulation ratio" es="Proporción de modulación" zh="调制倍率" ko="변조 배율"/>
    public float ModulationRatio=2f;
    /// <summary>立ち上がり、減り、鳴り続ける大きさ（0～1）、消えるまで。</summary>
    /// <summary xml:lang="en">Attack, decay, sustain level (0 to 1), and release.</summary>
    /// <summary xml:lang="es">Ataque, caída, nivel de sostenido (0 a 1) y liberación.</summary>
    /// <summary xml:lang="zh">起音、衰减、延音音量（0～1）、释音。</summary>
    /// <summary xml:lang="ko">어택, 디케이, 서스테인 크기(0～1), 릴리스.</summary>
    /// <name ja="アタック" en="Attack" es="Ataque" zh="起音" ko="어택"/>
    public float Attack=0.01f;
    /// <name ja="ディケイ" en="Decay" es="Caída" zh="衰减" ko="디케이"/>
    public float Decay=0.1f;
    /// <name ja="サステイン" en="Sustain" es="Sostenido" zh="延音" ko="서스테인"/>
    public float Sustain=0.7f;
    /// <name ja="リリース" en="Release" es="Liberación" zh="释音" ko="릴리스"/>
    public float Release=0.15f;
    /// <summary>この高さ（Hz）より上を弱める。0 なら弱めない。</summary>
    /// <summary xml:lang="en">Attenuates above this frequency (Hz). 0 disables it.</summary>
    /// <summary xml:lang="es">Atenúa por encima de esta frecuencia (Hz). 0 no atenúa.</summary>
    /// <summary xml:lang="zh">削弱高于该频率（Hz）的声音。0 表示不削弱。</summary>
    /// <summary xml:lang="ko">이 주파수(Hz)보다 위를 약하게 한다. 0이면 약하게 하지 않는다.</summary>
    /// <name ja="カットオフ周波数" en="Cutoff frequency" es="Frecuencia de corte" zh="截止频率" ko="차단 주파수"/>
    public float Cutoff=0f;
    /// <summary>少しずらした音を重ねて厚くする（0～1）。</summary>
    /// <summary xml:lang="en">Layers a slightly shifted sound to make it thicker (0 to 1).</summary>
    /// <summary xml:lang="es">Superpone un sonido ligeramente desplazado para darle cuerpo (0 a 1).</summary>
    /// <summary xml:lang="zh">叠加略微偏移的声音使其更厚实（0～1）。</summary>
    /// <summary xml:lang="ko">살짝 어긋난 소리를 겹쳐 두껍게 만든다(0～1).</summary>
    /// <name ja="デチューン" en="Detune" es="Desafinación" zh="失谐" ko="디튠"/>
    public float Detune=0f;
}
public struct SynthSourceRuntime:IRuntimeComponent<SynthSource>{
    internal SynthSource Built;
    internal string?Name;
}
/// <summary>
/// 響きのある場所。耳がこの箱（Entity から見た大きさ）の中にあると、鳴る音に残響が付く。入れ子なら、いちばん強い所が効く。
/// </summary>
/// <name ja="響きの場所" en="Reverb zone" es="Zona de reverberación" zh="混响区域" ko="리버브 영역"/>
[SceneComponentOrder(SceneComponentCategory.Audio,11)]
public struct ReverbZone(){
    /// <name ja="幅" en="Width" es="Ancho" zh="宽度" ko="너비"/>
    public float Width=10f;
    /// <name ja="高さ" en="Height" es="Alto" zh="高度" ko="높이"/>
    public float Height=5f;
    /// <name ja="奥行き" en="Length" es="Longitud" zh="长度" ko="길이"/>
    public float Length=10f;
    /// <summary>響きが消えるまでの長さ（秒）。広い部屋ほど長い。</summary>
    /// <summary xml:lang="en">Time until the reverberation dies out (seconds). Longer for larger rooms.</summary>
    /// <summary xml:lang="es">Duración hasta que se apaga la reverberación (segundos). Más larga en salas grandes.</summary>
    /// <summary xml:lang="zh">混响消失所需时间（秒）。房间越大越长。</summary>
    /// <summary xml:lang="ko">울림이 사라지기까지의 길이(초). 넓은 방일수록 깁니다.</summary>
    /// <name ja="響きの長さ" en="Reverb time" es="Tiempo de reverberación" zh="混响时间" ko="잔향 시간"/>
    public float Seconds=2f;
    /// <summary>元の音に混ぜる大きさ（0～1）。</summary>
    /// <summary xml:lang="en">Amount mixed into the original sound (0 to 1).</summary>
    /// <summary xml:lang="es">Cantidad que se mezcla con el sonido original (0 a 1).</summary>
    /// <summary xml:lang="zh">混入原声的大小（0～1）。</summary>
    /// <summary xml:lang="ko">원래 소리에 섞는 크기(0~1).</summary>
    /// <name ja="混ぜる量" en="Wet level" es="Nivel de efecto" zh="混响量" ko="혼합량"/>
    public float Amount=0.5f;
    /// <summary>高い音が早く消える強さ（0～1）。柔らかい壁ほど大きい。</summary>
    /// <summary xml:lang="en">How quickly high frequencies die out (0 to 1). Larger for soft walls.</summary>
    /// <summary xml:lang="es">Rapidez con la que se apagan los agudos (0 a 1). Mayor con paredes blandas.</summary>
    /// <summary xml:lang="zh">高音更快消失的强度（0～1）。墙面越柔软越大。</summary>
    /// <summary xml:lang="ko">높은 소리가 빨리 사라지는 정도(0~1). 부드러운 벽일수록 큽니다.</summary>
    /// <name ja="高音の減衰" en="Damping" es="Amortiguación" zh="阻尼" ko="감쇠"/>
    public float Damping=0.4f;
    /// <summary>箱の縁から、この距離（m）で弱まる。</summary>
    /// <summary xml:lang="en">It weakens within this distance (m) from the edge of the box.</summary>
    /// <summary xml:lang="es">Se debilita a partir de esta distancia (m) del borde de la caja.</summary>
    /// <summary xml:lang="zh">从箱体边缘起在此距离（m）内减弱。</summary>
    /// <summary xml:lang="ko">상자 가장자리에서 이 거리(m)만큼 약해집니다.</summary>
    /// <name ja="縁で弱まる距離" en="Fade distance" es="Distancia de atenuación" zh="淡出距离" ko="페이드 거리"/>
    public float Fade=1f;
}
/// <summary>耳のある所の響き。</summary>
internal readonly record struct ReverbSetting(float Seconds,float Damping,float Amount);
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(AudioListenerSync))]
[RunsBefore(typeof(AudioSourceSync))]
public struct SynthBuild:ISystem{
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
public struct ReverbZoneCollect:ISystem{
    public void Update(Entity Entity,in Transform Transform,in ReverbZone Zone,EngineHost Host,ref State State){
        if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out var Frame)!=FixedTransformResolveStatus.Success||!Host.TryListenerFrom(in World,Frame,out var Ear)){return;}
        var Inside=MathF.Min(Zone.Width*0.5f-MathF.Abs(Ear.X),MathF.Min(Zone.Height*0.5f-MathF.Abs(Ear.Y),Zone.Length*0.5f-MathF.Abs(Ear.Z)));
        if(!(Inside>0f)){return;}
        var Amount=Math.Clamp(Zone.Amount,0f,1f);
        if(Zone.Fade>0f){Amount*=Math.Clamp(Inside/Zone.Fade,0f,1f);}
        Host.Sound.Offer(new(Math.Clamp(Zone.Seconds,0.1f,8f),Math.Clamp(Zone.Damping,0f,1f),Amount));
    }
}
