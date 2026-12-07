using System.Text.Json;
using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Runtime.Windows;
using AIGameEngine.Engine.Rendering.View;
using AIGameEngine.Numerics.World;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class PlaytestPhysicsReport{
    [Fact,Trait("Category","Unit")]public void OrbitalReportUsesAnIntegratedEndpointAtOrBeforeThePublishedTick(){
        var Root=ReferenceFrameId.Root;
        var Frame=ReferenceFrameId.Parse("00000000-0000-5000-8000-00000000006a");
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Frame,Root,FramePose.Identity);
        Assert.True(Graph.TryInitialize(out _,out var Error),Error.Message);
        using var Domains=new Runtime.Physics.PhysicsDomainRegistry(Id=>Graph.Current.Contains(Id));
        Assert.Null(Domains.ReadOrbitalConservation());
        Assert.False(Report(null,Root).TryGetProperty("orbitalConservation",out _));
        Physics<LogicalScalar>.OrbitalBody[]Bodies=[new(1,2,new(3,0,0),new(new(0,4,0),default))];
        Assert.Equal(OrbitalStepStatus.Success,Runtime.Physics.OrbitalTimeline.Create(Bodies,0,60,8,1000,out var Timeline));
        Domains.ConfigureOrbitalTimeline(Graph,Timeline!,[new(Frame,new(1,1),new(Frame,0))]);
        var Samples=new OrbitalFrameSample[1];
        foreach(ulong Tick in new ulong[]{1,8}){
            Assert.Equal(OrbitalStepStatus.Success,Timeline!.Enqueue(Graph,Root,Tick,[new(Frame,0)],Samples));
            Assert.True(Graph.TryCommit(Tick,out _,out Error),Error.Message);
            var Orbit=Report(null,Root,Orbit:Domains.ReadOrbitalConservation()).GetProperty("orbitalConservation");
            Assert.Equal("Success",Orbit.GetProperty("status").GetString());
            Assert.Equal(Root.ToString(),Orbit.GetProperty("inertialFrameId").GetString());
            Assert.Equal(Tick,Orbit.GetProperty("publishedTick").GetUInt64());
            ulong 選んだ値;
            if(Tick==1){
                選んだ値=0UL;
            }else{
                選んだ値=Tick;
            }
            Assert.Equal(選んだ値,Orbit.GetProperty("integratedTick").GetUInt64());
            Assert.Equal("1000",Orbit.GetProperty("metresPerLengthUnit").GetString());
            Assert.Equal("4",Orbit.GetProperty("linearMomentum").GetProperty("U").GetString());
            Assert.Equal("0",Orbit.GetProperty("linearMomentumResidual").GetProperty("U").GetString());
            Assert.Equal("12",Orbit.GetProperty("angularMomentum").GetProperty("F").GetString());
            Assert.Equal("4",Orbit.GetProperty("totalEnergy").GetString());
        }
        Assert.Equal(0UL,Timeline!.StartTick);
        Assert.Equal(8UL,Timeline.EndTick);
    }
    [Fact,Trait("Category","Unit")]public void ContactProjectionUsesImageAxesAndRejectsPointsOutsideTheView(){
        var Camera=RenderCamera.CreateFirstPerson(Vector3.Zero);
        var View=RenderViewPolicy.FromCamera(Camera,16f/9f);
        Assert.Equal(new Vector2(.5f,.5f),Runtime.Windows.PlaytestPhysicsReport.ProjectContact(new(0,0,4),View));
        var RightAndUp=Runtime.Windows.PlaytestPhysicsReport.ProjectContact(new(.5f,.5f,4f),View);
        Assert.NotNull(RightAndUp);
        Assert.True(RightAndUp.Value.X>.5f&&RightAndUp.Value.Y<.5f);
        var Ndc=new Vector4(RightAndUp.Value.X*2f-1f,1f-RightAndUp.Value.Y*2f,1f,1f);
        var Reconstructed=Vector4.Transform(Ndc,View.InverseViewProjection);
        Assert.True(Reconstructed.W>0f&&Reconstructed.X/Reconstructed.W>0f&&Reconstructed.Y/Reconstructed.W>0f);
        Assert.Null(Runtime.Windows.PlaytestPhysicsReport.ProjectContact(new(0,0,-4),View));
        Assert.Null(Runtime.Windows.PlaytestPhysicsReport.ProjectContact(new(20,0,4),View));
        Assert.Null(Runtime.Windows.PlaytestPhysicsReport.ProjectContact(new(0,0,Camera.FarZ*2),View));
    }
    [Fact,Trait("Category","Unit")]public void UnavailableAndEmptyDomainsAreDistinguishable(){
        var Unavailable=Report(null,ReferenceFrameId.Root);
        Assert.False(Unavailable.GetProperty("domainAvailable").GetBoolean());
        Assert.False(Unavailable.TryGetProperty("contactSamples",out _));
        var Empty=Report(new Runtime.Physics.DeterministicPhysicsWorld(),ReferenceFrameId.Root);
        Assert.True(Empty.GetProperty("domainAvailable").GetBoolean());
        Assert.Equal(0,Empty.GetProperty("bodyCount").GetInt32());
        Assert.Empty(Empty.GetProperty("contactSamples").EnumerateArray());
        Assert.False(Empty.GetProperty("contactSamplesTruncated").GetBoolean());
    }
    [Fact,Trait("Category","Unit")]public void TimingSeparatesTheAdaptiveRangeFromTheCompletedLogicalStep(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Body=PhysicsBodyDescription.CreateStaticBox(new(1,1),default,new(1,1,1))with{
            RigidBody=new RigidBody{GravityFactor=LogicalScalar.Zero},
            Velocity=new PhysicsVelocity{Linear=new(100,0,0)},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Body));
        Assert.Equal(4,World.StepAdaptive(7,59,1,8));
        var Precision=Report(World,ReferenceFrameId.Root,1,8);
        Assert.Equal(4,Precision.GetProperty("substeps").GetInt32());
        var Timing=Precision.GetProperty("substepTiming");
        Assert.Equal("adaptive",Timing.GetProperty("mode").GetString());
        Assert.Equal(1,Timing.GetProperty("minimum").GetInt32());
        Assert.Equal(8,Timing.GetProperty("maximum").GetInt32());
        var Last=Timing.GetProperty("lastCompleted");
        Assert.Equal(7UL,Last.GetProperty("tick").GetUInt64());
        Assert.Equal(59,Last.GetProperty("tickRateHz").GetInt32());
        Assert.Equal(4,Last.GetProperty("count").GetInt32());
        var Tick=LogicalScalar.FromRatio(1,59);
        var Step=Tick*LogicalScalar.FromRatio(1,4);
        Assert.Equal(Step.ToStringInvariant(),Last.GetProperty("substepSeconds").GetString());
        Assert.Equal((Tick-Step-Step-Step).ToStringInvariant(),Last.GetProperty("lastSubstepSeconds").GetString());
        var Solver=Precision.GetProperty("localContactSolver");
        Assert.Equal("serial",Solver.GetProperty("dispatch").GetString());
        Assert.Equal(0,Solver.GetProperty("constraints").GetInt32());
        Assert.Equal(JsonValueKind.Null,Solver.GetProperty("islands").ValueKind);
    }
    [Fact,Trait("Category","Unit")]public void CachePlaybackDoesNotPassOffAStaleLiveStepAsTheCurrentTiming(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        World.Step(1,60,2);
        Assert.True(World.TryApplyCacheFrame(new PhysicsCacheFrame(2,[],[]),out var Error),Error);
        var Precision=Report(World,ReferenceFrameId.Root);
        Assert.Equal(2,Precision.GetProperty("substeps").GetInt32());
        var Timing=Precision.GetProperty("substepTiming");
        Assert.Equal("fixed",Timing.GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Null,Timing.GetProperty("lastCompleted").ValueKind);
    }
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void ResettingTheWorldClearsTimingUntilAnotherStepCompletes(bool RemoveBodies){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        World.Step(1,60,2);
        if(RemoveBodies){World.Clear();}else{World.Reset(0);}
        Assert.Equal(JsonValueKind.Null,Report(World,ReferenceFrameId.Root)
            .GetProperty("substepTiming").GetProperty("lastCompleted").ValueKind);
        World.Step(1,60,2);
        Assert.Equal(1UL,Report(World,ReferenceFrameId.Root)
            .GetProperty("substepTiming").GetProperty("lastCompleted").GetProperty("tick").GetUInt64());
    }
    [Fact,Trait("Category","Unit")]public void SamplesPreserveFrameLocalPositionsAndExposeConversionLoss(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Base=LogicalScalar.FromInt64(65536)+LogicalScalar.FromRatio(1,1024);
        var Half=LogicalScalar.FromRatio(1,2);
        var Extents=new Logical.Vector3(Half,Half,Half);
        for(int Pair=0;Pair<9;Pair++){
            var X=Base+LogicalScalar.FromInt64(10*Pair);
            var First=PhysicsBodyDescription.CreateStaticBox(new(1+Pair*2,1),new(X,0,0),Extents);
            var Second=PhysicsBodyDescription.CreateStaticBox(new(2+Pair*2,1),new(X,Half,0),Extents)with{
                RigidBody=new RigidBody{GravityFactor=LogicalScalar.Zero}
            };
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(First));
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Second));
        }
        World.Step(1);
        var Frame=ReferenceFrameId.Parse("25559065-208a-4258-9614-0ea9741e7c5f");
        var Precision=Report(World,Frame);
        Assert.Equal(Frame.ToString(),Precision.GetProperty("referenceFrameId").GetString());
        Assert.Equal(LogicalNumeric.ProfileId,Precision.GetProperty("storageProfile").GetString());
        Assert.Equal(LogicalNumeric.PrecisionStep.ToStringInvariant(),Precision.GetProperty("storageStepAtOneMetre").GetString());
        Assert.Equal("notRecorded",Precision.GetProperty("contactKernelSelection").GetString());
        var Body=Precision.GetProperty("bodySample");
        Assert.Equal(Base.ToStringInvariant(),Body.GetProperty("positionMetres").GetProperty("R").GetString());
        Assert.Equal("0.0009765625",Body.GetProperty("positionMinusFloat32Metres").GetProperty("R").GetString());
        Assert.True(Precision.GetProperty("contactSamplesTruncated").GetBoolean());
        var Reported=Precision.GetProperty("contactSamples").EnumerateArray().ToArray();
        Assert.Equal(8,Reported.Length);
        Assert.All(Reported,Contact=>Assert.Equal("Unrecorded",Contact.GetProperty("arithmetic").GetString()));
        List<PhysicsContactManifold>Actual=[];
        World.CollectContactManifolds(Actual);
        var Point=Actual[0].Points[0];
        var ReportedPoint=Reported[0].GetProperty("points")[0];
        Assert.Equal(Point.Position.R.ToStringInvariant(),ReportedPoint.GetProperty("positionMetres").GetProperty("R").GetString());
        Assert.Equal(Point.Penetration.ToStringInvariant(),ReportedPoint.GetProperty("penetrationMetres").GetString());
    }
    [Theory,Trait("Category","Unit")][InlineData(0)][InlineData(1)][InlineData(2)]public void ReportIdentifiesTheKernelAndReasonForTheAcceptedSphereContact(int Scenario){
        var UsesLocalQ64=LogicalScalar.TotalBits==192&&LogicalScalar.FractionalBits==96;
        if(Scenario==2&&!UsesLocalQ64){return;}
        string Expected;
        if(Scenario==1){
            Expected="WideFixed";
        }else if(UsesLocalQ64){
            string 選んだ値3;
            if(Scenario==2){
                選んだ値3="Storage";
            }else{
                選んだ値3="LocalQ64_64";
            }
            Expected=選んだ値3;
        }else{
            Expected="Storage";
        }
        string 選んだ値;
        if(UsesLocalQ64){
            選んだ値="ExactLocalGeometry";
        }else{
            選んだ値="StorageProfile";
        }
        string 選んだ値2;
        if(UsesLocalQ64){
            選んだ値2="LocalGeometryNotExact";
        }else{
            選んだ値2="StorageNeedsWiderArithmetic";
        }
        var Reason=Scenario switch{
            0=>選んだ値,
            1=>選んだ値2,
            _=>"LocalResultUncertain",
        };
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        Assert.True(ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.One,out var Quantum));
        LogicalScalar Distance=Scenario switch{0=>3,1=>4-Quantum,_=>4-Quantum*4294967296L};
        var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=2};
        var First=new PhysicsBodyDescription(new(1,1),1,Sphere,null,default,LogicalQuaternion.Identity,default);
        var Second=new PhysicsBodyDescription(new(2,1),2,Sphere,new RigidBody{GravityFactor=LogicalScalar.Zero},
            new(Distance,0,0),LogicalQuaternion.Identity,default);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(First));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Second));
        World.Step(1);
        var Precision=Report(World,ReferenceFrameId.Root);
        Assert.Equal("perContact",Precision.GetProperty("contactKernelSelection").GetString());
        var Contact=Assert.Single(Precision.GetProperty("contactSamples").EnumerateArray());
        Assert.Equal(Expected,Contact.GetProperty("arithmetic").GetString());
        Assert.Equal(Reason,Contact.GetProperty("precisionReason").GetString());
        if(UsesLocalQ64&&Scenario!=0){
            World.Step(2);
            var Continued=Assert.Single(Report(World,ReferenceFrameId.Root).GetProperty("contactSamples").EnumerateArray());
            Assert.Equal("RetainedHighPrecision",Continued.GetProperty("precisionReason").GetString());
        }
    }
    [Fact,Trait("Category","Unit")]public void PrecisionHistoryRecordsNewAndRestoredLocalPrecisionWithBoundedRetention(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        Assert.False(Report(World,ReferenceFrameId.Root).TryGetProperty("spherePrecisionTransitions",out _));
        World.EnableSpherePrecisionCapture();
        if(!ProfileScalarMath.UsesQ96_96){
            Assert.Equal(0,Report(World,ReferenceFrameId.Root).GetProperty("spherePrecisionTransitions").GetArrayLength());
            return;
        }
        var Tiny=LogicalScalar.One/LogicalScalar.FromInt64(1L<<40)/LogicalScalar.FromInt64(1L<<40);
        var Trigger=new Collider{Shape=ColliderShape.Sphere,Radius=1,IsTrigger=true};
        var Motion=new RigidBody{GravityFactor=0,AllowSleep=false};
        for(int Pair=0;Pair<9;Pair++){
            var First=new Entity(1+Pair*2,1);
            var Second=new Entity(2+Pair*2,1);
            LogicalScalar Origin=10*Pair;
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(First,(ulong)First.Id,Trigger,null,
                new(Origin,0,0),LogicalQuaternion.Identity,default)));
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Second,(ulong)Second.Id,Trigger,Motion,
                new(Origin+1+Tiny,0,0),LogicalQuaternion.Identity,default)));
            World.Commands.SetVelocity(2,1,(uint)Pair,Second,new(-Tiny*64,0,0),default);
            World.Commands.SetVelocity(3,1,(uint)Pair,Second,default,default);
        }
        for(ulong Tick=1;Tick<=18;Tick++){World.Step(Tick,64);}
        var Precision=Report(World,ReferenceFrameId.Root);
        Assert.True(Precision.GetProperty("spherePrecisionTransitionsTruncated").GetBoolean());
        var Transitions=Precision.GetProperty("spherePrecisionTransitions").EnumerateArray().ToArray();
        Assert.Equal(16,Transitions.Length);
        Assert.All(Transitions[..7],Transition=>{
            Assert.Equal(1UL,Transition.GetProperty("tick").GetUInt64());
            Assert.Equal("Q64_64",Transition.GetProperty("from").GetString());
            Assert.Equal("Q96_96",Transition.GetProperty("to").GetString());
            Assert.Equal("LocalGeometryNotExact",Transition.GetProperty("reason").GetString());
        });
        Assert.All(Transitions[7..],Transition=>{
            Assert.InRange(Transition.GetProperty("tick").GetUInt64(),2UL,17UL);
            Assert.Equal("Q96_96",Transition.GetProperty("from").GetString());
            Assert.Equal("Q64_64",Transition.GetProperty("to").GetString());
            Assert.Equal("ReturnedToLocalPrecision",Transition.GetProperty("reason").GetString());
        });
        Assert.Equal(9,Transitions[7..].Select(Transition=>Transition.GetProperty("pairId").GetString()).Distinct().Count());
        Assert.True(Transitions[7..].Select(Transition=>Transition.GetProperty("tick").GetUInt64()).Distinct().Count()>=4);
        World.Reset(0);
        Precision=Report(World,ReferenceFrameId.Root);
        Assert.False(Precision.GetProperty("spherePrecisionTransitionsTruncated").GetBoolean());
        Assert.Equal(0,Precision.GetProperty("spherePrecisionTransitions").GetArrayLength());
    }
    [Fact,Trait("Category","Unit")]public void ConstraintIslandsJoinDynamicBodiesThroughContactsAndKeepSharedStaticGroundSeparate(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Floor=PhysicsBodyDescription.CreateStaticBox(new(1,1),new(0,-1,0),new(10,1,10));
        var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,2)};
        var Motion=new RigidBody{GravityFactor=0,AllowSleep=false};
        var Lower=new PhysicsBodyDescription(new(2,1),30,Sphere,Motion,
            new(0,LogicalScalar.FromRatio(45,100),0),LogicalQuaternion.Identity,default);
        var Upper=new PhysicsBodyDescription(new(3,1),20,Sphere,Motion,
            new(0,LogicalScalar.FromRatio(135,100),0),LogicalQuaternion.Identity,default);
        var Separate=new PhysicsBodyDescription(new(4,1),40,Sphere,Motion,
            new(5,LogicalScalar.FromRatio(45,100),0),LogicalQuaternion.Identity,default);
        foreach(var Body in new[]{Floor,Lower,Upper,Separate}){
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Body));
        }
        World.Step(1);
        var StateHash=World.ComputeStateHash();
        var Contacts=Report(World,ReferenceFrameId.Root).GetProperty("contactSamples").EnumerateArray().ToArray();
        Assert.Equal(StateHash,World.ComputeStateHash());
        Assert.Equal(3,Contacts.Length);
        Assert.Equal("20",Find(1,2).GetProperty("constraintIslandId").GetString());
        Assert.Equal("20",Find(2,3).GetProperty("constraintIslandId").GetString());
        Assert.Equal("40",Find(1,4).GetProperty("constraintIslandId").GetString());
        JsonElement Find(int First,int Second)=>Assert.Single(Contacts,Contact=>
            (Contact.GetProperty("firstEntityId").GetInt32(),Contact.GetProperty("secondEntityId").GetInt32())is var Pair
            &&(Pair==(First,Second)||Pair==(Second,First)));
    }
    [Fact,Trait("Category","Unit")]public void CrossFrameImpactsKeepTheirOwnAxesAndDistinguishUnknownDepthFromZero(){
        var Root=ReferenceFrameId.Root;
        var Other=ReferenceFrameId.Parse("25559065-208a-4258-9614-0ea9741e7c5f");
        var Pair=new PhysicsContactCandidatePair(new(new(1,1),10),new(new(2,1),20));
        var Contact=new PhysicsCrossFrameContact(Pair,new(20,0,0),new(-1,0,0),-Logical.Vector3.UnitR,0,uint.MaxValue,false);
        var Sample=new CrossFrameSphereImpactSample(3,LogicalScalar.FromRatio(1,512),Other,Root,Contact,0,1024);
        var Impacts=Enumerable.Repeat(Sample,Runtime.Physics.PhysicsDomainRegistry.MaximumCrossFrameImpactSamples+1).ToArray();
        Impacts[1]=Sample with{Penetration=null};
        var Precision=Report(null,Root,Impacts:Impacts);
        Assert.True(Precision.GetProperty("crossFrameSphereImpactsTruncated").GetBoolean());
        var Values=Precision.GetProperty("crossFrameSphereImpacts");
        Assert.Equal(8,Values.GetArrayLength());
        Assert.Equal(Other.ToString(),Values[0].GetProperty("firstFrameId").GetString());
        Assert.Equal(Root.ToString(),Values[0].GetProperty("secondFrameId").GetString());
        Assert.Equal("20",Values[0].GetProperty("firstBodyOriginMetres").GetProperty("R").GetString());
        Assert.Equal("-1",Values[0].GetProperty("offsetMetres").GetProperty("R").GetString());
        Assert.Equal("-1",Values[0].GetProperty("normal").GetProperty("R").GetString());
        Assert.Equal("1024",Values[0].GetProperty("normalImpulseNewtonSeconds").GetString());
        Assert.Equal("0",Values[0].GetProperty("penetrationMetres").GetString());
        Assert.Equal(JsonValueKind.Null,Values[1].GetProperty("penetrationMetres").ValueKind);
    }
    [Fact,Trait("Category","Unit")]public void ReportSeparatesCrossFrameConstraintsFromCoupledLocalConstraints(){
        var Root=ReferenceFrameId.Root;
        Assert.False(Report(null,Root).TryGetProperty("crossFrameContactSolver",out _));
        var Precision=Report(null,Root,CrossSolve:new(21,new(4,2,3),7));
        var Solver=Precision.GetProperty("crossFrameContactSolver");
        Assert.Equal(21UL,Solver.GetProperty("tick").GetUInt64());
        Assert.Equal(4,Solver.GetProperty("constraints").GetInt32());
        Assert.Equal(7,Solver.GetProperty("coupledLocalConstraints").GetInt32());
        Assert.Equal(2,Solver.GetProperty("islands").GetInt32());
        Assert.Equal(3,Solver.GetProperty("workerLimit").GetInt32());
        Assert.Equal("parallel",Solver.GetProperty("dispatch").GetString());
        Assert.False(Precision.TryGetProperty("localContactSolver",out _));
    }
    private static JsonElement Report(Runtime.Physics.DeterministicPhysicsWorld?World,ReferenceFrameId Frame,int Minimum=2,int Maximum=2,
        IReadOnlyList<CrossFrameSphereImpactSample>?Impacts=null,OrbitalConservationSample?Orbit=null,
        CrossFrameContactSolveExecution?CrossSolve=null){
        using var Stream=new MemoryStream();
        using(var Writer=new Utf8JsonWriter(Stream)){
            Writer.WriteStartObject();
            Runtime.Windows.PlaytestPhysicsReport.Write(Writer,Frame,Minimum,Maximum,World,CrossFrameImpacts:Impacts,Orbit:Orbit,CrossFrameSolve:CrossSolve);
            Writer.WriteEndObject();
        }
        using var Parsed=JsonDocument.Parse(Stream.ToArray());
        return Parsed.RootElement.GetProperty("physicsPrecision").Clone();
    }
}
