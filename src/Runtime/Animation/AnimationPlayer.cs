using System.Collections.Immutable;
using System.Numerics;
using CSharpGameEngine.Entities;
namespace CSharpGameEngine.Runtime.Animation;
/// <summary>
/// <see cref="SkeletalMesh"/> に、選んだ動きを 1 つ流す。<see cref="Clip"/> を変えると、前の姿勢から <see cref="BlendSeconds"/> 秒かけて次の動きへ移る。
/// 歩く人の動きには <see cref="Locomotion"/> を使う。両方を同じ Entity に付けない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,4)]
public struct AnimationPlayer() {
    /// <summary>動きのファイル（<c>Assets/…</c>）。1 つのファイルに複数の動きがあるときは <c>道:動きの名前</c>。</summary>
    public string Clip="";
    /// <summary>速さの倍率。負なら逆向き。</summary>
    public float Speed=1f;
    public bool Loop=true;
    public bool Playing=true;
    /// <summary>動きの中の時刻（秒）。書き換えると、その時刻へ飛ぶ。</summary>
    public float Time=0f;
    public float BlendSeconds=0.2f;
    /// <summary>
    /// 動きに入っている根の関節の移動と向きで、Entity を動かす（ルートモーション）。足が地面を滑らない。固定ティックで進み、
    /// 描く姿勢からは根の水平の移動と向きを除く。
    /// </summary>
    public bool RootMotion=false;
    /// <summary>動きが別の骨格のために作られているときの、その骨格のモデル（<c>Assets/…</c>）。空なら同じ骨格。</summary>
    public string RetargetFrom="";
    /// <summary>名前が違う関節の組。<c>この骨格の名前=元の名前</c> を <c>;</c> で区切る。</summary>
    public string RetargetJoints="";
    /// <summary>
    /// 動きの途中の合図。<c>名前@秒</c> を <c>;</c> で区切り、付け足しの文字は <c>|</c> の後に書く。ファイルに入っている合図にも加える。
    /// 合図のある動きは固定ティックで進み、通ったときに <see cref="AnimationNotified"/> を送る。
    /// </summary>
    public string Notifies="";
}
public struct AnimationPlayerRuntime:IRuntimeComponent<AnimationPlayer> {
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
internal struct AnimationPlayerUpdate:ISystem {
    /// <summary>処理落ちしたフレームで進める時間の上限（秒）。</summary>
    private const float MaximumDeltaSeconds=0.1f;
    public void Update(ref SkeletalMeshRuntime Mesh,ref AnimationPlayer Player,ref AnimationPlayerRuntime Runtime,in State State){
        if(Mesh.Skeleton is not { } Skeleton||Mesh.Palette is null||Mesh.Model is null){ return; }
        if(!string.Equals(Runtime.Current,Player.Clip,StringComparison.Ordinal)){
            var First=Runtime.Clip is null;
            Runtime.Current=Player.Clip;
            Runtime.Error=null;
            Runtime.Clip=null;
            Runtime.Finished=false;
            if(!First){ Player.Time=0f; }
            if(!string.IsNullOrEmpty(Player.Clip)){
                try {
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
        if(Runtime.Clip is not { } Clip||Runtime.Fade is not { } Fade||Runtime.Target is not { } Target||Runtime.Pose is not { } Pose){ return; }
        var Delta=Math.Min(State.FrameDeltaSeconds,MaximumDeltaSeconds);
        // ルートモーションと合図のある動きは、固定ティックで進む。
        var Fixed=Player.RootMotion||!Notifies(ref Runtime,Clip,Player.Notifies).IsEmpty;
        if(Player.Playing&&!Fixed&&float.IsFinite(Player.Speed)){ Player.Time+=Delta*Player.Speed; }
        Runtime.Finished=!Player.Loop&&(Player.Speed>=0f&&Player.Time>=Clip.DurationSeconds||Player.Speed<0f&&Player.Time<=0f);
        Player.Time=Clip.ClipTime(Player.Time,Player.Loop);
        if(Runtime.Retarget is { } Retarget&&Runtime.Source is { } Source&&Runtime.SourceSkeleton is { } SourceSkeleton){
            Clip.Sample(SourceSkeleton,Player.Time,Player.Loop,Source);
            Retarget.Apply(Source,Target);
        }else{
            Clip.Sample(Skeleton,Player.Time,Player.Loop,Target);
        }
        if(Player.RootMotion){ RootMotion.Pin(Skeleton,Target); }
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
            try {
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
internal struct RootMotionStep:ISystem {
    /// <summary>Entity を、自分の向きから見て <paramref name="Step"/> だけ動かす。</summary>
    internal static void Move(ref Transform Transform,in RootPlace Step){
        var Local=AnimationMath.ToLogical(Step.Position);
        Local=new(Local.R*Transform.Scale.R,Local.U*Transform.Scale.U,Local.F*Transform.Scale.F);
        if(!Transform.Rotation.TryRotate(Local,out var Moved)
            ||!LogicalQuaternion.TryMultiply(Transform.Rotation,AnimationMath.ToLogical(Quaternion.CreateFromAxisAngle(Vector3.UnitY,Step.Yaw)),out var Turned)
            ||!Turned.TryNormalize(out var Rotation)){ return; }
        Transform.Position+=Moved;
        Transform.Rotation=Rotation;
    }
    public void Update(Entity Entity,ref Transform Transform,ref AnimationPlayer Player,ref AnimationPlayerRuntime Runtime,in EventWriter<AnimationNotified>Sent,in State State){
        if(!Player.Playing||!float.IsFinite(Player.Speed)||Runtime.Clip is not { } Clip||Runtime.SourceSkeleton is not { } Skeleton
            ||!string.Equals(Runtime.Current,Player.Clip,StringComparison.Ordinal)){ return; }
        var Notifies=AnimationPlayerUpdate.Notifies(ref Runtime,Clip,Player.Notifies);
        if(!Player.RootMotion&&Notifies.IsEmpty){ return; }
        var Seconds=Player.Speed/State.FixedTickRate;
        if(Player.RootMotion){
            var Scratch=Runtime.Scratch;
            if(Scratch is null||Scratch.Length!=Skeleton.JointCount){ Runtime.Scratch=Scratch=new JointPose[Skeleton.JointCount]; }
            Move(ref Transform,RootMotion.Advance(Clip,Skeleton,Player.Time,Seconds,Player.Loop,Scratch));
        }
        if(!Notifies.IsEmpty){
            var Due=Runtime.Due??=[];
            Due.Clear();
            AnimationNotifies.Collect(Notifies.AsSpan(),Clip.DurationSeconds,Clip.ClipTime(Player.Time,Player.Loop),Seconds,Player.Loop,Due);
            foreach(var Notify in Due){ Sent.Send(new AnimationNotified{Source=Entity,Name=Notify.Name,Payload=Notify.Payload}); }
        }
        Player.Time=Clip.ClipTime(Player.Time+Seconds,Player.Loop);
    }
}
