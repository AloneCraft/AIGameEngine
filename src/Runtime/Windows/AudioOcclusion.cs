using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Runtime.Windows;

/// <summary>
/// 壁ごしの音。<see cref="AudioSource"/> と同じ Entity に付けると、耳との間に形（<see cref="Collider"/>）がある間、
/// 音が小さくこもって聞こえる。耳へ 3 本の光線を飛ばし、遮られた本数で決めるので、角の近くでは途中の大きさになる。
/// 音源と耳の Entity、その親の形、通り抜けられる形（トリガー）は数えない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Audio,30)]
public struct AudioOcclusion{
    /// <summary>音を遮る層。</summary>
    public PhysicsLayerMask Layers;
    /// <summary>全部遮られた時の音量の倍率。0 から 1。</summary>
    public float Volume;
    /// <summary>全部遮られた時に、これより高い音を弱める（Hz）。0 ならこもらせない。</summary>
    public float CutoffHertz;
    /// <summary>左右の光線を、音源の中心から離す幅（m）。</summary>
    public float Width;
    /// <summary>今の遮られ方。0 は遮る物が無く、1 は全部遮られている。実行中に書かれる。</summary>
    public float Amount;
    /// <summary>今こもった音を鳴らしているか。実行中に書かれる。</summary>
    public bool Muffled;
    /// <summary>直近に調べた、遮られた割合。実行中に書かれる。</summary>
    public float Target;
    /// <summary>次に調べるまでの秒数。実行中に書かれる。</summary>
    public float Wait;
    /// <summary>1 度でも調べたか。実行中に書かれる。</summary>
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
internal struct AudioOcclusionSync:ISystem{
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
