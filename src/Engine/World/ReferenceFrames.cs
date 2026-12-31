using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
namespace AIGameEngine.World;
/// <summary>指定された座標枠の軸で表した平行速度（m/s）と角速度（rad/s）。</summary>
public readonly record struct FrameMotion(Logical.Vector3 Linear,Logical.Vector3 Angular);
/// <summary>指定の座標枠で表した原点加速度（m/s²）と角加速度（rad/s²）。</summary>
public readonly record struct FrameAcceleration(Logical.Vector3 Linear,Logical.Vector3 Angular);
/// <summary>ルートを慣性系としたときの運動。全成分を対象の座標枠の軸で表す。</summary>
public readonly record struct FrameDynamics(Logical.Vector3 AngularVelocity,FrameAcceleration Acceleration);

public readonly record struct FramePose(Logical.Vector3 Position,LogicalQuaternion Rotation,Logical.Vector3 Scale){
    public static FramePose Identity=>new(Logical.Vector3.Zero,LogicalQuaternion.Identity,Logical.Vector3.One);
    internal bool TryCanonicalize(out FramePose Result){
        Result=default;
        if(this.Scale.R.IsZero||this.Scale.U.IsZero||this.Scale.F.IsZero||!this.Rotation.TryNormalize(out var Rotation)){return false;}
        Result=new FramePose(this.Position,Rotation,this.Scale);
        return true;
    }
    public bool TryTransformPoint(Logical.Vector3 Point,out Logical.Vector3 Result){
        Result=default;
        if(!TryScale(Point,this.Scale,out var Scaled)||!this.Rotation.TryRotate(Scaled,out var Rotated)){return false;}
        return Logical.Vector3.TryAdd(Rotated,this.Position,out Result);
    }
    public bool TryTransformVector(Logical.Vector3 Vector,out Logical.Vector3 Result){
        Result=default;
        return TryScale(Vector,this.Scale,out var Scaled)&&this.Rotation.TryRotate(Scaled,out Result);
    }
    public bool TryInverseTransformPoint(Logical.Vector3 Point,out Logical.Vector3 Result){
        Result=default;
        if(!Logical.Vector3.TrySubtract(Point,this.Position,out var Relative)){return false;}
        if(!this.Rotation.Conjugate().TryRotate(Relative,out var Unrotated)){return false;}
        return TryDivide(Unrotated,this.Scale,out Result);
    }
    public bool TryInverseTransformVector(Logical.Vector3 Vector,out Logical.Vector3 Result){
        Result=default;
        return this.Rotation.Conjugate().TryRotate(Vector,out var Unrotated)&&TryDivide(Unrotated,this.Scale,out Result);
    }
    private static bool TryScale(Logical.Vector3 Left,Logical.Vector3 Right,out Logical.Vector3 Result){
        Result=default;
        if(!LogicalScalar.TryMultiply(Left.R,Right.R,out var R)||!LogicalScalar.TryMultiply(Left.U,Right.U,out var U)||!LogicalScalar.TryMultiply(Left.F,Right.F,out var F)){return false;}
        Result=new Logical.Vector3(R,U,F);
        return true;
    }
    private static bool TryDivide(Logical.Vector3 Left,Logical.Vector3 Right,out Logical.Vector3 Result){
        Result=default;
        if(!LogicalScalar.TryDivide(Left.R,Right.R,out var R)||!LogicalScalar.TryDivide(Left.U,Right.U,out var U)||!LogicalScalar.TryDivide(Left.F,Right.F,out var F)){return false;}
        Result=new Logical.Vector3(R,U,F);
        return true;
    }
}
public enum ReferenceFrameErrorCode{None,InvalidId,DuplicateFrame,MissingFrame,MissingParent,MultipleParentAssignment,ConflictingCommands,Cycle,DepthExceeded,HasChildren,InvalidPose,RootMutation,StaleTick}
public readonly record struct ReferenceFrameError(ReferenceFrameErrorCode Code,ReferenceFrameId Frame,string Message){
    public static ReferenceFrameError None=>new(ReferenceFrameErrorCode.None,default,string.Empty);
}
public sealed class ReferenceFrameSnapshot{
    private readonly IReadOnlyDictionary<ReferenceFrameId,FrameNode>Nodes;
    internal ReferenceFrameSnapshot(ReferenceFrameId Root,ulong Tick,ulong Version,IReadOnlyDictionary<ReferenceFrameId,FrameNode>Nodes){this.Root=Root;this.Tick=Tick;this.Version=Version;this.Nodes=Nodes;}
    public ReferenceFrameId Root{get;}
    public ulong Tick{get;}
    public ulong Version{get;}
    public int Count=>this.Nodes.Count;
    public bool Contains(ReferenceFrameId Frame)=>this.Nodes.ContainsKey(Frame);
    public FramePose GetPose(ReferenceFrameId Frame)=>this.Nodes.TryGetValue(Frame,out var Node)?Node.Pose:throw new KeyNotFoundException($"Unknown reference frame: {Frame}");
    /// <summary>枠自身の速度と加速度を、直接の親の軸で取得する。</summary>
    public bool TryGetLocalKinematics(ReferenceFrameId Frame,out FrameMotion Motion,out FrameAcceleration Acceleration){
        var Found=this.Nodes.TryGetValue(Frame,out var Node);
        Motion=Node.Motion;
        Acceleration=Node.Acceleration;
        return Found;
    }
    public bool TryGetParent(ReferenceFrameId Frame,out ReferenceFrameId Parent){
        Parent=default;
        if(!this.Nodes.TryGetValue(Frame,out var Node)||Node.Parent is not {} Value){return false;}
        Parent=Value;
        return true;
    }
    public bool TryTransformPoint(Logical.Vector3 Point,ReferenceFrameId Source,ReferenceFrameId Target,out Logical.Vector3 Result){
        Result=default;
        Span<ReferenceFrameId>SourcePath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        Span<ReferenceFrameId>TargetPath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        if(!this.TryBuildRelativePaths(Source,SourcePath,Target,TargetPath,out int SourceCommonIndex,out int TargetCommonIndex)){return false;}
        var RelativePoint=Point;
        for(var Index=0;Index<SourceCommonIndex;Index++){
            if(!this.Nodes[SourcePath[Index]].Pose.TryTransformPoint(RelativePoint,out RelativePoint)){return false;}
        }
        for(var Index=TargetCommonIndex-1;Index>=0;Index--){
            if(!this.Nodes[TargetPath[Index]].Pose.TryInverseTransformPoint(RelativePoint,out RelativePoint)){return false;}
        }
        Result=RelativePoint;
        return true;
    }
    public bool TryTransformAffine(LogicalAffineTransform Affine,ReferenceFrameId Source,ReferenceFrameId Target,out LogicalAffineTransform Result){
        Result=default;
        Span<ReferenceFrameId>SourcePath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        if(Source==Target){
            if(!this.TryBuildPath(Source,SourcePath,out _)){return false;}
            Result=Affine;
            return true;
        }
        Span<ReferenceFrameId>TargetPath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        if(!this.TryBuildRelativePaths(Source,SourcePath,Target,TargetPath,out int SourceCommonIndex,out int TargetCommonIndex)){return false;}
        var Relative=Affine;
        for(var Index=0;Index<SourceCommonIndex;Index++){
            if(!TryApply(this.Nodes[SourcePath[Index]].Pose,Relative,false,out Relative)){return false;}
        }
        for(var Index=TargetCommonIndex-1;Index>=0;Index--){
            if(!TryApply(this.Nodes[TargetPath[Index]].Pose,Relative,true,out Relative)){return false;}
        }
        Result=Relative;
        return true;
    }

