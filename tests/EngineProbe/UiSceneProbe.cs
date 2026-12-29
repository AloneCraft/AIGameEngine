using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 画面全体の飾りと、止めた画面を、絵から調べる。
/// 開く動きは 3 フレーム目から。切り口は 0.26 秒、項目は最後が 0.38 秒で出そろう。「ファイル」は 40 フレーム目に開き、人物は 0.35 秒で動く。
/// </summary>
internal static class UiSceneProbe{
    /// <summary>開く途中、出そろった所（0.4 秒）、その後、人物が動く途中、動き終わり。</summary>
    private const int Early=6,Opened=27,Later=38,Turning=48,Turned=66;
    private const int GoldRow=1000;

    internal static JsonObject Windows(){
        var Run=UiGameRun.Start(new Dictionary<string,string>{["UI_PROBE"]="never",["UI_SCENE"]="cut"},Early,Opened,Later,Turning,Turned);
        var Again=UiGameRun.Start(new Dictionary<string,string>{["UI_PROBE"]="never",["UI_SCENE"]="cut"},Early,Turning);
        var Never=UiGameRun.Start(new Dictionary<string,string>{["UI_PROBE"]="never"},Later);
        int[] Edges=[..Run.Frames.Select(EdgeOf)];
        var (Before,Half,After)=(GoldOf(Run.Frames[2]),GoldOf(Run.Frames[3]),GoldOf(Run.Frames[4]));
        return new(){
            ["changedPixelsBetweenRuns"]=UiGameRun.Changed(Run.Frames[0],Again.Frames[0])+UiGameRun.Changed(Run.Frames[3],Again.Frames[1]),
            ["problems"]=int.Parse(Run.Words("SCENE problems ")[2],CultureInfo.InvariantCulture),
            // 白が見え始めるのは、黒い縁の右の線から。線は (1064,-40) と (724,1120) を通る。
            ["edgeError"]=Math.Abs(Edges[2]-EdgeAt(GoldRow)),
            ["edgeIsMovingEarly"]=Edges[0]-Edges[2]>200?1:0,
            ["edgeIsSettledAfter24Frames"]=Edges[1]==Edges[2]?1:0,
            // 絵の中の星は (230,620)。絵の左上は、ふだん (1120,90)。
            ["figureError"]=Distance(Before,(1120+230,90+620)),
            ["turnedFigureError"]=Distance(After,TurnedAt()),
            ["figureIsBetween"]=Half.X<Before.X-20&&Half.X>After.X+20?1:0,
            ["behindError"]=BehindError(Run.Frames[2],Never.Frames[0])
        };
    }

    /// <summary>止めている間の絵。63 フレーム目に開き、72 で閉じる。赤い箱は、ずっと右へ進んでいる。</summary>
    internal static JsonObject Hold(){
        var Run=UiGameRun.Start(new Dictionary<string,string>{["UI_PROBE"]="never",["UI_SCENE"]="hold"},15,62,64,67,71,78);
        // 描く点が 6 画素の大きさなので、離れた 2 枚で速さを測る。
        var (First,Speed)=(RedOf(Run.Frames[0]),(RedOf(Run.Frames[1])-RedOf(Run.Frames[0]))/47);
        double At(int Frame)=>First+(Frame-15)*Speed;
        return new(){
            ["movesBefore"]=UiGameRun.Changed(Run.Frames[0],Run.Frames[1])>200?1:0,
            ["changedPixelsWhileHeld"]=UiGameRun.Changed(Run.Frames[2],Run.Frames[3])+UiGameRun.Changed(Run.Frames[3],Run.Frames[4]),
            ["menuIsVisible"]=UiGameRun.Changed(Run.Frames[1],Run.Frames[4])>20000?1:0,
            // 箱はいつも同じ速さで右へ進む。止めている間は開いた時の場所、閉じたら進んだ場所に出る。
            ["heldBoxError"]=Math.Round(Math.Abs(RedOf(Run.Frames[4])-At(63)),1),
            ["boxErrorAfterClosing"]=Math.Round(Math.Abs(RedOf(Run.Frames[5])-At(78)),1),
            ["boxSpeed"]=Math.Round(Speed,1)
        };
    }

