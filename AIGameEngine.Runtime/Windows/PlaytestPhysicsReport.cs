using System.Globalization;
using System.Numerics;
using System.Text.Json;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Runtime.Windows;
internal static class PlaytestPhysicsReport{
    private const int MaximumPairs=8;
    internal static void Write(Utf8JsonWriter Writer,ReferenceFrameId Frame,int MinimumSubsteps,int MaximumSubsteps,DeterministicPhysicsWorld?World,
        Func<Logical.Vector3,Vector2?>?Project=null,Func<Entity,string?>?ResolveScene=null,
        IReadOnlyList<CrossFrameSphereImpactSample>?CrossFrameImpacts=null,OrbitalConservationSample?Orbit=null,
        CrossFrameContactSolveExecution?CrossFrameSolve=null){
        Writer.WriteStartObject("physicsPrecision");
        Writer.WriteString("storageProfile",LogicalNumeric.ProfileId);
        Writer.WriteString("storageSelection","gameBuild");
        Writer.WriteString("storageStepAtOneMetre",LogicalNumeric.PrecisionStep.ToStringInvariant());
        Writer.WriteString("referenceFrameId",Frame.ToString());
        var LastStep=World?.LastCompletedStep;
        Writer.WriteNumber("substeps",LastStep?.Substeps??MinimumSubsteps);
        Writer.WriteStartObject("substepTiming");
        string 選んだ値;
        if(MinimumSubsteps==MaximumSubsteps){
            選んだ値="fixed";
        }else{
            選んだ値="adaptive";
        }
        Writer.WriteString("mode",選んだ値);
        Writer.WriteNumber("minimum",MinimumSubsteps);
        Writer.WriteNumber("maximum",MaximumSubsteps);
        if(LastStep is{}Step){
            Writer.WriteStartObject("lastCompleted");
            Writer.WriteNumber("tick",Step.Tick);
            Writer.WriteNumber("tickRateHz",Step.TickRate);
            Writer.WriteNumber("count",Step.Substeps);
            Writer.WriteString("substepSeconds",Step.SubstepSeconds.ToStringInvariant());
            Writer.WriteString("lastSubstepSeconds",Step.LastSubstepSeconds.ToStringInvariant());
            Writer.WriteEndObject();
        }else{
            Writer.WriteNull("lastCompleted");
        }
        Writer.WriteEndObject();
        Writer.WriteBoolean("domainAvailable",World!=null);
        List<PhysicsContactManifold>Contacts=[];
        World?.CollectDiagnosticContactManifolds(Contacts,MaximumPairs+1);
        var Samples=Contacts.Take(MaximumPairs);
        string 選んだ値2;
        if(Samples.Any(Contact=>Contact.SphereArithmetic.HasValue)){
            選んだ値2="perContact";
        }else{
            選んだ値2="notRecorded";
        }
        Writer.WriteString("contactKernelSelection",選んだ値2);
        if(World!=null){
            Writer.WriteNumber("bodyCount",World.BodyCount);
            if(World.LastContactSolve is{}Solve){
                Writer.WriteStartObject("localContactSolver");
                WriteContactSolve(Writer,Solve);
                Writer.WriteEndObject();
            }
            List<PhysicsDebugBody>Body=[];
            World.CollectDebugBodies(Body,1);
            if(Body.Count>0){
                Writer.WriteStartObject("bodySample");
                Writer.WriteNumber("entityId",Body[0].EntityId);
                Writer.WriteString("stableId",Body[0].StableId.ToString(CultureInfo.InvariantCulture));
                WritePosition(Writer,Body[0].Position);
                Writer.WriteEndObject();
            }
            Writer.WriteBoolean("contactSamplesTruncated",Contacts.Count>MaximumPairs);
            Writer.WriteStartArray("contactSamples");
            foreach(var Contact in Samples){
                Writer.WriteStartObject();
                Writer.WriteString("pairId",Contact.PairId.ToString("x16",CultureInfo.InvariantCulture));
                Writer.WriteNumber("firstEntityId",Contact.First.Id);
                Writer.WriteNumber("secondEntityId",Contact.Second.Id);
                if(ResolveScene?.Invoke(Contact.First)is{}FirstScene){Writer.WriteString("firstSceneDefinition",FirstScene);}
                if(ResolveScene?.Invoke(Contact.Second)is{}SecondScene){Writer.WriteString("secondSceneDefinition",SecondScene);}
                Writer.WriteString("arithmetic",Contact.SphereArithmetic?.ToString()??"Unrecorded");
                if(Contact.SpherePrecisionReason is{}Reason){Writer.WriteString("precisionReason",Reason.ToString());}
                if(Contact.ConstraintIslandId is{}Island){
                    Writer.WriteString("constraintIslandId",Island.ToString(CultureInfo.InvariantCulture));
                }else{
                    Writer.WriteNull("constraintIslandId");
                }
                Writer.WriteStartArray("points");
                foreach(var Point in Contact.Points){
                    Writer.WriteStartObject();
                    WritePosition(Writer,Point.Position);
                    Writer.WriteString("penetrationMetres",Point.Penetration.ToStringInvariant());
                    if(Project?.Invoke(Point.Position)is{}Screen){
                        Writer.WriteStartObject("capturePosition");
                        Writer.WriteNumber("x",Screen.X);
                        Writer.WriteNumber("y",Screen.Y);
                        Writer.WriteEndObject();
                    }
                    Writer.WriteEndObject();
                }
                Writer.WriteEndArray();
                Writer.WriteEndObject();
            }
            Writer.WriteEndArray();
        }
        if(World?.RecordedSpherePrecisionTransitions is{}Transitions){
            Writer.WriteBoolean("spherePrecisionTransitionsTruncated",World.SpherePrecisionTransitionsTruncated);
            Writer.WriteStartArray("spherePrecisionTransitions");
            foreach(var Transition in Transitions){
                Writer.WriteStartObject();
                Writer.WriteNumber("tick",Transition.Tick);
                Writer.WriteString("pairId",Transition.PairId.ToString("x16",CultureInfo.InvariantCulture));
                Writer.WriteString("from",Transition.From.ToString());
                Writer.WriteString("to",Transition.To.ToString());
                Writer.WriteString("reason",Transition.Reason.ToString());
                Writer.WriteEndObject();
            }
            Writer.WriteEndArray();
        }
        if(CrossFrameSolve is{}CrossFrame){
            Writer.WriteStartObject("crossFrameContactSolver");
            Writer.WriteNumber("tick",CrossFrame.Tick);
            Writer.WriteNumber("coupledLocalConstraints",CrossFrame.CoupledLocalConstraints);
            WriteContactSolve(Writer,CrossFrame.Solve);
            Writer.WriteEndObject();
        }
        if(CrossFrameImpacts!=null){WriteCrossFrameImpacts(Writer,CrossFrameImpacts);}
        if(Orbit is{}Sample){WriteOrbitalConservation(Writer,Sample);}
        Writer.WriteEndObject();
    }
    private static void WriteContactSolve(Utf8JsonWriter Writer,in ContactSolveExecution Solve){
        Writer.WriteNumber("workerLimit",Solve.WorkerLimit);
        Writer.WriteNumber("constraints",Solve.ConstraintCount);
        if(Solve.IslandCount is{}Islands){Writer.WriteNumber("islands",Islands);}else{Writer.WriteNull("islands");}
        string 選んだ値3;
        if(Solve.UsedParallelDispatch){
            選んだ値3="parallel";
        }else{
            選んだ値3="serial";
        }
        Writer.WriteString("dispatch",選んだ値3);
    }
    private static void WriteOrbitalConservation(Utf8JsonWriter Writer,in OrbitalConservationSample Sample){
        Writer.WriteStartObject("orbitalConservation");
        Writer.WriteString("status",Sample.Status.ToString());
        Writer.WriteString("inertialFrameId",Sample.InertialRoot.ToString());
        Writer.WriteNumber("publishedTick",Sample.PublishedTick);
        Writer.WriteNumber("integratedTick",Sample.IntegratedTick);
        Writer.WriteNumber("bodyCount",Sample.BodyCount);
        Writer.WriteString("metresPerLengthUnit",Sample.MetresPerUnit.ToStringInvariant());
        if(Sample.Status==OrbitalStepStatus.Success){
            var Values=Sample.Values;
            WriteVector(Writer,"linearMomentum",new(Values.LinearMomentum.Primary.R,Values.LinearMomentum.Primary.U,Values.LinearMomentum.Primary.F));
            WriteVector(Writer,"linearMomentumResidual",new(Values.LinearMomentum.Residual.R,Values.LinearMomentum.Residual.U,Values.LinearMomentum.Residual.F));
            WriteVector(Writer,"angularMomentum",new(Values.AngularMomentum.R,Values.AngularMomentum.U,Values.AngularMomentum.F));
            Writer.WriteString("kineticEnergy",Values.KineticEnergy.ToStringInvariant());
            Writer.WriteString("potentialEnergy",Values.PotentialEnergy.ToStringInvariant());
            Writer.WriteString("totalEnergy",Values.TotalEnergy.ToStringInvariant());
        }
        Writer.WriteEndObject();
    }
    private static void WriteCrossFrameImpacts(Utf8JsonWriter Writer,IReadOnlyList<CrossFrameSphereImpactSample>Samples){
        const int Limit=PhysicsDomainRegistry.MaximumCrossFrameImpactSamples;
        Writer.WriteBoolean("crossFrameSphereImpactsTruncated",Samples.Count>Limit);
        Writer.WriteStartArray("crossFrameSphereImpacts");
        foreach(var Sample in Samples.Take(Limit)){
            Writer.WriteStartObject();
            Writer.WriteNumber("tick",Sample.Tick);
            Writer.WriteString("secondsIntoTick",Sample.Seconds.ToStringInvariant());
            Writer.WriteString("firstFrameId",Sample.FirstFrame.ToString());
            Writer.WriteString("secondFrameId",Sample.SecondFrame.ToString());
            Writer.WriteNumber("firstEntityId",Sample.Contact.Pair.First.Entity.Id);
            Writer.WriteNumber("secondEntityId",Sample.Contact.Pair.Second.Entity.Id);
            WriteVector(Writer,"firstBodyOriginMetres",Sample.Contact.FirstBodyOrigin);
            WriteVector(Writer,"offsetMetres",Sample.Contact.Offset);
            WriteVector(Writer,"normal",Sample.Contact.Normal);
            if(Sample.Penetration is{}Depth){Writer.WriteString("penetrationMetres",Depth.ToStringInvariant());}else{Writer.WriteNull("penetrationMetres");}
            Writer.WriteString("normalImpulseNewtonSeconds",Sample.NormalImpulse.ToStringInvariant());
            Writer.WriteEndObject();
        }
        Writer.WriteEndArray();
    }
    internal static Vector2?ProjectContact(Vector3 CameraRelative,in RenderView View){
        if(!View.IsValid){return null;}
        var Clip=Vector4.Transform(new Vector4(CameraRelative,1),View.ViewProjection);
        if(!float.IsFinite(Clip.W)||Clip.W<=0f||!float.IsFinite(Clip.Z)||Clip.Z<0f||Clip.Z>Clip.W){return null;}
        var X=Clip.X/Clip.W;
        var Y=Clip.Y/Clip.W;
        if(!float.IsFinite(X)||!float.IsFinite(Y)||MathF.Abs(X)>1f||MathF.Abs(Y)>1f){return null;}
        return new Vector2((X+1f)*.5f,(1f-Y)*.5f);
    }
    private static void WritePosition(Utf8JsonWriter Writer,Logical.Vector3 Position){
        WriteVector(Writer,"positionMetres",Position);
        Writer.WriteStartObject("positionMinusFloat32Metres");
        WriteDifference(Writer,"R",Position.R);
        WriteDifference(Writer,"U",Position.U);
        WriteDifference(Writer,"F",Position.F);
        Writer.WriteEndObject();
    }
    private static void WriteVector(Utf8JsonWriter Writer,string Name,Logical.Vector3 Value){
        Writer.WriteStartObject(Name);
        Writer.WriteString("R",Value.R.ToStringInvariant());
        Writer.WriteString("U",Value.U.ToStringInvariant());
        Writer.WriteString("F",Value.F.ToStringInvariant());
        Writer.WriteEndObject();
    }
    private static void WriteDifference(Utf8JsonWriter Writer,string Axis,LogicalScalar Value){
        if(Value.TryToSingle(out float Single)&&LogicalScalar.TryFromSingle(Single,out var Restored)
            &&LogicalScalar.TrySubtract(Value,Restored,out var Difference)){
            Writer.WriteString(Axis,Difference.ToStringInvariant());
        }else{
            Writer.WriteNull(Axis);
        }
    }
}
