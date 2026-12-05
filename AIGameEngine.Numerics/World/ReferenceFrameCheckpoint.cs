using System.Buffers.Binary;
using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
using static AIGameEngine.Numerics.LogicalCheckpointCodec;
namespace AIGameEngine.Numerics.World;
public sealed partial class ReferenceFrameGraph{
    private static ReadOnlySpan<byte>CheckpointMagic=>"CGEFRM01"u8;
    private const int CheckpointHeaderSize=IdSize+2*sizeof(ulong)+sizeof(int);
    private static int CheckpointFrameSize=>2*IdSize+22*LogicalScalar.SerializedSize;
    /// <summary>確定済みの参照枠を、ID順で同じ数値プロファイル用のチェックポイントに書き出す。</summary>
    public byte[]CaptureCheckpoint(){
        if(this.AddCommands.Count!=0||this.PoseCommands.Count!=0||this.ParentCommands.Count!=0||this.RemoveCommands.Count!=0){
            throw new InvalidOperationException("Reference frame checkpoints require a completed commit.");
        }
        var Artifact=Allocate(CheckpointMagic,checked(CheckpointHeaderSize+this.Nodes.Count*CheckpointFrameSize),out var Data);
        WriteId(ref Data,this.Root.Value);
        BinaryPrimitives.WriteUInt64LittleEndian(Data,this.Current.Tick);
        BinaryPrimitives.WriteUInt64LittleEndian(Data[8..],this.Version);
        BinaryPrimitives.WriteInt32LittleEndian(Data[16..],this.Nodes.Count);
        Data=Data[20..];
        foreach(var(Id,Node)in this.Nodes.OrderBy(static Entry=>Entry.Key.Value)){
            WriteId(ref Data,Id.Value);
            WriteId(ref Data,Node.Parent.GetValueOrDefault().Value);
            WriteVector(ref Data,Node.Pose.Position.R,Node.Pose.Position.U,Node.Pose.Position.F);
            WriteScalar(ref Data,Node.Pose.Rotation.R);
            WriteScalar(ref Data,Node.Pose.Rotation.U);
            WriteScalar(ref Data,Node.Pose.Rotation.F);
            WriteScalar(ref Data,Node.Pose.Rotation.W);
            WriteVector(ref Data,Node.Pose.Scale.R,Node.Pose.Scale.U,Node.Pose.Scale.F);
            WriteVector(ref Data,Node.Motion.Linear.R,Node.Motion.Linear.U,Node.Motion.Linear.F);
            WriteVector(ref Data,Node.Motion.Angular.R,Node.Motion.Angular.U,Node.Motion.Angular.F);
            WriteVector(ref Data,Node.Acceleration.Linear.R,Node.Acceleration.Linear.U,Node.Acceleration.Linear.F);
            WriteVector(ref Data,Node.Acceleration.Angular.R,Node.Acceleration.Angular.U,Node.Acceleration.Angular.F);
        }
        Seal(Artifact);
        return Artifact;
    }
    /// <summary>確定済みの階層と各枠の運動を正確に復元し、独立したグラフを作る。</summary>
    public static LogicalCheckpointStatus RestoreCheckpoint(ReadOnlySpan<byte>Artifact,out ReferenceFrameGraph?Graph){
        Graph=null;
        var Status=Open(Artifact,CheckpointMagic,out var Data);
        if(Status!=LogicalCheckpointStatus.Success){return Status;}
        if(Data.Length<CheckpointHeaderSize){return LogicalCheckpointStatus.InvalidData;}
        var Root=new ReferenceFrameId(ReadId(ref Data));
        ulong Tick=BinaryPrimitives.ReadUInt64LittleEndian(Data);
        ulong Version=BinaryPrimitives.ReadUInt64LittleEndian(Data[8..]);
        int Count=BinaryPrimitives.ReadInt32LittleEndian(Data[16..]);
        Data=Data[20..];
        bool 選んだ真偽値か;
        if(Version==0){
            選んだ真偽値か=Tick!=0||Count!=1;
        }else{
            選んだ真偽値か=Version-1>Tick;
        }
        if(!Root.IsValid||Count<=0||Data.Length!=(long)Count*CheckpointFrameSize
            ||選んだ真偽値か){
            return LogicalCheckpointStatus.InvalidData;
        }
        var Candidate=new ReferenceFrameGraph(Root){Version=Version};
        Candidate.Nodes.Clear();
        ReferenceFrameId Previous=default;
        try{
            for(int I=0;I<Count;I++){
                var Id=new ReferenceFrameId(ReadId(ref Data));
                var Parent=new ReferenceFrameId(ReadId(ref Data));
                if(!Id.IsValid||(I>0&&Id.Value.CompareTo(Previous.Value)<=0)
                    ||(Id==Root?Parent.IsValid:!Parent.IsValid)){return LogicalCheckpointStatus.InvalidData;}
                Previous=Id;
                var Position=ReadVector(ref Data);
                var Rotation=new LogicalQuaternion(ReadScalar(ref Data),ReadScalar(ref Data),ReadScalar(ref Data),ReadScalar(ref Data));
                var Pose=new FramePose(Position,Rotation,ReadVector(ref Data));
                if(!Pose.TryCanonicalize(out _)){return LogicalCheckpointStatus.InvalidData;}
                var Motion=new FrameMotion(ReadVector(ref Data),ReadVector(ref Data));
                var Acceleration=new FrameAcceleration(ReadVector(ref Data),ReadVector(ref Data));
                ReferenceFrameId?選んだ値2;
                if(Parent.IsValid){
                    選んだ値2=Parent;
                }else{
                    選んだ値2=null;
                }
                Candidate.Nodes.Add(Id,new(選んだ値2,Pose,Motion,Acceleration));
            }
        }catch(InvalidDataException){return LogicalCheckpointStatus.InvalidData;}catch(OverflowException){return LogicalCheckpointStatus.InvalidData;}
        if(!Candidate.Nodes.TryGetValue(Root,out var RootNode)||RootNode!=new ReferenceFrameSnapshot.FrameNode(null,FramePose.Identity)
            ||!Candidate.TryValidateTopology(Candidate.Nodes,out _)){return LogicalCheckpointStatus.InvalidData;}
        Candidate.Current=Candidate.CreateSnapshot(Tick);
        Graph=Candidate;
        return LogicalCheckpointStatus.Success;
    }
}
