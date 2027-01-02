using System.Collections.Immutable;
using System.Numerics;
using AIGameEngine.Entities;
namespace AIGameEngine.Runtime.Animation;
/// <summary>
/// <see cref="SkeletalMesh"/> に、選んだ動きを 1 つ流す。<see cref="Clip"/> を変えると、前の姿勢から <see cref="BlendSeconds"/> 秒かけて次の動きへ移る。
/// 歩く人の動きには <see cref="Locomotion"/> を使う。両方を同じ Entity に付けない。
/// </summary>
/// <name ja="アニメーション再生" en="Animation player" es="Reproductor de animación" zh="动画播放器" ko="애니메이션 플레이어"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,4)]
public struct AnimationPlayer(){
    /// <summary>動きのファイル（<c>Assets/…</c>）。1 つのファイルに複数の動きがあるときは <c>道:動きの名前</c>。</summary>
    /// <name ja="動き" en="Clip" es="Clip" zh="动画片段" ko="클립"/>
    /// <summary xml:lang="en">Motion file (<c>Assets/…</c>). If one file holds several motions, use <c>path:motion name</c>.</summary>
    /// <summary xml:lang="es">Archivo de movimiento (<c>Assets/…</c>). Si un archivo tiene varios movimientos, <c>ruta:nombre del movimiento</c>.</summary>
    /// <summary xml:lang="zh">动作文件（<c>Assets/…</c>）。一个文件含多个动作时写 <c>路径:动作名</c>。</summary>
    /// <summary xml:lang="ko">움직임 파일(<c>Assets/…</c>). 한 파일에 움직임이 여러 개면 <c>경로:움직임 이름</c>.</summary>
    public string Clip="";
    /// <summary>速さの倍率。負なら逆向き。</summary>
    /// <name ja="再生速度" en="Play rate" es="Velocidad de reproducción" zh="播放速率" ko="재생 속도"/>
    /// <summary xml:lang="en">Speed multiplier. Negative plays backwards.</summary>
    /// <summary xml:lang="es">Multiplicador de velocidad. Un valor negativo va hacia atrás.</summary>
    /// <summary xml:lang="zh">速度倍率。负数为倒放。</summary>
    /// <summary xml:lang="ko">속도 배율. 음수면 거꾸로 재생합니다.</summary>
    public float Speed=1f;
    /// <name ja="ループ" en="Loop" es="Bucle" zh="循环" ko="루프"/>
    public bool Loop=true;
    /// <name ja="再生中" en="Playing" es="Reproduciendo" zh="播放中" ko="재생 중"/>
    public bool Playing=true;
    /// <summary>動きの中の時刻（秒）。書き換えると、その時刻へ飛ぶ。</summary>
    /// <name ja="再生時刻" en="Time" es="Tiempo" zh="时间" ko="시간"/>
    /// <summary xml:lang="en">Time within the motion (seconds). Writing it jumps to that time.</summary>
    /// <summary xml:lang="es">Tiempo dentro del movimiento (segundos). Al cambiarlo salta a ese instante.</summary>
    /// <summary xml:lang="zh">动作内的时刻（秒）。改写后跳到该时刻。</summary>
    /// <summary xml:lang="ko">움직임 안의 시각(초). 바꾸면 그 시각으로 건너뜁니다.</summary>
    public float Time=0f;
    /// <name ja="ブレンド秒数" en="Blend time" es="Tiempo de mezcla" zh="混合时间" ko="블렌드 시간"/>
    public float BlendSeconds=0.2f;
    /// <summary>
    /// 動きに入っている根の関節の移動と向きで、Entity を動かす（ルートモーション）。足が地面を滑らない。固定ティックで進み、
    /// 描く姿勢からは根の水平の移動と向きを除く。
    /// </summary>
    /// <name ja="ルートモーション" en="Root motion" es="Movimiento raíz" zh="根运动" ko="루트 모션"/>
    /// <summary xml:lang="en">Moves the Entity by the movement and rotation of the root joint in the motion (root motion), so feet do not slide. It advances on fixed ticks, and the horizontal movement and rotation of the root are removed from the drawn pose.</summary>
    /// <summary xml:lang="es">Mueve la Entity con el desplazamiento y el giro de la articulación raíz del movimiento (root motion), sin que los pies resbalen. Avanza en ticks fijos y de la pose dibujada se quitan el desplazamiento horizontal y el giro de la raíz.</summary>
    /// <summary xml:lang="zh">用动作中根关节的移动和朝向来移动 Entity（根运动），脚不会打滑。按固定 Tick 推进，绘制的姿势中去除根的水平移动和朝向。</summary>
    /// <summary xml:lang="ko">움직임에 담긴 루트 관절의 이동과 방향으로 Entity를 움직입니다(루트 모션). 발이 미끄러지지 않습니다. 고정 틱으로 진행하며, 그리는 포즈에서는 루트의 수평 이동과 방향을 뺍니다.</summary>
    public bool RootMotion=false;
    /// <summary>動きが別の骨格のために作られているときの、その骨格のモデル（<c>Assets/…</c>）。空なら同じ骨格。</summary>
    /// <name ja="リターゲット元" en="Retarget source" es="Origen de retargeting" zh="重定向源" ko="리타깃 소스"/>
    /// <summary xml:lang="en">When the motion was made for another skeleton, the model with that skeleton (<c>Assets/…</c>). Empty means the same skeleton.</summary>
    /// <summary xml:lang="es">Si el movimiento se hizo para otro esqueleto, el modelo con ese esqueleto (<c>Assets/…</c>). Si está vacío, es el mismo esqueleto.</summary>
    /// <summary xml:lang="zh">当动作是为其他骨骼制作时，带该骨骼的模型（<c>Assets/…</c>）。留空表示同一骨骼。</summary>
    /// <summary xml:lang="ko">움직임이 다른 스켈레톤용으로 만들어졌을 때, 그 스켈레톤의 모델(<c>Assets/…</c>). 비우면 같은 스켈레톤입니다.</summary>
    public string RetargetFrom="";
    /// <summary>名前が違う関節の組。<c>この骨格の名前=元の名前</c> を <c>;</c> で区切る。</summary>
    /// <name ja="関節の対応" en="Joint mapping" es="Correspondencia de articulaciones" zh="关节映射" ko="관절 매핑"/>
    /// <summary xml:lang="en">Pairs of joints with different names: <c>name in this skeleton=original name</c>, separated by <c>;</c>.</summary>
    /// <summary xml:lang="es">Pares de articulaciones con distinto nombre: <c>nombre en este esqueleto=nombre original</c>, separados por <c>;</c>.</summary>
    /// <summary xml:lang="zh">名称不同的关节对。写作 <c>本骨骼的名称=原名称</c>，用 <c>;</c> 分隔。</summary>
    /// <summary xml:lang="ko">이름이 다른 관절의 쌍. <c>이 스켈레톤의 이름=원래 이름</c>을 <c>;</c>로 구분합니다.</summary>
    public string RetargetJoints="";
    /// <summary>
    /// 動きの途中の合図。<c>名前@秒</c> を <c>;</c> で区切り、付け足しの文字は <c>|</c> の後に書く。ファイルに入っている合図にも加える。
    /// 合図のある動きは固定ティックで進み、通ったときに <see cref="AnimationNotified"/> を送る。
    /// </summary>
    /// <name ja="合図" en="Notifies" es="Notificaciones" zh="通知" ko="노티파이"/>
    /// <summary xml:lang="en">Notifies during the motion. Write <c>name@seconds</c> separated by <c>;</c>, with extra text after <c>|</c>. Added to the notifies in the file. A motion with notifies advances on fixed ticks and sends <see cref="AnimationNotified"/> when one is passed.</summary>
    /// <summary xml:lang="es">Notificaciones durante el movimiento. Se escriben como <c>nombre@segundos</c> separados por <c>;</c>, con texto adicional tras <c>|</c>. Se suman a las del archivo. Un movimiento con notificaciones avanza en ticks fijos y envía <see cref="AnimationNotified"/> al pasarlas.</summary>
    /// <summary xml:lang="zh">动作途中的通知。以 <c>名称@秒</c> 书写并用 <c>;</c> 分隔，附加文字写在 <c>|</c> 之后。会追加到文件中已有的通知。带通知的动作按固定 Tick 推进，经过时发送 <see cref="AnimationNotified"/>。</summary>
    /// <summary xml:lang="ko">움직임 중간의 신호. <c>이름@초</c>를 <c>;</c>로 구분하고, 덧붙이는 글은 <c>|</c> 뒤에 씁니다. 파일에 든 신호에도 더해집니다. 신호가 있는 움직임은 고정 틱으로 진행하며, 지날 때 <see cref="AnimationNotified"/>를 보냅니다.</summary>
    public string Notifies="";
}
public struct AnimationPlayerRuntime:IRuntimeComponent<AnimationPlayer>{
    /// <summary>今流している動きの名前。</summary>
    public string?Current;
    public AnimationClip?Clip;
    public PoseFade?Fade;
    public JointPose[]?Target;
    public JointPose[]?Pose;
    public SkeletonRetarget?Retarget;
    /// <summary>ファイルの合図と <see cref="AnimationPlayer.Notifies"/> を合わせた並び。</summary>
    internal ImmutableArray<AnimationNotify>Notifies;
    internal string?NotifyText;
    internal AnimationClip?NotifyClip;
    internal List<AnimationNotify>?Due;
    /// <summary>元の骨格での姿勢。</summary>
    public JointPose[]?Source;
    public Skeleton?SourceSkeleton;
    internal JointPose[]?Scratch;
    /// <summary>繰り返さない動きが端まで進んだか。</summary>
    public bool Finished;
    public string?Error;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SkeletalMeshSetup))]
