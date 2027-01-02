using System.Numerics;
using System.Text.Json;
using AIGameEngine.Contracts;

namespace AIGameEngine.Authoring.Dcc;

public enum DccMotionStateKind{
    Idle,
    Walk,
    Run,
    Attack
}

public sealed record DccMotionTransitionRule(
    DccMotionStateKind From,
    DccMotionStateKind To,
    float BlendDurationSeconds=0.18f);

/// <summary>
/// #4 モーション遷移（待機・歩き・走り・攻撃ブレンド）＆材質連動足音の非破壊定義。
/// </summary>
public sealed class DccLocomotionGraph{
    public required string Name{get;set;}
    public string GroundMaterialTag{get;set;}="Stone";
    public bool FootGroundingEnabled{get;set;}=true;
    public float DefaultBlendSeconds{get;set;}=0.18f;
    public List<DccMotionTransitionRule> Transitions{get;set;}=[];
    /// <summary>動かすキャラクター（「自動リグ」で骨を付けた <c>Assets/…/名前.glb</c>）。空なら、見本の体。</summary>
    public string Model{get;set;}="";
    /// <summary>足音の大きさ（0～1）。</summary>
    public float FootstepVolume{get;set;}=0.6f;

    /// <summary>足音の材質。</summary>
    public static readonly string[] GroundMaterials=["Stone","Metal","Grass"];

    /// <summary>1 つの切り替えにかける時間を決める。</summary>
    public void SetBlendDuration(DccMotionStateKind From,DccMotionStateKind To,float Seconds){
        if(From==To){throw new ArgumentException(UiText.T("同じ動きへの切り替えは決められません。","A transition to the same motion cannot be defined.","No se puede definir una transición al mismo movimiento.","无法设置切换到相同动作。","같은 동작으로의 전환은 정할 수 없습니다."),nameof(To));}
        this.Transitions.RemoveAll(Rule=>Rule.From==From&&Rule.To==To);
        this.Transitions.Add(new(From,To,Math.Clamp(Seconds,0.02f,1f)));
    }

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccLocomotionGraph);

    public static DccLocomotionGraph ReadJson(string Json){
        var Graph=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccLocomotionGraph);
        if(Graph is null||string.IsNullOrWhiteSpace(Graph.Name)){
            throw new InvalidDataException(UiText.T("動きの設定に名前がありません。","The motion settings have no name.","La configuración de movimiento no tiene nombre.","动作设置没有名称。","동작 설정에 이름이 없습니다."));
        }
        Graph.Model??="";
        Graph.Transitions??=[];
        Graph.GroundMaterialTag=GroundMaterials.FirstOrDefault(Name=>Name.Equals(Graph.GroundMaterialTag?.Trim(),StringComparison.OrdinalIgnoreCase))
            ??throw new InvalidDataException(UiText.T($"地面の材質「{Graph.GroundMaterialTag}」は使えません。",$"The ground material “{Graph.GroundMaterialTag}” cannot be used.",$"No se puede usar el material del suelo “{Graph.GroundMaterialTag}”.",$"地面材质“{Graph.GroundMaterialTag}”无法使用。",$"지면 머티리얼 '{Graph.GroundMaterialTag}'은(는) 사용할 수 없습니다."));
        if(!(Graph.DefaultBlendSeconds is >=0f and <=5f)||!(Graph.FootstepVolume is >=0f and <=1f)||Graph.Transitions.Any(static Rule=>Rule is null||!(Rule.BlendDurationSeconds is >=0f and <=5f))){
            throw new InvalidDataException(UiText.T("動きの設定の値が、使える範囲の外です。","A motion setting value is out of range.","Un valor de la configuración de movimiento está fuera de rango.","动作设置的值超出可用范围。","동작 설정 값이 사용할 수 있는 범위를 벗어났습니다."));
        }
        return Graph;
    }

    public static DccLocomotionGraph CreateDefault(string Name="HeroLocomotion")=>new(){
        Name=Name,
        GroundMaterialTag="Stone",
        FootGroundingEnabled=true,
        DefaultBlendSeconds=0.18f,
        Transitions=[
            new(DccMotionStateKind.Idle,DccMotionStateKind.Walk,0.16f),
            new(DccMotionStateKind.Walk,DccMotionStateKind.Run,0.14f),
            new(DccMotionStateKind.Run,DccMotionStateKind.Idle,0.22f),
            new(DccMotionStateKind.Walk,DccMotionStateKind.Idle,0.18f),
            new(DccMotionStateKind.Idle,DccMotionStateKind.Attack,0.08f),
            new(DccMotionStateKind.Walk,DccMotionStateKind.Attack,0.08f),
            new(DccMotionStateKind.Run,DccMotionStateKind.Attack,0.10f),
            new(DccMotionStateKind.Attack,DccMotionStateKind.Idle,0.20f)
        ]
    };

    public float GetBlendDuration(DccMotionStateKind From,DccMotionStateKind To){
        var Found=this.Transitions.FirstOrDefault(T=>T.From==From&&T.To==To);
        return Math.Clamp(Found?.BlendDurationSeconds??this.DefaultBlendSeconds,0.02f,1.0f);
    }
}