    /// <summary>固定された剛体座標枠の間で点を変換し、向きとベクトルの変換に使う相対回転も取得する。</summary>
    public bool TryTransformRigidPoint(Logical.Vector3 Point,ReferenceFrameId Source,ReferenceFrameId Target,
        out Logical.Vector3 Position,out LogicalQuaternion Rotation){
        Position=default;
        Rotation=default;
        Span<ReferenceFrameId>SourcePath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        Span<ReferenceFrameId>TargetPath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        if(!this.TryBuildRelativePaths(Source,SourcePath,Target,TargetPath,out int SourceCommonIndex,out int TargetCommonIndex)){return false;}
        var RelativePosition=Point;
        var RelativeRotation=LogicalQuaternion.Identity;
        for(int Index=0;Index<SourceCommonIndex;Index++){
            var Pose=this.Nodes[SourcePath[Index]].Pose;
            if(Pose.Scale!=Logical.Vector3.One
                ||!Pose.TryTransformPoint(RelativePosition,out RelativePosition)
                ||!LogicalQuaternion.TryMultiply(Pose.Rotation,RelativeRotation,out RelativeRotation)){return false;}
        }
        for(int Index=TargetCommonIndex-1;Index>=0;Index--){
            var Pose=this.Nodes[TargetPath[Index]].Pose;
            if(Pose.Scale!=Logical.Vector3.One
                ||!Pose.TryInverseTransformPoint(RelativePosition,out RelativePosition)
                ||!LogicalQuaternion.TryMultiply(Pose.Rotation.Conjugate(),RelativeRotation,out RelativeRotation)){return false;}
        }
        if(!RelativeRotation.TryNormalize(out Rotation)){return false;}
        Position=RelativePosition;
        return true;
    }

