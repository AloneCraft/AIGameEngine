using System.Numerics;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
namespace AIGameEngine.Runtime.Animation;
/// <summary>握りに使う手の指定。</summary>
public enum GraspHand:byte{
    /// <name ja="どちらでも" en="Any" es="Cualquiera" zh="任意" ko="아무 손"/>
    Any,
    /// <name ja="左手" en="Left" es="Izquierda" zh="左手" ko="왼손"/>
    Left,
    /// <name ja="右手" en="Right" es="Derecha" zh="右手" ko="오른손"/>
    Right,
}
/// <summary>握り方の基本モード。</summary>
public enum GraspMode:byte{
    /// <summary>棒やカップを包み込んで握る。</summary>
    /// <name ja="包み握り" en="Wrap" es="Envolvente" zh="包握" ko="감싸 쥐기"/>
    Wrap,
    /// <summary>小さな物をつまむ。</summary>
    /// <name ja="つまみ" en="Pinch" es="Pinza" zh="捏取" ko="집기"/>
    Pinch,
    /// <summary>平手で押さえる。</summary>
    /// <name ja="平手" en="Flat" es="Mano plana" zh="平掌" ko="편 손"/>
    Flat,
}
/// <summary>持ち手位置の決定方式。</summary>
public enum GraspAnchorMode:byte{
    /// <summary>距離場・形状から握りやすい位置を自動推定する。</summary>
    /// <name ja="自動" en="Auto" es="Automático" zh="自动" ko="자동"/>
    Auto,
    /// <summary>手続き型レシピの統一属性に追従する。</summary>
    /// <name ja="表面の属性" en="Surface attribute" es="Atributo de superficie" zh="表面属性" ko="표면 어트리뷰트"/>
    SurfaceAttribute,
    /// <summary>手動指定のローカル座標をそのまま使う。</summary>
    /// <name ja="手動" en="Manual" es="Manual" zh="手动" ko="수동"/>
    Manual,
}
/// <summary>握った後の物体の追従方式。</summary>
public enum GraspCarryMode:byte{
    /// <summary>手に付いて動く（剣、コップ等）。</summary>
    /// <name ja="手にアタッチ" en="Attach to hand" es="Adjuntar a la mano" zh="附加到手" ko="손에 부착"/>
    AttachToHand,
    /// <summary>固定物に手が吸い付く（ドアノブ、はしご等）。</summary>
    /// <name ja="固定物に手を合わせる" en="Anchor fixed" es="Anclaje fijo" zh="固定锚点" ko="앵커 고정"/>
    AnchorFixed,
    /// <summary>物理関節で繋ぐ（重い箱、扉等）。</summary>
    /// <name ja="物理ジョイント" en="Physics joint" es="Articulación física" zh="物理关节" ko="피직스 조인트"/>
    PhysicsJoint,
}
/// <summary>指の接触判定に使う表面データの種類。</summary>
public enum GraspSurfaceSource:byte{
    /// <name ja="自動" en="Auto" es="Automático" zh="自动" ko="자동"/>
    Auto,
    /// <name ja="距離フィールド" en="Distance field" es="Campo de distancia" zh="距离场" ko="디스턴스 필드"/>
    DistanceField,
    /// <name ja="コライダー" en="Collider" es="Colisionador" zh="碰撞体" ko="콜라이더"/>
    Collider,
}
/// <summary>ユーザーが特定の指だけ角度を微調整したときの非破壊差分（rad、正でさらに曲げる・負で開く）。</summary>
/// <name ja="指の角度調整" en="Finger pose bias" es="Ajuste de dedos" zh="手指姿势偏移" ko="손가락 포즈 보정"/>
/// <name of="Thumb" ja="親指" en="Thumb" es="Pulgar" zh="拇指" ko="엄지"/>
/// <name of="Index" ja="人差し指" en="Index" es="Índice" zh="食指" ko="검지"/>
/// <name of="Middle" ja="中指" en="Middle" es="Corazón" zh="中指" ko="중지"/>
/// <name of="Ring" ja="薬指" en="Ring" es="Anular" zh="无名指" ko="약지"/>
/// <name of="Pinky" ja="小指" en="Pinky" es="Meñique" zh="小指" ko="새끼"/>
public readonly record struct FingerPoseBias(float Thumb=0f,float Index=0f,float Middle=0f,float Ring=0f,float Pinky=0f){
    public float At(int Finger)=>Finger switch{
        0=>this.Thumb,
        1=>this.Index,
        2=>this.Middle,
        3=>this.Ring,
        4=>this.Pinky,
        _=>0f,
    };
}
/// <summary>握られる物体側の持ち手定義。1 つの物体に複数配置できる（両手持ちの Primary / Sub 等）。</summary>
/// <name ja="持ち手" en="Grasp anchor" es="Punto de agarre" zh="抓握锚点" ko="그랩 앵커"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,5)]
public struct GraspAnchor(){
    /// <name ja="名前" en="Name" es="Nombre" zh="名称" ko="이름"/>
    public string Name="Primary";
    /// <name ja="使える手" en="Allowed hand" es="Mano permitida" zh="允许的手" ko="허용 손"/>
    public GraspHand AllowedHand=GraspHand.Any;
    /// <name ja="握り方" en="Grasp mode" es="Modo de agarre" zh="抓握方式" ko="그랩 모드"/>
    public GraspMode Mode=GraspMode.Wrap;
    /// <name ja="持ち手の決め方" en="Anchor mode" es="Modo de anclaje" zh="锚定方式" ko="앵커 모드"/>
    public GraspAnchorMode AnchorMode=GraspAnchorMode.Auto;
    /// <name ja="ローカル位置" en="Local offset" es="Desplazamiento local" zh="局部偏移" ko="로컬 오프셋"/>
    public Logical.Vector3 LocalOffset=Logical.Vector3.Zero;
    /// <name ja="ローカル回転" en="Local rotation" es="Rotación local" zh="局部旋转" ko="로컬 회전"/>
    public LogicalQuaternion LocalRotation=LogicalQuaternion.Identity;
    /// <name ja="持ち運び方" en="Carry mode" es="Modo de transporte" zh="携带方式" ko="운반 모드"/>
    public GraspCarryMode CarryMode=GraspCarryMode.AttachToHand;
    /// <name ja="表面の判定元" en="Surface source" es="Origen de la superficie" zh="表面来源" ko="표면 소스"/>
    public GraspSurfaceSource SurfaceSource=GraspSurfaceSource.Auto;
}
/// <summary>キャラクター側の握り密着コンポーネント。<see cref="SkeletalMesh"/> の直接の子に左右それぞれ配置する。</summary>
/// <name ja="手の握り" en="Hand grasp" es="Agarre de mano" zh="手部抓握" ko="손 그랩"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,5)]
public struct HandGrasp(){
    /// <name ja="手" en="Hand" es="Mano" zh="手" ko="손"/>
    public GraspHand Hand=GraspHand.Right;
    /// <name ja="対象" en="Target" es="Objetivo" zh="目标" ko="대상"/>
    public Entity Target=default;
    /// <name ja="持ち手の名前" en="Anchor name" es="Nombre del punto de agarre" zh="锚点名称" ko="앵커 이름"/>
    public string AnchorName="Primary";
    /// <summary>握りの吸い付き強さ（0..1）。シーケンサーやゲームロジックから操作する。</summary>
    /// <name ja="ウェイト" en="Weight" es="Peso" zh="权重" ko="가중치"/>
    /// <summary xml:lang="en">Strength with which the grip snaps on (0..1). Controlled from the sequencer or game logic.</summary>
    /// <summary xml:lang="es">Fuerza con la que el agarre se adhiere (0..1). Se controla desde el secuenciador o la lógica del juego.</summary>
    /// <summary xml:lang="zh">抓握的吸附强度（0..1）。由定序器或游戏逻辑控制。</summary>
    /// <summary xml:lang="ko">쥐는 흡착 강도(0..1). 시퀀서나 게임 로직에서 조작합니다.</summary>
    public float Weight=0f;
    /// <summary>掴み・離し時の滑らか補間秒数。</summary>
    /// <name ja="ブレンド秒数" en="Blend time" es="Tiempo de mezcla" zh="混合时间" ko="블렌드 시간"/>
    /// <summary xml:lang="en">Seconds of smooth interpolation when grabbing and releasing.</summary>
    /// <summary xml:lang="es">Segundos de interpolación suave al agarrar y soltar.</summary>
    /// <summary xml:lang="zh">抓取和松开时平滑插值的秒数。</summary>
    /// <summary xml:lang="ko">잡고 놓을 때의 부드러운 보간 시간(초).</summary>
    public float BlendSeconds=0.12f;
    /// <summary>指の厚み余白倍率（手袋着用時などは 1 より大きくする）。</summary>
    /// <name ja="指の太さの倍率" en="Finger radius scale" es="Escala de grosor de dedos" zh="手指半径倍率" ko="손가락 반경 배율"/>
    /// <summary xml:lang="en">Multiplier for finger thickness margin (use more than 1 when wearing gloves, for example).</summary>
    /// <summary xml:lang="es">Multiplicador del margen de grosor de los dedos (mayor que 1 con guantes, por ejemplo).</summary>
    /// <summary xml:lang="zh">手指厚度余量倍率（例如戴手套时设为大于 1）。</summary>
    /// <summary xml:lang="ko">손가락 두께 여유 배율(장갑을 낄 때 등은 1보다 크게 합니다).</summary>
    public float FingerRadiusScale=1.0f;
    /// <summary>ユーザーによる指ごとの非破壊角度差分。</summary>
    /// <name ja="指の角度調整" en="Finger pose bias" es="Ajuste de dedos" zh="手指姿势偏移" ko="손가락 포즈 보정"/>
    /// <summary xml:lang="en">Non-destructive per-finger angle offsets set by the user.</summary>
    /// <summary xml:lang="es">Diferencias de ángulo no destructivas por dedo definidas por el usuario.</summary>
    /// <summary xml:lang="zh">用户设置的各手指非破坏性角度差值。</summary>
    /// <summary xml:lang="ko">사용자가 정한 손가락별 비파괴 각도 차이.</summary>
    public FingerPoseBias FingerBias=default;
    /// <name ja="上腕の関節" en="Upper arm joint" es="Articulación del brazo" zh="上臂关节" ko="위팔 관절"/>
    public string UpperArm="upperarm_r";
    /// <name ja="前腕の関節" en="Forearm joint" es="Articulación del antebrazo" zh="前臂关节" ko="아래팔 관절"/>
    public string Forearm="lowerarm_r";
    /// <name ja="手の関節" en="Hand joint" es="Articulación de la mano" zh="手部关节" ko="손 관절"/>
    public string HandJoint="hand_r";
    /// <name ja="親指の付け根" en="Thumb root" es="Base del pulgar" zh="拇指根关节" ko="엄지 루트"/>
    public string ThumbRoot="thumb_01_r";
    /// <name ja="人差し指の付け根" en="Index finger root" es="Base del índice" zh="食指根关节" ko="검지 루트"/>
    public string IndexRoot="index_01_r";
    /// <name ja="中指の付け根" en="Middle finger root" es="Base del corazón" zh="中指根关节" ko="중지 루트"/>
    public string MiddleRoot="middle_01_r";
    /// <name ja="薬指の付け根" en="Ring finger root" es="Base del anular" zh="无名指根关节" ko="약지 루트"/>
    public string RingRoot="ring_01_r";
    /// <name ja="小指の付け根" en="Pinky root" es="Base del meñique" zh="小指根关节" ko="새끼손가락 루트"/>
    public string PinkyRoot="pinky_01_r";
    /// <summary>指を曲げるローカル軸。</summary>
    /// <name ja="指を曲げる軸" en="Finger curl axis" es="Eje de flexión de dedos" zh="手指弯曲轴" ko="손가락 굽힘 축"/>
    /// <summary xml:lang="en">Local axis around which fingers bend.</summary>
    /// <summary xml:lang="es">Eje local en torno al que se doblan los dedos.</summary>
    /// <summary xml:lang="zh">弯曲手指所绕的局部轴。</summary>
    /// <summary xml:lang="ko">손가락을 굽히는 로컬 축.</summary>
    public Vector3 FingerCurlAxis=Vector3.UnitX;
    /// <summary>腕の肘を曲げる方向（モデル空間）。</summary>
    /// <name ja="肘を曲げる向き" en="Elbow bend direction" es="Dirección de flexión del codo" zh="肘部弯曲方向" ko="팔꿈치 굽힘 방향"/>
    /// <summary xml:lang="en">Direction in which the elbow bends (model space).</summary>
    /// <summary xml:lang="es">Dirección en la que se dobla el codo (espacio del modelo).</summary>
    /// <summary xml:lang="zh">手臂肘部弯曲的方向（模型空间）。</summary>
    /// <summary xml:lang="ko">팔꿈치를 굽히는 방향(모델 공간).</summary>
    public Vector3 ElbowBendHint=new(0f,0f,-1f);
}
/// <summary>握り密着の診断情報（Studio の密着インジケーター表示・ハーネス検査用）。</summary>
public readonly record struct HandGraspContactDiagnostics(
    float MaxPenetrationMeters,
    float MaxGapMeters,
    float WristErrorMeters,
    long GeometryRevision,
    float AverageCurlRadians,
    float ThumbCurlRadians,
    float IndexCurlRadians,
    float MiddleCurlRadians,
    float RingCurlRadians,
    float PinkyCurlRadians);
