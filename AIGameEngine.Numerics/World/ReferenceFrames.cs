using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
namespace AIGameEngine.Numerics.World;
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
        try{Result=Rotated+this.Position;return true;}catch(OverflowException){return false;}
    }
    public bool TryTransformVector(Logical.Vector3 Vector,out Logical.Vector3 Result){
        Result=default;
        return TryScale(Vector,this.Scale,out var Scaled)&&this.Rotation.TryRotate(Scaled,out Result);
    }
    public bool TryInverseTransformPoint(Logical.Vector3 Point,out Logical.Vector3 Result){
        Result=default;
        Logical.Vector3 Relative;
        try{Relative=Point-this.Position;}catch(OverflowException){return false;}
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
    public FramePose GetPose(ReferenceFrameId Frame){
        if(this.Nodes.TryGetValue(Frame,out var Node)){
            return Node.Pose;
        }else{
            throw new KeyNotFoundException($"Unknown reference frame: {Frame}");
        }
    }
    /// <summary>枠自身の速度と加速度を、直接の親の軸で取得する。</summary>
    public bool TryGetLocalKinematics(ReferenceFrameId Frame,out FrameMotion Motion,out FrameAcceleration Acceleration){
        var Found=this.Nodes.TryGetValue(Frame,out var Node);
        Motion=Node.Motion;
        Acceleration=Node.Acceleration;
        return Found;
    }
    public bool TryGetParent(ReferenceFrameId Frame,out ReferenceFrameId Parent){
        Parent=default;
        if(!this.Nodes.TryGetValue(Frame,out var Node)||Node.Parent is not{}Value){return false;}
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
            if(!this.Nodes[SourcePath[Index]].Pose.TryTransformPoint(RelativePoint,out RelativePoint)){
                return this.TryTransformWideRigid(Point,null,SourcePath[..SourceCommonIndex],TargetPath[..TargetCommonIndex],out Result,out _,out _);
            }
        }
        for(var Index=TargetCommonIndex-1;Index>=0;Index--){
            if(!this.Nodes[TargetPath[Index]].Pose.TryInverseTransformPoint(RelativePoint,out RelativePoint)){
                return this.TryTransformWideRigid(Point,null,SourcePath[..SourceCommonIndex],TargetPath[..TargetCommonIndex],out Result,out _,out _);
            }
        }
        Result=RelativePoint;
        return true;
    }
    public bool TryTransformAffine(LogicalAffineTransform Affine,ReferenceFrameId Source,ReferenceFrameId Target,out LogicalAffineTransform Result){
        Result=default;
        Span<ReferenceFrameId>SourcePath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        Span<ReferenceFrameId>TargetPath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        if(!this.TryBuildRelativePaths(Source,SourcePath,Target,TargetPath,out int SourceCommonIndex,out int TargetCommonIndex)){return false;}
        var Relative=Affine;
        for(var Index=0;Index<SourceCommonIndex;Index++){
            if(!TryApply(this.Nodes[SourcePath[Index]].Pose,Relative,false,out Relative)){
                return this.TryTransformWideAffine(Affine,SourcePath[..SourceCommonIndex],TargetPath[..TargetCommonIndex],default,out Result);
            }
        }
        for(var Index=TargetCommonIndex-1;Index>=0;Index--){
            if(!TryApply(this.Nodes[TargetPath[Index]].Pose,Relative,true,out Relative)){
                return this.TryTransformWideAffine(Affine,SourcePath[..SourceCommonIndex],TargetPath[..TargetCommonIndex],default,out Result);
            }
        }
        Result=Relative;
        return true;
    }
    /// <summary>並進だけの参照座標枠に対し、指定原点との差を取ったアフィン変換を固定小数点で求める。</summary>
    public bool TryTransformTranslatedAffineRelativeTo(LogicalAffineTransform Affine,ReferenceFrameId Source,ReferenceFrameId Target,
        Logical.Vector3 TargetOrigin,out LogicalAffineTransform Result){
        Result=default;
        Span<ReferenceFrameId>SourcePath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        Span<ReferenceFrameId>TargetPath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        return this.TryBuildRelativePaths(Source,SourcePath,Target,TargetPath,out var SourceCommon,out var TargetCommon)
            &&this.TryTransformWideAffine(Affine,SourcePath[..SourceCommon],TargetPath[..TargetCommon],TargetOrigin,out Result);
    }
    /// <summary>並進枠間の相対変位を広い固定小数点で求め、描画境界で単精度の行列に変換する。</summary>
    [ExternalNumericAdapter]
    public bool TryProjectTranslatedAffineRelativeToSingle(LogicalAffineTransform Affine,ReferenceFrameId Source,ReferenceFrameId Target,
        Logical.Vector3 TargetOrigin,out System.Numerics.Matrix4x4 Matrix){
        Matrix=default;
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
        return false;
#else
        Span<ReferenceFrameId>SourcePath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        Span<ReferenceFrameId>TargetPath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        if(!this.TryBuildRelativePaths(Source,SourcePath,Target,TargetPath,out var SourceCommon,out var TargetCommon)
            ||!this.TryAccumulateWideTranslation(Affine.Translation,SourcePath[..SourceCommon],TargetPath[..TargetCommon],
                TargetOrigin,out var Delta)
            ||!Delta.R.TryToSingle(ProfileScalarMath.FixedFractionBits,out var R)
            ||!Delta.U.TryToSingle(ProfileScalarMath.FixedFractionBits,out var U)
            ||!Delta.F.TryToSingle(ProfileScalarMath.FixedFractionBits,out var F)){return false;}
        return AIGameEngine.Numerics.Rendering<LogicalScalar>.TryCreateRelativeMatrix<ProfileScalarMath>(
            Affine.ToAffine(),new(R,U,F),out Matrix);
#endif
    }
    private bool TryTransformWideAffine(in LogicalAffineTransform Affine,ReadOnlySpan<ReferenceFrameId>SourceSteps,
        ReadOnlySpan<ReferenceFrameId>TargetSteps,Logical.Vector3 Origin,out LogicalAffineTransform Result){
        Result=default;
        if(!this.TryTransformWideTranslation(Affine.Translation,SourceSteps,TargetSteps,out var Translation,Origin:Origin)){return false;}
        Result=Affine with{Translation=Translation};
        return true;
    }
    /// <summary>固定された剛体座標枠の間で点を変換し、向きとベクトルの変換に使う相対回転も取得する。</summary>
    public bool TryTransformRigidPoint(Logical.Vector3 Point,ReferenceFrameId Source,ReferenceFrameId Target,
        out Logical.Vector3 Position,out LogicalQuaternion Rotation)=>
        this.TryTransformRigidPointRelativeTo(Point,Source,Target,default,out Position,out Rotation);
    /// <summary>位置を合成せず、剛体の参照枠間で方向ベクトルを変換する回転を取得する。</summary>
    public bool TryGetRigidRotation(ReferenceFrameId Source,ReferenceFrameId Target,out LogicalQuaternion Rotation){
        Rotation=default;
        Span<ReferenceFrameId>SourcePath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        Span<ReferenceFrameId>TargetPath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        if(!this.TryBuildRelativePaths(Source,SourcePath,Target,TargetPath,out var SourceCommon,out var TargetCommon)){return false;}
        var Relative=LogicalQuaternion.Identity;
        for(var Index=0;Index<SourceCommon;Index++){
            var Pose=this.Nodes[SourcePath[Index]].Pose;
            if(Pose.Scale!=Logical.Vector3.One||!LogicalQuaternion.TryMultiply(Pose.Rotation,Relative,out Relative)){return false;}
        }
        for(var Index=TargetCommon-1;Index>=0;Index--){
            var Pose=this.Nodes[TargetPath[Index]].Pose;
            if(Pose.Scale!=Logical.Vector3.One||!LogicalQuaternion.TryMultiply(Pose.Rotation.Conjugate(),Relative,out Relative)){return false;}
        }
        return Relative.TryNormalize(out Rotation);
    }
    /// <summary>変換先の原点との差を保存型へ戻す前に取り、相対回転も返す。</summary>
    public bool TryTransformRigidPointRelativeTo(Logical.Vector3 Point,ReferenceFrameId Source,ReferenceFrameId Target,
        Logical.Vector3 TargetOrigin,out Logical.Vector3 Position,out LogicalQuaternion Rotation){
        Position=default;
        Rotation=default;
        Span<ReferenceFrameId>SourcePath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        Span<ReferenceFrameId>TargetPath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        if(!this.TryBuildRelativePaths(Source,SourcePath,Target,TargetPath,out int SourceCommonIndex,out int TargetCommonIndex)){return false;}
        var SourceSteps=SourcePath[..SourceCommonIndex];
        var TargetSteps=TargetPath[..TargetCommonIndex];
        return this.TryTransformRigidPoint(Point,SourceSteps,TargetSteps,TargetOrigin,out Position,out Rotation)
            ||this.TryTransformWideRigid(Point,null,SourceSteps,TargetSteps,out Position,out Rotation,out _,TargetOrigin);
    }
    private bool TryTransformRigidPoint(Logical.Vector3 Point,ReadOnlySpan<ReferenceFrameId>SourceSteps,
        ReadOnlySpan<ReferenceFrameId>TargetSteps,Logical.Vector3 TargetOrigin,out Logical.Vector3 Position,out LogicalQuaternion Rotation){
        Position=default;
        Rotation=default;
        var RelativePosition=Point;
        var RelativeRotation=LogicalQuaternion.Identity;
        foreach(var Frame in SourceSteps){
            var Pose=this.Nodes[Frame].Pose;
            if(Pose.Scale!=Logical.Vector3.One
                ||!Pose.TryTransformPoint(RelativePosition,out RelativePosition)
                ||!LogicalQuaternion.TryMultiply(Pose.Rotation,RelativeRotation,out RelativeRotation)){return false;}
        }
        for(int Index=TargetSteps.Length-1;Index>=0;Index--){
            var Pose=this.Nodes[TargetSteps[Index]].Pose;
            if(Pose.Scale!=Logical.Vector3.One
                ||!Pose.TryInverseTransformPoint(RelativePosition,out RelativePosition)
                ||!LogicalQuaternion.TryMultiply(Pose.Rotation.Conjugate(),RelativeRotation,out RelativeRotation)){return false;}
        }
        if(!RelativeRotation.TryNormalize(out Rotation)){return false;}
        try{if(TargetOrigin==default){
            Position=RelativePosition;
        }else{
            Position=RelativePosition-TargetOrigin;
        }}catch(OverflowException){return false;}
        return true;
    }
    private bool TryTransformWideTranslation(Logical.Vector3 Point,ReadOnlySpan<ReferenceFrameId>SourceSteps,
        ReadOnlySpan<ReferenceFrameId>TargetSteps,out Logical.Vector3 Result,Logical.Vector3 Origin){
        Result=default;
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
        return false;
#else
        if(!this.TryAccumulateWideTranslation(Point,SourceSteps,TargetSteps,Origin,out var Delta)
            ||!ProfileScalarMath.TryCreateFixedInteger(Delta.R,out var Right)
            ||!ProfileScalarMath.TryCreateFixedInteger(Delta.U,out var Up)
            ||!ProfileScalarMath.TryCreateFixedInteger(Delta.F,out var Forward)){return false;}
        Result=new(Right,Up,Forward);
        return true;
#endif
    }
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
    private bool TryAccumulateWideTranslation(Logical.Vector3 Point,ReadOnlySpan<ReferenceFrameId>SourceSteps,
        ReadOnlySpan<ReferenceFrameId>TargetSteps,Logical.Vector3 Origin,out Space<WideFixedInteger>.Vector3 Delta){
        Delta=default;
        // 並進だけなら、共通の親における中間点が範囲外でも、最終的な差が表現できる。
        var R=ProfileScalarMath.ReadFixedInteger(Point.R)-ProfileScalarMath.ReadFixedInteger(Origin.R);
        var U=ProfileScalarMath.ReadFixedInteger(Point.U)-ProfileScalarMath.ReadFixedInteger(Origin.U);
        var F=ProfileScalarMath.ReadFixedInteger(Point.F)-ProfileScalarMath.ReadFixedInteger(Origin.F);
        foreach(var Frame in SourceSteps){
            if(!Accumulate(Frame,false)){return false;}
        }
        foreach(var Frame in TargetSteps){
            if(!Accumulate(Frame,true)){return false;}
        }
        Delta=new(R,U,F);
        return true;
        bool Accumulate(ReferenceFrameId Frame,bool Inverse){
            var Node=this.Nodes[Frame];
            if(Node.Pose.Rotation!=LogicalQuaternion.Identity||Node.Pose.Scale!=Logical.Vector3.One){return false;}
            var Offset=Node.Pose.Position;
            var RightDelta=ProfileScalarMath.ReadFixedInteger(Offset.R);
            var UpDelta=ProfileScalarMath.ReadFixedInteger(Offset.U);
            var ForwardDelta=ProfileScalarMath.ReadFixedInteger(Offset.F);
            if(Inverse){
                R-=RightDelta;
                U-=UpDelta;
                F-=ForwardDelta;
            }else{
                R+=RightDelta;
                U+=UpDelta;
                F+=ForwardDelta;
            }
            return true;
        }
    }
