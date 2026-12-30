using System.Text.Json.Nodes;
using static AIGameEngine.EngineProbe.EffectVolumeProbe;

namespace AIGameEngine.EngineProbe;

/// <summary>作り方から焼いた石、旗、煙が、ゲームの絵に出ることを確かめる。動かすのは tests/EffectRecipeProbe。</summary>
internal static class EffectRecipeProbe{
    private const string Game="EffectRecipeProbe";
    private const int Frames=60,Ticks=1;

    internal static JsonObject Pictures()=>InFolder(static Folder=>{
        var Names=new[]{"none","rock","flag @0.7","flag @1.5","flag @4.5","smoke #0","smoke #5"};
        var Pictures=Names.AsParallel().WithDegreeOfParallelism(Math.Clamp(Environment.ProcessorCount/2,1,4))
            .Select(Name=>(Name,Picture:GameRun.Start(Folder,Game,Frames,Ticks,("EFFECT_RECIPE",Name)).Picture())).ToDictionary(static Item=>Item.Name,static Item=>Item.Picture);
        var None=Pictures["none"];
        var Flag=Pictures["flag @1.5"];
        return new(){
            ["rockPixels"]=Changed(Pictures["rock"],None),
            ["flagGreenPixels"]=Of(Flag,static (R,G,B)=>G>R*1.5&&G>B*1.5),
            ["flagMovedPixels"]=Changed(Flag,Pictures["flag @0.7"]),
            // 旗の動きは 3 秒でくり返す。
            ["flagLoopChangedPixels"]=Changed(Pictures["flag @4.5"],Flag),
            ["flamePixels"]=Of(Pictures["smoke #5"],static (R,_,B)=>R>B+60),
            ["smokeMovedPixels"]=Changed(Pictures["smoke #5"],Pictures["smoke #0"])
        };
    });

    private static int Of(PngImage Image,Func<int,int,int,bool>Is)=>Enumerable.Range(0,Image.Width*Image.Height).Count(Index=>{
        var (R,G,B)=Image.At(Index%Image.Width,Index/Image.Width);
        return Is(R,G,B);
    });
}
