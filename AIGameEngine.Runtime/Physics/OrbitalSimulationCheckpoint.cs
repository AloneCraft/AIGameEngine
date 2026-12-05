using System.Buffers.Binary;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Numerics.World;
using static AIGameEngine.Numerics.LogicalCheckpointCodec;
using static AIGameEngine.Runtime.Physics.DeterministicPhysicsWorld;
using EcsWorld=AIGameEngine.Entities.World;
namespace AIGameEngine.Runtime.Physics;
public enum OrbitalSimulationRestoreStatus:byte{
    Success,InvalidData,NumericProfileMismatch,IncompatibleTiming,TargetAlreadyStarted,MissingCells,MissingReceiver,EcsRejected
}
public sealed partial class PhysicsDomainRegistry{
    private static ReadOnlySpan<byte>ContactPrecisionCheckpointMagic=>"CGEOPS07"u8;
    private static ReadOnlySpan<byte>AdaptiveCheckpointMagic=>"CGEOPS06"u8;
    private static ReadOnlySpan<byte>SimulationCheckpointMagic=>"CGEOPS05"u8;
    private static ReadOnlySpan<byte>SleepCheckpointMagic=>"CGEOPS04"u8;
    private static ReadOnlySpan<byte>CommandCheckpointMagic=>"CGEOPS03"u8;
    private static ReadOnlySpan<byte>RemainderCheckpointMagic=>"CGEOPS02"u8;
    private static ReadOnlySpan<byte>PreviousSimulationCheckpointMagic=>"CGEOPS01"u8;
    private const int SimulationHeaderSize=IdSize+6*sizeof(int);
    private const int BindingSize=3*IdSize+sizeof(int);
    private const int DomainSize=IdSize+sizeof(int);
    private static int RemainderSize=>2*IdSize+6*LogicalScalar.SerializedSize;
    private const int SleepStateSize=sizeof(ushort)+sizeof(byte);
    private static int DynamicsSize=>IdSize+9*LogicalScalar.SerializedSize;
    private const int CommandHeaderSize=2*sizeof(ulong)+sizeof(uint)+sizeof(byte);
    private static int CommandSize=>2*IdSize+CommandHeaderSize+10*LogicalScalar.SerializedSize;
    private const int ContactHeaderSize=IdSize+2*sizeof(ulong)+2;
    private static int ContactPatchSize=>sizeof(uint)+1+3*LogicalScalar.SerializedSize;
    private static int ContactPointSize=>1+10*LogicalScalar.SerializedSize;
    private readonly record struct CheckpointCommand(ReferenceFrameId Frame,PersistentEntityId Persistent,PhysicsCommand Value);
    /// <summary>完了した固定ティックの軌道、参照枠、永続ECS状態を同じ成果物に保存する。</summary>
    internal byte[]CaptureOrbitalCheckpoint(ref State State,string EventHash){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        var Update=this.OrbitalUpdate??throw new InvalidOperationException("No orbital timeline is configured.");
        var Frames=Update.Graph.Current;
        ulong Tick=Frames.Tick;
        if(Tick==ulong.MaxValue||State.ExecutionMode!=EngineExecutionMode.Runtime
            ||State.FixedTick!=Tick+1||State.FixedTickRate!=Update.Timeline.LocalTicksPerSecond){
            throw new InvalidOperationException("The checkpoint requires the same completed tick in the orbital frames and the ECS.");
        }
        if(!Frames.Contains(this.Frame)){
            throw new InvalidOperationException("The selected physics frame must exist in the checkpoint.");
        }
        var DomainSubsteps=this.FrameSubsteps
            .Where(Entry=>Frames.Contains(Entry.Key))
            .OrderBy(static Entry=>Entry.Key.Value).ToArray();
        var Graph=Update.Graph.CaptureCheckpoint();
        var Orbit=Update.Timeline.CaptureCheckpoint();
        var Ecs=State.World.CaptureSnapshot(Tick,EventHash);
        var BodyContinuations=this.CaptureBodyContinuations(ref State,Frames);
        var Dynamics=this.CaptureCheckpointDynamics(Frames);
        var Commands=this.CapturePendingCommands(ref State,Frames);
        var Contacts=this.CaptureCheckpointContacts(State.World,Frames);
        int ContactBytes=Contacts.Sum(static Pair=>ContactHeaderSize+
            Pair.Contact.Patches.Sum(static Patch=>ContactPatchSize+Patch.Points.Length*ContactPointSize));
        ReadOnlySpan<byte>Magic;
        if(Contacts.Any(static Pair=>Pair.Contact.RetainHighSpherePrecision)){
            Magic=ContactPrecisionCheckpointMagic;
        }else if(DomainSubsteps.Any(static Entry=>Entry.Value.IsAdaptive)){
            Magic=AdaptiveCheckpointMagic;
        }else{
            Magic=SimulationCheckpointMagic;
        }
        byte[]Artifact=Allocate(Magic,checked(SimulationHeaderSize+4*sizeof(int)+Graph.Length+Orbit.Length+Ecs.Length
            +Update.Bindings.Length*BindingSize+DomainSubsteps.Length*DomainSize
            +BodyContinuations.Length*(RemainderSize+SleepStateSize)+Commands.Count*CommandSize+Dynamics.Count*DynamicsSize+ContactBytes),out var Data);
        WriteId(ref Data,this.Frame.Value);
        BinaryPrimitives.WriteInt32LittleEndian(Data,this.Substeps);
        BinaryPrimitives.WriteInt32LittleEndian(Data[4..],Graph.Length);
        BinaryPrimitives.WriteInt32LittleEndian(Data[8..],Orbit.Length);
        BinaryPrimitives.WriteInt32LittleEndian(Data[12..],Ecs.Length);
        BinaryPrimitives.WriteInt32LittleEndian(Data[16..],Update.Bindings.Length);
        BinaryPrimitives.WriteInt32LittleEndian(Data[20..],DomainSubsteps.Length);
        BinaryPrimitives.WriteInt32LittleEndian(Data[24..],BodyContinuations.Length);
        BinaryPrimitives.WriteInt32LittleEndian(Data[28..],Commands.Count);
        BinaryPrimitives.WriteInt32LittleEndian(Data[32..],Dynamics.Count);
        BinaryPrimitives.WriteInt32LittleEndian(Data[36..],ContactBytes);
        Data=Data[40..];
        Graph.CopyTo(Data);
        Data=Data[Graph.Length..];
        Orbit.CopyTo(Data);
        Data=Data[Orbit.Length..];
        Ecs.CopyTo(Data);
        Data=Data[Ecs.Length..];
        foreach(var Binding in Update.Bindings.OrderBy(static Item=>Item.Orbit.BodyIndex)){
            var Persistent=State.World.GetPersistentEntityId(Binding.Receiver);
            if(!Persistent.IsValid||!State.World.IsEntityEnabled(Binding.Receiver)){
                throw new InvalidOperationException("A checkpoint receiver requires an enabled persistent ECS entity.");
            }
            WriteId(ref Data,Binding.ReceiverFrame.Value);
            WriteId(ref Data,Persistent.Value);
            WriteId(ref Data,Binding.Orbit.Frame.Value);
            BinaryPrimitives.WriteInt32LittleEndian(Data,Binding.Orbit.BodyIndex);
            Data=Data[sizeof(int)..];
        }
        foreach(var(Frame,Steps)in DomainSubsteps){
            WriteId(ref Data,Frame.Value);
            // Fixed entries retain their original encoding; adaptive entries pack the maximum above the minimum.
            int Encoded;
            if(Steps.IsAdaptive){
                Encoded=(Steps.Maximum<<8)|Steps.Minimum;
            }else{
                Encoded=Steps.Minimum;
            }
            BinaryPrimitives.WriteInt32LittleEndian(Data,Encoded);
            Data=Data[sizeof(int)..];
        }
        foreach(var Body in BodyContinuations){
            WriteId(ref Data,Body.Frame.Value);
            WriteId(ref Data,Body.Persistent.Value);
            var Value=Body.State.Impulse;
            WriteVector(ref Data,Value.Linear.R,Value.Linear.U,Value.Linear.F);
            WriteVector(ref Data,Value.Angular.R,Value.Angular.U,Value.Angular.F);
            BinaryPrimitives.WriteUInt16LittleEndian(Data,Body.State.SleepTicks);
            int 選んだ値;
            if(Body.State.IsSleeping){
                選んだ値=1;
            }else{
                選んだ値=0;
            }
            int 選んだ値2;
            if(Body.State.WakeRequested){
                選んだ値2=2;
            }else{
                選んだ値2=0;
            }
            Data[2]=(byte)(選んだ値|選んだ値2);
            Data=Data[SleepStateSize..];
        }
        foreach(var Item in Commands){
            WriteId(ref Data,Item.Frame.Value);
            WriteId(ref Data,Item.Persistent.Value);
            var Command=Item.Value;
            BinaryPrimitives.WriteUInt64LittleEndian(Data,Command.TargetTick);
            BinaryPrimitives.WriteUInt64LittleEndian(Data[8..],Command.SourceStableId);
            BinaryPrimitives.WriteUInt32LittleEndian(Data[16..],Command.Sequence);
            Data[20]=(byte)Command.Type;
            Data=Data[CommandHeaderSize..];
            WriteVector(ref Data,Command.Vector.R,Command.Vector.U,Command.Vector.F);
            WriteScalar(ref Data,Command.Rotation.R);
            WriteScalar(ref Data,Command.Rotation.U);
            WriteScalar(ref Data,Command.Rotation.F);
            WriteScalar(ref Data,Command.Rotation.W);
            WriteVector(ref Data,Command.Point.R,Command.Point.U,Command.Point.F);
        }
        foreach(var(Frame,Value)in Dynamics.OrderBy(static Entry=>Entry.Key.Value)){
            WriteId(ref Data,Frame.Value);
            WriteVector(ref Data,Value.AngularVelocity.R,Value.AngularVelocity.U,Value.AngularVelocity.F);
            WriteVector(ref Data,Value.Acceleration.Linear.R,Value.Acceleration.Linear.U,Value.Acceleration.Linear.F);
            WriteVector(ref Data,Value.Acceleration.Angular.R,Value.Acceleration.Angular.U,Value.Acceleration.Angular.F);
        }
        foreach(var Pair in Contacts){WriteCheckpointContact(ref Data,Pair);}
        Seal(Artifact);
        return Artifact;
    }
    private bool IsCheckpointDomain(PhysicsDomainRuntime Domain,ReferenceFrameSnapshot Frames)=>
        Frames.Contains(Domain.Frame)&&IsLive(Domain)
        &&(Domain.Frame==this.Frame||this.FrameSubsteps.ContainsKey(Domain.Frame));
    private CheckpointPair[]CaptureCheckpointContacts(EcsWorld World,ReferenceFrameSnapshot Frames){
        if(this.PendingContactContinuations.Length!=0){
            return this.PendingContactContinuations.Where(Pair=>Frames.Contains(Pair.Frame)).ToArray();
        }
        List<CheckpointPair>Pairs=[];
        List<CheckpointContact>Contacts=[];
        foreach(var(Frame,Domain)in this.Domains.OrderBy(static Entry=>Entry.Key.Value)){
            if(!this.IsCheckpointDomain(Domain,Frames)){continue;}
            Contacts.Clear();
            Domain.MutableWorld.CollectCheckpointContacts(Contacts,Entity=>Domain.IsManagedTerrain(Entity)
                ||(World.IsEntityEnabled(Entity)&&World.GetPersistentEntityId(Entity).IsValid
                    &&World.TryGetComponent(Entity,out Transform Pose)&&Pose.Frame==Frame));
            foreach(var Contact in Contacts){Pairs.Add(new(Frame,Contact));}
        }
        return Pairs.ToArray();
    }
    private static void WriteCheckpointContact(ref Span<byte>Data,in CheckpointPair Pair){
        WriteId(ref Data,Pair.Frame.Value);
        BinaryPrimitives.WriteUInt64LittleEndian(Data,Pair.Contact.First);
        BinaryPrimitives.WriteUInt64LittleEndian(Data[8..],Pair.Contact.Second);
        int 選んだ値2;
        if(Pair.Contact.IsTrigger){
            選んだ値2=1;
        }else{
            選んだ値2=0;
        }
        int 選んだ値;
        if(Pair.Contact.RetainHighSpherePrecision){
            選んだ値=2;
        }else{
            選んだ値=0;
        }
        Data[16]=(byte)(選んだ値2|選んだ値);
        Data[17]=(byte)Pair.Contact.Patches.Length;
        Data=Data[18..];
        foreach(var Patch in Pair.Contact.Patches){
            BinaryPrimitives.WriteUInt32LittleEndian(Data,Patch.Feature);
            Data[4]=(byte)Patch.Points.Length;
            Data=Data[5..];
            WriteVector(ref Data,Patch.Normal.R,Patch.Normal.U,Patch.Normal.F);
            foreach(var Point in Patch.Points){
                int 選んだ値3;
                if(Point.Reaching){
                    選んだ値3=1;
                }else{
                    選んだ値3=0;
                }
                int 選んだ値4;
                if(Point.Impacted){
                    選んだ値4=2;
                }else{
                    選んだ値4=0;
                }
                Data[0]=(byte)(選んだ値3|選んだ値4);
                Data=Data[1..];
                WriteVector(ref Data,Point.Position.R,Point.Position.U,Point.Position.F);
                WriteVector(ref Data,Point.Tangent.R,Point.Tangent.U,Point.Tangent.F);
                WriteScalar(ref Data,Point.Penetration);
                WriteScalar(ref Data,Point.NormalImpulse);
                WriteScalar(ref Data,Point.TangentImpulse);
                WriteScalar(ref Data,Point.Bounce);
            }
        }
    }
    private List<CheckpointCommand>CapturePendingCommands(ref State State,ReferenceFrameSnapshot Frames){
        List<CheckpointCommand>Commands=[];
        foreach(var(Frame,Domain)in this.Domains){
            foreach(var Command in Domain.Commands.Pending){
                AddCheckpointCommand(Commands,ref State,Frames,Frame,Command.Payload);
            }
        }
        if(this.PendingCheckpointCommands is{}Pending){
            foreach(var(Frame,Items)in Pending){
                foreach(var Command in Items){AddCheckpointCommand(Commands,ref State,Frames,Frame,Command);}
            }
        }
        // 同じ領域内の投入順は維持する。コマンドキューが実行順を決める。
        return Commands.OrderBy(static Command=>Command.Frame.Value).ToList();
    }
    private static void AddCheckpointCommand(List<CheckpointCommand>Commands,ref State State,
        ReferenceFrameSnapshot Frames,ReferenceFrameId Frame,in PhysicsCommand Command){
        bool Discarded=Command.TargetTick<=Frames.Tick||!State.World.IsAlive(Command.Entity);
        if(Discarded&&!Frames.Contains(Frame)){return;}
        PersistentEntityId Persistent;
        if(Discarded){
            Persistent=default;
        }else{
            Persistent=State.World.GetPersistentEntityId(Command.Entity);
        }
        if(!Discarded&&(!Persistent.IsValid||!Frames.Contains(Frame))){
            throw new InvalidOperationException("A pending checkpoint command requires a persistent target and an existing physics frame.");
        }
        // 無効な対象も投入位置を保持し、同じ実行キーに対する既存キューの並べ替えを再現する。
        Commands.Add(new(Frame,Persistent,Command));
    }
    private CheckpointBody[]CaptureBodyContinuations(ref State State,ReferenceFrameSnapshot Frames){
        if(this.PendingBodyContinuations.Length!=0){
            return this.PendingBodyContinuations.Where(Body=>Frames.Contains(Body.Frame)).ToArray();
        }
        List<CheckpointBody>Continuations=[];
        List<(Entity Entity,PhysicsBodyContinuation State)>Bodies=[];
        foreach(var(Frame,Domain)in this.Domains){
            if(!this.IsCheckpointDomain(Domain,Frames)){continue;}
            Bodies.Clear();
            Domain.MutableWorld.CollectBodyContinuations(Bodies);
            foreach(var Body in Bodies){
                var Persistent=State.World.GetPersistentEntityId(Body.Entity);
                if(Persistent.IsValid&&State.World.IsEntityEnabled(Body.Entity)
                    &&State.World.TryGetComponent(Body.Entity,out Transform Pose)&&Pose.Frame==Frame){
                    Continuations.Add(new(Frame,Persistent,Body.Entity,Body.State));
                }
            }
        }
        Continuations.Sort(static(Left,Right)=>Left.Persistent.Value.CompareTo(Right.Persistent.Value));
        return Continuations.ToArray();
    }
    private Dictionary<ReferenceFrameId,FrameDynamics>CaptureCheckpointDynamics(ReferenceFrameSnapshot Frames){
        Dictionary<ReferenceFrameId,FrameDynamics>Dynamics;
        if(this.PendingCheckpointDynamics is{}Pending){
            Dynamics=Pending.Where(Entry=>Frames.Contains(Entry.Key)).ToDictionary(static Entry=>Entry.Key,static Entry=>Entry.Value);
        }else{
            Dynamics=[];
        }
        foreach(var(Frame,Domain)in this.Domains){
            if(this.IsCheckpointDomain(Domain,Frames)
                &&Domain.MutableWorld.ConfiguredFrameDynamics is{}Value){Dynamics.Add(Frame,Value);}
        }
        return Dynamics;
    }
    internal OrbitalSimulationRestoreStatus RestoreOrbitalCheckpoint(ReadOnlySpan<byte>Artifact,ref State State,
        out ReferenceFrameGraph?Graph){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        Graph=null;
        if(this.OrbitalUpdate!=null||this.Domains.Count!=0||this.FrameSubsteps.Count!=0
            ||State.ExecutionMode!=EngineExecutionMode.Runtime){return OrbitalSimulationRestoreStatus.TargetAlreadyStarted;}
        bool IncludesContactPrecision=Artifact.StartsWith(ContactPrecisionCheckpointMagic);
        bool IncludesAdaptive=IncludesContactPrecision||Artifact.StartsWith(AdaptiveCheckpointMagic);
        bool IncludesContacts=IncludesAdaptive||Artifact.StartsWith(SimulationCheckpointMagic);
        bool IncludesSleep=IncludesContacts||Artifact.StartsWith(SleepCheckpointMagic);
        bool IncludesCommands=IncludesSleep||Artifact.StartsWith(CommandCheckpointMagic);
        bool IncludesRemainders=IncludesCommands||Artifact.StartsWith(RemainderCheckpointMagic);
        ReadOnlySpan<byte>選んだ値;
        if(IncludesContactPrecision){
            選んだ値=ContactPrecisionCheckpointMagic;
        }else if(IncludesAdaptive){
            選んだ値=AdaptiveCheckpointMagic;
        }else if(IncludesContacts){
            選んだ値=SimulationCheckpointMagic;
        }else if(IncludesSleep){
            選んだ値=SleepCheckpointMagic;
        }else if(IncludesCommands){
            選んだ値=CommandCheckpointMagic;
        }else if(IncludesRemainders){
            選んだ値=RemainderCheckpointMagic;
        }else{
            選んだ値=PreviousSimulationCheckpointMagic;
        }
        var Header=Open(Artifact,選んだ値,out var Data);
        if(Header==LogicalCheckpointStatus.NumericProfileMismatch){return OrbitalSimulationRestoreStatus.NumericProfileMismatch;}
        int AdditionalHeader;
        if(IncludesContacts){
            AdditionalHeader=4*sizeof(int);
        }else if(IncludesSleep){
            AdditionalHeader=3*sizeof(int);
        }else if(IncludesCommands){
            AdditionalHeader=2*sizeof(int);
        }else if(IncludesRemainders){
            AdditionalHeader=sizeof(int);
        }else{
            AdditionalHeader=0;
        }
        if(Header!=LogicalCheckpointStatus.Success||Data.Length<SimulationHeaderSize+AdditionalHeader){return OrbitalSimulationRestoreStatus.InvalidData;}
        var Active=new ReferenceFrameId(ReadId(ref Data));
        int Substeps=BinaryPrimitives.ReadInt32LittleEndian(Data);
        int GraphSize=BinaryPrimitives.ReadInt32LittleEndian(Data[4..]);
        int OrbitSize=BinaryPrimitives.ReadInt32LittleEndian(Data[8..]);
        int EcsSize=BinaryPrimitives.ReadInt32LittleEndian(Data[12..]);
        int BindingCount=BinaryPrimitives.ReadInt32LittleEndian(Data[16..]);
        int DomainCount=BinaryPrimitives.ReadInt32LittleEndian(Data[20..]);
        int RemainderCount;
        if(IncludesRemainders){
            RemainderCount=BinaryPrimitives.ReadInt32LittleEndian(Data[24..]);
        }else{
            RemainderCount=0;
        }
        int CommandCount;
        if(IncludesCommands){
            CommandCount=BinaryPrimitives.ReadInt32LittleEndian(Data[28..]);
        }else{
            CommandCount=0;
        }
        int DynamicsCount;
        if(IncludesSleep){
            DynamicsCount=BinaryPrimitives.ReadInt32LittleEndian(Data[32..]);
        }else{
            DynamicsCount=0;
        }
        int ContactBytes;
        if(IncludesContacts){
            ContactBytes=BinaryPrimitives.ReadInt32LittleEndian(Data[36..]);
        }else{
            ContactBytes=0;
        }
        Data=Data[(24+AdditionalHeader)..];
        int 選んだ値2;
        if(IncludesSleep){
            選んだ値2=SleepStateSize;
        }else{
            選んだ値2=0;
        }
        if(GraphSize<=0||OrbitSize<=0||EcsSize<=0||BindingCount<=0||DomainCount<0||RemainderCount<0||CommandCount<0||DynamicsCount<0||ContactBytes<0
            ||Data.Length!=(long)GraphSize+OrbitSize+EcsSize+(long)BindingCount*BindingSize+(long)DomainCount*DomainSize
                +(long)RemainderCount*(RemainderSize+選んだ値2)+(long)CommandCount*CommandSize
                +(long)DynamicsCount*DynamicsSize+ContactBytes){
            return OrbitalSimulationRestoreStatus.InvalidData;
        }
        if(Substeps!=this.Substeps){return OrbitalSimulationRestoreStatus.IncompatibleTiming;}
        var FrameStatus=ReferenceFrameGraph.RestoreCheckpoint(Data[..GraphSize],out var Frames);
        Data=Data[GraphSize..];
        var OrbitStatus=OrbitalTimeline.RestoreCheckpoint(Data[..OrbitSize],out var Timeline);
        Data=Data[OrbitSize..];
        if(FrameStatus!=LogicalCheckpointStatus.Success||OrbitStatus!=OrbitalCheckpointStatus.Success
            ||Frames is null||Timeline is null||Frames.Current.Tick==ulong.MaxValue||!Frames.Current.Contains(Active)){
            return OrbitalSimulationRestoreStatus.InvalidData;
        }
        if(State.FixedTickRate!=Timeline.LocalTicksPerSecond){return OrbitalSimulationRestoreStatus.IncompatibleTiming;}
        var Ecs=Data[..EcsSize];
        Data=Data[EcsSize..];
        if(!EcsSnapshotArtifactCodec.TryRead(Ecs,EcsWorld.SnapshotSchemaFingerprint,out var Document,out _)
            ||Document is null||Document.Tick!=Frames.Current.Tick){return OrbitalSimulationRestoreStatus.EcsRejected;}
        foreach(var Cell in Document.CapturedCells){
            if(!State.World.HasOwnedCell(Cell)){return OrbitalSimulationRestoreStatus.MissingCells;}
        }
        var Saved=Document.Entities.ToDictionary(static Entity=>Entity.Persistent);
        var Bindings=new OrbitalTerrainBinding[BindingCount];
        int PreviousIndex=-1;
        for(int I=0;I<BindingCount;I++){
            var ReceiverFrame=new ReferenceFrameId(ReadId(ref Data));
            var Persistent=new PersistentEntityId(ReadId(ref Data));
            var OrbitFrame=new ReferenceFrameId(ReadId(ref Data));
            int Index=BinaryPrimitives.ReadInt32LittleEndian(Data);
            Data=Data[sizeof(int)..];
            if(Index<=PreviousIndex){return OrbitalSimulationRestoreStatus.InvalidData;}
            PreviousIndex=Index;
            if(!Persistent.IsValid||!Saved.TryGetValue(Persistent,out var Receiver)||!Receiver.Enabled
                ||!State.World.TryResolve(Persistent,out var Entity)||!State.World.TryGetComponent(Entity,out RigidBody _)){
                return OrbitalSimulationRestoreStatus.MissingReceiver;
            }
            Bindings[I]=new(ReceiverFrame,Entity,new(OrbitFrame,Index));
        }
        var Domains=new Dictionary<ReferenceFrameId,SubstepRange>();
        var PreviousFrame=default(ReferenceFrameId);
        for(int I=0;I<DomainCount;I++){
            var Frame=new ReferenceFrameId(ReadId(ref Data));
            int Steps=BinaryPrimitives.ReadInt32LittleEndian(Data);
            Data=Data[sizeof(int)..];
            SubstepRange Range;
            if(IncludesAdaptive&&Steps>64){
                Range=new SubstepRange(Steps&255,Steps>>8);
            }else{
                Range=new SubstepRange(Steps,Steps);
            }
            if(!Frames.Current.Contains(Frame)||(I>0&&Frame.Value.CompareTo(PreviousFrame.Value)<=0)
                ||Range.Maximum>64||Range.Minimum>Range.Maximum
                ||(Steps>64&&Range.Minimum==Range.Maximum)
                ||!System.Numerics.BitOperations.IsPow2(Range.Minimum)
                ||!System.Numerics.BitOperations.IsPow2(Range.Maximum)){return OrbitalSimulationRestoreStatus.InvalidData;}
            Domains.Add(Frame,Range);
            PreviousFrame=Frame;
        }
        var BodyContinuations=new CheckpointBody[RemainderCount];
        PersistentEntityId PreviousPersistent=default;
        for(int I=0;I<RemainderCount;I++){
            var Frame=new ReferenceFrameId(ReadId(ref Data));
            var Persistent=new PersistentEntityId(ReadId(ref Data));
            if(!Persistent.IsValid||(I>0&&Persistent.Value.CompareTo(PreviousPersistent.Value)<=0)
                ||(Frame!=Active&&!Domains.ContainsKey(Frame))||!Saved.TryGetValue(Persistent,out var SavedBody)||!SavedBody.Enabled
                ||!State.World.TryResolve(Persistent,out var Entity)||!State.World.TryGetComponent(Entity,out RigidBody _)){
                return OrbitalSimulationRestoreStatus.InvalidData;
            }
            TerrainReactionImpulse Impulse;
            try{Impulse=new(ReadVector(ref Data),ReadVector(ref Data));}catch(InvalidDataException){return OrbitalSimulationRestoreStatus.InvalidData;}
            ushort SleepTicks=0;
            byte Flags=0;
            if(IncludesSleep){
                SleepTicks=BinaryPrimitives.ReadUInt16LittleEndian(Data);
                Flags=Data[2];
                Data=Data[SleepStateSize..];
                if(Flags>3||SleepTicks>60){return OrbitalSimulationRestoreStatus.InvalidData;}
            }
            var Continuation=new PhysicsBodyContinuation(Impulse,SleepTicks,(Flags&1)!=0,(Flags&2)!=0);
            if(Continuation==default){return OrbitalSimulationRestoreStatus.InvalidData;}
            BodyContinuations[I]=new(Frame,Persistent,Entity,Continuation);
            PreviousPersistent=Persistent;
        }
        if(!TryReadCheckpointCommands(Data,CommandCount,Frames.Current,Saved,ref State,out var Commands)){
            return OrbitalSimulationRestoreStatus.InvalidData;
        }
        Data=Data[(CommandCount*CommandSize)..];
        if(!TryReadCheckpointDynamics(Data,DynamicsCount,Active,Domains,out var Dynamics)){
            return OrbitalSimulationRestoreStatus.InvalidData;
        }
        if(!TryReadCheckpointContacts(Data[(DynamicsCount*DynamicsSize)..],Active,Domains,IncludesContactPrecision,out var Contacts)){
            return OrbitalSimulationRestoreStatus.InvalidData;
        }
        OrbitalFixedUpdate Update;
        try{Update=new(Frames,Timeline,Bindings);}catch(ArgumentException){return OrbitalSimulationRestoreStatus.InvalidData;}
        var Result=State.World.RestoreSnapshot(Ecs);
        if(!Result.Succeeded){return OrbitalSimulationRestoreStatus.EcsRejected;}
        foreach(var(Frame,Steps)in Domains){this.FrameSubsteps.Add(Frame,Steps);}
        this.Frame=Active;
        this.OrbitalUpdate=Update;
        this.PendingBodyContinuations=BodyContinuations;
        this.PendingContactContinuations=Contacts;
        this.PendingCheckpointCommands=Commands;
        this.PendingCheckpointDynamics=Dynamics;
        State.SetSimulationTiming(Frames.Current.Tick+1,Timeline.LocalTicksPerSecond,SystemPhase.FixedSimulation);
        State.ResumeSimulation();
        State.Enabled=true;
        State.InterpolationAlpha=0;
        Graph=Frames;
        return OrbitalSimulationRestoreStatus.Success;
    }
    private static bool TryReadCheckpointContacts(ReadOnlySpan<byte>Data,ReferenceFrameId Active,
        IReadOnlyDictionary<ReferenceFrameId,SubstepRange>Domains,bool IncludesContactPrecision,out CheckpointPair[]Contacts){
        Contacts=[];
        List<CheckpointPair>Parsed=[];
        (AIGameEngine.Contracts.StableId Frame,ulong First,ulong Second)Previous=default;
        try{
            while(!Data.IsEmpty){
                if(Data.Length<ContactHeaderSize){return false;}
                var Frame=new ReferenceFrameId(ReadId(ref Data));
                ulong First=BinaryPrimitives.ReadUInt64LittleEndian(Data);
                ulong Second=BinaryPrimitives.ReadUInt64LittleEndian(Data[8..]);
                byte PairFlags=Data[16],PatchCount=Data[17];
                Data=Data[18..];
                var Key=(Frame.Value,First,Second);
                int 選んだ値;
                if(IncludesContactPrecision){
                    選んだ値=3;
                }else{
                    選んだ値=1;
                }
                if((Frame!=Active&&!Domains.ContainsKey(Frame))||First==0||First>=Second||PairFlags>選んだ値
                    ||PatchCount is 0 or>PhysicsNarrowPhase.MaximumContactPatches
                    ||(Parsed.Count!=0&&Key.CompareTo(Previous)<=0)){return false;}
                var Patches=new CheckpointPatch[PatchCount];
                for(int Index=0;Index<Patches.Length;Index++){
                    if(Data.Length<ContactPatchSize){return false;}
                    uint Feature=BinaryPrimitives.ReadUInt32LittleEndian(Data);
                    int PointCount=Data[4];
                    Data=Data[5..];
                    var Normal=ReadVector(ref Data);
                    if(PointCount is<1 or>4||Data.Length<PointCount*ContactPointSize){return false;}
                    var Points=new CachedPoint[PointCount];
                    for(int PointIndex=0;PointIndex<Points.Length;PointIndex++){
                        byte Flags=Data[0];
                        if(Flags>3){return false;}
                        Data=Data[1..];
                        Points[PointIndex]=new(){
                            Normal=new(Normal.R,Normal.U,Normal.F),
                            Position=ReadCheckpointVector(ref Data),Tangent=ReadCheckpointVector(ref Data),
                            Penetration=ReadScalar(ref Data),NormalImpulse=ReadScalar(ref Data),
                            TangentImpulse=ReadScalar(ref Data),Bounce=ReadScalar(ref Data),
                            Reaching=(Flags&1)!=0,Impacted=(Flags&2)!=0,
                        };
                        if(Points[PointIndex].NormalImpulse<LogicalScalar.Zero){return false;}
                    }
                    Patches[Index]=new(Feature,new(Normal.R,Normal.U,Normal.F),Points);
                }
                Parsed.Add(new(Frame,new(First,Second,(PairFlags&1)!=0,Patches,(PairFlags&2)!=0)));
                Previous=Key;
            }
        }catch(InvalidDataException){return false;}
        Contacts=Parsed.ToArray();
        return true;
    }
    private static Logical.Vector3 ReadCheckpointVector(ref ReadOnlySpan<byte>Data){
        var(R,U,F)=ReadVector(ref Data);
        return new(R,U,F);
    }
    private static bool TryReadCheckpointDynamics(ReadOnlySpan<byte>Data,int Count,ReferenceFrameId Active,
        IReadOnlyDictionary<ReferenceFrameId,SubstepRange>Domains,out Dictionary<ReferenceFrameId,FrameDynamics>?Dynamics){
        Dynamics=null;
        if(Count==0){return true;}
        Dictionary<ReferenceFrameId,FrameDynamics>Parsed=[];
        ReferenceFrameId Previous=default;
        try{
            for(int I=0;I<Count;I++){
                var Frame=new ReferenceFrameId(ReadId(ref Data));
                if((Frame!=Active&&!Domains.ContainsKey(Frame))||(I>0&&Frame.Value.CompareTo(Previous.Value)<=0)){return false;}
                Parsed.Add(Frame,new(ReadVector(ref Data),new(ReadVector(ref Data),ReadVector(ref Data))));
                Previous=Frame;
            }
        }catch(InvalidDataException){return false;}
        Dynamics=Parsed;
        return true;
    }
    private static bool TryReadCheckpointCommands(ReadOnlySpan<byte>Data,int Count,ReferenceFrameSnapshot Frames,
        IReadOnlyDictionary<PersistentEntityId,EcsSnapshotEntityData>Saved,ref State State,
        out Dictionary<ReferenceFrameId,List<PhysicsCommand>>?Commands){
        Commands=null;
        if(Count==0){return true;}
        Dictionary<ReferenceFrameId,List<PhysicsCommand>>Parsed=[];
        ReferenceFrameId Previous=default;
        try{
            for(int I=0;I<Count;I++){
                var Frame=new ReferenceFrameId(ReadId(ref Data));
                var Persistent=new PersistentEntityId(ReadId(ref Data));
                var Tick=BinaryPrimitives.ReadUInt64LittleEndian(Data);
                var Source=BinaryPrimitives.ReadUInt64LittleEndian(Data[8..]);
                var Sequence=BinaryPrimitives.ReadUInt32LittleEndian(Data[16..]);
                var Type=(PhysicsCommandType)Data[20];
                Data=Data[CommandHeaderSize..];
                if((I>0&&Frame.Value.CompareTo(Previous.Value)<0)||!Frames.Contains(Frame)||!Enum.IsDefined(Type)){
                    return false;
                }
                Entity Entity=default;
                if(Persistent.IsValid&&(Tick<=Frames.Tick||!Saved.ContainsKey(Persistent)||!State.World.TryResolve(Persistent,out Entity))){
                    return false;
                }
                var Vector=ReadVector(ref Data);
                var Rotation=new LogicalQuaternion(ReadScalar(ref Data),ReadScalar(ref Data),ReadScalar(ref Data),ReadScalar(ref Data));
                var Point=ReadVector(ref Data);
                if(I==0||Frame!=Previous){Parsed.Add(Frame,[]);}
                Parsed[Frame].Add(new(Tick,Source,Sequence,Type,Entity,Vector,Rotation,Point));
                Previous=Frame;
            }
        }catch(InvalidDataException){return false;}
        Commands=Parsed;
        return true;
    }
}
