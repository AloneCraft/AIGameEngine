using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>測定を一つ行い、<c>{"measures":{名前:値}}</c> をファイルに書く。合否は決めない。</summary>
internal static class Program{
    private static readonly Dictionary<string,Func<JsonObject>> Probes=new(){
        ["camera.orthographic"]=CameraProbe.Windows,
        ["camera.orthographic-web"]=CameraProbe.Web,
        ["camera.turn"]=CameraTurnProbe.Windows,
        ["effects.pictures"]=EffectProbe.Pictures,
        ["effects.cost"]=EffectProbe.Cost,
        ["effects.portable"]=EffectPortableProbe.Pictures,
        ["effects.sources"]=EffectSourcesProbe.Pictures,
        ["effects.volume"]=EffectVolumeProbe.Pictures,
        ["effects.volume-cost"]=EffectVolumeProbe.Cost,
        ["effects.sequence"]=EffectSequenceProbe.Pictures,
        ["effects.recipe"]=EffectRecipeProbe.Pictures,
        ["effects.splash"]=EffectSplashProbe.Pictures,
        ["effects.splash-cost"]=EffectSplashProbe.Cost,
        ["effects.values"]=EffectValuesProbe.Translations,
        ["lighting.phenomena"]=LightingProbe.Phenomena,
        ["lighting.jump"]=LightingProbe.Jump,
        ["lighting.pictures"]=LightingProbe.Pictures,
        ["lighting.record"]=LightingProbe.Record,
        ["lighting.cost-point"]=LightingProbe.CostPoint,
        ["lighting.cost-sun"]=LightingProbe.CostSun,
        ["rendering.canvas"]=MaterialProgramProbe.Canvas,
        ["rendering.canvas-programs"]=MaterialProgramProbe.Programs,
        ["rendering.canvas-entries"]=MaterialProgramProbe.Entries,
        ["rendering.pixel-look"]=PixelLookProbe.Windows,
        ["rendering.pixel-look-scroll"]=PixelLookProbe.Scroll,
        ["rendering.pixel-look-web"]=PixelLookProbe.Web,
        ["rendering.toon"]=ToonProbe.Windows,
        ["sample.side-scroller-web"]=SideScrollerProbe.Web,
        ["physics.gravity-cost"]=GravityProbe.Cost,
        ["physics.gravity-hashes"]=GravityProbe.Compare,
        ["physics.gravity-readers"]=GravityProbe.Readers,
        ["physics.gravity-source-motion"]=GravitySourceProbe.Motion,
        ["physics.gravity-source-rules"]=GravitySourceProbe.Rules,
        ["physics.gravity-source-workers"]=GravitySourceProbe.Workers,
        ["physics.gravity-record"]=GravityProbe.Record,
        ["physics.free-fall"]=PhysicsProbe.FreeFall,
        ["physics.worker-count"]=PhysicsProbe.WorkerCount,
        ["ui.menu"]=UiMenuProbe.Windows,
        ["ui.menu-cost"]=UiMenuProbe.Cost,
        ["ui.binding"]=UiBindingProbe.Windows,
        ["ui.binding-cost"]=UiBindingProbe.Cost,
        ["ui.binding-build"]=UiBindingProbe.Build,
        ["ui.shapes"]=UiShapesProbe.Windows,
        ["ui.shapes-cost"]=UiShapesProbe.Cost,
        ["ui.motion"]=UiMotionProbe.Windows,
        ["ui.motion-cost"]=UiMotionProbe.Cost,
        ["ui.scene"]=UiSceneProbe.Windows,
        ["ui.scene-hold"]=UiSceneProbe.Hold,
        ["ui.scene-cost"]=UiSceneProbe.Cost,
        ["studio.cli"]=StudioCliProbe.Run,
        ["studio.cli-unsaved"]=StudioUnsavedMapProbe.Run,
        ["studio.cli-busy"]=StudioBusyProbe.Run
    };

    private static int Main(string[] Args){
        if(Environment.GetEnvironmentVariable(StudioBusyProbe.PretendVariable) is {Length:>0} Signals){return StudioBusyProbe.Pretend(Signals);}
        if(Args is not [var Name,var Output]||!Probes.TryGetValue(Name,out var Probe)){
            Console.Error.WriteLine("使い方: EngineProbe 測定名 出力ファイル\n測定名: "+string.Join("、",Probes.Keys));
            return 2;
        }
        var Text=new JsonObject{["measures"]=Probe()}.ToJsonString(new JsonSerializerOptions{WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        File.WriteAllText(Output,Text);
        Console.WriteLine(Text);
        return 0;
    }
}
