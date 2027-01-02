using AIGameEngine.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Runtime.Physics;

namespace AIGameEngine.Runtime.Windows;

/// <summary>
/// 壁ごしの音。<see cref="AudioSource"/> と同じ Entity に付けると、耳との間に形（<see cref="Collider"/>）がある間、
/// 音が小さくこもって聞こえる。耳へ 3 本の光線を飛ばし、遮られた本数で決めるので、角の近くでは途中の大きさになる。
/// 音源と耳の Entity、その親の形、通り抜けられる形（トリガー）は数えない。
/// </summary>
/// <name ja="音の遮り" en="Audio occlusion" es="Oclusión de audio" zh="声音遮挡" ko="오디오 오클루전"/>
[SceneComponentOrder(SceneComponentCategory.Audio,30)]
public struct AudioOcclusion{
    /// <summary>音を遮る層。</summary>
    /// <summary xml:lang="en">Layers that block sound.</summary>
    /// <summary xml:lang="es">Capas que bloquean el sonido.</summary>
    /// <summary xml:lang="zh">遮挡声音的层。</summary>
    /// <summary xml:lang="ko">소리를 가리는 레이어.</summary>
    /// <name ja="遮る層" en="Occlusion layers" es="Capas de oclusión" zh="遮挡层" ko="차폐 레이어"/>
    public PhysicsLayerMask Layers;
    /// <summary>全部遮られた時の音量の倍率。0 から 1。</summary>
    /// <summary xml:lang="en">Volume multiplier when fully blocked. 0 to 1.</summary>
    /// <summary xml:lang="es">Multiplicador de volumen con bloqueo total. De 0 a 1.</summary>
    /// <summary xml:lang="zh">完全遮挡时的音量倍率。0 到 1。</summary>
    /// <summary xml:lang="ko">완전히 가려졌을 때의 음량 배율. 0~1.</summary>
    /// <name ja="遮られた時の音量" en="Occluded volume" es="Volumen ocluido" zh="遮挡时音量" ko="차폐 시 음량"/>
    public float Volume;
    /// <summary>全部遮られた時に、これより高い音を弱める（Hz）。0 ならこもらせない。</summary>
    /// <summary xml:lang="en">Attenuates sounds higher than this when fully blocked (Hz). 0 disables muffling.</summary>
    /// <summary xml:lang="es">Atenúa los sonidos más agudos que esto con bloqueo total (Hz). 0 no amortigua.</summary>
    /// <summary xml:lang="zh">完全遮挡时削弱高于此值的声音（Hz）。0 则不发闷。</summary>
    /// <summary xml:lang="ko">완전히 가려졌을 때 이보다 높은 소리를 줄입니다(Hz). 0이면 먹먹하게 하지 않습니다.</summary>
    /// <name ja="こもらせる周波数" en="Cutoff frequency" es="Frecuencia de corte" zh="截止频率" ko="차단 주파수"/>
    public float CutoffHertz;
    /// <summary>左右の光線を、音源の中心から離す幅（m）。</summary>
    /// <summary xml:lang="en">Distance by which the left and right rays are offset from the source center (m).</summary>
    /// <summary xml:lang="es">Separación de los rayos izquierdo y derecho respecto al centro de la fuente (m).</summary>
    /// <summary xml:lang="zh">左右射线偏离声源中心的距离（米）。</summary>
    /// <summary xml:lang="ko">좌우 광선을 음원 중심에서 떨어뜨리는 폭(m).</summary>
    /// <name ja="光線の左右の幅" en="Ray spread width" es="Separación de rayos" zh="射线左右间距" ko="광선 좌우 간격"/>
    public float Width;
    /// <summary>今の遮られ方。0 は遮る物が無く、1 は全部遮られている。実行中に書かれる。</summary>
    /// <summary xml:lang="en">Current occlusion: 0 nothing blocks, 1 fully blocked. Written at runtime.</summary>
    /// <summary xml:lang="es">Oclusión actual: 0 nada bloquea, 1 bloqueo total. Se escribe en ejecución.</summary>
    /// <summary xml:lang="zh">当前遮挡状况：0 无遮挡，1 完全遮挡。运行时写入。</summary>
    /// <summary xml:lang="ko">현재 차폐 상태: 0은 가림 없음, 1은 완전 차폐. 실행 중에 기록됩니다.</summary>
    /// <name ja="遮られ具合" en="Occlusion amount" es="Grado de oclusión" zh="遮挡程度" ko="차폐 정도"/>
    public float Amount;
    /// <summary>今こもった音を鳴らしているか。実行中に書かれる。</summary>
    /// <summary xml:lang="en">Whether a muffled sound is playing now. Written at runtime.</summary>
    /// <summary xml:lang="es">Si ahora suena amortiguado. Se escribe en ejecución.</summary>
    /// <summary xml:lang="zh">当前是否在播放发闷的声音。运行时写入。</summary>
    /// <summary xml:lang="ko">지금 먹먹한 소리를 내는지 여부. 실행 중에 기록됩니다.</summary>
    /// <name ja="こもっている" en="Muffled" es="Amortiguado" zh="声音发闷" ko="먹먹함"/>
    public bool Muffled;
    /// <summary>直近に調べた、遮られた割合。実行中に書かれる。</summary>
    /// <summary xml:lang="en">Blocked ratio from the latest check. Written at runtime.</summary>
    /// <summary xml:lang="es">Proporción bloqueada de la última comprobación. Se escribe en ejecución.</summary>
    /// <summary xml:lang="zh">最近一次检测的遮挡比例。运行时写入。</summary>
    /// <summary xml:lang="ko">최근에 조사한 가려진 비율. 실행 중에 기록됩니다.</summary>
    /// <name ja="直近の遮られ割合" en="Target occlusion" es="Oclusión objetivo" zh="目标遮挡比例" ko="목표 차폐 비율"/>
    public float Target;
    /// <summary>次に調べるまでの秒数。実行中に書かれる。</summary>
    /// <summary xml:lang="en">Seconds until the next check. Written at runtime.</summary>
    /// <summary xml:lang="es">Segundos hasta la próxima comprobación. Se escribe en ejecución.</summary>
    /// <summary xml:lang="zh">距下次检测的秒数。运行时写入。</summary>
    /// <summary xml:lang="ko">다음 검사까지의 초. 실행 중에 기록됩니다.</summary>
    /// <name ja="次に調べるまでの秒数" en="Time to next check" es="Tiempo hasta la comprobación" zh="下次检测倒计时" ko="다음 검사까지 시간"/>
    public float Wait;
    /// <summary>1 度でも調べたか。実行中に書かれる。</summary>
    /// <summary xml:lang="en">Whether it has been checked at least once. Written at runtime.</summary>
    /// <summary xml:lang="es">Si se ha comprobado al menos una vez. Se escribe en ejecución.</summary>
    /// <summary xml:lang="zh">是否至少检测过一次。运行时写入。</summary>
    /// <summary xml:lang="ko">한 번이라도 조사했는지 여부. 실행 중에 기록됩니다.</summary>
    /// <name ja="調べた" en="Checked" es="Comprobado" zh="已检测" ko="검사함"/>
    public bool Listened;