#endif
    /// <summary>点と、その点における Source 相対の速度を、同じ時刻の Target 相対の位置と速度に変換する。</summary>
    public bool TryTransformRigidMotion(Logical.Vector3 Point,FrameMotion Motion,ReferenceFrameId Source,ReferenceFrameId Target,
        out Logical.Vector3 Position,out LogicalQuaternion Rotation,out FrameMotion Velocity)=>
        this.TryTransformRigidMotionRelativeTo(Point,Motion,Source,Target,default,out Position,out Rotation,out Velocity);
    /// <summary>変換先の原点からの位置差と、同じ軸で表した速度を取得する。</summary>
    public bool TryTransformRigidMotionRelativeTo(Logical.Vector3 Point,FrameMotion Motion,ReferenceFrameId Source,ReferenceFrameId Target,
        Logical.Vector3 TargetOrigin,out Logical.Vector3 Position,out LogicalQuaternion Rotation,out FrameMotion Velocity){
        Position=default;Rotation=default;Velocity=default;
        Span<ReferenceFrameId>SourcePath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        Span<ReferenceFrameId>TargetPath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        if(!this.TryBuildRelativePaths(Source,SourcePath,Target,TargetPath,out var SourceCommon,out var TargetCommon)){return false;}
        var SourceSteps=SourcePath[..SourceCommon];
        var TargetSteps=TargetPath[..TargetCommon];
        return this.TryTransformRigidMotion(Point,Motion,SourceSteps,TargetSteps,TargetOrigin,out Position,out Rotation,out Velocity)
            ||this.TryTransformWideRigid(Point,Motion,SourceSteps,TargetSteps,out Position,out Rotation,out Velocity,TargetOrigin);
    }
    private bool TryTransformRigidMotion(Logical.Vector3 Point,FrameMotion Motion,ReadOnlySpan<ReferenceFrameId>SourceSteps,
        ReadOnlySpan<ReferenceFrameId>TargetSteps,Logical.Vector3 TargetOrigin,
        out Logical.Vector3 Position,out LogicalQuaternion Rotation,out FrameMotion Velocity){
        Position=default;Rotation=default;Velocity=default;
        var RelativeRotation=LogicalQuaternion.Identity;
        try{
            foreach(var Frame in SourceSteps){
                var Node=this.Nodes[Frame];
                var Pose=Node.Pose;
                if(Pose.Scale!=Logical.Vector3.One||!Pose.Rotation.TryRotate(Point,out var Offset)
                    ||!Pose.Rotation.TryRotate(Motion.Linear,out var Linear)||!Pose.Rotation.TryRotate(Motion.Angular,out var Angular)
                    ||!LogicalQuaternion.TryMultiply(Pose.Rotation,RelativeRotation,out RelativeRotation)){return false;}
                Point=Pose.Position+Offset;
                Motion=new(Linear+Node.Motion.Linear+Logical.Vector3.Cross(Node.Motion.Angular,Offset),Angular+Node.Motion.Angular);
            }
            for(var I=TargetSteps.Length-1;I>=0;I--){
                var Node=this.Nodes[TargetSteps[I]];
                var Pose=Node.Pose;
                var Inverse=Pose.Rotation.Conjugate();
                var Offset=Point-Pose.Position;
                if(Pose.Scale!=Logical.Vector3.One||!Inverse.TryRotate(Offset,out Point)
                    ||!Inverse.TryRotate(Motion.Linear-Node.Motion.Linear-Logical.Vector3.Cross(Node.Motion.Angular,Offset),out var Linear)
                    ||!Inverse.TryRotate(Motion.Angular-Node.Motion.Angular,out var Angular)
                    ||!LogicalQuaternion.TryMultiply(Inverse,RelativeRotation,out RelativeRotation)){return false;}
                Motion=new(Linear,Angular);
            }
            if(TargetOrigin!=default){Point-=TargetOrigin;}
        }catch(OverflowException){return false;}
        if(!RelativeRotation.TryNormalize(out Rotation)){return false;}
        Position=Point;Velocity=Motion;
        return true;
    }
    private bool TryTransformWideRigid(Logical.Vector3 Point,FrameMotion?Motion,ReadOnlySpan<ReferenceFrameId>SourceSteps,
        ReadOnlySpan<ReferenceFrameId>TargetSteps,out Logical.Vector3 Position,out LogicalQuaternion Rotation,out FrameMotion Velocity,
        Logical.Vector3 TargetOrigin=default){
        Position=default;Rotation=default;Velocity=default;
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
        return false;
#else
        var Relative=WideRigidVector.Read(Point);
        var Linear=WideRigidVector.Read(Motion?.Linear??default);
        var Angular=WideRigidVector.Read(Motion?.Angular??default);
        var Orientation=LogicalQuaternion.Identity;
        try{
            foreach(var Frame in SourceSteps){
                var Node=this.Nodes[Frame];
                var Pose=Node.Pose;
                if(Pose.Scale!=Logical.Vector3.One||!LogicalQuaternion.TryMultiply(Pose.Rotation,Orientation,out Orientation)){return false;}
                var Offset=Relative.Rotate(Pose.Rotation);
                Relative=Offset+WideRigidVector.Read(Pose.Position);
                if(Motion.HasValue){
                    var Spin=WideRigidVector.Read(Node.Motion.Angular);
                    Linear=Linear.Rotate(Pose.Rotation)+WideRigidVector.Read(Node.Motion.Linear)+WideRigidVector.Cross(Spin,Offset);
                    Angular=Angular.Rotate(Pose.Rotation)+Spin;
                }
            }
            for(var Index=TargetSteps.Length-1;Index>=0;Index--){
                var Node=this.Nodes[TargetSteps[Index]];
                var Pose=Node.Pose;
                var Inverse=Pose.Rotation.Conjugate();
                if(Pose.Scale!=Logical.Vector3.One||!LogicalQuaternion.TryMultiply(Inverse,Orientation,out Orientation)){return false;}
                var Offset=Relative-WideRigidVector.Read(Pose.Position);
                Relative=Offset.Rotate(Inverse);
                if(Motion.HasValue){
                    var Spin=WideRigidVector.Read(Node.Motion.Angular);
                    Linear=(Linear-WideRigidVector.Read(Node.Motion.Linear)-WideRigidVector.Cross(Spin,Offset)).Rotate(Inverse);
                    Angular=(Angular-Spin).Rotate(Inverse);
                }
            }
            if(TargetOrigin!=default){Relative-=WideRigidVector.Read(TargetOrigin);}
        }catch(OverflowException){return false;}
        if(!Relative.TryNarrow(out var FinalPosition)||!Orientation.TryNormalize(out var FinalRotation)
            ||!Linear.TryNarrow(out var FinalLinear)||!Angular.TryNarrow(out var FinalAngular)){return false;}
        Position=FinalPosition;
        Rotation=FinalRotation;
        Velocity=new(FinalLinear,FinalAngular);
        return true;
#endif
    }
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
    // Round the products on the same fixed-point grid as LogicalQuaternion, retaining the wider integer range.
    private readonly record struct WideRigidVector(WideFixedInteger R,WideFixedInteger U,WideFixedInteger F){
        internal static WideRigidVector Read(Logical.Vector3 Value)=>new(
            ProfileScalarMath.ReadFixedInteger(Value.R),ProfileScalarMath.ReadFixedInteger(Value.U),ProfileScalarMath.ReadFixedInteger(Value.F));
        internal bool TryNarrow(out Logical.Vector3 Result){
            Result=default;
            if(!ProfileScalarMath.TryCreateFixedInteger(this.R,out var R)||!ProfileScalarMath.TryCreateFixedInteger(this.U,out var U)
                ||!ProfileScalarMath.TryCreateFixedInteger(this.F,out var F)){return false;}
            Result=new(R,U,F);
            return true;
        }
        public static WideRigidVector operator+(WideRigidVector A,WideRigidVector B)=>new(A.R+B.R,A.U+B.U,A.F+B.F);
        public static WideRigidVector operator-(WideRigidVector A,WideRigidVector B)=>new(A.R-B.R,A.U-B.U,A.F-B.F);
        private WideRigidVector Scale(WideFixedInteger Value)=>new(Product(this.R,Value),Product(this.U,Value),Product(this.F,Value));
        private static WideFixedInteger Product(WideFixedInteger A,WideFixedInteger B)=>WideFixedInteger.MultiplyScaled(A,B,ProfileScalarMath.FixedFractionBits);
        internal static WideRigidVector Cross(WideRigidVector A,WideRigidVector B)=>new(
            Product(A.U,B.F)-Product(A.F,B.U),Product(A.F,B.R)-Product(A.R,B.F),Product(A.R,B.U)-Product(A.U,B.R));
        internal WideRigidVector Rotate(LogicalQuaternion Rotation){
            if(Rotation==LogicalQuaternion.Identity){return this;}
            var Axis=Read(new(Rotation.R,Rotation.U,Rotation.F));
            var W=ProfileScalarMath.ReadFixedInteger(Rotation.W);
            // The vector and negated scalar of q*v, followed by multiplication by conjugate(q).
            var Vector=this.Scale(W)+Cross(Axis,this);
            var Dot=Product(Axis.R,this.R)+Product(Axis.U,this.U)+Product(Axis.F,this.F);
            return Vector.Scale(W)+Axis.Scale(Dot)+Cross(Axis,Vector);
        }
    }
