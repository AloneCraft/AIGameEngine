using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>tests/CameraProbe のカメラを回し、回転のとおりの向きで写るかを、回さない絵との差で調べる。</summary>
internal static class CameraTurnProbe{
    /// <summary>回した名残（前のコマを混ぜる処理）が消えるまで待つ。</summary>
    private const int Frames=120;

    internal static JsonObject Windows()=>EffectVolumeProbe.InFolder(static Folder=>{
        PngImage Take(string Turn)=>GameRun.Start(Folder,"CameraProbe",Frames,Frames,("CAMERA_PROBE","perspective"),("CAMERA_TURN",Turn)).Picture();
        var Turns=new[]{string.Empty,"away","back","slight"};
        var Pictures=new PngImage[Turns.Length];
        Parallel.For(0,Turns.Length,Index=>Pictures[Index]=Take(Turns[Index]));
        return new(){
            // 0 でなければ、回す試験になっている。
            ["awayChangedPixels"]=EffectVolumeProbe.Changed(Pictures[0],Pictures[1]),
            // 回転を 0 に戻した後は、回さなかった絵と同じになる。
            ["backChangedPixels"]=EffectVolumeProbe.Changed(Pictures[0],Pictures[2]),
            // 0 に近い回転も、絵に出る。
            ["slightChangedPixels"]=EffectVolumeProbe.Changed(Pictures[0],Pictures[3])
        };
    });
}