public struct HandGraspRuntime:IRuntimeComponent<HandGrasp>{
    public HandGraspPose?Pose;
    public Matrix4x4[]?Scratch;
    public HandGraspContactDiagnostics Diagnostics;
    public string?Error;
}
/// <summary>指の接触判定に使う符号付き距離場の抽象。</summary>
public interface IGraspSurface{
    /// <summary>物体形状が変更されるたびに増えるバージョン番号。</summary>
    long GeometryRevision{get;}
    /// <summary>物体ローカル空間上の点から表面までの符号付き距離（外側が正、内部が負、メートル）。</summary>
    float SampleDistance(Vector3 LocalPoint);
    /// <summary>自動推定の持ち手位置（物体ローカル空間）。</summary>
    Vector3 AutoGripPoint();
}
/// <summary><see cref="MeshDistanceField"/> を握り密着の表面源として扱うアダプタ。</summary>
public sealed class DistanceFieldGraspSurface:IGraspSurface{
    private readonly MeshDistanceField Field;
    public DistanceFieldGraspSurface(MeshDistanceField Field,long GeometryRevision=1){
        ArgumentNullException.ThrowIfNull(Field);
        this.Field=Field;
        this.GeometryRevision=GeometryRevision;
    }
    public long GeometryRevision{get;}
    public float SampleDistance(Vector3 LocalPoint)=>this.Field.Sample(LocalPoint);
    public Vector3 AutoGripPoint()=>(this.Field.BoundsMin+this.Field.BoundsMax)*0.5f;
}
/// <summary>片手分の腕 IK と 5 指表面密着の求解器。</summary>
public sealed class HandGraspPose{
    public const int FingerCount=5;
    public const int SegmentsPerFinger=3;
    private const float MaxSegmentCurl=1.35f;
    private const float MinSegmentCurl=-0.35f;
    private const float TipExtensionMeters=0.025f;
    private static readonly float[]DefaultFingerRadii=[0.008f,0.007f,0.007f,0.0065f,0.006f];
    private readonly Skeleton Skeleton;
    private readonly int UpperArmJoint;
    private readonly int ForearmJoint;
    private readonly int HandJoint;
    private readonly int[,]FingerJoints=new int[FingerCount,SegmentsPerFinger];
    private readonly float[,]SolvedAngles=new float[FingerCount,SegmentsPerFinger];
    private readonly float[]FingerCurls=new float[FingerCount];
    private long LastGeometryRevision=long.MinValue;
    private float BlendedWeight;
    private HandGraspContactDiagnostics LastDiagnostics;
    public HandGraspPose(Skeleton Skeleton,in HandGrasp Settings){
        ArgumentNullException.ThrowIfNull(Skeleton);
        this.Skeleton=Skeleton;
        this.UpperArmJoint=Find(Skeleton,Settings.UpperArm);
        this.ForearmJoint=Find(Skeleton,Settings.Forearm);
        this.HandJoint=Find(Skeleton,Settings.HandJoint);
        if(Skeleton.ParentOf(this.ForearmJoint)!=this.UpperArmJoint||Skeleton.ParentOf(this.HandJoint)!=this.ForearmJoint){
            throw new ArgumentException("The upperarm, forearm and hand joints must form a chain.");
        }
        string[]Roots=[Settings.ThumbRoot,Settings.IndexRoot,Settings.MiddleRoot,Settings.RingRoot,Settings.PinkyRoot];
        for(var Finger=0;Finger<FingerCount;Finger++){
            var Root=FindOptional(Skeleton,Roots[Finger]);
            var Current=Root;
            for(var Seg=0;Seg<SegmentsPerFinger;Seg++){
                this.FingerJoints[Finger,Seg]=Current;
                Current=Current>=0?FirstChild(Skeleton,Current):-1;
            }
        }
    }
    public HandGraspContactDiagnostics Diagnostics=>this.LastDiagnostics;
    public float CurrentWeight=>this.BlendedWeight;
    public void Solve(
        Span<JointPose> Local,
        Span<Matrix4x4> Model,
        in HandGrasp Settings,
        in GraspAnchor Anchor,
        IGraspSurface Surface,
        Matrix4x4 ObjectToCharacterModel,
        float DeltaSeconds){
        ArgumentNullException.ThrowIfNull(Surface);
        var Dt=float.IsFinite(DeltaSeconds)?Math.Max(DeltaSeconds,0f):0f;
        var TargetWeight=float.IsFinite(Settings.Weight)?Math.Clamp(Settings.Weight,0f,1f):0f;
        var BlendSeconds=float.IsFinite(Settings.BlendSeconds)?Math.Max(Settings.BlendSeconds,0f):0f;
        if(BlendSeconds<=1e-4f){
            this.BlendedWeight=TargetWeight;
        }else{
            var MaxDelta=Dt/BlendSeconds;
            this.BlendedWeight=this.BlendedWeight<TargetWeight
                ?Math.Min(TargetWeight,this.BlendedWeight+MaxDelta)
                :Math.Max(TargetWeight,this.BlendedWeight-MaxDelta);
        }
        if(this.BlendedWeight<=1e-4f){
            return;
        }
        // 1. 持ち手位置・向きの解決（Auto は形状の自動推定点＋微調整オフセット）
        var OffsetSingle=Anchor.LocalOffset.TryToSingle(out Vector3 Off)?Off:Vector3.Zero;
        var AnchorLocalPos=Anchor.AnchorMode==GraspAnchorMode.Auto?Surface.AutoGripPoint()+OffsetSingle:OffsetSingle;
        var AnchorLocalRot=ToSingleQuaternion(Anchor.LocalRotation);
        var TargetWristPos=Vector3.Transform(AnchorLocalPos,ObjectToCharacterModel);
        var ObjectRot=TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(ObjectToCharacterModel));
        var TargetWristRot=Quaternion.Normalize(Quaternion.Concatenate(AnchorLocalRot,ObjectRot));