public sealed record DccLocomotionStepResult(
    long Tick,
    DccMotionStateKind CurrentState,
    DccMotionStateKind? BlendingFromState,
    float BlendAlpha,
    DccPoseFrame Pose,
    IReadOnlyList<string> TriggeredEvents,
    float[]? TriggeredAudioPcm,
    DccAiEarReport? AudioReport);

/// <summary>
/// 待機・歩き・走り・攻撃の状態遷移・クロスフェード補間・足接地 IK・地面材質連動足音 SE を
/// 60Hz で決定論的に試遊プレビューするセッション。
/// </summary>
public sealed class DccLocomotionPreviewSession{
    public const int TickRate=60;
    private readonly DccLocomotionGraph Graph;
    private DccMotionStateKind State=DccMotionStateKind.Idle;
    private DccMotionStateKind? PreviousState;
    private float BlendElapsed;
    private float BlendDuration=0.18f;
    private long CurrentTick;
    private int StateTicks;
    private bool PrevLeftPlanted=true;
    private bool PrevRightPlanted=true;

    public DccLocomotionPreviewSession(DccLocomotionGraph Graph){
        this.Graph=Graph??throw new ArgumentNullException(nameof(Graph));
    }

    public DccMotionStateKind ActiveState=>this.State;
    public long Tick=>this.CurrentTick;

    public void RequestState(DccMotionStateKind Target){
        if(Target==this.State){return;}
        this.PreviousState=this.State;
        this.BlendDuration=this.Graph.GetBlendDuration(this.State,Target);
        this.BlendElapsed=0f;
        this.State=Target;
        this.StateTicks=0;
    }

    public DccLocomotionStepResult StepTick(bool SynthesizeAudio=true){
        const float Dt=1f/TickRate;
        this.CurrentTick++;
        this.StateTicks++;

        // 攻撃は、1 回振ったら待機へ戻る。
        if(this.State==DccMotionStateKind.Attack&&this.StateTicks>33){
            this.RequestState(DccMotionStateKind.Idle);
        }

        var TargetPose=EvaluateStatePose(this.State,this.CurrentTick,this.CurrentTick*Dt,this.StateTicks*Dt);
        var BlendAlpha=1f;
        DccPoseFrame Blended=TargetPose;
        if(this.PreviousState is { } Prev){
            this.BlendElapsed+=Dt;
            BlendAlpha=Math.Clamp(this.BlendElapsed/Math.Max(0.02f,this.BlendDuration),0f,1f);
            var PrevPose=EvaluateStatePose(Prev,this.CurrentTick,this.CurrentTick*Dt,Prev==DccMotionStateKind.Attack?AttackSeconds:this.StateTicks*Dt);
            Blended=LerpPose(PrevPose,TargetPose,BlendAlpha);
            if(BlendAlpha>=1f){this.PreviousState=null;}
        }

        var FinalPose=this.Graph.FootGroundingEnabled
            ?DccMotionEngine.ApplyFootGrounding([Blended],0f)[0]
            :Blended;

        var Events=new List<string>();
        float[]? AudioPcm=null;
        DccAiEarReport? Report=null;

        var LeftStep=!this.PrevLeftPlanted&&FinalPose.LeftPlanted;
        var RightStep=!this.PrevRightPlanted&&FinalPose.RightPlanted;
        if(LeftStep||RightStep){
            var FootTag=LeftStep?"Footstep_L":"Footstep_R";
            Events.Add($"{FootTag}:{this.Graph.GroundMaterialTag}");
            if(SynthesizeAudio){
                AudioPcm=SynthesizeFootstep(this.Graph.GroundMaterialTag,this.State==DccMotionStateKind.Run?9.0f:5.5f,(uint)this.CurrentTick);
                Report=DccAiEarInspector.Inspect(AudioPcm,DccAudioSynthEngine.DefaultSampleRate,ExpectLoop:false);
            }
        }
        if(this.State==DccMotionStateKind.Attack&&this.StateTicks==12){
            Events.Add("AttackHit:Metal");
            if(SynthesizeAudio){
                AudioPcm=DccAudioSynthEngine.RenderImpact("Metal",11.0f,Seed:(uint)(700+this.CurrentTick));
                Report=DccAiEarInspector.Inspect(AudioPcm,DccAudioSynthEngine.DefaultSampleRate,ExpectLoop:false);
            }
        }

        this.PrevLeftPlanted=FinalPose.LeftPlanted;
        this.PrevRightPlanted=FinalPose.RightPlanted;
        return new DccLocomotionStepResult(this.CurrentTick,this.State,this.PreviousState,BlendAlpha,FinalPose,Events,AudioPcm,Report);
    }

