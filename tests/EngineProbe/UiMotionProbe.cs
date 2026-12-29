using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 動きのある切り抜きの見た目を、決まったフレームで止めた絵から調べる。3 フレーム目に開き、6 で「ファイル」を開き、9 で 1 つ下を選ぶ。
/// 選んだ瞬間は、水色の三角が行の幅の 0.9 倍だけ左へ伸びる。6 フレーム（0.1 秒）で、ふだんの 0.12 倍へ戻る。
/// </summary>
internal static class UiMotionProbe{
    private static readonly Dictionary<string,string> Opened=new(){["UI_PROBE"]="open",["UI_MOTION"]="切り抜き動き"};
    private const int Selected=9,Settled=44;

    internal static JsonObject Windows(){
        var Run=UiGameRun.Start(Opened,Selected,Selected+2,Settled);
        var Again=UiGameRun.Start(Opened,Selected+2,Settled);
        var Less=UiGameRun.Start(new Dictionary<string,string>(Opened){["UI_MOTION_LESS"]="1"},Selected,Settled);
        // 15 フレーム目に閉じる。閉じる動きは 0.3 秒あまり。
        var Closing=UiGameRun.Start(new Dictionary<string,string>(Opened){["UI_PROBE"]="closed"},18,Settled);
        var Never=UiGameRun.Start(new Dictionary<string,string>{["UI_PROBE"]="never"},18,Settled);
        var Words=Run.Words("MOTION ");
        int[] Reach=[..Run.Frames.Select(LeftOf)];
        return new(){
            ["changedPixelsBetweenRuns"]=UiGameRun.Changed(Run.Frames[1],Again.Frames[0]),
            ["selectionReached"]=Words[1]=="ファイル|上書き保存"||Words[1]=="ファイル|別の窓で開く"?1:0,
            // 開く音と、1 つ下を選んだ音。エンジンが選んだ時は鳴らない。
            ["sounds"]=int.Parse(Words[3],CultureInfo.InvariantCulture),
            ["problems"]=int.Parse(Words[5],CultureInfo.InvariantCulture),
            ["triangleReachesLeft"]=Reach[2]-Reach[0]>200&&Reach[1]>Reach[0]&&Reach[1]<Reach[2]?1:0,
            ["lessMotionIsSettledAtOnce"]=Math.Abs(LeftOf(Less.Frames[0])-Reach[2])<40?1:0,
            ["lessMotionStaysStill"]=UiGameRun.Changed(Less.Frames[0],Less.Frames[1]),
            ["closingIsVisible"]=UiGameRun.Changed(Closing.Frames[0],Never.Frames[0])>5000?1:0,
            ["changedPixelsAfterClosing"]=UiGameRun.Changed(Closing.Frames[1],Never.Frames[1])
        };
    }

    /// <summary>水色が出ている、一番左の画素。無ければ絵の幅。開いている途中の、少し透けた水色も数える。</summary>
    private static int LeftOf(PngImage Image){
        for(var X=0;X<Image.Width;X++){
            for(var Y=0;Y<Image.Height;Y++){
                if(Image.At(X,Y) is {R:<0x90,G:>0xB0,B:>0xC0}){return X;}
            }
        }
        return Image.Width;
    }

    internal static JsonObject Cost(){
        var Words=UiGameRun.Start(new Dictionary<string,string>(Opened){["UI_MOTION_COST"]="1"},Settled).Words("MOTION cost ");
        return new(){
            ["movingHundredRowsMilliseconds"]=double.Parse(Words[2],CultureInfo.InvariantCulture),
            ["movingHundredRowsDraws"]=int.Parse(Words[3],CultureInfo.InvariantCulture)
        };
    }
}
