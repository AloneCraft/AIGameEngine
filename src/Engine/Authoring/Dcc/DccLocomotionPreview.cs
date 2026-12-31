using System.Numerics;
using System.Text.Json;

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

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccLocomotionGraph);

    public static DccLocomotionGraph ReadJson(string Json){
        var Graph=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccLocomotionGraph);
        if(Graph is null||string.IsNullOrWhiteSpace(Graph.Name)){
            throw new InvalidDataException("Locomotion graph JSON is invalid.");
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

        // 攻撃は 0.55 秒後に自動で待機へ復帰
        if(this.State==DccMotionStateKind.Attack&&this.StateTicks>33){
            this.RequestState(DccMotionStateKind.Idle);
        }

        var TargetPose=EvaluateStatePose(this.State,this.CurrentTick,this.StateTicks);
        var BlendAlpha=1f;
        DccPoseFrame Blended=TargetPose;
        if(this.PreviousState is { } Prev){
            this.BlendElapsed+=Dt;
            BlendAlpha=Math.Clamp(this.BlendElapsed/Math.Max(0.02f,this.BlendDuration),0f,1f);
            var PrevPose=EvaluateStatePose(Prev,this.CurrentTick,this.StateTicks);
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

    private static DccPoseFrame EvaluateStatePose(DccMotionStateKind Kind,long Tick,int StateTicks){
        var Time=Tick/(float)TickRate;
        return Kind switch{
            DccMotionStateKind.Walk=>MakeLocomotionPose(Tick,Time,FreqHz:1.8f,Stride:0.28f,Lift:0.14f,Pitch:6f),
            DccMotionStateKind.Run=>MakeLocomotionPose(Tick,Time,FreqHz:3.1f,Stride:0.46f,Lift:0.26f,Pitch:16f),
            DccMotionStateKind.Attack=>MakeAttackPose(Tick,StateTicks),
            _=>new DccPoseFrame(
                Tick,
                new Vector3(0f,0.92f+MathF.Sin(Time*2.2f)*0.02f,0f),
                new Vector3(-0.16f,0f,0f),
                new Vector3(0.16f,0f,0f),
                LeftPlanted:true,
                RightPlanted:true,
                TorsoPitchDegrees:MathF.Sin(Time*2.2f)*1.5f)
        };
    }

    private static DccPoseFrame MakeLocomotionPose(long Tick,float Time,float FreqHz,float Stride,float Lift,float Pitch){
        var Phase=Time*FreqHz*MathF.PI*2f;
        var LeftSin=MathF.Sin(Phase);
        var RightSin=MathF.Sin(Phase+MathF.PI);
        var LeftLift=MathF.Max(0f,LeftSin)*Lift;
        var RightLift=MathF.Max(0f,RightSin)*Lift;
        var HipBob=MathF.Abs(MathF.Cos(Phase))*0.055f;
        return new DccPoseFrame(
            Tick,
            new Vector3(0f,0.90f+HipBob,0f),
            new Vector3(-0.16f,LeftLift,MathF.Cos(Phase)*Stride),
            new Vector3(0.16f,RightLift,MathF.Cos(Phase+MathF.PI)*Stride),
            LeftPlanted:LeftLift<0.02f,
            RightPlanted:RightLift<0.02f,
            TorsoPitchDegrees:Pitch+MathF.Sin(Phase*2f)*2.5f);
    }

    private static DccPoseFrame MakeAttackPose(long Tick,int StateTicks){
        var T=Math.Clamp(StateTicks/33f,0f,1f);
        var Swing=MathF.Sin(T*MathF.PI);
        return new DccPoseFrame(
            Tick,
            new Vector3(0f,0.86f-Swing*0.08f,Swing*0.24f),
            new Vector3(-0.20f,0f,Swing*0.22f),
            new Vector3(0.22f,0f,-Swing*0.18f),
            LeftPlanted:true,
            RightPlanted:true,
            TorsoPitchDegrees:24f*Swing);
    }

    private static DccPoseFrame LerpPose(DccPoseFrame A,DccPoseFrame B,float T)=>new(
        B.Tick,
        Vector3.Lerp(A.HipPosition,B.HipPosition,T),
        Vector3.Lerp(A.LeftFoot,B.LeftFoot,T),
        Vector3.Lerp(A.RightFoot,B.RightFoot,T),
        T<0.5f?A.LeftPlanted:B.LeftPlanted,
        T<0.5f?A.RightPlanted:B.RightPlanted,
        A.TorsoPitchDegrees+(B.TorsoPitchDegrees-A.TorsoPitchDegrees)*T);
}
