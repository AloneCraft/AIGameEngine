using System.Numerics;
using System.Text.Json;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
namespace AIGameEngine.Runtime.Animation;
/// <summary>
/// たくさんの動きの中から、今の姿勢と、これから行きたい道筋にいちばん近い 1 コマを探し続けて流す（モーションマッチング）。
/// 状態と移り変わりを人が書かなくてよい。動きの根の関節が、Entity を動かす（<see cref="AnimationPlayer.RootMotion"/> と同じ）。
/// 行きたい速さは <see cref="VelocityR"/> と <see cref="VelocityF"/>（世界の向き）に毎ティック書く。
/// </summary>
/// <name ja="モーションマッチング" en="Motion matching" es="Motion matching" zh="运动匹配" ko="모션 매칭"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,11)]
public struct MotionMatching(){
    /// <summary>使う動きの一覧（<c>Assets/…</c> の JSON。<c>{"clips":["Assets/歩く.glb",…]}</c>）。</summary>
    /// <name ja="動きの一覧" en="Motion list" es="Lista de movimientos" zh="动作列表" ko="모션 목록"/>
    /// <summary xml:lang="en">List of motions to use (JSON under <c>Assets/…</c>, e.g. <c>{"clips":["Assets/歩く.glb",…]}</c>).</summary>
    /// <summary xml:lang="es">Lista de movimientos que se usan (JSON en <c>Assets/…</c>, p. ej. <c>{"clips":["Assets/歩く.glb",…]}</c>).</summary>
    /// <summary xml:lang="zh">使用的动作列表（<c>Assets/…</c> 下的 JSON，例如 <c>{"clips":["Assets/歩く.glb",…]}</c>）。</summary>
    /// <summary xml:lang="ko">사용할 움직임 목록(<c>Assets/…</c>의 JSON. 예: <c>{"clips":["Assets/歩く.glb",…]}</c>).</summary>
    public string Asset="";
    /// <summary>足の関節の名前。</summary>
    /// <name ja="左足の関節" en="Left foot joint" es="Articulación del pie izquierdo" zh="左脚关节" ko="왼발 관절"/>
    /// <summary xml:lang="en">Names of the foot joints.</summary>
    /// <summary xml:lang="es">Nombres de las articulaciones de los pies.</summary>
    /// <summary xml:lang="zh">脚部关节的名称。</summary>
    /// <summary xml:lang="ko">발 관절의 이름.</summary>
    public string LeftFoot="foot_l";
    /// <name ja="右足の関節" en="Right foot joint" es="Articulación del pie derecho" zh="右脚关节" ko="오른발 관절"/>
    public string RightFoot="foot_r";
    /// <summary>行きたい速さ（m/s、世界の +R と +F）。</summary>
    /// <name ja="右向きの目標速度" en="Desired velocity R" es="Velocidad deseada R" zh="期望速度 R" ko="목표 속도 R"/>
    /// <summary xml:lang="en">Desired speed (m/s, world +R and +F).</summary>
    /// <summary xml:lang="es">Velocidad deseada (m/s, +R y +F del mundo).</summary>
    /// <summary xml:lang="zh">期望速度（m/s，世界的 +R 和 +F）。</summary>
    /// <summary xml:lang="ko">원하는 속도(m/s, 월드의 +R과 +F).</summary>
    public LogicalScalar VelocityR=LogicalScalar.Zero;
    /// <name ja="前向きの目標速度" en="Desired velocity F" es="Velocidad deseada F" zh="期望速度 F" ko="목표 속도 F"/>
    public LogicalScalar VelocityF=LogicalScalar.Zero;
    /// <summary>探し直す間隔（秒）。</summary>
    /// <name ja="探索の間隔" en="Search interval" es="Intervalo de búsqueda" zh="搜索间隔" ko="탐색 간격"/>
    /// <summary xml:lang="en">Interval between new searches (seconds).</summary>
    /// <summary xml:lang="es">Intervalo entre búsquedas (segundos).</summary>
    /// <summary xml:lang="zh">重新搜索的间隔（秒）。</summary>
    /// <summary xml:lang="ko">다시 찾는 간격(초).</summary>
    public float SearchSeconds=0.1f;
    /// <summary>行きたい速さに近づく速さ。大きいほど急に向きを変える。</summary>
    /// <name ja="反応の速さ" en="Responsiveness" es="Capacidad de respuesta" zh="响应速度" ko="반응성"/>
    /// <summary xml:lang="en">How fast it approaches the desired speed. Larger turns more sharply.</summary>
    /// <summary xml:lang="es">Rapidez con la que se acerca a la velocidad deseada. Cuanto mayor, más bruscos los giros.</summary>
    /// <summary xml:lang="zh">趋近期望速度的快慢。越大转向越急。</summary>
    /// <summary xml:lang="ko">원하는 속도에 다가가는 빠르기. 클수록 급하게 방향을 바꿉니다.</summary>
    public float Responsiveness=4f;
    /// <summary>道筋を、姿勢のなめらかさより大事にする度合い。</summary>
    /// <name ja="道筋の重み" en="Trajectory weight" es="Peso de la trayectoria" zh="轨迹权重" ko="궤적 가중치"/>
    /// <summary xml:lang="en">How much the trajectory matters compared with pose smoothness.</summary>
    /// <summary xml:lang="es">Cuánto importa la trayectoria frente a la suavidad de la pose.</summary>
    /// <summary xml:lang="zh">相对于姿势平滑度，对轨迹的重视程度。</summary>
    /// <summary xml:lang="ko">포즈의 매끄러움보다 궤적을 중시하는 정도.</summary>
    public float TrajectoryWeight=1.5f;
    /// <name ja="ブレンド秒数" en="Blend time" es="Tiempo de mezcla" zh="混合时间" ko="블렌드 시간"/>
    public float BlendSeconds=0.2f;
}
public struct MotionMatchingRuntime:IRuntimeComponent<MotionMatching>{
    internal MotionDatabase?Data;
    internal string?Loaded;
    /// <summary>今流している動きの番号（一覧の順）と、その中の時刻。</summary>
    public int Clip;
    public float Time;
    internal float SinceSearch;
    internal Vector3 Velocity;
    /// <summary>動きを移った回数。</summary>
    public int Jumps;
    internal int Shown;
    internal PoseFade?Fade;
    internal JointPose[]?Target;
    internal JointPose[]?Pose;
}
/// <summary>動きを一定の間隔で区切り、1 コマごとの特徴（足の場所と速さ、これからの道筋）を並べた表。</summary>
public sealed class MotionDatabase{
    public const float FrameSeconds=1f/30f;
    /// <summary>道筋を比べる先の時刻（秒）。</summary>
    private static readonly float[]Ahead=[0.2f,0.4f,0.7f];
    // 左右の足の場所と速さ（12）、体の速さ（2）、先の 3 点の場所と向き（12）。
    private const int PoseSize=14;
    private const int Size=PoseSize+12;
    private readonly record struct Frame(int Clip,float Time);
    private readonly AnimationClip[]Clips;
    private readonly bool[]Loops;
    private readonly Skeleton Skeleton;
    private readonly List<Frame>Frames=[];
    private readonly float[]Features;
    private readonly float[]Scale;
    private readonly int[]FirstFrame;
    /// <summary>動きがふだん進む向き（モデルの座標）。素材によって +F か -F になる。</summary>
    private readonly Vector3 Front;
    public MotionDatabase(Skeleton Skeleton,AnimationClip[]Clips,string LeftFoot,string RightFoot){
        if(Clips.Length==0){throw new InvalidDataException("Motion matching needs at least one clip.");}
        this.Skeleton=Skeleton;
        this.Clips=Clips;
        this.Loops=new bool[Clips.Length];
        this.FirstFrame=new int[Clips.Length];
        var Left=Skeleton.IndexOf(LeftFoot);var Right=Skeleton.IndexOf(RightFoot);
        if(Left<0||Right<0){throw new InvalidDataException($"The skeleton has no foot joint '{(Left<0?LeftFoot:RightFoot)}'.");}
        var Pose=new JointPose[Skeleton.JointCount];
        var Model=new Matrix4x4[Skeleton.JointCount];
        List<float>Values=[];
        for(var Index=0;Index<Clips.Length;Index++){
            var Clip=Clips[Index];
            this.FirstFrame[Index]=this.Frames.Count;
            this.Loops[Index]=IsLoop(Skeleton,Clip,Pose);
            var Count=Math.Max(1,(int)MathF.Floor(Clip.DurationSeconds/FrameSeconds));
            for(var Step=0;Step<Count;Step++){
                var Time=Step*FrameSeconds;
                // 繰り返さない動きの終わり際は、先の道筋が分からないので候補にしない。
                if(!this.Loops[Index]&&Time+Ahead[^1]*0.5f>Clip.DurationSeconds){break;}
                this.Frames.Add(new(Index,Time));
                var (LeftNow,RightNow)=this.Feet(Clip,Time,Pose,Model,Left,Right);
                var (LeftNext,RightNext)=this.Feet(Clip,Time+FrameSeconds,Pose,Model,Left,Right);
                var Speed=RootMotion.Advance(Clip,Skeleton,Time,FrameSeconds,this.Loops[Index],Pose).Position/FrameSeconds;
                Add(Values,LeftNow);Add(Values,RightNow);
                Add(Values,(LeftNext-LeftNow)/FrameSeconds);Add(Values,(RightNext-RightNow)/FrameSeconds);
                Values.Add(Speed.X);Values.Add(Speed.Z);
                foreach(var Later in Ahead){
                    var Place=RootMotion.Advance(Clip,Skeleton,Time,Later,this.Loops[Index],Pose);
                    Values.Add(Place.Position.X);Values.Add(Place.Position.Z);Values.Add(MathF.Sin(Place.Yaw));Values.Add(MathF.Cos(Place.Yaw));
                }
            }
        }
        this.Features=[.. Values];
        var Sum=Vector3.Zero;
        for(var Row=0;Row<this.Frames.Count;Row++){Sum+=new Vector3(this.Features[Row*Size+12],0f,this.Features[Row*Size+13]);}
        this.Front=Sum.Z<0f?-Vector3.UnitZ:Vector3.UnitZ;
        this.Scale=new float[Size];
        for(var Feature=0;Feature<Size;Feature++){
            var Mean=0f;var Spread=0f;
            for(var Row=0;Row<this.Frames.Count;Row++){Mean+=this.Features[Row*Size+Feature];}
            Mean/=this.Frames.Count;
            for(var Row=0;Row<this.Frames.Count;Row++){var Off=this.Features[Row*Size+Feature]-Mean;Spread+=Off*Off;}
            this.Scale[Feature]=1f/MathF.Max(MathF.Sqrt(Spread/this.Frames.Count),0.05f);
        }
    }
    public int FrameCount=>this.Frames.Count;
    public AnimationClip Clip(int Index)=>this.Clips[Index];
    public bool Loop(int Index)=>this.Loops[Index];
    private static void Add(List<float>Values,Vector3 Value){Values.Add(Value.X);Values.Add(Value.Y);Values.Add(Value.Z);}
    /// <summary>始めと終わりの姿勢がほぼ同じなら、繰り返せる動きとみなす。</summary>
    private static bool IsLoop(Skeleton Skeleton,AnimationClip Clip,JointPose[]Pose){
        Clip.Sample(Skeleton,0f,false,Pose);
        RootMotion.Pin(Skeleton,Pose);
        JointPose[]First=[.. Pose];
        Clip.Sample(Skeleton,Clip.DurationSeconds,false,Pose);
        RootMotion.Pin(Skeleton,Pose);
        for(var Joint=0;Joint<Pose.Length;Joint++){
            if(MathF.Abs(Quaternion.Dot(First[Joint].Rotation,Pose[Joint].Rotation))<0.998f||Vector3.Distance(First[Joint].Translation,Pose[Joint].Translation)>0.02f){return false;}
        }
        return true;
    }
    private (Vector3 Left,Vector3 Right)Feet(AnimationClip Clip,float Time,JointPose[]Pose,Matrix4x4[]Model,int Left,int Right){
        Clip.Sample(this.Skeleton,Clip.ClipTime(Time,this.Loops[Array.IndexOf(this.Clips,Clip)]),false,Pose);
        RootMotion.Pin(this.Skeleton,Pose);
        this.Skeleton.ComputeModel(Pose,Model);
        return(Model[Left].Translation,Model[Right].Translation);
    }
    /// <summary>
    /// 今のコマの姿勢と、行きたい道筋（自分から見た、今の速さ・目指す速さ）にいちばん近いコマ。今のコマの続きでよければ、少しひいきして変えない。
    /// </summary>
    public (int Clip,float Time)Search(int CurrentClip,float CurrentTime,Vector3 Velocity,Vector3 Goal,float Responsiveness,float TrajectoryWeight){
        Span<float>Query=stackalloc float[Size];
        var Current=this.RowOf(CurrentClip,CurrentTime);
        this.Features.AsSpan(Current*Size,PoseSize).CopyTo(Query);
        for(var Point=0;Point<Ahead.Length;Point++){
            var Time=Ahead[Point];
            // 速さが、目指す速さへ指数で近づくとしたときの道筋。
            var Rate=MathF.Max(Responsiveness,0.1f);
            var Lag=(1f-MathF.Exp(-Rate*Time))/Rate;
            var Place=Goal*Time+(Velocity-Goal)*Lag;
            var Then=Goal+(Velocity-Goal)*MathF.Exp(-Rate*Time);
            var Yaw=Then.LengthSquared()>0.04f?this.YawTo(Then):0f;
            var At=PoseSize+Point*4;
            Query[At]=Place.X;Query[At+1]=Place.Z;Query[At+2]=MathF.Sin(Yaw);Query[At+3]=MathF.Cos(Yaw);
        }
        var Best=Current;
        var BestCost=this.Cost(Current,Query,TrajectoryWeight)*0.85f;
        for(var Row=0;Row<this.Frames.Count;Row++){
            var Cost=this.Cost(Row,Query,TrajectoryWeight);
            if(Cost<BestCost){BestCost=Cost;Best=Row;}
        }
        // すぐ近くのコマへ移っても絵は変わらず、ぼやけるだけなので、今のまま続ける。
        var Found=this.Frames[Best];
        return Best==Current||Found.Clip==CurrentClip&&MathF.Abs(Found.Time-CurrentTime)<0.2f?(CurrentClip,CurrentTime):(Found.Clip,Found.Time);
    }
    /// <summary>ふだん進む向きから <paramref name="Direction"/> まで回る角度。</summary>
    public float YawTo(Vector3 Direction)=>MathF.Atan2(Direction.X*this.Front.Z-Direction.Z*this.Front.X,Vector3.Dot(Direction,this.Front));
    private float Cost(int Row,ReadOnlySpan<float>Query,float TrajectoryWeight){
        var Total=0f;
        for(var Feature=0;Feature<Size;Feature++){
            var Off=(this.Features[Row*Size+Feature]-Query[Feature])*this.Scale[Feature];
            Total+=Off*Off*(Feature<PoseSize?1f/PoseSize:TrajectoryWeight/(Size-PoseSize));
        }
        return Total;
    }
    private int RowOf(int Clip,float Time){
        var First=this.FirstFrame[Clip];
        var End=Clip+1<this.FirstFrame.Length?this.FirstFrame[Clip+1]:this.Frames.Count;
        return Math.Clamp(First+(int)(Time/FrameSeconds),First,Math.Max(First,End-1));
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
public struct MotionMatchingStep:ISystem{
    public void Update(ref Transform Transform,in MotionMatching Settings,ref MotionMatchingRuntime Runtime,ref SkeletalMeshRuntime Mesh,in State State){
        if(Mesh.Skeleton is not {} Skeleton){return;}
        if(!string.Equals(Runtime.Loaded,Settings.Asset,StringComparison.Ordinal)){
            Runtime.Loaded=Settings.Asset;
            Runtime.Data=null;
            try{
                using var List=JsonDocument.Parse(File.ReadAllText(ContentRoot.Resolve(Settings.Asset)));
                AnimationClip[]Clips=[.. List.RootElement.GetProperty("clips").EnumerateArray().Select(Item=>SkeletalAssetCache.Clip(Item.GetString()??string.Empty,Skeleton))];
                Runtime.Data=new(Skeleton,Clips,Settings.LeftFoot,Settings.RightFoot);
            }
            catch(Exception Failure) when(Failure is InvalidDataException or JsonException or KeyNotFoundException or InvalidOperationException or IOException or ArgumentException or UnauthorizedAccessException){
                Mesh.Error=Failure.Message;
                Console.Error.WriteLine($"CGE-MOTIONMATCHING {Settings.Asset}: {Failure.Message}");
            }
            Runtime.Clip=0;
            Runtime.Time=0f;
            Runtime.Target=new JointPose[Skeleton.JointCount];
        }
        if(Runtime.Data is not {} Data||Runtime.Target is not {} Scratch||!Transform.Rotation.TryRotate(Logical.Vector3.UnitF,out var Forward)
            ||!Forward.TryToSingle(out Vector3 Facing)||!Settings.VelocityR.TryToSingle(out var R)||!Settings.VelocityF.TryToSingle(out var F)){return;}
        var Seconds=1f/State.FixedTickRate;
        var Yaw=MathF.Atan2(Facing.X,Facing.Z);
        var Goal=Vector3.Transform(new Vector3(R,0f,F),Quaternion.CreateFromAxisAngle(Vector3.UnitY,-Yaw));
        Runtime.SinceSearch+=Seconds;
        if(Runtime.SinceSearch>=Settings.SearchSeconds||!Data.Loop(Runtime.Clip)&&Runtime.Time+Seconds>=Data.Clip(Runtime.Clip).DurationSeconds){
            Runtime.SinceSearch=0f;
            var Found=Data.Search(Runtime.Clip,Runtime.Time,Runtime.Velocity,Goal,Settings.Responsiveness,Settings.TrajectoryWeight);
            if(Found!=(Runtime.Clip,Runtime.Time)){
                (Runtime.Clip,Runtime.Time)=Found;
                Runtime.Jumps++;
            }
        }
        var Clip=Data.Clip(Runtime.Clip);
        var Step=RootMotion.Advance(Clip,Skeleton,Runtime.Time,Seconds,Data.Loop(Runtime.Clip),Scratch);
        Runtime.Velocity=Vector3.Transform(Step.Position/Seconds,Quaternion.CreateFromAxisAngle(Vector3.UnitY,-Step.Yaw));
        // 動きの曲がり方だけでは向きが少しずつずれるので、進みながら行きたい向きへ少し寄せる。
        if(Goal.LengthSquared()>0.04f&&Step.Position.LengthSquared()>1e-6f){
            var Off=Data.YawTo(Goal);
            if(MathF.Abs(Off)<1.2f){Step=Step with{Yaw=Step.Yaw+Off*Math.Min(1f,Seconds*2f)};}
        }
        RootMotionStep.Move(ref Transform,Step);
        Runtime.Time=Clip.ClipTime(Runtime.Time+Seconds,Data.Loop(Runtime.Clip));
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SkeletalMeshSetup))]
[RunsAfter(typeof(AnimationPlayerUpdate))]
[RunsBefore(typeof(RigGoalCollect))]
public struct MotionMatchingPose:ISystem{
    public void Update(ref SkeletalMeshRuntime Mesh,in MotionMatching Settings,ref MotionMatchingRuntime Runtime,in State State){
        if(Mesh.Skeleton is not {} Skeleton||Mesh.Model is not {} Model||Mesh.Palette is null||Runtime.Data is not {} Data||Runtime.Target is not {} Target){return;}
        var Pose=Runtime.Pose??=new JointPose[Skeleton.JointCount];
        var Fade=Runtime.Fade??=new(Skeleton.Rest);
        if(Runtime.Shown!=Runtime.Jumps){Runtime.Shown=Runtime.Jumps;Fade.Start(Settings.BlendSeconds);}
        Data.Clip(Runtime.Clip).Sample(Skeleton,Runtime.Time,false,Target);
        RootMotion.Pin(Skeleton,Target);
        Fade.Apply(Math.Min(State.FrameDeltaSeconds,0.1f),Target,Pose);
        Mesh.Pose=Pose;
        Skeleton.ComputePalette(Pose,Model,Mesh.Palette);
    }
}