[RunsAfter(typeof(LocomotionAnimation))]
public struct AnimationPlayerUpdate:ISystem{
    /// <summary>処理落ちしたフレームで進める時間の上限（秒）。</summary>
    private const float MaximumDeltaSeconds=0.1f;
    public void Update(ref SkeletalMeshRuntime Mesh,ref AnimationPlayer Player,ref AnimationPlayerRuntime Runtime,in State State){
        if(Mesh.Skeleton is not {} Skeleton||Mesh.Palette is null||Mesh.Model is null){return;}
        if(!string.Equals(Runtime.Current,Player.Clip,StringComparison.Ordinal)){
            var First=Runtime.Clip is null;
            Runtime.Current=Player.Clip;
            Runtime.Error=null;
            Runtime.Clip=null;
            Runtime.Finished=false;
            if(!First){Player.Time=0f;}
            if(!string.IsNullOrEmpty(Player.Clip)){
                try{
                    Runtime.Retarget=null;
                    Runtime.SourceSkeleton=Skeleton;
                    if(!string.IsNullOrEmpty(Player.RetargetFrom)){
                        Runtime.SourceSkeleton=SkeletalAssetCache.Skeleton(Player.RetargetFrom);
                        Runtime.Retarget=new(Runtime.SourceSkeleton,Skeleton,Player.RetargetJoints);
                        Runtime.Source=new JointPose[Runtime.SourceSkeleton.JointCount];
                    }
                    Runtime.Clip=SkeletalAssetCache.Clip(Player.Clip,Runtime.SourceSkeleton);
                }
                catch(Exception Failure) when(Failure is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException){
                    // 読めない動きは理由を残し、今の姿勢のままにする。
                    Runtime.Error=Failure.Message;
                }
            }
            Runtime.Fade??=new(Skeleton.Rest);
            Runtime.Target??=new JointPose[Skeleton.JointCount];
            Runtime.Pose??=new JointPose[Skeleton.JointCount];
            Runtime.Fade.Start(First?0f:Player.BlendSeconds);
        }
        if(Runtime.Clip is not {} Clip||Runtime.Fade is not {} Fade||Runtime.Target is not {} Target||Runtime.Pose is not {} Pose){return;}
        var Delta=Math.Min(State.FrameDeltaSeconds,MaximumDeltaSeconds);
        // ルートモーションと合図のある動きは、固定ティックで進む。
        var Fixed=Player.RootMotion||!Notifies(ref Runtime,Clip,Player.Notifies).IsEmpty;
        if(Player.Playing&&!Fixed&&float.IsFinite(Player.Speed)){Player.Time+=Delta*Player.Speed;}
        Runtime.Finished=!Player.Loop&&(Player.Speed>=0f&&Player.Time>=Clip.DurationSeconds||Player.Speed<0f&&Player.Time<=0f);
        Player.Time=Clip.ClipTime(Player.Time,Player.Loop);
        if(Runtime.Retarget is {} Retarget&&Runtime.Source is {} Source&&Runtime.SourceSkeleton is {} SourceSkeleton){
            Clip.Sample(SourceSkeleton,Player.Time,Player.Loop,Source);
            Retarget.Apply(Source,Target);
        }else{
            Clip.Sample(Skeleton,Player.Time,Player.Loop,Target);
        }
        if(Player.RootMotion){RootMotion.Pin(Skeleton,Target);}
        Fade.Apply(Delta,Target,Pose);
        Mesh.Pose=Pose;
        Skeleton.ComputePalette(Pose,Mesh.Model,Mesh.Palette);
    }
    /// <summary>今の動きの合図。動きか書いた内容が変わったときだけ作り直す。</summary>
    internal static ImmutableArray<AnimationNotify>Notifies(ref AnimationPlayerRuntime Runtime,AnimationClip Clip,string?Text){
        Text??="";
        if(!ReferenceEquals(Runtime.NotifyClip,Clip)||!string.Equals(Runtime.NotifyText,Text,StringComparison.Ordinal)){
            Runtime.NotifyClip=Clip;
            Runtime.NotifyText=Text;
            try{
                Runtime.Notifies=AnimationNotifies.Sorted([..Clip.Notifies,..AnimationNotifies.Parse(Text)]);
            }
            catch(InvalidDataException Failure){
                Runtime.Notifies=Clip.Notifies;
                Runtime.Error=Failure.Message;
            }
        }
        return Runtime.Notifies;
    }
}
/// <summary>ルートモーションと合図のある動きを、固定ティックで進める。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
public struct RootMotionStep:ISystem{
    /// <summary>Entity を、自分の向きから見て <paramref name="Step"/> だけ動かす。</summary>
    internal static void Move(ref Transform Transform,in RootPlace Step){
        var Local=AnimationMath.ToLogical(Step.Position);
        Local=new(Local.R*Transform.Scale.R,Local.U*Transform.Scale.U,Local.F*Transform.Scale.F);
        if(!Transform.Rotation.TryRotate(Local,out var Moved)
            ||!LogicalQuaternion.TryMultiply(Transform.Rotation,AnimationMath.ToLogical(Quaternion.CreateFromAxisAngle(Vector3.UnitY,Step.Yaw)),out var Turned)
            ||!Turned.TryNormalize(out var Rotation)){return;}
        Transform.Position+=Moved;
        Transform.Rotation=Rotation;
    }
    public void Update(Entity Entity,ref Transform Transform,ref AnimationPlayer Player,ref AnimationPlayerRuntime Runtime,in EventWriter<AnimationNotified>Sent,in State State){
        if(!Player.Playing||!float.IsFinite(Player.Speed)||Runtime.Clip is not {} Clip||Runtime.SourceSkeleton is not {} Skeleton
            ||!string.Equals(Runtime.Current,Player.Clip,StringComparison.Ordinal)){return;}
        var Notifies=AnimationPlayerUpdate.Notifies(ref Runtime,Clip,Player.Notifies);
        if(!Player.RootMotion&&Notifies.IsEmpty){return;}
        var Seconds=Player.Speed/State.FixedTickRate;
        if(Player.RootMotion){
            var Scratch=Runtime.Scratch;
            if(Scratch is null||Scratch.Length!=Skeleton.JointCount){Runtime.Scratch=Scratch=new JointPose[Skeleton.JointCount];}
            Move(ref Transform,RootMotion.Advance(Clip,Skeleton,Player.Time,Seconds,Player.Loop,Scratch));
        }
        if(!Notifies.IsEmpty){
            var Due=Runtime.Due??=[];
            Due.Clear();
            AnimationNotifies.Collect(Notifies.AsSpan(),Clip.DurationSeconds,Clip.ClipTime(Player.Time,Player.Loop),Seconds,Player.Loop,Due);
            foreach(var Notify in Due){Sent.Send(new AnimationNotified{Source=Entity,Name=Notify.Name,Payload=Notify.Payload});}
        }
        Player.Time=Clip.ClipTime(Player.Time+Seconds,Player.Loop);
    }
}