    public AudioOcclusion(){
        this.Layers=PhysicsLayerMask.All;
        this.Volume=0.35f;
        this.CutoffHertz=900f;
        this.Width=0.5f;
    }
    /// <summary>今の遮られ方での音量の倍率。</summary>
    public readonly float Gain=>1f+(Math.Clamp(float.IsFinite(this.Volume)?this.Volume:0f,0f,1f)-1f)*Math.Clamp(float.IsFinite(this.Amount)?this.Amount:0f,0f,1f);
}

/// <summary>耳と音源の間の形を調べて、<see cref="AudioOcclusion.Amount"/> をなめらかに近づける。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(AudioListenerSync))]
[RunsBefore(typeof(AudioSourceSync))]
public struct AudioOcclusionSync:ISystem{
    /// <summary>0 から 1 まで変わるのにかける秒数。急に切り替わると耳につく。</summary>
    private const float FadeSeconds=0.15f;
    /// <summary>形を調べ直す間隔。光線は重いので、毎回は飛ばさない。</summary>
    private const float CheckSeconds=0.1f;
    /// <summary>音源が一度に調べないように、時期を分ける数。</summary>
    private const int Groups=6;
    public void Update(Entity Entity,in Transform Transform,ref AudioOcclusion Occlusion,EngineHost Host,ref State State){
        var Delta=Math.Clamp(State.FrameDeltaSeconds,0f,0.25f);
        Occlusion.Wait-=Delta;
        if(!Occlusion.Listened||Occlusion.Wait<=0f){
            if(!Host.TryOcclusion(Entity,State.World,in Occlusion,out var Found)){Found=0f;}
            Occlusion.Target=Found;
            Occlusion.Wait=Occlusion.Listened?CheckSeconds:CheckSeconds*(Entity.Id%Groups+1)/Groups;
            Occlusion.Listened=true;
        }
        var Target=Occlusion.Target;
        var Step=Delta/FadeSeconds;
        Occlusion.Amount=Target>Occlusion.Amount?MathF.Min(Target,Occlusion.Amount+Step):MathF.Max(Target,Occlusion.Amount-Step);
        // 境目で行き来しないように、こもらせ始める値と、やめる値を分ける。
        if(Occlusion.Amount>0.6f){Occlusion.Muffled=true;}else if(Occlusion.Amount<0.4f){Occlusion.Muffled=false;}
    }
}
