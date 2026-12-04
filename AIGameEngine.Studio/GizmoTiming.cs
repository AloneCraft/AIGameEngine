using System.Diagnostics;
using System.Diagnostics.Tracing;

namespace AIGameEngine.Studio;

[EventSource(Name="AIGameEngine-Studio-Gizmo")]
internal sealed class GizmoTiming:EventSource{
    internal static readonly GizmoTiming Log=new();

    [NonEvent]
    internal long Input(){
        if(!this.IsEnabled()){return 0;}
        var Tick=Stopwatch.GetTimestamp();
        this.Stage("input",Tick,Tick);
        return Tick;
    }

    [NonEvent]
    internal void Mark(string Phase,long InputTick){
        if(InputTick!=0&&this.IsEnabled()){this.Stage(Phase,InputTick,Stopwatch.GetTimestamp());}
    }

    [Event(1,Level=EventLevel.Informational)]
    public void Stage(string Phase,long InputTick,long Tick)=>this.WriteEvent(1,Phase,InputTick,Tick);
}