    /// <summary>点と、その点における Source 相対の速度を、同じ時刻の Target 相対の位置と速度に変換する。</summary>
    public bool TryTransformRigidMotion(Logical.Vector3 Point,FrameMotion Motion,ReferenceFrameId Source,ReferenceFrameId Target,
        out Logical.Vector3 Position,out LogicalQuaternion Rotation,out FrameMotion Velocity){
        Position=default;Rotation=default;Velocity=default;
        Span<ReferenceFrameId> SourcePath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        Span<ReferenceFrameId> TargetPath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        if(!this.TryBuildRelativePaths(Source,SourcePath,Target,TargetPath,out var SourceCommon,out var TargetCommon)){return false;}
        var RelativeRotation=LogicalQuaternion.Identity;
        for(var I=0;I<SourceCommon;I++){
            var Node=this.Nodes[SourcePath[I]];
            var Pose=Node.Pose;
            if(Pose.Scale!=Logical.Vector3.One||!Pose.Rotation.TryRotate(Point,out var Offset)
                ||!Pose.Rotation.TryRotate(Motion.Linear,out var Linear)||!Pose.Rotation.TryRotate(Motion.Angular,out var Angular)
                ||!LogicalQuaternion.TryMultiply(Pose.Rotation,RelativeRotation,out RelativeRotation)
                ||!Logical.Vector3.TryAdd(Pose.Position,Offset,out Point)
                ||!Logical.Vector3.TryCross(Node.Motion.Angular,Offset,out var SpinOffset)
                ||!Logical.Vector3.TryAdd(Linear,Node.Motion.Linear,out var LinearSum)
                ||!Logical.Vector3.TryAdd(LinearSum,SpinOffset,out var NextLinear)
                ||!Logical.Vector3.TryAdd(Angular,Node.Motion.Angular,out var NextAngular)){return false;}
            Motion=new(NextLinear,NextAngular);
        }
        for(var I=TargetCommon-1;I>=0;I--){
            var Node=this.Nodes[TargetPath[I]];
            var Pose=Node.Pose;
            var Inverse=Pose.Rotation.Conjugate();
            if(Pose.Scale!=Logical.Vector3.One
                ||!Logical.Vector3.TrySubtract(Point,Pose.Position,out var Offset)
                ||!Inverse.TryRotate(Offset,out Point)
                ||!Logical.Vector3.TryCross(Node.Motion.Angular,Offset,out var SpinOffset)
                ||!Logical.Vector3.TrySubtract(Motion.Linear,Node.Motion.Linear,out var LinearDiff)
                ||!Logical.Vector3.TrySubtract(LinearDiff,SpinOffset,out var RelativeLinear)
                ||!Inverse.TryRotate(RelativeLinear,out var Linear)
                ||!Logical.Vector3.TrySubtract(Motion.Angular,Node.Motion.Angular,out var RelativeAngular)
                ||!Inverse.TryRotate(RelativeAngular,out var Angular)
                ||!LogicalQuaternion.TryMultiply(Inverse,RelativeRotation,out RelativeRotation)){return false;}
            Motion=new(Linear,Angular);
        }
        if(!RelativeRotation.TryNormalize(out Rotation)){return false;}
        Position=Point;Velocity=Motion;
        return true;
    }

