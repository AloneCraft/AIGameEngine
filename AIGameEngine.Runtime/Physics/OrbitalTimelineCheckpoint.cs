using System.Buffers.Binary;
using CSharpGameEngine.Numerics;
using static CSharpGameEngine.Numerics.LogicalCheckpointCodec;

namespace CSharpGameEngine.Runtime.Physics;

public enum OrbitalCheckpointStatus : byte { Success,InvalidData,NumericProfileMismatch,InvalidOrbit }

public sealed partial class OrbitalTimeline {
    private static ReadOnlySpan<byte> CheckpointMagic=>"CGEORB01"u8;
    // ローカルHz、積分ティック幅、区間始点、直近の力積ティック、天体数。
    private const int ClockHeaderSize=28;
    private static int CheckpointBodySize=>sizeof(ulong)+16*LogicalScalar.SerializedSize;

    /// <summary>同じ数値プロファイルで現在の補間区間を再現するための軌道状態を書き出す。</summary>
    public byte[] CaptureCheckpoint(){
        int DataLength=checked(ClockHeaderSize+LogicalScalar.SerializedSize+this.BodyCount*CheckpointBodySize);
        byte[] Artifact=Allocate(CheckpointMagic,DataLength,out var Clock);
        BinaryPrimitives.WriteInt32LittleEndian(Clock,this.LocalTicksPerSecond);
        BinaryPrimitives.WriteInt32LittleEndian(Clock[4..],this.StepTicks);
        BinaryPrimitives.WriteUInt64LittleEndian(Clock[8..],this.StartTick);
        BinaryPrimitives.WriteUInt64LittleEndian(Clock[16..],this.LastImpulseTick);
        BinaryPrimitives.WriteInt32LittleEndian(Clock[24..],this.BodyCount);
        Span<byte> BodyData=Clock[ClockHeaderSize..];
        WriteScalar(ref BodyData,this.MetresPerUnit);
        for(int I=0;I<this.BodyCount;I++){
            var Body=this.Start.Bodies[I];
            BinaryPrimitives.WriteUInt64LittleEndian(BodyData,Body.Id);
            BodyData=BodyData[sizeof(ulong)..];
            WriteScalar(ref BodyData,Body.GravityParameter);
            WriteVector(ref BodyData,Body.Position.R,Body.Position.U,Body.Position.F);
            WriteVector(ref BodyData,Body.ScaledMomentum.Primary.R,Body.ScaledMomentum.Primary.U,Body.ScaledMomentum.Primary.F);
            WriteVector(ref BodyData,Body.ScaledMomentum.Residual.R,Body.ScaledMomentum.Residual.U,Body.ScaledMomentum.Residual.F);
            var Position=this.Start.Samples[I].Position;
            WriteVector(ref BodyData,Position.R,Position.U,Position.F);
            var Deferred=this.Deferred[I];
            WriteVector(ref BodyData,Deferred.R,Deferred.U,Deferred.F);
        }
        Seal(Artifact);
        return Artifact;
    }

    /// <summary>正規チェックポイントを読み、同じ区間を持つ独立した軌道を生成する。</summary>
    public static OrbitalCheckpointStatus RestoreCheckpoint(ReadOnlySpan<byte> Artifact,out OrbitalTimeline? Timeline){
        Timeline=null;
        var Status=Open(Artifact,CheckpointMagic,out var Clock);
        if(Status==LogicalCheckpointStatus.NumericProfileMismatch){return OrbitalCheckpointStatus.NumericProfileMismatch;}
        if(Status!=LogicalCheckpointStatus.Success||Clock.Length<ClockHeaderSize){return OrbitalCheckpointStatus.InvalidData;}
        int Rate=BinaryPrimitives.ReadInt32LittleEndian(Clock);
        int Step=BinaryPrimitives.ReadInt32LittleEndian(Clock[4..]);
        ulong StartTick=BinaryPrimitives.ReadUInt64LittleEndian(Clock[8..]);
        ulong ImpulseTick=BinaryPrimitives.ReadUInt64LittleEndian(Clock[16..]);
        int Count=BinaryPrimitives.ReadInt32LittleEndian(Clock[24..]);
        ReadOnlySpan<byte> BodyData=Clock[ClockHeaderSize..];
        if(Rate<=0||Step<=0||Count<=0||BodyData.Length!=LogicalScalar.SerializedSize+(long)Count*CheckpointBodySize
            ||(ImpulseTick>StartTick&&ImpulseTick-StartTick>(ulong)Step)){
            return OrbitalCheckpointStatus.InvalidData;
        }
        try{
            var Unit=ReadScalar(ref BodyData);
            if(Unit<=0){return OrbitalCheckpointStatus.InvalidOrbit;}
            var Seconds=LogicalScalar.FromRatio(Step,Rate);
            var Restored=new OrbitalTimeline(Count,StartTick,Rate,Step,Seconds,Unit){LastImpulseTick=ImpulseTick};
            for(int I=0;I<Count;I++){
                ulong Id=BinaryPrimitives.ReadUInt64LittleEndian(BodyData);
                BodyData=BodyData[sizeof(ulong)..];
                var GM=ReadScalar(ref BodyData);
                var Position=ReadVector(ref BodyData);
                var Primary=ReadVector(ref BodyData);
                var Residual=ReadVector(ref BodyData);
                Restored.Start.Bodies[I]=new(Id,GM,new(Position.R,Position.U,Position.F),
                    new(new(Primary.R,Primary.U,Primary.F),new(Residual.R,Residual.U,Residual.F)));
                Restored.Start.Samples[I]=new(ReadVector(ref BodyData),default,default);
                Restored.Deferred[I]=ReadVector(ref BodyData);
            }
            if(Restored.InitializeWindow(KeepPosition:true)!=OrbitalStepStatus.Success){return OrbitalCheckpointStatus.InvalidOrbit;}
            Timeline=Restored;
            return OrbitalCheckpointStatus.Success;
        }catch(InvalidDataException){return OrbitalCheckpointStatus.InvalidData;}
        catch(OverflowException){return OrbitalCheckpointStatus.InvalidOrbit;}
    }

}
