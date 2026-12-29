using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>測定を一つ行い、<c>{"measures":{名前:値}}</c> をファイルに書く。合否は決めない。</summary>
internal static class Program{
    private static readonly Dictionary<string,Func<JsonObject>> Probes=new(){
        ["antialias.pictures"]=AntiAliasingProbe.Pictures,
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
        ["lighting.emissive-once"]=EmissiveLightProbe.Once,
        ["lighting.emissive-kept"]=EmissiveLightProbe.Kept,
        ["lighting.emissive-unchanged"]=EmissiveLightProbe.Unchanged,
        ["lighting.emissive-record"]=EmissiveLightProbe.Record,
        ["lighting.sized-cards"]=SizedLightProbe.Cards,
        ["lighting.sized-probes"]=SizedLightProbe.Probes,
        ["lighting.sized-leaks"]=SizedLightProbe.Leaks,
        ["rendering.pixel-look"]=PixelLookProbe.Windows,
        ["rendering.pixel-look-scroll"]=PixelLookProbe.Scroll,
        ["rendering.pixel-look-web"]=PixelLookProbe.Web,
        ["rendering.toon"]=ToonProbe.Windows,
        ["sample.side-scroller-web"]=SideScrollerProbe.Web,
        ["fluid.dam"]=WaterProbe.Dam,
        ["fluid.still"]=WaterProbe.Still,
        ["fluid.conservation"]=WaterProbe.Conservation,
        ["fluid.seiche"]=WaterProbe.Seiche,
        ["fluid.slope"]=WaterProbe.Slope,
        ["fluid.resting"]=WaterProbe.Resting,
        ["fluid.edge"]=WaterProbe.Edge,
        ["fluid.lanes"]=WaterProbe.Lanes,
        ["fluid.game"]=WaterProbe.Game,
        ["fluid.precision"]=WaterProbe.Precision,
        ["fluid.speed"]=WaterProbe.Speed,
        ["fluid.float-depth"]=FloatProbe.Depth,
        ["fluid.float-drift"]=FloatProbe.Drift,
        ["fluid.float-upright"]=FloatProbe.Upright,
        ["fluid.float-light"]=FloatProbe.Light,
        ["fluid.float-speed"]=FloatProbe.Speed,
        ["fluid.float-game"]=FloatProbe.Game,
        ["fluid.gate-cells"]=GateProbe.Cells,
        ["fluid.gate-closed"]=GateProbe.Closed,
        ["fluid.gate-moving"]=GateProbe.Moving,
        ["fluid.gate-gap"]=GateProbe.Gap,
        ["fluid.gate-speed"]=GateProbe.Speed,
        ["fluid.gate-game"]=GateProbe.Game,
        ["fluid.wave-rise"]=WaveProbe.Rise,
        ["fluid.wave-spread"]=WaveProbe.Spread,
        ["fluid.wave-moving"]=WaveProbe.Moving,
        ["fluid.wave-push"]=WaveProbe.Push,
        ["fluid.wave-speed"]=WaveProbe.Speed,
        ["fluid.wave-game"]=WaveProbe.Game,
        ["fluid.look-shape"]=LookProbe.Shape,
        ["fluid.look-panel"]=LookProbe.Panel,
        ["fluid.look-image"]=LookProbe.Image,
        ["numerics.fixed64-speed"]=NumericsProbe.Fixed64Speed,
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
        ["ui.studio-vertices"]=UiStudioProbe.Vertices,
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
        ["ui.migrate"]=UiMigrateProbe.Compare,
        ["ui.migrate-short"]=UiMigrateProbe.CompareShort,
        ["ui.migrate-build"]=UiMigrateProbe.Build,
        ["ui.migrate-record"]=UiMigrateProbe.Record,
        ["ui.portable-web"]=UiPortableProbe.Web,
        ["ui.portable-android"]=UiPortableProbe.Android,
        ["import.texture-compression"]=TextureCompressionProbe.Run,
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