    /// <summary>ルートに対する枠の加速度と角速度を、物理計算に使う局所軸で取得する。</summary>
    public bool TryGetFrameDynamics(ReferenceFrameId Frame,out FrameDynamics Dynamics){
        Dynamics=default;
        Span<ReferenceFrameId> Path=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        if(!this.TryBuildPath(Frame,Path,out var Count)){return false;}
        var Orientation=LogicalQuaternion.Identity;
        Logical.Vector3 Position=default,Velocity=default,AngularVelocity=default;
        FrameAcceleration Acceleration=default;
        var Two=LogicalScalar.FromInt64(2);
        for(var I=0;I<Count-1;I++){
            var Node=this.Nodes[Path[I]];
            var Pose=Node.Pose;
            if(Pose.Scale!=Logical.Vector3.One||!Pose.Rotation.TryRotate(Position,out var Offset)
                ||!Pose.Rotation.TryRotate(Velocity,out var LinearVelocity)
                ||!Pose.Rotation.TryRotate(AngularVelocity,out var Angular)
                ||!Pose.Rotation.TryRotate(Acceleration.Linear,out var LinearAcceleration)
                ||!Pose.Rotation.TryRotate(Acceleration.Angular,out var AngularAcceleration)
                ||!LogicalQuaternion.TryMultiply(Pose.Rotation,Orientation,out Orientation)){return false;}
            var Spin=Node.Motion.Angular;
            if(!Logical.Vector3.TryCross(Spin,Offset,out var AngularOffset)
                ||!Logical.Vector3.TryCross(Node.Acceleration.Angular,Offset,out var Tangential)
                ||!Logical.Vector3.TryCross(Spin,AngularOffset,out var Centripetal)
                ||!Logical.Vector3.TryCross(Spin,LinearVelocity,out var CoriolisHalf)
                ||!Logical.Vector3.TryMultiply(CoriolisHalf,Two,out var Coriolis)
                ||!Logical.Vector3.TryAdd(Node.Acceleration.Linear,LinearAcceleration,out var Acc0)
                ||!Logical.Vector3.TryAdd(Acc0,Tangential,out var Acc1)
                ||!Logical.Vector3.TryAdd(Acc1,Centripetal,out var Acc2)
                ||!Logical.Vector3.TryAdd(Acc2,Coriolis,out var NextLinearAcc)
                ||!Logical.Vector3.TryCross(Spin,Angular,out var Precession)
                ||!Logical.Vector3.TryAdd(Node.Acceleration.Angular,AngularAcceleration,out var AngAcc0)
                ||!Logical.Vector3.TryAdd(AngAcc0,Precession,out var NextAngularAcc)
                ||!Logical.Vector3.TryAdd(Node.Motion.Linear,LinearVelocity,out var Vel0)
                ||!Logical.Vector3.TryAdd(Vel0,AngularOffset,out Velocity)
                ||!Logical.Vector3.TryAdd(Spin,Angular,out AngularVelocity)
                ||!Logical.Vector3.TryAdd(Pose.Position,Offset,out Position)){return false;}
            Acceleration=new(NextLinearAcc,NextAngularAcc);
        }
        if(!Orientation.TryNormalize(out var Rotation)){return false;}
        var ToLocal=Rotation.Conjugate();
        if(!ToLocal.TryRotate(AngularVelocity,out var LocalSpin)
            ||!ToLocal.TryRotate(Acceleration.Linear,out var LocalLinear)
            ||!ToLocal.TryRotate(Acceleration.Angular,out var LocalAngular)){return false;}
        Dynamics=new(LocalSpin,new(LocalLinear,LocalAngular));
        return true;
    }

    private bool TryBuildRelativePaths(ReferenceFrameId Source,Span<ReferenceFrameId>SourcePath,ReferenceFrameId Target,
        Span<ReferenceFrameId>TargetPath,out int SourceCommonIndex,out int TargetCommonIndex){
        SourceCommonIndex=0;
        TargetCommonIndex=0;
        if(!this.TryBuildPath(Source,SourcePath,out int SourceCount)||!this.TryBuildPath(Target,TargetPath,out int TargetCount)){return false;}
        SourceCommonIndex=SourceCount-1;
        TargetCommonIndex=TargetCount-1;
        while(SourceCommonIndex>0&&TargetCommonIndex>0&&SourcePath[SourceCommonIndex-1]==TargetPath[TargetCommonIndex-1]){
            SourceCommonIndex--;
            TargetCommonIndex--;
        }
        return true;
    }

