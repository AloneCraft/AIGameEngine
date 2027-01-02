using System.Numerics;
using AIGameEngine.Entities;
namespace AIGameEngine.Runtime.Animation;
/// <summary>
/// 動きの途中の合図。<see cref="Source"/> は動きを流している Entity。固定ティックで送るので、受け取る System は
/// <c>Update(in AnimationNotified Event)</c> と書けば、合図 1 回につき 1 回呼ばれる。
/// </summary>
public struct AnimationNotified:IEvent{
    public Entity Source;
    public string Name;
    public string Payload;
}
/// <summary>
/// <see cref="SkeletalMesh"/> の今の動き（<see cref="AnimationPlayer"/>、<see cref="Locomotion"/> など）の上に、別の動きを重ねる。
/// <see cref="Clip"/> は指定した部位を置き換え（走りながら手を振る、攻撃する）、その後で <see cref="Additive"/> は初めの姿勢からの差を足し込む
/// （息づかい、反動、のけぞり）。どちらも <see cref="BlendSeconds"/> 秒かけて現れて消える。空にすると消える。
/// </summary>
/// <name ja="アニメーションの重ね合わせ" en="Animation layers" es="Capas de animación" zh="动画分层" ko="애니메이션 레이어"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,8)]
public struct AnimationLayers(){
    /// <summary>上書きする動き（<c>Assets/…</c> または <c>道:動きの名前</c>）。</summary>
    /// <name ja="上書きする動き" en="Override clip" es="Clip de sustitución" zh="覆盖动画" ko="덮어쓰기 클립"/>
    /// <summary xml:lang="en">Overriding motion (<c>Assets/…</c> or <c>path:motion name</c>).</summary>
    /// <summary xml:lang="es">Movimiento que sustituye (<c>Assets/…</c> o <c>ruta:nombre del movimiento</c>).</summary>
    /// <summary xml:lang="zh">覆盖用的动作（<c>Assets/…</c> 或 <c>路径:动作名</c>）。</summary>
    /// <summary xml:lang="ko">덮어쓰는 움직임(<c>Assets/…</c> 또는 <c>경로:움직임 이름</c>).</summary>
    public string Clip="";
    /// <summary>上書きする関節。名前を <c>;</c> で区切ると、その関節と先の全部。空なら全身。</summary>
    /// <name ja="上書きする関節" en="Joints" es="Articulaciones" zh="骨骼关节" ko="관절"/>
    /// <summary xml:lang="en">Joints to override. Separate names with <c>;</c>; each includes the joint and everything beyond it. Empty means the whole body.</summary>
    /// <summary xml:lang="es">Articulaciones que se sustituyen. Separa los nombres con <c>;</c>; cada uno incluye esa articulación y todas las siguientes. Si está vacío, es todo el cuerpo.</summary>
    /// <summary xml:lang="zh">要覆盖的关节。名称用 <c>;</c> 分隔，包括该关节及其之后的全部。留空表示全身。</summary>
    /// <summary xml:lang="ko">덮어쓸 관절. 이름을 <c>;</c>로 구분하면 그 관절과 그 아래 전부입니다. 비우면 전신입니다.</summary>
    public string Joints="";
    /// <summary>効きの強さ（0～1）。</summary>
    /// <name ja="ウェイト" en="Weight" es="Peso" zh="权重" ko="가중치"/>
    /// <summary xml:lang="en">Strength of the effect (0 to 1).</summary>
    /// <summary xml:lang="es">Intensidad del efecto (de 0 a 1).</summary>
    /// <summary xml:lang="zh">作用强度（0～1）。</summary>
    /// <summary xml:lang="ko">효과의 세기(0~1).</summary>
    public float Weight=1f;
    /// <name ja="再生速度" en="Play rate" es="Velocidad de reproducción" zh="播放速率" ko="재생 속도"/>
    public float Speed=1f;
    /// <summary>false なら 1 回流して消える。<see cref="Time"/> を 0 に戻すと、もう一度流れる。</summary>
    /// <name ja="ループ" en="Loop" es="Bucle" zh="循环" ko="루프"/>
    /// <summary xml:lang="en">If false, plays once and disappears. Set <see cref="Time"/> back to 0 to play it again.</summary>
    /// <summary xml:lang="es">Si es false, se reproduce una vez y desaparece. Devuelve <see cref="Time"/> a 0 para reproducirlo otra vez.</summary>
    /// <summary xml:lang="zh">为 false 时播放一次后消失。将 <see cref="Time"/> 归 0 可再次播放。</summary>
    /// <summary xml:lang="ko">false이면 한 번 재생하고 사라집니다. <see cref="Time"/>을 0으로 되돌리면 다시 재생합니다.</summary>
    public bool Loop=false;
    /// <name ja="再生時刻" en="Time" es="Tiempo" zh="时间" ko="시간"/>
    public float Time=0f;
    /// <summary><see cref="Clip"/> の途中の合図。書き方は <see cref="AnimationPlayer.Notifies"/> と同じ。</summary>
    /// <name ja="合図" en="Notifies" es="Notificaciones" zh="通知" ko="노티파이"/>
    /// <summary xml:lang="en">Notifies during <see cref="Clip"/>. Written the same way as <see cref="AnimationPlayer.Notifies"/>.</summary>
    /// <summary xml:lang="es">Notificaciones durante <see cref="Clip"/>. Se escriben igual que <see cref="AnimationPlayer.Notifies"/>.</summary>
    /// <summary xml:lang="zh"><see cref="Clip"/> 播放途中的通知。写法与 <see cref="AnimationPlayer.Notifies"/> 相同。</summary>
    /// <summary xml:lang="ko"><see cref="Clip"/> 중간의 신호. 쓰는 법은 <see cref="AnimationPlayer.Notifies"/>와 같습니다.</summary>
    public string Notifies="";
    /// <summary>足し込む動き。</summary>
    /// <name ja="加算する動き" en="Additive clip" es="Clip aditivo" zh="叠加动画" ko="애디티브 클립"/>
    /// <summary xml:lang="en">Motion to add on top.</summary>
    /// <summary xml:lang="es">Movimiento que se suma.</summary>
    /// <summary xml:lang="zh">叠加的动作。</summary>
    /// <summary xml:lang="ko">더해 넣는 움직임.</summary>
    public string Additive="";
    /// <name ja="加算する関節" en="Additive joints" es="Articulaciones aditivas" zh="叠加关节" ko="애디티브 관절"/>
    public string AdditiveJoints="";
    /// <name ja="加算のウェイト" en="Additive weight" es="Peso aditivo" zh="叠加权重" ko="애디티브 가중치"/>
    public float AdditiveWeight=1f;
    /// <name ja="加算の再生速度" en="Additive play rate" es="Velocidad aditiva" zh="叠加播放速率" ko="애디티브 재생 속도"/>
    public float AdditiveSpeed=1f;
    /// <name ja="加算のループ" en="Additive loop" es="Bucle aditivo" zh="叠加循环" ko="애디티브 루프"/>
    public bool AdditiveLoop=true;
    /// <name ja="加算の再生時刻" en="Additive time" es="Tiempo aditivo" zh="叠加时间" ko="애디티브 시간"/>
    public float AdditiveTime=0f;
    /// <name ja="ブレンド秒数" en="Blend time" es="Tiempo de mezcla" zh="混合时间" ko="블렌드 시간"/>
    public float BlendSeconds=0.2f;
}
public struct AnimationLayersRuntime:IRuntimeComponent<AnimationLayers>{
    internal AnimationLayerSlot?Override;
    internal AnimationLayerSlot?Added;
    /// <summary>重ねた結果。元の動きの並びは書き換えない。</summary>
    internal JointPose[]?Output;
    /// <summary>重ねる前の姿勢の並び。null は静止した姿勢。</summary>
    internal JointPose[]?Source;
    internal List<AnimationNotify>?Due;
    public string?Error;
}
/// <summary>重ねる動き 1 つ分の状態。</summary>
internal sealed class AnimationLayerSlot{
    internal string Name="";
    internal AnimationClip?Clip;
    /// <summary>現れ具合（0～1）。</summary>
    private float Blend;
    private PoseFade?Fade;
    private bool Restarted;
    private string?MaskText;
    private bool[]?Mask;
    private string?NotifyText;
    private JointPose[]?Target;
    private JointPose[]?Sampled;
    private JointPose[]?Reference;
    private AnimationClip?ReferenceClip;
    private System.Collections.Immutable.ImmutableArray<AnimationNotify>Notifies=[];
    /// <summary>合図があれば、時刻は固定ティックで進める。</summary>
    internal bool FixedTime=>!this.Notifies.IsDefaultOrEmpty;