    internal static JsonObject Cost(){
        var Words=UiGameRun.Start(new Dictionary<string,string>{["UI_PROBE"]="never",["UI_SCENE"]="cut",["UI_SCENE_COST"]="1"},44).Words("SCENE cost ");
        return new(){
            ["cutSceneMilliseconds"]=double.Parse(Words[2],CultureInfo.InvariantCulture),
            ["cutSceneDraws"]=int.Parse(Words[3],CultureInfo.InvariantCulture)
        };
    }

    private static int EdgeAt(int Row)=>(int)Math.Round(1064-340.0*(Row+40)/1160);

    /// <summary>紙の白が、右端まで続き始める所。柄の星と人物は、灰色と黒なので数えない。</summary>
    private static int EdgeOf(PngImage Image){
        for(var X=0;X+24<Image.Width;X++){
            if(Enumerable.Range(X,24).All(Next=>UiGameRun.Near(Image.At(Next,GoldRow),(245,245,245)))){return X;}
        }
        return Image.Width;
    }

    /// <summary>金の星の中央。</summary>
    private static (double X,double Y) GoldOf(PngImage Image)=>CenterOf(Image,static Color=>Color is {R:>0xD0,G:>0x90 and <0xD0,B:<0x40});

    private static (double X,double Y) CenterOf(PngImage Image,Func<(int R,int G,int B),bool> Is){
        double Across=0,Down=0;
        var Count=0;
        for(var Y=0;Y<Image.Height;Y++){
            for(var X=0;X<Image.Width;X++){
                if(!Is(Image.At(X,Y))){continue;}
                (Across,Down,Count)=(Across+X,Down+Y,Count+1);
            }
        }
        if(Count==0){return (0,0);}
        return (Across/Count,Down/Count);
    }

    private static double RedOf(PngImage Image)=>CenterOf(Image,static Color=>Color.R>120&&Color.G<Color.R/2&&Color.B<Color.R/2).X;

    /// <summary>「ファイル」の姿：絵の中央 (380,500) を中心に、1.15 倍、左へ 6 度回し、左上を (900,60) へ置く。</summary>
    private static (double X,double Y) TurnedAt(){
        var Angle=-6*Math.PI/180;
        var (X,Y)=((230-380)*1.15,(620-500)*1.15);
        return (900+380+X*Math.Cos(Angle)-Y*Math.Sin(Angle),60+500+X*Math.Sin(Angle)+Y*Math.Cos(Angle));
    }

    private static double Distance((double X,double Y) One,(double X,double Y) Other)=>Math.Round(Math.Sqrt(Math.Pow(One.X-Other.X,2)+Math.Pow(One.Y-Other.Y,2)),1);

    /// <summary>字の重なっていない、壁、赤い箱、緑の箱の上。明るさの重みで白黒にしてから、赤 (230,0,18) を掛けた色との、一番大きい差。</summary>
    private static double BehindError(PngImage Stained,PngImage Usual){
        var Worst=0.0;
        foreach(var (Left,Top) in new[]{(20,20),(220,300),(600,700)}){
            for(var Index=0;Index<225;Index++){
                var (X,Y)=(Left+Index%15*4,Top+Index/15*4);
                var (Color,From)=(Stained.At(X,Y),Usual.At(X,Y));
                var Grey=0.2126*From.R+0.7152*From.G+0.0722*From.B;
                Worst=Math.Max(Worst,Math.Max(Math.Abs(Color.R-Grey*230/255),Math.Max(Color.G,Math.Abs(Color.B-Grey*18/255))));
            }
        }
        return Math.Round(Worst,1);
    }
}
