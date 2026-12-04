using System.Collections.Concurrent;
using System.Diagnostics;
using AIGameEngine.Entities;
namespace AIGameEngine.Runtime.Android;
internal static class AndroidFrameReport{
    internal static bool Enabled;
    internal static bool PhaseTimingEnabled;
    internal static bool RenderTimingEnabled;
    internal static bool PhysicsSystemTimingEnabled;
    internal static bool GpuTimingEnabled;
    internal static bool GpuSynchronizationEnabled;
    private static long FixedSteps,FixedCounter;
    private static readonly long[]PhaseCounters=new long[(int)SystemPhase.Presentation+1];
    private sealed class SystemTiming{internal long Elapsed;}
    private static readonly ConcurrentDictionary<string,SystemTiming>PhysicsSystems=new(StringComparer.Ordinal);
    private static int Backlog;
    private static long LastReport;
    private static int Displayed,NewScenes,VirtualPages,GeometryFrames,ToneMappedFrames,CulledDraws;
    private static int RenderFrames,IndirectUpdates,IndirectUploads,IndirectUploadRows;
    private static long RenderTicks,IndirectTicks,IndirectUploadTicks;
    internal static void RecordRender(long Elapsed,long Indirect,long Upload){
        RenderFrames++;
        if(Indirect>0){IndirectUpdates++;}
        if(Upload>0){IndirectUploads++;}
        RenderTicks+=Elapsed;
        IndirectTicks+=Indirect-Upload;
        IndirectUploadTicks+=Upload;
    }
    internal static void RecordIndirectUploadRows(int Rows)=>IndirectUploadRows+=Rows;
    internal static void RecordSimulation(long Started,int Steps,int Pending){
        Interlocked.Add(ref FixedSteps,Steps);
        Interlocked.Add(ref FixedCounter,Stopwatch.GetTimestamp()-Started);
        Volatile.Write(ref Backlog,Pending);
    }
    internal static void RecordPhase(SystemPhase Phase,long Started){
        Interlocked.Add(ref PhaseCounters[(int)Phase],Stopwatch.GetTimestamp()-Started);
    }
    private static long TakePhaseMicroseconds(SystemPhase Phase)=>
        Interlocked.Exchange(ref PhaseCounters[(int)Phase],0)*1000000/Stopwatch.Frequency;
    internal static long StartPhysicsDetail(){
        if(PhysicsSystemTimingEnabled){
            return Stopwatch.GetTimestamp();
        }else{
            return 0;
        }
    }
    internal static void RecordPhysicsDetail(string Name,long Started){
        if(Started!=0){RecordPhysicsSystem(Name,Started);}
    }
    internal static void RecordPhysicsSystem(string Name,long Started){
        var Elapsed=Stopwatch.GetTimestamp()-Started;
        var Counter=PhysicsSystems.GetOrAdd(Name,static _=>new());
        Interlocked.Add(ref Counter.Elapsed,Elapsed);
    }
    internal static void RecordDisplay(bool IsNewScene,int ShadowPages,int Resolution,bool DrewGeometry,bool ToneMapped,int Culled){
        var Now=Stopwatch.GetTimestamp();
        if(LastReport==0){LastReport=Now;}
        Displayed++;
        if(IsNewScene){NewScenes++;}
        if(DrewGeometry){GeometryFrames++;}
        if(ToneMapped){ToneMappedFrames++;}
        CulledDraws+=Culled;
        VirtualPages+=ShadowPages;
        var Interval=Now-LastReport;
        if(Interval<Stopwatch.Frequency){return;}
        var Ticks=Interlocked.Exchange(ref FixedSteps,0);
        var Fixed=Interlocked.Exchange(ref FixedCounter,0);
        global::Android.Util.Log.Info("AigeFrameReport",
            $"interval_ms={Interval*1000/Stopwatch.Frequency} displayed={Displayed} scenes={NewScenes} ticks={Ticks} fixed_us={Fixed*1000000/Stopwatch.Frequency} backlog={Volatile.Read(ref Backlog)} virtual_pages={VirtualPages} resolution_pct={Resolution} geometry_frames={GeometryFrames} tonemapped_frames={ToneMappedFrames} culled_draws={CulledDraws}");
        if(PhaseTimingEnabled){
            global::Android.Util.Log.Info("AigePhaseProfile",
                $"interval_ms={Interval*1000/Stopwatch.Frequency} frame_input_us={TakePhaseMicroseconds(SystemPhase.FrameInput)} fixed_simulation_us={TakePhaseMicroseconds(SystemPhase.FixedSimulation)} physics_simulation_us={TakePhaseMicroseconds(SystemPhase.PhysicsSimulation)} post_physics_us={TakePhaseMicroseconds(SystemPhase.PostPhysics)} presentation_us={TakePhaseMicroseconds(SystemPhase.Presentation)}");
        }
        if(RenderTimingEnabled){
            global::Android.Util.Log.Info("AigeRenderProfile",
                $"interval_ms={Interval*1000/Stopwatch.Frequency} frames={RenderFrames} indirect_updates={IndirectUpdates} indirect_uploads={IndirectUploads} indirect_upload_rows={IndirectUploadRows} callback_us={RenderTicks*1000000/Stopwatch.Frequency} indirect_cpu_us={IndirectTicks*1000000/Stopwatch.Frequency} indirect_upload_us={IndirectUploadTicks*1000000/Stopwatch.Frequency}");
            RenderFrames=IndirectUpdates=IndirectUploads=IndirectUploadRows=0;
            RenderTicks=IndirectTicks=IndirectUploadTicks=0;
        }
        if(PhysicsSystemTimingEnabled){
            foreach(var(Name,Counter)in PhysicsSystems){
                var Elapsed=Interlocked.Exchange(ref Counter.Elapsed,0);
                if(Elapsed>0){
                    global::Android.Util.Log.Info("AigeSystemProfile",
                        $"interval_ms={Interval*1000/Stopwatch.Frequency} system={Name} elapsed_us={Elapsed*1000000/Stopwatch.Frequency}");
                }
            }
        }
        LastReport=Now;
        Displayed=NewScenes=VirtualPages=GeometryFrames=ToneMappedFrames=CulledDraws=0;
    }
}
