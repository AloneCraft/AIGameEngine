#if CGE_BROWSER_ECS_PROFILING
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Runtime.Browser;

internal sealed class BrowserFrameProfile {
    [ThreadStatic]
    internal static BrowserFrameProfile? Active;
    private readonly long[] Phases=new long[(int)SystemPhase.Presentation+1];
    private readonly Dictionary<string,long> Systems=new(StringComparer.Ordinal);
    private readonly Dictionary<string,(long Ticks,int Calls)> PhysicsDetails=new(StringComparer.Ordinal);
    private readonly Dictionary<string,int> PhysicsEvents=new(StringComparer.Ordinal);
    private readonly Dictionary<(ulong Body,uint? Triangle),PhysicsShapeContact> FloorContacts=[];
    private int Frames,FixedSteps;
    private int Backlog;
    private int FloorBisectionDepth;

    internal static long StartTiming()=>Active!=null?Stopwatch.GetTimestamp():0;
    internal static long StartPhysicsDetail()=>StartTiming();
    internal static long StartFloorDetail()=>Active is {FloorBisectionDepth:>0}?Stopwatch.GetTimestamp():0;

    internal readonly struct FloorBisectionScope:IDisposable {
        private readonly BrowserFrameProfile? Profile;
        internal FloorBisectionScope(BrowserFrameProfile? Profile){
            this.Profile=Profile;
            if(Profile!=null){Profile.FloorBisectionDepth++;}
        }
        public void Dispose(){
            if(this.Profile!=null){this.Profile.FloorBisectionDepth--;}
        }
    }

    internal static FloorBisectionScope MeasureFloorBisection()=>new(Active);
    internal readonly struct FloorDetailScope(string Name,long Started):IDisposable {
        public void Dispose()=>RecordPhysicsDetail(Name,Started);
    }
    internal static FloorDetailScope MeasureFloorDetail(string Name)=>new(Name,StartFloorDetail());

    internal static void RecordPhysicsEvent(string Name,int Count=1){
        if(Active is not { } Profile){return;}
        Profile.PhysicsEvents[Name]=Profile.PhysicsEvents.GetValueOrDefault(Name)+Count;
    }

    internal static void RecordFloorContact(in PhysicsShapeContact Contact){
        if(Active is not { } Profile||Profile.FloorContacts.Count>=24){return;}
        Profile.FloorContacts.TryAdd((Contact.StableId,Contact.SourceTriangle),Contact);
    }

    internal static void RecordPhysicsDetail(string Name,long Started){
        if(Started==0){return;}
        var Details=Active!.PhysicsDetails;
        var (Ticks,Calls)=Details.GetValueOrDefault(Name);
        Details[Name]=(Ticks+Stopwatch.GetTimestamp()-Started,Calls+1);
    }

    internal void RecordFrame()=>this.Frames++;

    internal static void RecordSchedule(int Steps,Int128 Pending){
        if(Active is not { } Profile){return;}
        Profile.FixedSteps+=Steps;
        Profile.Backlog=Pending>int.MaxValue?int.MaxValue:(int)Pending;
    }

    internal static void RecordPhase(SystemPhase Phase,long Started)=>
        Active!.Phases[(int)Phase]+=Stopwatch.GetTimestamp()-Started;

    internal static void RecordSystem(string Name,long Started){
        var SystemTotals=Active!.Systems;
        SystemTotals[Name]=SystemTotals.GetValueOrDefault(Name)+Stopwatch.GetTimestamp()-Started;
    }

    internal string ReadAndReset(){
        using var Buffer=new MemoryStream();
        using(var Json=new Utf8JsonWriter(Buffer)){
            Json.WriteStartObject();
            Json.WriteNumber("frames",this.Frames);
            Json.WriteNumber("fixedSteps",this.FixedSteps);
            Json.WriteNumber("backlog",this.Backlog);
            Json.WriteStartObject("phaseUs");
            foreach(var Phase in Enum.GetValues<SystemPhase>()){
                Json.WriteNumber(Phase.ToString(),ToMicroseconds(this.Phases[(int)Phase]));
            }
            Json.WriteEndObject();
            Json.WriteStartObject("systemUs");
            foreach(var (Name,Ticks) in this.Systems){Json.WriteNumber(Name,ToMicroseconds(Ticks));}
            Json.WriteEndObject();
            Json.WriteStartObject("physicsDetails");
            foreach(var (Name,(Ticks,Calls)) in this.PhysicsDetails){
                Json.WriteStartObject(Name);
                Json.WriteNumber("totalUs",ToMicroseconds(Ticks));
                Json.WriteNumber("calls",Calls);
                Json.WriteEndObject();
            }
            Json.WriteEndObject();
            Json.WriteStartObject("physicsEvents");
            foreach(var (Name,Calls) in this.PhysicsEvents){Json.WriteNumber(Name,Calls);}
            Json.WriteEndObject();
            Json.WriteStartArray("floorContacts");
            foreach(var Contact in this.FloorContacts.Values){
                Json.WriteStartObject();
                Json.WriteString("stableId",Contact.StableId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Json.WriteString("collider",Contact.SourceCollider);
                if(Contact.SourceTriangle is { } Triangle){Json.WriteNumber("triangle",Triangle);}
                Json.WriteString("height",Contact.Point.U.ToString());
                Json.WriteStartArray("surfaceNormalRuf");
                Json.WriteStringValue(Contact.SurfaceNormal.R.ToString());
                Json.WriteStringValue(Contact.SurfaceNormal.U.ToString());
                Json.WriteStringValue(Contact.SurfaceNormal.F.ToString());
                Json.WriteEndArray();
                Json.WriteEndObject();
            }
            Json.WriteEndArray();
            Json.WriteEndObject();
        }
        this.Frames=this.FixedSteps=0;
        this.Backlog=0;
        Array.Clear(this.Phases);
        this.Systems.Clear();
        this.PhysicsDetails.Clear();
        this.PhysicsEvents.Clear();
        this.FloorContacts.Clear();
        return Encoding.UTF8.GetString(Buffer.GetBuffer(),0,checked((int)Buffer.Length));
    }

    private static long ToMicroseconds(long Ticks)=>(long)((Int128)Ticks*1_000_000/Stopwatch.Frequency);
}
#endif