    public static float[] SynthesizeFootstep(string GroundMaterialTag,float SpeedMetersPerSec,uint Seed=1u,int SampleRate=DccAudioSynthEngine.DefaultSampleRate){
        var Tag=string.IsNullOrWhiteSpace(GroundMaterialTag)?"Stone":GroundMaterialTag.Trim();
        if(string.Equals(Tag,"Grass",StringComparison.OrdinalIgnoreCase)){
            var Patch=new DccAudioPatch(DccWaveKind.Noise,180f,0.004f,0.045f,0.18f,0.08f,1200f,Loop:false,Seed:Seed+901u);
            var Pcm=DccAudioSynthEngine.Render(Patch,0.20f,SampleRate);
            for(var I=0;I<Pcm.Length;I++){Pcm[I]*=0.55f;}
            return Pcm;
        }
        var PcmImpact=DccAudioSynthEngine.RenderImpact(Tag,Math.Clamp(SpeedMetersPerSec,2f,15f),Seed:Seed+401u,SampleRate:SampleRate);
        return PcmImpact;
    }

    /// <summary>歩く・走るの、1 秒の歩数の半分。</summary>
    private static float CyclesPerSecond(DccMotionStateKind Kind)=>Kind==DccMotionStateKind.Run?2.9f:1.7f;
    private static float StrideOf(DccMotionStateKind Kind)=>Kind==DccMotionStateKind.Run?0.38f:0.28f;
    private const float AttackSeconds=34f/TickRate;
    private const float HitSeconds=12f/TickRate;

    /// <summary>動きが 1 回りする時間（秒）。</summary>
    public static float CycleSeconds(DccMotionStateKind Kind){
        if(Kind==DccMotionStateKind.Idle){return 2.8f;}
        if(Kind==DccMotionStateKind.Attack){return AttackSeconds;}
        return 1f/CyclesPerSecond(Kind);
    }

    /// <summary>足が滑らない、進む速さ（m/s）。身長 1.75 m ほどの体のときの値。</summary>
    public static float NaturalSpeed(DccMotionStateKind Kind)=>2f*StrideOf(Kind)*CyclesPerSecond(Kind)/0.52f;

    /// <summary>動きの途中の合図。足音は、付く足の L か R を添える。</summary>
    public static IReadOnlyList<(float Seconds,string Name,string Payload)> EventsOf(DccMotionStateKind Kind){
        if(Kind==DccMotionStateKind.Attack){return [(HitSeconds,DccMotionBaker.HitNotify,"")];}
        if(Kind==DccMotionStateKind.Idle){return [];}
        var Cycle=CycleSeconds(Kind);
        return [(Cycle*0.02f,DccMotionBaker.FootstepNotify,"R"),(Cycle*0.5f,DccMotionBaker.FootstepNotify,"L")];
    }

    /// <summary>1 つの動きの、<paramref name="Seconds"/> 秒の所の姿勢。書き出しも見本の絵も、これを使う。</summary>
    public static DccPoseFrame EvaluatePose(DccMotionStateKind Kind,float Seconds,bool GroundFeet=true){
        var Pose=EvaluateStatePose(Kind,(long)MathF.Round(Seconds*TickRate),Seconds,Seconds);
        return GroundFeet?DccMotionEngine.ApplyFootGrounding([Pose],0f)[0]:Pose;
    }

    private static DccPoseFrame EvaluateStatePose(DccMotionStateKind Kind,long Tick,float Time,float StateTime)=>Kind switch{
        DccMotionStateKind.Walk=>MakeLocomotionPose(Kind,Tick,Time,Lift:0.13f,Pitch:5f,Arm:24f,Elbow:18f),
        DccMotionStateKind.Run=>MakeLocomotionPose(Kind,Tick,Time,Lift:0.26f,Pitch:14f,Arm:46f,Elbow:80f),
        DccMotionStateKind.Attack=>MakeAttackPose(Tick,StateTime),
        _=>MakeIdlePose(Tick,Time)
    };

