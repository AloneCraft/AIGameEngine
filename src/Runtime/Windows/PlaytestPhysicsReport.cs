using System.Globalization;
using System.Numerics;
using System.Text.Json;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Runtime.Windows;

internal static class PlaytestPhysicsReport {
    private const int MaximumPairs=8;

    internal static void Write(Utf8JsonWriter Writer,ReferenceFrameId Frame,int MinimumSubsteps,int MaximumSubsteps,DeterministicPhysicsWorld? World,
        Func<Logical.Vector3,Vector2?>? Project=null,Func<Entity,string?>? ResolveScene=null){
        Writer.WriteStartObject("physicsPrecision");
        Writer.WriteString("storageProfile",LogicalNumeric.ProfileId);
        Writer.WriteString("storageSelection","gameBuild");
        Writer.WriteString("storageStepAtOneMetre",LogicalNumeric.PrecisionStep.ToStringInvariant());
        Writer.WriteString("referenceFrameId",Frame.ToString());
        var LastStep=World?.LastCompletedStep;
        Writer.WriteNumber("substeps",LastStep?.Substeps??MinimumSubsteps);
        Writer.WriteStartObject("substepTiming");
        Writer.WriteString("mode",MinimumSubsteps==MaximumSubsteps?"fixed":"adaptive");
        Writer.WriteNumber("minimum",MinimumSubsteps);
        Writer.WriteNumber("maximum",MaximumSubsteps);
        if(LastStep is { } Step){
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
        List<PhysicsContactManifold> Contacts=[];
        World?.CollectContactManifolds(Contacts,MaximumPairs+1);
        var Samples=Contacts.Take(MaximumPairs);
        Writer.WriteString("contactKernelSelection",Samples.Any(Contact=>Contact.SphereArithmetic.HasValue)?"perContact":"notRecorded");
        if(World!=null){
            Writer.WriteNumber("bodyCount",World.BodyCount);
            List<PhysicsDebugBody> Body=[];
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
                if(ResolveScene?.Invoke(Contact.First) is { } FirstScene){Writer.WriteString("firstSceneDefinition",FirstScene);}
                if(ResolveScene?.Invoke(Contact.Second) is { } SecondScene){Writer.WriteString("secondSceneDefinition",SecondScene);}
                Writer.WriteString("arithmetic",Contact.SphereArithmetic?.ToString()??"Unrecorded");
                Writer.WriteStartArray("points");
                foreach(var Point in Contact.Points){
                    Writer.WriteStartObject();
                    WritePosition(Writer,Point.Position);
                    Writer.WriteString("penetrationMetres",Point.Penetration.ToStringInvariant());
                    if(Project?.Invoke(Point.Position) is { } Screen){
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
        Writer.WriteEndObject();
    }

    internal static Vector2? ProjectContact(Vector3 CameraRelative,in RenderView View){
        if(!View.IsValid){return null;}
        var Clip=Vector4.Transform(new Vector4(CameraRelative,1),View.ViewProjection);
        if(!float.IsFinite(Clip.W)||Clip.W<=0f||!float.IsFinite(Clip.Z)||Clip.Z<0f||Clip.Z>Clip.W){return null;}
        var X=Clip.X/Clip.W;
        var Y=Clip.Y/Clip.W;
        if(!float.IsFinite(X)||!float.IsFinite(Y)||MathF.Abs(X)>1f||MathF.Abs(Y)>1f){return null;}
        return new Vector2((X+1f)*.5f,(1f-Y)*.5f);
    }

    private static void WritePosition(Utf8JsonWriter Writer,Logical.Vector3 Position){
        Writer.WriteStartObject("positionMetres");
        Writer.WriteString("R",Position.R.ToStringInvariant());
        Writer.WriteString("U",Position.U.ToStringInvariant());
        Writer.WriteString("F",Position.F.ToStringInvariant());
        Writer.WriteEndObject();
        Writer.WriteStartObject("positionMinusFloat32Metres");
        WriteDifference(Writer,"R",Position.R);
        WriteDifference(Writer,"U",Position.U);
        WriteDifference(Writer,"F",Position.F);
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
