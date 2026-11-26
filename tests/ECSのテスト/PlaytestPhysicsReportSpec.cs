using System.Text.Json;
using System.Numerics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Rendering.View;

namespace CSharpGameEngine.Entities.Tests;

public sealed class PlaytestPhysicsReportSpec {
    [Fact]
    public void ContactProjectionUsesImageAxesAndRejectsPointsOutsideTheView(){
        var Camera=RenderCamera.CreateFirstPerson(Vector3.Zero);
        var View=RenderViewPolicy.FromCamera(Camera,16f/9f);
        Assert.Equal(new Vector2(.5f,.5f),PlaytestPhysicsReport.ProjectContact(new(0,0,4),View));
        var RightAndUp=PlaytestPhysicsReport.ProjectContact(new(.5f,.5f,4f),View);
        Assert.NotNull(RightAndUp);
        Assert.True(RightAndUp.Value.X>.5f&&RightAndUp.Value.Y<.5f);
        var Ndc=new Vector4(RightAndUp.Value.X*2f-1f,1f-RightAndUp.Value.Y*2f,1f,1f);
        var Reconstructed=Vector4.Transform(Ndc,View.InverseViewProjection);
        Assert.True(Reconstructed.W>0f&&Reconstructed.X/Reconstructed.W>0f&&Reconstructed.Y/Reconstructed.W>0f);
        Assert.Null(PlaytestPhysicsReport.ProjectContact(new(0,0,-4),View));
        Assert.Null(PlaytestPhysicsReport.ProjectContact(new(20,0,4),View));
        Assert.Null(PlaytestPhysicsReport.ProjectContact(new(0,0,Camera.FarZ*2),View));
    }
    [Fact]
    public void UnavailableAndEmptyDomainsAreDistinguishable(){
        var Unavailable=Report(null,ReferenceFrameId.Root);
        Assert.False(Unavailable.GetProperty("domainAvailable").GetBoolean());
        Assert.False(Unavailable.TryGetProperty("contactSamples",out _));
        var Empty=Report(new DeterministicPhysicsWorld(),ReferenceFrameId.Root);
        Assert.True(Empty.GetProperty("domainAvailable").GetBoolean());
        Assert.Equal(0,Empty.GetProperty("bodyCount").GetInt32());
        Assert.Empty(Empty.GetProperty("contactSamples").EnumerateArray());
        Assert.False(Empty.GetProperty("contactSamplesTruncated").GetBoolean());
    }

    [Fact]
    public void TimingSeparatesTheAdaptiveRangeFromTheCompletedLogicalStep(){
        var World=new DeterministicPhysicsWorld();
        var Body=PhysicsBodyDescription.CreateStaticBox(new(1,1),default,new(1,1,1)) with {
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
    }

    [Fact]
    public void CachePlaybackDoesNotPassOffAStaleLiveStepAsTheCurrentTiming(){
        var World=new DeterministicPhysicsWorld();
        World.Step(1,60,2);
        Assert.True(World.TryApplyCacheFrame(new PhysicsCacheFrame(2,[],[]),out var Error),Error);

        var Precision=Report(World,ReferenceFrameId.Root);
        Assert.Equal(2,Precision.GetProperty("substeps").GetInt32());
        var Timing=Precision.GetProperty("substepTiming");
        Assert.Equal("fixed",Timing.GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Null,Timing.GetProperty("lastCompleted").ValueKind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResettingTheWorldClearsTimingUntilAnotherStepCompletes(bool RemoveBodies){
        var World=new DeterministicPhysicsWorld();
        World.Step(1,60,2);
        if(RemoveBodies){World.Clear();}
        else{World.Reset(0);}
        Assert.Equal(JsonValueKind.Null,Report(World,ReferenceFrameId.Root)
            .GetProperty("substepTiming").GetProperty("lastCompleted").ValueKind);

        World.Step(1,60,2);
        Assert.Equal(1UL,Report(World,ReferenceFrameId.Root)
            .GetProperty("substepTiming").GetProperty("lastCompleted").GetProperty("tick").GetUInt64());
    }

    [Fact]
    public void SamplesPreserveFrameLocalPositionsAndExposeConversionLoss(){
        var World=new DeterministicPhysicsWorld();
        var Base=LogicalScalar.FromInt64(65536)+LogicalScalar.FromRatio(1,1024);
        var Half=LogicalScalar.FromRatio(1,2);
        var Extents=new Logical.Vector3(Half,Half,Half);
        for(int Pair=0;Pair<9;Pair++){
            var X=Base+LogicalScalar.FromInt64(10*Pair);
            var First=PhysicsBodyDescription.CreateStaticBox(new(1+Pair*2,1),new(X,0,0),Extents);
            var Second=PhysicsBodyDescription.CreateStaticBox(new(2+Pair*2,1),new(X,Half,0),Extents) with {
                RigidBody=new RigidBody {GravityFactor=LogicalScalar.Zero}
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
        List<PhysicsContactManifold> Actual=[];
        World.CollectContactManifolds(Actual);
        var Point=Actual[0].Points[0];
        var ReportedPoint=Reported[0].GetProperty("points")[0];
        Assert.Equal(Point.Position.R.ToStringInvariant(),ReportedPoint.GetProperty("positionMetres").GetProperty("R").GetString());
        Assert.Equal(Point.Penetration.ToStringInvariant(),ReportedPoint.GetProperty("penetrationMetres").GetString());
    }

    [Theory]
    [InlineData(false,"Storage")]
    [InlineData(true,"WideFixed")]
    public void ReportIdentifiesTheKernelThatProducedTheAcceptedSphereContact(bool NearBoundary,string Expected){
        var World=new DeterministicPhysicsWorld();
        Assert.True(ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.One,out var Quantum));
        LogicalScalar Distance=NearBoundary?4-Quantum:3;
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
    }

    private static JsonElement Report(DeterministicPhysicsWorld? World,ReferenceFrameId Frame,int Minimum=2,int Maximum=2){
        using var Stream=new MemoryStream();
        using(var Writer=new Utf8JsonWriter(Stream)){
            Writer.WriteStartObject();
            PlaytestPhysicsReport.Write(Writer,Frame,Minimum,Maximum,World);
            Writer.WriteEndObject();
        }
        using var Parsed=JsonDocument.Parse(Stream.ToArray());
        return Parsed.RootElement.GetProperty("physicsPrecision").Clone();
    }
}
