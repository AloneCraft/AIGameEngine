using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// カメラが向きを変えずに離れた場所へ飛んだとき、前の場所の絵が残らないかを、tests/CameraCutProbe で測る。
/// 飛んだ先では、画面の全部が 1 色の空になる。左上の画素との違い（256 段階の最大）が、残った絵である。
/// </summary>
internal static class CameraCutProbe{
    /// <summary>この回の更新で飛ぶ。<see cref="After"/> コマ目の絵は、飛んでから 3 コマほど後。</summary>
    private const int JumpTick=30,After=32;
    private static readonly (string Name,int Frames,(string,string)[]Settings)[]Shots=[
        ("floorLevels",After,[]),
        ("jumpMaximumLevels",After,[("CUT_PROBE_TICK",$"{JumpTick}")]),
        // 自動実行でカメラの場所を置き換えたときは、1 コマ目から置き換えた場所で描く。
        ("firstFrameMaximumLevels",1,[("CGE_AUTOMATION_CAMERA","0,60,0,0,0")]),
        ("secondFrameMaximumLevels",2,[("CGE_AUTOMATION_CAMERA","0,60,0,0,0")]),
    ];

    internal static JsonObject Pictures()=>EffectVolumeProbe.InFolder(static Folder=>{
        var Levels=new int[Shots.Length];
        Parallel.For(0,Shots.Length,new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount/2,1,4)},Index=>{
            Levels[Index]=Farthest(GameRun.Start(Folder,"CameraCutProbe",Shots[Index].Frames,1,Shots[Index].Settings).Picture());
        });
        var Result=new JsonObject();
        for(var Index=0;Index<Shots.Length;Index++){Result[Shots[Index].Name]=Levels[Index];}
        return Result;
    });
    private static int Farthest(PngImage Shot){
        var Sky=Shot.At(0,0);
        var Worst=0;
        for(var Y=0;Y<Shot.Height;Y++){
            for(var X=0;X<Shot.Width;X++){
                var (R,G,B)=Shot.At(X,Y);
                Worst=Math.Max(Worst,Math.Max(Math.Abs(R-Sky.R),Math.Max(Math.Abs(G-Sky.G),Math.Abs(B-Sky.B))));
            }
        }
        return Worst;
    }
}