        // 2. 腕 2 ボーン IK と手首回転合わせ
        this.Skeleton.ComputeModel(Local,Model);
        var CurrentWristPos=Model[this.HandJoint].Translation;
        var BlendedWristPos=Vector3.Lerp(CurrentWristPos,TargetWristPos,this.BlendedWeight);
        var BendHint=Settings.ElbowBendHint.LengthSquared()>1e-6f?Vector3.Normalize(Settings.ElbowBendHint):new Vector3(0f,0f,-1f);
        TwoBoneIk.Solve(this.Skeleton,Local,Model,this.UpperArmJoint,this.ForearmJoint,this.HandJoint,BlendedWristPos,BendHint);
        this.Skeleton.ComputeModel(Local,Model);
        var ForearmRot=TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Model[this.ForearmJoint]));
        var DesiredHandLocal=Quaternion.Normalize(Quaternion.Concatenate(TargetWristRot,Quaternion.Inverse(ForearmRot)));
        Local[this.HandJoint].Rotation=Quaternion.Slerp(Local[this.HandJoint].Rotation,DesiredHandLocal,this.BlendedWeight);
        this.Skeleton.ComputeModel(Local,Model);
        var WristError=Vector3.Distance(Model[this.HandJoint].Translation,TargetWristPos);

        // 3. 5 本の指を距離場・表面に対して貫通なしで自動フィット（GeometryRevision 変化にも即追従）
        if(!Matrix4x4.Invert(ObjectToCharacterModel,out var CharacterToObject)){
            return;
        }
        var CurlAxis=Settings.FingerCurlAxis.LengthSquared()>1e-6f?Vector3.Normalize(Settings.FingerCurlAxis):Vector3.UnitX;
        var RadiusScale=float.IsFinite(Settings.FingerRadiusScale)?Math.Max(Settings.FingerRadiusScale,0.1f):1f;
        var MaxPenetration=0f;
        var MaxGap=0f;
        var CurlSum=0f;
        var ActiveFingers=0;
        if(this.LastGeometryRevision!=Surface.GeometryRevision){
            Array.Clear(this.SolvedAngles);
            this.LastGeometryRevision=Surface.GeometryRevision;
        }
        for(var Finger=0;Finger<FingerCount;Finger++){
            var RootJoint=this.FingerJoints[Finger,0];
            if(RootJoint<0){
                this.FingerCurls[Finger]=0f;
                continue;
            }
            var FingerRadius=DefaultFingerRadii[Finger]*RadiusScale;
            var BaseRots=new Quaternion[SegmentsPerFinger];
            var SegTips=new Vector3[SegmentsPerFinger];
            var Locked=new bool[SegmentsPerFinger];
            var Angles=new float[SegmentsPerFinger];
            var SegDists=new float[SegmentsPerFinger];
            for(var Seg=0;Seg<SegmentsPerFinger;Seg++){
                var Joint=this.FingerJoints[Finger,Seg];
                if(Joint<0){
                    Locked[Seg]=true;
                    SegDists[Seg]=float.PositiveInfinity;
                    continue;
                }
                BaseRots[Seg]=Local[Joint].Rotation;
                var NextJoint=Seg+1<SegmentsPerFinger?this.FingerJoints[Finger,Seg+1]:-1;
                SegTips[Seg]=NextJoint>=0?Local[NextJoint].Translation:new Vector3(0f,0f,TipExtensionMeters);
                SegDists[Seg]=this.SampleSegmentDistance(Local,Model,Joint,SegTips[Seg],Surface,in CharacterToObject);
                if(SegDists[Seg]<=FingerRadius){
                    Locked[Seg]=true;
                }
            }
            // 同時巻き込み＋逐次接触ロック：3 関節を同時に曲げ、サブツリー全体で表面へ触れた関節から順に二分探索でピタッと止める
            const int SweepSteps=36;
            var StepAngle=MaxSegmentCurl/SweepSteps;
            for(var Step=1;Step<=SweepSteps;Step++){
                var AnyUnlocked=false;
                for(var Seg=0;Seg<SegmentsPerFinger;Seg++){
                    if(Locked[Seg]){continue;}
                    AnyUnlocked=true;
                    var Joint=this.FingerJoints[Finger,Seg];
                    var PrevAngle=Angles[Seg];
                    var NextAngle=Math.Min(MaxSegmentCurl,PrevAngle+StepAngle);
                    var Dist=this.EvaluateSubtree(Local,Model,Finger,Seg,BaseRots[Seg],SegTips,CurlAxis,Surface,in CharacterToObject,NextAngle);
                    if(Dist<=FingerRadius){
                        var Low=PrevAngle;
                        var High=NextAngle;
                        for(var Iter=0;Iter<8;Iter++){
                            var Mid=(Low+High)*0.5f;
                            if(this.EvaluateSubtree(Local,Model,Finger,Seg,BaseRots[Seg],SegTips,CurlAxis,Surface,in CharacterToObject,Mid)<=FingerRadius){
                                High=Mid;
                            }else{
                                Low=Mid;
                            }
                        }
                        Angles[Seg]=Low;
                        SegDists[Seg]=this.EvaluateSubtree(Local,Model,Finger,Seg,BaseRots[Seg],SegTips,CurlAxis,Surface,in CharacterToObject,Low);
                        Locked[Seg]=true;
                    }else{
                        Angles[Seg]=NextAngle;
                        SegDists[Seg]=Dist;
                    }
                }
                if(!AnyUnlocked){break;}
            }
            var TotalAutoCurl=0f;
            var BestContactDist=float.PositiveInfinity;
            var FingerPenetration=0f;
            for(var Seg=0;Seg<SegmentsPerFinger;Seg++){
                var Joint=this.FingerJoints[Finger,Seg];
                if(Joint<0){break;}
                this.SolvedAngles[Finger,Seg]=Angles[Seg];
                TotalAutoCurl+=Angles[Seg];
                var AppliedAngle=Angles[Seg]*this.BlendedWeight;
                Local[Joint].Rotation=Quaternion.Normalize(Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(CurlAxis,AppliedAngle),BaseRots[Seg]));
            }
            this.Skeleton.ComputeModel(Local,Model);
            for(var Seg=0;Seg<SegmentsPerFinger;Seg++){
                var Joint=this.FingerJoints[Finger,Seg];
                if(Joint<0){break;}
                var FinalDist=this.SampleSegmentDistance(Local,Model,Joint,SegTips[Seg],Surface,in CharacterToObject);
                if(FinalDist<BestContactDist){BestContactDist=FinalDist;}
                if(FinalDist<FingerRadius){
                    FingerPenetration=Math.Max(FingerPenetration,FingerRadius-FinalDist);
                }
            }
            // 4. ユーザーの非破壊差分（FingerBias）を自動フィット結果の上に重ねる
            var Bias=Settings.FingerBias.At(Finger);
            var FinalCurl=TotalAutoCurl;
            if(float.IsFinite(Bias)&&MathF.Abs(Bias)>1e-5f){
                var PerSegBias=Bias/SegmentsPerFinger;
                FinalCurl=0f;
                for(var Seg=0;Seg<SegmentsPerFinger;Seg++){
                    var Joint=this.FingerJoints[Finger,Seg];
                    if(Joint<0){break;}
                    var Adjusted=Math.Clamp(this.SolvedAngles[Finger,Seg]+PerSegBias,MinSegmentCurl,MaxSegmentCurl);
                    var Delta=Adjusted-this.SolvedAngles[Finger,Seg];
                    Local[Joint].Rotation=Quaternion.Normalize(Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(CurlAxis,Delta*this.BlendedWeight),Local[Joint].Rotation));
                    FinalCurl+=Adjusted;
                }
                this.Skeleton.ComputeModel(Local,Model);
            }
            this.FingerCurls[Finger]=FinalCurl;
            CurlSum+=FinalCurl;
            ActiveFingers++;
            if(FingerPenetration>MaxPenetration){MaxPenetration=FingerPenetration;}
            var Gap=Math.Max(0f,BestContactDist-FingerRadius);
            if(Gap>MaxGap){MaxGap=Gap;}
        }
        var AvgCurl=ActiveFingers>0?CurlSum/ActiveFingers:0f;
        this.LastDiagnostics=new HandGraspContactDiagnostics(
            MaxPenetration,
            MaxGap,
            WristError,
            Surface.GeometryRevision,
            AvgCurl,
            this.FingerCurls[0],
            this.FingerCurls[1],
            this.FingerCurls[2],
            this.FingerCurls[3],
            this.FingerCurls[4]);
    }
    private float SampleSegmentDistance(
        Span<JointPose> Local,
        Span<Matrix4x4> Model,
        int Joint,
        Vector3 SegTipLocal,
        IGraspSurface Surface,
        in Matrix4x4 CharacterToObject){
        var JointMatrix=Model[Joint];
        var P1=Vector3.Transform(Vector3.Transform(SegTipLocal*0.4f,JointMatrix),CharacterToObject);
        var P2=Vector3.Transform(Vector3.Transform(SegTipLocal*0.7f,JointMatrix),CharacterToObject);
        var P3=Vector3.Transform(Vector3.Transform(SegTipLocal,JointMatrix),CharacterToObject);
        return MathF.Min(Surface.SampleDistance(P1),MathF.Min(Surface.SampleDistance(P2),Surface.SampleDistance(P3)));
    }
    private float EvaluateSubtree(
        Span<JointPose> Local,
        Span<Matrix4x4> Model,
        int Finger,
        int StartSeg,
        Quaternion BaseRot,
        Vector3[] SegTips,
        Vector3 CurlAxis,
        IGraspSurface Surface,
        in Matrix4x4 CharacterToObject,
        float Angle){
        var Joint=this.FingerJoints[Finger,StartSeg];
        Local[Joint].Rotation=Quaternion.Normalize(Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(CurlAxis,Angle),BaseRot));
        this.Skeleton.ComputeModel(Local,Model);
        var MinDist=float.PositiveInfinity;
        for(var Seg=StartSeg;Seg<SegmentsPerFinger;Seg++){
            var SubJoint=this.FingerJoints[Finger,Seg];
            if(SubJoint<0){break;}
            var Dist=this.SampleSegmentDistance(Local,Model,SubJoint,SegTips[Seg],Surface,in CharacterToObject);
            if(Dist<MinDist){MinDist=Dist;}
        }
        return MinDist;
    }
    private static Quaternion ToSingleQuaternion(in LogicalQuaternion Q){
        if(Q.R.TryToSingle(out var X)&&Q.U.TryToSingle(out var Y)&&Q.F.TryToSingle(out var Z)&&Q.W.TryToSingle(out var W)){
            var Result=new Quaternion(X,Y,Z,W);
            if(Result.LengthSquared()>1e-8f){return Quaternion.Normalize(Result);}
        }
        return Quaternion.Identity;
    }
    private static int Find(Skeleton Skeleton,string Name){
        var Joint=Skeleton.IndexOf(Name??string.Empty);
        if(Joint<0){throw new ArgumentException($"The skeleton has no joint named '{Name}'.");}
        return Joint;
    }
    private static int FindOptional(Skeleton Skeleton,string Name)=>string.IsNullOrEmpty(Name)?-1:Skeleton.IndexOf(Name);
    private static int FirstChild(Skeleton Skeleton,int Parent){
        for(var Index=0;Index<Skeleton.JointCount;Index++){
            if(Skeleton.ParentOf(Index)==Parent){return Index;}
        }
        return -1;
    }
}