    private bool TryBuildPath(ReferenceFrameId Frame,Span<ReferenceFrameId>Path,out int Count){
        Count=0;
        while(true){
            if(Count>=Path.Length||!this.Nodes.TryGetValue(Frame,out var Node)){return false;}
            Path[Count++]=Frame;
            if(Frame==this.Root){return true;}
            if(Node.Parent is not {} Parent){return false;}
            Frame=Parent;
        }
    }
    private static bool TryApply(FramePose Pose,LogicalAffineTransform Affine,bool Inverse,out LogicalAffineTransform Result){
        Result=default;
        if(Inverse){
            if(!Pose.TryInverseTransformVector(Affine.RAxis,out var RAxis)
                ||!Pose.TryInverseTransformVector(Affine.UAxis,out var UAxis)
                ||!Pose.TryInverseTransformVector(Affine.FAxis,out var FAxis)
                ||!Pose.TryInverseTransformPoint(Affine.Translation,out var Translation)){return false;}
            Result=new LogicalAffineTransform(RAxis,UAxis,FAxis,Translation);
            return true;
        }
        if(!Pose.TryTransformVector(Affine.RAxis,out var ForwardRAxis)
            ||!Pose.TryTransformVector(Affine.UAxis,out var ForwardUAxis)
            ||!Pose.TryTransformVector(Affine.FAxis,out var ForwardFAxis)
            ||!Pose.TryTransformPoint(Affine.Translation,out var ForwardTranslation)){return false;}
        Result=new LogicalAffineTransform(ForwardRAxis,ForwardUAxis,ForwardFAxis,ForwardTranslation);
        return true;
    }
    internal readonly record struct FrameNode(ReferenceFrameId?Parent,FramePose Pose,FrameMotion Motion=default,FrameAcceleration Acceleration=default);
}
public sealed partial class ReferenceFrameGraph{
    public const int MaximumDepth=32;
    private readonly ReferenceFrameId Root;
    private readonly Dictionary<ReferenceFrameId,ReferenceFrameSnapshot.FrameNode>Nodes=[];
    private readonly List<AddCommand>AddCommands=[];
    private readonly List<PoseCommand>PoseCommands=[];
    private readonly List<ParentCommand>ParentCommands=[];
    private readonly List<ReferenceFrameId>RemoveCommands=[];
    private ulong Version;
    public ReferenceFrameGraph(ReferenceFrameId Root){
        if(!Root.IsValid){throw new ArgumentException("A valid root frame ID is required.",nameof(Root));}
        this.Root=Root;
        this.Nodes.Add(Root,new ReferenceFrameSnapshot.FrameNode(null,FramePose.Identity));
        this.Current=this.CreateSnapshot(0);
    }
    public ReferenceFrameSnapshot Current{get;private set;}
    public void Add(ReferenceFrameId Frame,ReferenceFrameId Parent,FramePose Pose)=>this.AddCommands.Add(new AddCommand(Frame,Parent,Pose));
    public void SetPose(ReferenceFrameId Frame,FramePose Pose)=>this.SetPose(Frame,Pose,default);
    /// <summary>姿勢と、この座標枠の原点速度・角速度を親参照系の軸で指定する。</summary>
    public void SetPose(ReferenceFrameId Frame,FramePose Pose,FrameMotion Motion)=>this.SetPose(Frame,Pose,Motion,default);
    /// <summary>枠の姿勢と、その原点・回転の速度と加速度を親の軸で指定する。</summary>
    public void SetPose(ReferenceFrameId Frame,FramePose Pose,FrameMotion Motion,FrameAcceleration Acceleration)=>
        this.PoseCommands.Add(new PoseCommand(Frame,Pose,Motion,Acceleration));
    public void Reparent(ReferenceFrameId Frame,ReferenceFrameId Parent)=>this.ParentCommands.Add(new ParentCommand(Frame,Parent));
    public void Remove(ReferenceFrameId Frame)=>this.RemoveCommands.Add(Frame);
    /// <summary>初回の固定ティックより前に、ティック0の初期スナップショットを確定する。</summary>
    public bool TryInitialize(out ReferenceFrameSnapshot Snapshot,out ReferenceFrameError Error)=>
        this.TryCommitCore(0,Initialize:true,out Snapshot,out Error);
    public bool TryCommit(ulong Tick,out ReferenceFrameSnapshot Snapshot,out ReferenceFrameError Error)=>
        this.TryCommitCore(Tick,Initialize:false,out Snapshot,out Error);
    private bool TryCommitCore(ulong Tick,bool Initialize,out ReferenceFrameSnapshot Snapshot,out ReferenceFrameError Error){
        var Candidate=new Dictionary<ReferenceFrameId,ReferenceFrameSnapshot.FrameNode>(this.Nodes);
        try{
            if(Initialize?this.Version!=0:Tick<=this.Current.Tick){
                Snapshot=this.Current;
                Error=CreateError(ReferenceFrameErrorCode.StaleTick,this.Root,Initialize?
                    "The initial frame snapshot may only be set before the first commit.":"Snapshot ticks must increase monotonically.");
                return false;
            }
            if(!this.TryApply(Candidate,out Error)){Snapshot=this.Current;return false;}
            this.Nodes.Clear();
            foreach(var Pair in Candidate){this.Nodes.Add(Pair.Key,Pair.Value);}
            this.Version++;
            this.Current=this.CreateSnapshot(Tick);
            Snapshot=this.Current;
            Error=ReferenceFrameError.None;
            return true;
        }finally{
            this.AddCommands.Clear();
            this.PoseCommands.Clear();
            this.ParentCommands.Clear();
            this.RemoveCommands.Clear();
        }
    }
    private bool TryApply(Dictionary<ReferenceFrameId,ReferenceFrameSnapshot.FrameNode>Candidate,out ReferenceFrameError Error){
        var DuplicateAdd=this.AddCommands.GroupBy(static Command=>Command.Frame).FirstOrDefault(static Group=>Group.Count()>1);
        if(DuplicateAdd is not null){Error=CreateError(ReferenceFrameErrorCode.DuplicateFrame,DuplicateAdd.Key,"Frame is added more than once in one tick.");return false;}
        var RemoveSet=this.RemoveCommands.ToHashSet();
        if(RemoveSet.Count!=this.RemoveCommands.Count){Error=CreateError(ReferenceFrameErrorCode.ConflictingCommands,this.RemoveCommands[0],"Frame is removed more than once in one tick.");return false;}
        foreach(var Command in this.AddCommands){
            if(!Command.Frame.IsValid||!Command.Parent.IsValid){Error=CreateError(ReferenceFrameErrorCode.InvalidId,Command.Frame,"Frame and parent IDs must be valid.");return false;}
            if(Command.Frame==this.Root){Error=CreateError(ReferenceFrameErrorCode.RootMutation,Command.Frame,"The root frame cannot be added.");return false;}
            if(Candidate.ContainsKey(Command.Frame)){Error=CreateError(ReferenceFrameErrorCode.DuplicateFrame,Command.Frame,"Frame already exists.");return false;}
            if(RemoveSet.Contains(Command.Frame)||this.ParentCommands.Any(Parent=>Parent.Frame==Command.Frame)){Error=CreateError(ReferenceFrameErrorCode.MultipleParentAssignment,Command.Frame,"A newly added frame cannot receive another parent command in the same tick.");return false;}
            if(!Command.Pose.TryCanonicalize(out var Pose)){Error=CreateError(ReferenceFrameErrorCode.InvalidPose,Command.Frame,"Frame pose has a zero scale or invalid rotation.");return false;}
            Candidate.Add(Command.Frame,new ReferenceFrameSnapshot.FrameNode(Command.Parent,Pose));
        }
        foreach(var Duplicate in this.PoseCommands.GroupBy(static Command=>Command.Frame).Where(static Group=>Group.Count()>1)){Error=CreateError(ReferenceFrameErrorCode.ConflictingCommands,Duplicate.Key,"Frame pose is assigned more than once in one tick.");return false;}
        foreach(var Command in this.PoseCommands){
            if(Command.Frame==this.Root){Error=CreateError(ReferenceFrameErrorCode.RootMutation,Command.Frame,"The root frame pose is immutable.");return false;}
            if(RemoveSet.Contains(Command.Frame)){Error=CreateError(ReferenceFrameErrorCode.ConflictingCommands,Command.Frame,"A removed frame cannot receive a pose in the same tick.");return false;}
            if(!Candidate.TryGetValue(Command.Frame,out var Node)){Error=CreateError(ReferenceFrameErrorCode.MissingFrame,Command.Frame,"Pose target does not exist.");return false;}
            if(!Command.Pose.TryCanonicalize(out var Pose)){Error=CreateError(ReferenceFrameErrorCode.InvalidPose,Command.Frame,"Frame pose has a zero scale or invalid rotation.");return false;}
            Candidate[Command.Frame]=Node with{Pose=Pose,Motion=Command.Motion,Acceleration=Command.Acceleration};
        }
        foreach(var Duplicate in this.ParentCommands.GroupBy(static Command=>Command.Frame).Where(static Group=>Group.Count()>1)){Error=CreateError(ReferenceFrameErrorCode.MultipleParentAssignment,Duplicate.Key,"Frame parent is assigned more than once in one tick.");return false;}
        foreach(var Command in this.ParentCommands){
            if(Command.Frame==this.Root){Error=CreateError(ReferenceFrameErrorCode.RootMutation,Command.Frame,"The root frame cannot be reparented.");return false;}
            if(RemoveSet.Contains(Command.Frame)){Error=CreateError(ReferenceFrameErrorCode.ConflictingCommands,Command.Frame,"A removed frame cannot be reparented in the same tick.");return false;}
            if(!Candidate.TryGetValue(Command.Frame,out var Node)){Error=CreateError(ReferenceFrameErrorCode.MissingFrame,Command.Frame,"Reparent target does not exist.");return false;}
            var PoseAssigned=this.PoseCommands.Any(Pose=>Pose.Frame==Command.Frame)||Node.Parent==Command.Parent;
            Candidate[Command.Frame]=Node with{Parent=Command.Parent,
                Motion=PoseAssigned?Node.Motion:default,Acceleration=PoseAssigned?Node.Acceleration:default};
        }
        foreach(var Frame in RemoveSet){
            if(Frame==this.Root){Error=CreateError(ReferenceFrameErrorCode.RootMutation,Frame,"The root frame cannot be removed.");return false;}
            if(!Candidate.ContainsKey(Frame)){Error=CreateError(ReferenceFrameErrorCode.MissingFrame,Frame,"Remove target does not exist.");return false;}
        }
        foreach(var Pair in Candidate){
            if(RemoveSet.Contains(Pair.Key)){continue;}
            if(Pair.Value.Parent is {} Parent&&RemoveSet.Contains(Parent)){Error=CreateError(ReferenceFrameErrorCode.HasChildren,Parent,"A frame with surviving children cannot be removed.");return false;}
        }
        foreach(var Frame in RemoveSet){Candidate.Remove(Frame);}
        return this.TryValidateTopology(Candidate,out Error);
    }

