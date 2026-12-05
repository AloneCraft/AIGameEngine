using System.Diagnostics;
using System.Runtime.InteropServices;
using GL=Android.Opengl.GLES20;
namespace AIGameEngine.Runtime.Android;
internal sealed unsafe class AndroidGpuFrameTiming{
    private const int TimeElapsed=0x88BF,GpuDisjoint=0x8FBB,CounterBits=0x8864,Result=0x8866,ResultAvailable=0x8867;
    private const int Passes=6,Slots=4,SampleEvery=8;
    private readonly delegate*unmanaged<uint,uint,void>Begin;
    private readonly delegate*unmanaged<uint,void>End;
    private readonly delegate*unmanaged<uint,uint,uint*,void>ReadAvailable;
    private readonly delegate*unmanaged<uint,uint,ulong*,void>ReadResult;
    private readonly bool Synchronous;
    private readonly uint[]Queries=new uint[Slots*Passes];
    private readonly long[]CpuTicks=new long[Slots*Passes];
    private readonly long[]SynchronizedTicks=new long[Passes];
    private readonly int[]Value=[0];
    private readonly Sample[]Context=new Sample[Slots];
    private int Head,Pending,Frames,Writing=-1;
    private int Active,RecordedPasses,Submitted,Completed,Rejected,DisjointPolls,FullSkips,WaitingPolls;
    private long StartedCpu,LastQueueReport=Stopwatch.GetTimestamp();
    internal enum Pass{Shadows,ReceiverDepth,Occlusion,Geometry,VisibilityDepth,Display}
    private struct Sample{
        internal bool Invalid;
        internal int Frame,Resolution,VirtualPages,PassMask;
        internal bool Has(Pass Stage)=>(this.PassMask&(1<<(int)Stage))!=0;
    }
    [DllImport("libEGL.so",EntryPoint="eglGetProcAddress")]
    private static extern nint GetProcAddress([MarshalAs(UnmanagedType.LPStr)]string Name);
    private AndroidGpuFrameTiming(bool Synchronous){this.Synchronous=Synchronous;}
    private AndroidGpuFrameTiming(nint Generate,nint Begin,nint End,nint ReadAvailable,nint ReadResult){
        this.Begin=(delegate*unmanaged<uint,uint,void>)Begin;
        this.End=(delegate*unmanaged<uint,void>)End;
        this.ReadAvailable=(delegate*unmanaged<uint,uint,uint*,void>)ReadAvailable;
        this.ReadResult=(delegate*unmanaged<uint,uint,ulong*,void>)ReadResult;
        fixed(uint*Names=this.Queries){((delegate*unmanaged<int,uint*,void>)Generate)(this.Queries.Length,Names);}
    }
    internal static AndroidGpuFrameTiming?Create(bool Synchronous){
        if(Synchronous){
            global::Android.Util.Log.Info("AigeGpuReport","timer=glFinish_with_cpu_submission");
            return new(true);
        }
        const string Extension="GL_EXT_disjoint_timer_query";
        if((GL.GlGetString(GL.GlExtensions)??"").Split(' ').Contains(Extension,StringComparer.Ordinal)){
            var Generate=GetProcAddress("glGenQueriesEXT");
            var Begin=GetProcAddress("glBeginQueryEXT");
            var End=GetProcAddress("glEndQueryEXT");
            var ReadAvailable=GetProcAddress("glGetQueryObjectuivEXT");
            var ReadResult=GetProcAddress("glGetQueryObjectui64vEXT");
            var Query=GetProcAddress("glGetQueryivEXT");
            int Bits=0;
            if(Query!=0){((delegate*unmanaged<uint,uint,int*,void>)Query)(TimeElapsed,CounterBits,&Bits);}
            if(Bits>0&&Generate!=0&&Begin!=0&&End!=0&&ReadAvailable!=0&&ReadResult!=0){
                global::Android.Util.Log.Info("AigeGpuReport","timer=GL_EXT_disjoint_timer_query");
                return new(Generate,Begin,End,ReadAvailable,ReadResult);
            }
        }
        global::Android.Util.Log.Warn("AigeGpuReport","GPU timer query unavailable");
        return null;
    }
    internal void StartFrame(){
        this.Frames++;
        this.RecordedPasses=0;
        if(this.Synchronous){
            if(this.Frames%SampleEvery==0){GL.GlFinish();this.Writing=0;}
            return;
        }
        GL.GlGetIntegerv(GpuDisjoint,this.Value,0);
        if(this.Value[0]!=0){
            this.DisjointPolls++;
            for(var I=0;I<this.Pending;I++){this.Context[(this.Head+I)%Slots].Invalid=true;}
        }
        while(this.Pending>0){
            uint Available=0;
            this.ReadAvailable(this.Queries[this.Head*Passes+Passes-1],ResultAvailable,&Available);
            if(Available==0){this.WaitingPolls++;break;}
            var Sample=this.Context[this.Head];
            if(!Sample.Invalid){
                this.Report(Sample,this.Head);
                this.Completed++;
            }else{this.Rejected++;}
            this.Head=(this.Head+1)%Slots;
            this.Pending--;
        }
        if(this.Frames==120&&this.Completed==0){
            global::Android.Util.Log.Warn("AigeGpuReport",$"timer_no_samples pending={this.Pending} disjoint={this.Rejected} gl_error={GL.GlGetError()}");
        }
        if(this.Frames%SampleEvery==0){
            if(this.Pending<Slots){this.Writing=(this.Head+this.Pending)%Slots;}else{this.FullSkips++;}
        }
        var Now=Stopwatch.GetTimestamp();
        if(Now-this.LastQueueReport>=Stopwatch.Frequency){
            this.LastQueueReport=Now;
            global::Android.Util.Log.Info("AigeGpuQueryQueue",
                $"frame={this.Frames} submitted={this.Submitted} completed={this.Completed} disjoint_rejected={this.Rejected} disjoint_polls={this.DisjointPolls} full_skips={this.FullSkips} waiting_polls={this.WaitingPolls} pending={this.Pending}");
        }
    }
    internal void BeginPass(Pass Stage){
        if(this.Writing<0){return;}
        this.Active=this.Writing*Passes+(int)Stage;
        this.RecordedPasses|=1<<(int)Stage;
        this.StartedCpu=Stopwatch.GetTimestamp();
        if(!this.Synchronous){this.Begin(TimeElapsed,this.Queries[this.Active]);}
    }
    internal void EndPass(){
        if(this.Writing<0){return;}
        if(!this.Synchronous){this.End(TimeElapsed);}
        this.CpuTicks[this.Active]=Stopwatch.GetTimestamp()-this.StartedCpu;
        if(this.Synchronous){
            GL.GlFinish();
            this.SynchronizedTicks[this.Active]=Stopwatch.GetTimestamp()-this.StartedCpu;
        }
    }
    internal void FinishFrame(int Resolution,int Pages){
        if(this.Writing<0){return;}
        var Sample=new Sample(){Frame=this.Frames,Resolution=Resolution,VirtualPages=Pages,PassMask=this.RecordedPasses};
        if(this.Synchronous){
            this.Report(Sample,0);
        }else{
            this.Context[this.Writing]=Sample;
            this.Pending++;
            this.Submitted++;
        }
        this.Writing=-1;
    }
    private ulong ReadMicroseconds(int Index){
        ulong Nanoseconds=0;
        this.ReadResult(this.Queries[Index],Result,&Nanoseconds);
        return Nanoseconds/1000;
    }
    private static long ToMicroseconds(long Ticks)=>Ticks*1_000_000/Stopwatch.Frequency;
    private void Report(Sample Sample,int Slot){
        long Elapsed(Pass Stage){
            if(!Sample.Has(Stage)){
                return 0;
            }else if(this.Synchronous){
                return ToMicroseconds(this.SynchronizedTicks[(int)Stage]);
            }else{
                return(long)this.ReadMicroseconds(Slot*Passes+(int)Stage);
            }
        }
        long Cpu(Pass Stage){
            if(Sample.Has(Stage)){
                return ToMicroseconds(this.CpuTicks[Slot*Passes+(int)Stage]);
            }else{
                return 0;
            }
        }
        var Receiver=Elapsed(Pass.ReceiverDepth);
        var Occlusion=Elapsed(Pass.Occlusion);
        var Geometry=Elapsed(Pass.Geometry);
        var Visibility=Elapsed(Pass.VisibilityDepth);
        var ReceiverCpu=Cpu(Pass.ReceiverDepth);
        var OcclusionCpu=Cpu(Pass.Occlusion);
        var GeometryCpu=Cpu(Pass.Geometry);
        var VisibilityCpu=Cpu(Pass.VisibilityDepth);
        var 計り方="query";
        if(this.Synchronous){
            計り方="sync";
        }
        global::Android.Util.Log.Info("AigeGpuReport",
            $"frame={Sample.Frame} shadow_us={Elapsed(Pass.Shadows)} geometry_us={Receiver+Occlusion+Geometry+Visibility} display_us={Elapsed(Pass.Display)} shadow_cpu_us={Cpu(Pass.Shadows)} geometry_cpu_us={ReceiverCpu+OcclusionCpu+GeometryCpu+VisibilityCpu} display_cpu_us={Cpu(Pass.Display)} receiver_depth_us={Receiver} occlusion_us={Occlusion} main_geometry_us={Geometry} visibility_depth_us={Visibility} receiver_depth_cpu_us={ReceiverCpu} occlusion_cpu_us={OcclusionCpu} main_geometry_cpu_us={GeometryCpu} visibility_depth_cpu_us={VisibilityCpu} pass_mask={Sample.PassMask} resolution_pct={Sample.Resolution} virtual_pages={Sample.VirtualPages} mode={計り方}");
    }
}