#endif
    /// <summary>共通祖先に対して軸が固定された二つの枠の相対並進加速度を、変換先の軸で取得する。</summary>
    public bool TryGetRelativeFixedAxisAcceleration(ReferenceFrameId Source,ReferenceFrameId Target,out Logical.Vector3 Result){
        Result=default;
        Span<ReferenceFrameId>SourcePath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        Span<ReferenceFrameId>TargetPath=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        if(!this.TryBuildRelativePaths(Source,SourcePath,Target,TargetPath,out var SourceCommon,out var TargetCommon)){return false;}
        var SourceSteps=SourcePath[..SourceCommon];
        var TargetSteps=TargetPath[..TargetCommon];
        if(!HasFixedAxes(SourceSteps)||!HasFixedAxes(TargetSteps)){return false;}
        try{
            Logical.Vector3 Acceleration=default;
            var Representable=true;
            foreach(var Frame in SourceSteps){
                var Node=this.Nodes[Frame];
                if(!Node.Pose.Rotation.TryRotate(Acceleration,out Acceleration)){Representable=false;break;}
                Acceleration+=Node.Acceleration.Linear;
            }
            for(var Index=TargetSteps.Length-1;Representable&&Index>=0;Index--){
                var Node=this.Nodes[TargetSteps[Index]];
                Representable=Node.Pose.Rotation.Conjugate().TryRotate(Acceleration-Node.Acceleration.Linear,out Acceleration);
            }
            if(Representable){Result=Acceleration;return true;}
        }catch(OverflowException){
            // 枝ごとの中間値が範囲を超えても、最終的な差分は表現できる場合がある。
        }
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
        return false;
#else
        try{
            WideRigidVector Acceleration=default;
            foreach(var Frame in SourceSteps){
                var Node=this.Nodes[Frame];
                Acceleration=Acceleration.Rotate(Node.Pose.Rotation)+WideRigidVector.Read(Node.Acceleration.Linear);
            }
            for(var Index=TargetSteps.Length-1;Index>=0;Index--){
                var Node=this.Nodes[TargetSteps[Index]];
                Acceleration=(Acceleration-WideRigidVector.Read(Node.Acceleration.Linear)).Rotate(Node.Pose.Rotation.Conjugate());
            }
            return Acceleration.TryNarrow(out Result);
        }catch(OverflowException){return false;}
#endif
        bool HasFixedAxes(ReadOnlySpan<ReferenceFrameId>Steps){
            foreach(var Frame in Steps){
                var Node=this.Nodes[Frame];
                if(Node.Pose.Scale!=Logical.Vector3.One||Node.Motion.Angular!=default||Node.Acceleration.Angular!=default){return false;}
            }
            return true;
        }
    }
    /// <summary>ルートに対する枠の加速度と角速度を、物理計算に使う局所軸で取得する。</summary>
    public bool TryGetFrameDynamics(ReferenceFrameId Frame,out FrameDynamics Dynamics){
        Dynamics=default;
        Span<ReferenceFrameId>Path=stackalloc ReferenceFrameId[ReferenceFrameGraph.MaximumDepth+1];
        if(!this.TryBuildPath(Frame,Path,out var Count)){return false;}
        var Orientation=LogicalQuaternion.Identity;
        Logical.Vector3 Position=default,Velocity=default,AngularVelocity=default;
        FrameAcceleration Acceleration=default;
        try{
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
                var AngularOffset=Logical.Vector3.Cross(Spin,Offset);
                Acceleration=new(
                    Node.Acceleration.Linear+LinearAcceleration+Logical.Vector3.Cross(Node.Acceleration.Angular,Offset)
                    +Logical.Vector3.Cross(Spin,AngularOffset)+Logical.Vector3.Cross(Spin,LinearVelocity)*2,
                    Node.Acceleration.Angular+AngularAcceleration+Logical.Vector3.Cross(Spin,Angular));
                AngularVelocity=Spin+Angular;
                if(I<Count-2){
                    // 上位枠の加速度を求めるまでの中間値。ルートでの絶対位置と線速度は不要。
                    Position=Pose.Position+Offset;
                    Velocity=Node.Motion.Linear+LinearVelocity+AngularOffset;
                }
            }
        }catch(OverflowException){return false;}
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
            if(Node.Parent is not{}Parent){return false;}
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
            bool 選んだ真偽値か;
            if(Initialize){
                選んだ真偽値か=this.Version!=0;
            }else{
                選んだ真偽値か=Tick<=this.Current.Tick;
            }
            if(選んだ真偽値か){
                Snapshot=this.Current;
                string 選んだ値;
                if(Initialize){
                    選んだ値="The initial frame snapshot may only be set before the first commit.";
                }else{
                    選んだ値="Snapshot ticks must increase monotonically.";
                }
                Error=CreateError(ReferenceFrameErrorCode.StaleTick,this.Root,選んだ値);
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
            FrameMotion 選んだ値;
            if(PoseAssigned){
                選んだ値=Node.Motion;
            }else{
                選んだ値=default;
            }
            FrameAcceleration 選んだ値2;
            if(PoseAssigned){
                選んだ値2=Node.Acceleration;
            }else{
                選んだ値2=default;
            }
            Candidate[Command.Frame]=Node with{Parent=Command.Parent,
                Motion=選んだ値,Acceleration=選んだ値2};
        }
        foreach(var Frame in RemoveSet){
            if(Frame==this.Root){Error=CreateError(ReferenceFrameErrorCode.RootMutation,Frame,"The root frame cannot be removed.");return false;}
            if(!Candidate.ContainsKey(Frame)){Error=CreateError(ReferenceFrameErrorCode.MissingFrame,Frame,"Remove target does not exist.");return false;}
        }
        foreach(var Pair in Candidate){
            if(RemoveSet.Contains(Pair.Key)){continue;}
            if(Pair.Value.Parent is{}Parent&&RemoveSet.Contains(Parent)){Error=CreateError(ReferenceFrameErrorCode.HasChildren,Parent,"A frame with surviving children cannot be removed.");return false;}
        }
        foreach(var Frame in RemoveSet){Candidate.Remove(Frame);}
        return this.TryValidateTopology(Candidate,out Error);
    }
    private bool TryValidateTopology(Dictionary<ReferenceFrameId,ReferenceFrameSnapshot.FrameNode>Candidate,out ReferenceFrameError Error){
        foreach(var Pair in Candidate){
            if(Pair.Key==this.Root){continue;}
            if(Pair.Value.Parent is not{}Parent||!Candidate.ContainsKey(Parent)){Error=CreateError(ReferenceFrameErrorCode.MissingParent,Pair.Key,"Frame parent does not exist.");return false;}
            var Seen=new HashSet<ReferenceFrameId>{Pair.Key};
            var Current=Pair.Key;
            var Depth=0;
            while(Current!=this.Root){
                if(!Candidate.TryGetValue(Current,out var Node)||Node.Parent is not{}Next){Error=CreateError(ReferenceFrameErrorCode.MissingParent,Current,"Frame chain does not reach the root.");return false;}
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