    private bool TryValidateTopology(Dictionary<ReferenceFrameId,ReferenceFrameSnapshot.FrameNode> Candidate,out ReferenceFrameError Error){
        foreach(var Pair in Candidate){
            if(Pair.Key==this.Root){continue;}
            if(Pair.Value.Parent is not {} Parent||!Candidate.ContainsKey(Parent)){Error=CreateError(ReferenceFrameErrorCode.MissingParent,Pair.Key,"Frame parent does not exist.");return false;}
            var Seen=new HashSet<ReferenceFrameId>{Pair.Key};
            var Current=Pair.Key;
            var Depth=0;
            while(Current!=this.Root){
                if(!Candidate.TryGetValue(Current,out var Node)||Node.Parent is not {} Next){Error=CreateError(ReferenceFrameErrorCode.MissingParent,Current,"Frame chain does not reach the root.");return false;}
                if(!Seen.Add(Next)){Error=CreateError(ReferenceFrameErrorCode.Cycle,Pair.Key,"Frame chain contains a cycle.");return false;}
                if(++Depth>MaximumDepth){Error=CreateError(ReferenceFrameErrorCode.DepthExceeded,Pair.Key,$"Frame depth exceeds {MaximumDepth}.");return false;}
                Current=Next;
            }
        }
        Error=ReferenceFrameError.None;
        return true;
    }
    private ReferenceFrameSnapshot CreateSnapshot(ulong Tick)=>new(this.Root,Tick,this.Version,new Dictionary<ReferenceFrameId,ReferenceFrameSnapshot.FrameNode>(this.Nodes));
    private static ReferenceFrameError CreateError(ReferenceFrameErrorCode Code,ReferenceFrameId Frame,string Message)=>new(Code,Frame,Message);
    private readonly record struct AddCommand(ReferenceFrameId Frame,ReferenceFrameId Parent,FramePose Pose);
    private readonly record struct PoseCommand(ReferenceFrameId Frame,FramePose Pose,FrameMotion Motion,FrameAcceleration Acceleration);
    private readonly record struct ParentCommand(ReferenceFrameId Frame,ReferenceFrameId Parent);
}