    /// <summary>指定された動きと合図に合わせる。動きが変わったら、時刻を初めへ戻す。</summary>
    internal void Prepare(Skeleton Skeleton,string?Name,string?Notifies,ref float Time,ref string?Error){
        Name??="";
        if(!string.Equals(this.Name,Name,StringComparison.Ordinal)){
            var Replaced=this.Clip is not null;
            this.Name=Name;
            this.NotifyText=null;
            // 空にしたときは、前の動きを残して消していく。
            if(Name.Length>0){
                if(Replaced){
                    Time=0f;
                    this.Restarted=true;
                }
                this.Clip=null;
                Error=null;
                try{
                    this.Clip=SkeletalAssetCache.Clip(Name,Skeleton);
                }
                catch(Exception Failure) when(Failure is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException){
                    Error=Failure.Message;
                }
            }
        }
        Notifies??="";
        if(this.Clip is {} Clip&&!string.Equals(this.NotifyText,Notifies,StringComparison.Ordinal)){
            this.NotifyText=Notifies;
            try{
                this.Notifies=AnimationNotifies.Sorted([..Clip.Notifies,..AnimationNotifies.Parse(Notifies)]);
            }
            catch(InvalidDataException Failure){
                this.Notifies=Clip.Notifies;
                Error=Failure.Message;
            }
        }
    }
    /// <summary>固定ティック 1 つ分だけ時刻を進め、通った合図を <paramref name="Due"/> に入れる。</summary>
    internal void Step(float Seconds,bool Loop,ref float Time,List<AnimationNotify>Due){
        if(this.Clip is not {} Clip||this.Name.Length==0||!float.IsFinite(Seconds)){return;}
        AnimationNotifies.Collect(this.Notifies.AsSpan(),Clip.DurationSeconds,Clip.ClipTime(Time,Loop),Seconds,Loop,Due);
        Time=Clip.ClipTime(Time+Seconds,Loop);
    }
    /// <summary>画面の更新 1 回分。この動きを姿勢へ重ねる強さを返す。0 なら重ねない。</summary>
    internal float Advance(Skeleton Skeleton,float Delta,float Speed,bool Loop,float BlendSeconds,float Weight,string?Joints,ref float Time,ref string?Error){
        if(this.Clip is not {} Clip){return 0f;}
        if(!float.IsFinite(Speed)){Speed=0f;}
        if(this.Name.Length>0){
            if(!this.FixedTime){Time+=Delta*Speed;}
            Time=Clip.ClipTime(Time,Loop);
        }
        // 一回だけの動きは、端に着くときに消え終わるように、手前から消し始める。
        var Lead=Math.Min(Math.Max(BlendSeconds,0f)*Math.Abs(Speed),Clip.DurationSeconds*0.5f);
        var Shown=this.Name.Length>0&&(Loop||(Speed>=0f&&Time<Clip.DurationSeconds-Lead||Speed<0f&&Time>Lead));
        var Change=BlendSeconds>0f?Delta/BlendSeconds:1f;
        this.Blend=Math.Clamp(Shown?this.Blend+Change:this.Blend-Change,0f,1f);
        if(!(this.Blend>0f)){
            if(this.Name.Length==0){
                this.Clip=null;
                this.Notifies=[];
            }
            return 0f;
        }
        if(this.Mask is null||!string.Equals(this.MaskText,Joints,StringComparison.Ordinal)){
            this.MaskText=Joints;
            try{
                this.Mask=PoseLayers.Mask(Skeleton,Joints);
            }
            catch(InvalidDataException Failure){
                // 無い関節を指定したら、どこにも重ねずに理由を残す。
                this.Mask=new bool[Skeleton.JointCount];
                Error=Failure.Message;
            }
        }
        this.Target??=new JointPose[Skeleton.JointCount];
        this.Sampled??=new JointPose[Skeleton.JointCount];
        this.Fade??=new(Skeleton.Rest);
        if(this.Restarted){
            this.Restarted=false;
            this.Fade.Start(BlendSeconds);
        }
        Clip.Sample(Skeleton,Time,Loop,this.Target);
        this.Fade.Apply(Delta,this.Target,this.Sampled);
        return PoseFade.Cubic(this.Blend)*Math.Clamp(Weight,0f,1f);
    }
    internal void Override(Span<JointPose>Pose,float Weight)=>PoseLayers.Override(Pose,this.Sampled,this.Mask,Weight);
    internal void Add(Skeleton Skeleton,Span<JointPose>Pose,float Weight){
        if(this.Clip is not {} Clip){return;}
        if(!ReferenceEquals(this.ReferenceClip,Clip)){
            this.ReferenceClip=Clip;
            this.Reference??=new JointPose[Skeleton.JointCount];
            Clip.Sample(Skeleton,0f,false,this.Reference);
        }
        PoseLayers.Add(Pose,this.Sampled,this.Reference,this.Mask,Weight);
    }
}
/// <summary>動きの部品が姿勢を書いた後で重ね、足の接地と制御リグの前に終える。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SkeletalMeshSetup))]
[RunsAfter(typeof(AnimationPlayerUpdate))]
[RunsAfter(typeof(LocomotionAnimation))]
[RunsAfter(typeof(MotionMatchingPose))]
[RunsBefore(typeof(RigGoalCollect))]
[RunsBefore(typeof(Character.FootIkUpdate))]
public struct AnimationLayerUpdate:ISystem{
    private const float MaximumDeltaSeconds=0.1f;
    public void Update(ref SkeletalMeshRuntime Mesh,ref AnimationLayers Layers,ref AnimationLayersRuntime Runtime,in State State){
        if(Mesh.Skeleton is not {} Skeleton||Mesh.Pose is not {} Current||Mesh.Model is not {} Model||Mesh.Palette is not {} Palette){return;}
        var Delta=Math.Min(State.FrameDeltaSeconds,MaximumDeltaSeconds);
        var Over=Runtime.Override??=new();
        var Added=Runtime.Added??=new();
        Over.Prepare(Skeleton,Layers.Clip,Layers.Notifies,ref Layers.Time,ref Runtime.Error);
        Added.Prepare(Skeleton,Layers.Additive,"",ref Layers.AdditiveTime,ref Runtime.Error);
        var OverWeight=Over.Advance(Skeleton,Delta,Layers.Speed,Layers.Loop,Layers.BlendSeconds,Layers.Weight,Layers.Joints,ref Layers.Time,ref Runtime.Error);
        var AddedWeight=Added.Advance(Skeleton,Delta,Layers.AdditiveSpeed,Layers.AdditiveLoop,Layers.BlendSeconds,Layers.AdditiveWeight,Layers.AdditiveJoints,ref Layers.AdditiveTime,ref Runtime.Error);
        // 元の動きがこのフレームに書かなければ、前に覚えた並びが元の姿勢のまま。
        var Stacked=ReferenceEquals(Current,Runtime.Output);
        if(!Stacked){Runtime.Source=ReferenceEquals(Current,Mesh.RestPose)?null:Current;}
        if(!(OverWeight>0f)&&!(AddedWeight>0f)){
            if(!Stacked){return;}
            if(Runtime.Source is null&&Mesh.RestPose is {} Rest){Skeleton.Rest.CopyTo(Rest);}
            if((Runtime.Source??Mesh.RestPose) is {} Restored){
                Mesh.Pose=Restored;
                Skeleton.ComputePalette(Restored,Model,Palette);
            }
            return;
        }
        var Output=Runtime.Output??=new JointPose[Skeleton.JointCount];
        if(Runtime.Source is {} Source){
            Source.AsSpan(0,Output.Length).CopyTo(Output);
        }else{
            Skeleton.Rest.CopyTo(Output);
        }
        if(OverWeight>0f){Over.Override(Output,OverWeight);}
        if(AddedWeight>0f){Added.Add(Skeleton,Output,AddedWeight);}
        Mesh.Pose=Output;
        Skeleton.ComputePalette(Output,Model,Palette);
    }
}
/// <summary>合図のある重ねた動きは、固定ティックで時刻を進めて合図を送る。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
public struct AnimationLayerStep:ISystem{
    public void Update(Entity Entity,ref AnimationLayers Layers,ref AnimationLayersRuntime Runtime,in EventWriter<AnimationNotified>Sent,in State State){
        Send(Entity,Runtime.Override,Layers.Clip,Layers.Speed,Layers.Loop,ref Layers.Time,ref Runtime,Sent,State.FixedTickRate);
        Send(Entity,Runtime.Added,Layers.Additive,Layers.AdditiveSpeed,Layers.AdditiveLoop,ref Layers.AdditiveTime,ref Runtime,Sent,State.FixedTickRate);
    }
    private static void Send(Entity Entity,AnimationLayerSlot?Slot,string?Name,float Speed,bool Loop,ref float Time,ref AnimationLayersRuntime Runtime,in EventWriter<AnimationNotified>Sent,float TickRate){
        if(Slot is not {FixedTime:true}||!string.Equals(Slot.Name,Name??"",StringComparison.Ordinal)){return;}
        var Due=Runtime.Due??=[];
        Due.Clear();
        Slot.Step(Speed/TickRate,Loop,ref Time,Due);
        foreach(var Notify in Due){Sent.Send(new AnimationNotified{Source=Entity,Name=Notify.Name,Payload=Notify.Payload});}
    }
}
