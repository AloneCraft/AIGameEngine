using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>1 つの時刻の姿勢。前は -Z。</summary>
/// <param name="LeftArmDegrees">腕を、真下から前へ上げた角度。負なら後ろ。</param>
/// <param name="LeftElbowDegrees">肘を曲げた角度。</param>
public sealed record DccPoseFrame(long Tick,Vector3 HipPosition,Vector3 LeftFoot,Vector3 RightFoot,bool LeftPlanted,bool RightPlanted,float TorsoPitchDegrees,
    float LeftArmDegrees=0f,float RightArmDegrees=0f,float LeftElbowDegrees=12f,float RightElbowDegrees=12f);

public sealed record DccMotionNotify(long Tick,string Name,string Payload);

public sealed class DccPoseClip{
    public required string Name{get;init;}
    public required IReadOnlyList<DccPoseFrame> Frames{get;init;}
    public IReadOnlyList<DccMotionNotify> Notifies{get;init;}=[];
}

public sealed record DccPoseOverrideLayer(float TorsoPitchOffsetDegrees,float HipHeightOffsetMeters);

public static class DccMotionEngine{
    public static DccPoseClip RetargetByLegLength(DccPoseClip Source,float SourceLegLength,float TargetLegLength){
        ArgumentNullException.ThrowIfNull(Source);
        if(SourceLegLength<=1e-4f||TargetLegLength<=1e-4f){
            throw new ArgumentOutOfRangeException(nameof(SourceLegLength));
        }
        var Scale=TargetLegLength/SourceLegLength;
        var Frames=new List<DccPoseFrame>(Source.Frames.Count);
        foreach(var Frame in Source.Frames){
            Frames.Add(Frame with{
                HipPosition=Frame.HipPosition*Scale,
                LeftFoot=Frame.LeftFoot*Scale,
                RightFoot=Frame.RightFoot*Scale
            });
        }
        return new DccPoseClip{
            Name=Source.Name,
            Frames=Frames,
            Notifies=Source.Notifies
        };
    }

    public static IReadOnlyList<DccPoseFrame> ApplyFootGrounding(IReadOnlyList<DccPoseFrame> Frames,float GroundHeight){
        ArgumentNullException.ThrowIfNull(Frames);
        var Output=new List<DccPoseFrame>(Frames.Count);
        Vector3? LockedLeft=null;
        Vector3? LockedRight=null;
        foreach(var Frame in Frames){
            var Left=Frame.LeftFoot;
            var Right=Frame.RightFoot;
            if(Frame.LeftPlanted){
                if(!LockedLeft.HasValue){
                    LockedLeft=new Vector3(Left.X,GroundHeight,Left.Z);
                }
                Left=LockedLeft.Value;
            }else{
                LockedLeft=null;
                if(Left.Y<GroundHeight){
                    Left=new Vector3(Left.X,GroundHeight,Left.Z);
                }
            }
            if(Frame.RightPlanted){
                if(!LockedRight.HasValue){
                    LockedRight=new Vector3(Right.X,GroundHeight,Right.Z);
                }
                Right=LockedRight.Value;
            }else{
                LockedRight=null;
                if(Right.Y<GroundHeight){
                    Right=new Vector3(Right.X,GroundHeight,Right.Z);
                }
            }
            Output.Add(Frame with{
                LeftFoot=Left,
                RightFoot=Right
            });
        }
        return Output;
    }

    public static DccPoseFrame ApplyOverride(DccPoseFrame BaseFrame,DccPoseOverrideLayer Override){
        ArgumentNullException.ThrowIfNull(BaseFrame);
        ArgumentNullException.ThrowIfNull(Override);
        return BaseFrame with{
            HipPosition=BaseFrame.HipPosition+new Vector3(0f,Override.HipHeightOffsetMeters,0f),
            TorsoPitchDegrees=BaseFrame.TorsoPitchDegrees+Override.TorsoPitchOffsetDegrees
        };
    }

    public static DccFixedMillimeters3 ComputeFixedRootDisplacement(DccPoseClip Clip){
        ArgumentNullException.ThrowIfNull(Clip);
        if(Clip.Frames.Count<2){
            return new DccFixedMillimeters3(0,0,0);
        }
        var Start=DccFixedMillimeters3.FromMeters(Clip.Frames[0].HipPosition);
        var End=DccFixedMillimeters3.FromMeters(Clip.Frames[^1].HipPosition);
        return new DccFixedMillimeters3(End.X-Start.X,End.Y-Start.Y,End.Z-Start.Z);
    }

    public static IReadOnlyList<DccMotionNotify> CollectNotifies(DccPoseClip Clip,long FromTickExclusive,long ToTickInclusive){
        ArgumentNullException.ThrowIfNull(Clip);
        if(ToTickInclusive<=FromTickExclusive){
            return [];
        }
        var Result=new List<DccMotionNotify>();
        foreach(var Notify in Clip.Notifies){
            if(Notify.Tick>FromTickExclusive&&Notify.Tick<=ToTickInclusive){
                Result.Add(Notify);
            }
        }
        Result.Sort(static (Left,Right)=>Left.Tick.CompareTo(Right.Tick));
        return Result;
    }
}
