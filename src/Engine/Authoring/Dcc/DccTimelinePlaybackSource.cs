namespace AIGameEngine.Authoring.Dcc;

/// <summary>演出をゲームで流すための C#。演出の間だけカメラを切り替え、音と字幕を演出の時刻に合わせる。</summary>
public static class DccTimelinePlaybackSource{
    public const string Path="Source/Sequences/TimelinePlayback.cs";

    /// <summary>ゲームに書き出す。手で直してあれば、直した方を残す。</summary>
    /// <returns>手で直してあるために残したら true。</returns>
    public static bool Write(string GameDirectory){
        try{
            DccGeneratedSource.RequireNotEdited(GameDirectory,Path);
        }catch(InvalidOperationException){
            return true;
        }
        DccGeneratedSource.Write(GameDirectory,Path,Code);
        return false;
    }

    private const string Code="""
using System;
using System.Collections.Generic;
using AIGameEngine.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Behaviour;
using AIGameEngine.Runtime.Windows;

namespace GameTimeline;

/// <summary>Sequence と同じ物に付ける。流れている間だけ演出のカメラに切り替え、終わったら元のカメラに戻す。</summary>
public struct TimelinePlayback{
    public bool SwitchCamera=true;
    public TimelinePlayback(){}
}

/// <summary>AudioSource と同じ物に付ける。同じ時間割の Sequence に合わせて鳴らし、左右に偏らないように聞く位置へ動かす。</summary>
public struct TimelineSound{
    public string Asset="";
    public TimelineSound(){}
}

public struct TimelineSoundRuntime:IRuntimeComponent<TimelineSound>{
    public bool Started;
    public float Last;
}

[EngineService]
public sealed class TimelineStage{
    internal readonly Dictionary<string,(bool Playing,float Seconds,float Speed)> Players=new(StringComparer.Ordinal);
    internal readonly HashSet<Entity> GameCameras=[];
    internal Logical.Vector3 Listener;
    internal bool HasListener;
    private ulong Seen=ulong.MaxValue;
    private bool WasSwitching;
    internal bool Switching{get;private set;}
    internal bool Starting{get;private set;}
    internal bool Ending{get;private set;}

    internal void Begin(ulong Tick){
        if(this.Seen==Tick){return;}
        this.Seen=Tick;
        this.Players.Clear();
        this.WasSwitching=this.Switching;
        this.Switching=false;
        this.Starting=false;
        this.Ending=this.WasSwitching;
    }

    internal void Switch(){
        this.Switching=true;
        this.Starting=!this.WasSwitching;
        this.Ending=false;
    }
}

[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SequenceStep))]
[RunsBefore(typeof(SequenceApply))]
public struct TimelineWatch:ISystem{
    public void Update(in Sequence Sequence,in TimelinePlayback Playback,TimelineStage Stage,in State State){
        Stage.Begin(State.FixedTick);
        Sequence.Time.TryToSingle(out var Seconds);
        Sequence.Speed.TryToSingle(out var Speed);
        // 同じ時間割を何か所にも置いたら、流れている物の時刻で鳴らす。
        if(Sequence.Playing||!Stage.Players.ContainsKey(Sequence.Asset)){Stage.Players[Sequence.Asset]=(Sequence.Playing,Seconds,Speed);}
        if(Sequence.Playing&&Playback.SwitchCamera){Stage.Switch();}
    }
}

/// <summary>演出が始まる直前に、使っていたカメラを覚える。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(TimelineWatch))]
[RunsBefore(typeof(SequenceApply))]
public struct TimelineCameraRemember:ISystem{
    public void Update(Entity Entity,in Camera Camera,TimelineStage Stage){
        if(Stage.Starting&&Camera.Active){Stage.GameCameras.Add(Entity);}
    }
}

[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SequenceApply))]
public struct TimelineCameraSwitch:ISystem{
    public void Update(Entity Entity,ref Camera Camera,TimelineStage Stage,in State State){
        if(Stage.Switching){
            if(State.World.TryGetComponent(Entity,out SequenceTarget _)||!Camera.Active){return;}
            // 演出の途中で生まれたカメラも、終わったら戻す。
            Stage.GameCameras.Add(Entity);
            Camera.Active=false;
            return;
        }
        if(!Stage.Ending){return;}
        var World=State.World;
        Stage.GameCameras.RemoveWhere(Old=>!World.IsAlive(Old));
        if(Stage.GameCameras.Count>0){Camera.Active=Stage.GameCameras.Contains(Entity);}
    }
}

/// <summary>カメラを戻し終えたら、覚えた物を忘れる。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(TimelineCameraSwitch))]
public struct TimelineCameraForget:ISystem{
    public void Update(in TimelinePlayback Playback,TimelineStage Stage){
        if(Stage.Ending){Stage.GameCameras.Clear();}
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(AudioFrameBegin))]
[RunsBefore(typeof(AudioListenerSync))]
public struct TimelineListen:ISystem{
    public void Update(Entity Entity,in AudioListener Listener,TimelineStage Stage,in State State){
        if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform Place)!=FixedTransformResolveStatus.Success){return;}
        Stage.Listener=new(Place.M41,Place.M42,Place.M43);
        Stage.HasListener=true;
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(TimelineListen))]
[RunsBefore(typeof(AudioListenerSync))]
public struct TimelineSoundDrive:ISystem{
    public void Update(ref Transform Transform,ref AudioSource Source,in TimelineSound Sound,ref TimelineSoundRuntime Runtime,TimelineStage Stage,in State State){
        if(Stage.HasListener){Transform.Position=Stage.Listener;}
        if(!Stage.Players.TryGetValue(Sound.Asset,out var Player)||!Player.Playing||!State.IsSimulationAdvancing||!(Player.Speed>0f)){
            Source.Playing=false;
            Runtime.Started=false;
            return;
        }
        // 始まり、繰り返し、時刻を飛ばしたときだけ合わせ直す。毎フレーム書き換えると、音が途切れる。
        var Again=Player.Seconds<Runtime.Last-0.05f;
        Runtime.Last=Player.Seconds;
        if(!Runtime.Started||Again||Source.Playing&&MathF.Abs(Source.Elapsed-Player.Seconds)>0.25f){
            Runtime.Started=true;
            Source.Playing=true;
            Source.Elapsed=Player.Seconds;
            Source.Pitch=Math.Clamp(Player.Speed,0.0625f,4f);
        }
    }
}
""";
}