    private static DccPoseFrame MakeIdlePose(long Tick,float Time){
        var Breath=MathF.Sin(Time/CycleSeconds(DccMotionStateKind.Idle)*MathF.Tau);
        return new(Tick,new Vector3(0f,0.93f+Breath*0.008f,0f),new Vector3(-0.16f,0f,0f),new Vector3(0.16f,0f,0f),true,true,
            TorsoPitchDegrees:Breath*1.5f,LeftArmDegrees:3f+Breath,RightArmDegrees:3f+Breath,LeftElbowDegrees:14f,RightElbowDegrees:14f);
    }

    private static DccPoseFrame MakeLocomotionPose(DccMotionStateKind Kind,long Tick,float Time,float Lift,float Pitch,float Arm,float Elbow){
        var Cycle=Time*CyclesPerSecond(Kind);
        var Stride=StrideOf(Kind);
        var (Left,LeftPlanted)=Step(Cycle,Stride,Lift,-0.16f);
        var (Right,RightPlanted)=Step(Cycle+0.5f,Stride,Lift,0.16f);
        // 腕は、反対の足と一緒に前へ出る。足の前は -Z。
        return new(Tick,new Vector3(0f,0.945f,0f),Left,Right,LeftPlanted,RightPlanted,TorsoPitchDegrees:Pitch,
            LeftArmDegrees:-Right.Z/Stride*Arm,RightArmDegrees:-Left.Z/Stride*Arm,LeftElbowDegrees:Elbow,RightElbowDegrees:Elbow);
    }

    /// <summary>前半は足を上げて前へ運び、後半は地面に付けたまま、同じ速さで後ろへ送る。</summary>
    private static (Vector3 Place,bool Planted) Step(float Cycle,float Stride,float Lift,float Side){
        var Share=Cycle-MathF.Floor(Cycle);
        if(Share is >=0.02f and <0.5f){
            var Swing=(Share-0.02f)/0.48f;
            return (new(Side,MathF.Sin(Swing*MathF.PI)*Lift,MathF.Cos(Swing*MathF.PI)*Stride),false);
        }
        var Stance=(Share>=0.5f?Share-0.5f:Share+0.5f)/0.52f;
        return (new(Side,0f,(Stance*2f-1f)*Stride),true);
    }

    private static DccPoseFrame MakeAttackPose(long Tick,float Time){
        var Share=Math.Clamp(Time/AttackSeconds,0f,1f);
        var Step=MathF.Sin(Share*MathF.PI);
        // 振りかぶり、当たる合図の時刻に振り下ろし、ゆっくり戻る。
        var (Arm,Bend)=(8f,16f);
        var Hit=HitSeconds/AttackSeconds;
        if(Share<Hit*0.6f){
            var Raise=Smooth(Share/(Hit*0.6f));
            (Arm,Bend)=(float.Lerp(8f,165f,Raise),float.Lerp(16f,70f,Raise));
        }else if(Share<Hit*1.25f){
            var Down=Smooth((Share-Hit*0.6f)/(Hit*0.65f));
            (Arm,Bend)=(float.Lerp(165f,35f,Down),float.Lerp(70f,8f,Down));
        }else{
            var Back=Smooth((Share-Hit*1.25f)/(1f-Hit*1.25f));
            (Arm,Bend)=(float.Lerp(35f,8f,Back),float.Lerp(8f,16f,Back));
        }
        return new(Tick,new Vector3(0f,0.93f-Step*0.08f,-Step*0.2f),new Vector3(-0.16f-Step*0.03f,0f,-Step*0.3f),new Vector3(0.16f+Step*0.03f,0f,Step*0.12f),true,true,
            TorsoPitchDegrees:20f*Step,LeftArmDegrees:-25f*Step,RightArmDegrees:Arm,LeftElbowDegrees:30f,RightElbowDegrees:Bend);
    }

    private static float Smooth(float Share)=>Share*Share*(3f-2f*Share);

    private static DccPoseFrame LerpPose(DccPoseFrame A,DccPoseFrame B,float T)=>new(
        B.Tick,
        Vector3.Lerp(A.HipPosition,B.HipPosition,T),
        Vector3.Lerp(A.LeftFoot,B.LeftFoot,T),
        Vector3.Lerp(A.RightFoot,B.RightFoot,T),
        T<0.5f?A.LeftPlanted:B.LeftPlanted,
        T<0.5f?A.RightPlanted:B.RightPlanted,
        float.Lerp(A.TorsoPitchDegrees,B.TorsoPitchDegrees,T),
        float.Lerp(A.LeftArmDegrees,B.LeftArmDegrees,T),
        float.Lerp(A.RightArmDegrees,B.RightArmDegrees,T),
        float.Lerp(A.LeftElbowDegrees,B.LeftElbowDegrees,T),
        float.Lerp(A.RightElbowDegrees,B.RightElbowDegrees,T));
}
