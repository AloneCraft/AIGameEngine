using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace CSharpGameEngine.Entities;
// Only Studio-launched processes own this control channel. ECS state is touched on the game thread.
internal sealed partial class StudioPlayback {
    private sealed record PlaybackReport(
        [property:JsonPropertyName("tick")] ulong Tick,
        [property:JsonPropertyName("playback")] string Playback,
        [property:JsonPropertyName("world")] WorldStatistics World);

    [JsonSerializable(typeof(PlaybackReport))]
    private sealed partial class PlaybackJsonContext:JsonSerializerContext;
    private readonly ConcurrentQueue<string> Commands=new();
    private bool Report;
    internal static StudioPlayback? Open(){
        if(!OperatingSystem.IsWindows()||Environment.GetEnvironmentVariable("AIGE_STUDIO_PLAYBACK")!="1"||!Console.IsInputRedirected){return null;}
        var Channel=new StudioPlayback();
        _=Task.Run(async ()=>{
            if(OperatingSystem.IsWindows()){while(await Console.In.ReadLineAsync() is {} Line){Channel.Commands.Enqueue(Line);}}
        });
        return Channel;
    }
    internal void BeforeFrame(ref State State){
        if(!this.Commands.TryDequeue(out var Command)){return;}
        switch(Command){
            case "pause":State.PauseSimulation();break;
            case "step":State.StepSimulation();break;
            case "resume":State.ResumeSimulation();break;
            case "state":break;
            case "stop":State.Enabled=false;break;
            default:return;
        }
        this.Report=true;
    }
    internal void AfterFrame(ref State State){
        if(!this.Report){return;}
        this.Report=false;
        var Snapshot=new PlaybackReport(State.FixedTick,State.PlaybackState.ToString(),State.World.GetStatistics());
        Console.WriteLine("AIGE_STATE "+JsonSerializer.Serialize(Snapshot,PlaybackJsonContext.Default.PlaybackReport));
    }
}
