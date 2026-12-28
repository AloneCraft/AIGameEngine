using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// tests/MaterialProgramProbe を動かし、画面 UI の、後ろをぼかす箱、画面の写し、材質で塗る絵の色を、場面（ScreenProbe.cs）の数から手で計算した値と比べる。
/// ぼかしは、標準偏差の <see cref="Reach"/> 倍で打ち切った正規分布の重みを使う。境目から標準偏差の k 倍離れた所の明るさは、その重みの k までの割合になる。
/// </summary>
internal static class ScreenBackdropProbe{
    private const int Edge=960;
    private const int Blur=60;
    private const double Reach=1.5;
    private static readonly double[] Steps=[-2.5,-1.5,-1,-0.5,0,0.5,1,1.5,2.5];

    /// <summary>計算した色と違う点の数を返す。許す差は、ぼかしが 1 画素のずれと端の打ち切りの分、ほかは色の丸めの分だけ。</summary>
    internal static JsonObject Picture()=>EffectVolumeProbe.InFolder(static Folder=>{
        var Picture=GameRun.Start(Folder,"MaterialProgramProbe",60,1,("MATERIAL_PROBE","screen")).Picture();
        var Scale=Picture.Height/1080.0;
        var Points=0;
        var Wrong=new JsonArray();
        // 場所は、1920×1080 の画面の点。
        void Expect(string Name,double X,double Y,(double R,double G,double B) Want,double Limit){
            Points++;
            var Got=Picture.At((int)(X*Scale),(int)(Y*Scale));
            var Away=Math.Max(Math.Abs(Got.R-Want.R),Math.Max(Math.Abs(Got.G-Want.G),Math.Abs(Got.B-Want.B)));
            if(Away>Limit){Wrong.Add(FormattableString.Invariant($"{Name}（{X}, {Y}）が {Got}。計算では {Want}、許す差は {Limit}"));}
        }
        foreach(var (Name,Y) in new[]{("ぼかした箱",150),("ぼかした写し",960)}){
            foreach(var Step in Steps){
                var Level=Blurred(Step);
                Expect(Name,Edge+Step*Blur,Y,(Level,Level,Level),5);
            }
        }
        Expect("ぼかした箱の左の外",470,150,(0,0,0),1);
        Expect("ぼかした箱の右の外",1450,150,(255,255,255),1);
        Expect("ぼかした箱の上の赤",530,50,(255,0,0),1);
        Expect("赤のすぐ外",570,50,(0,0,0),3);
        Expect("明暗を逆にした黒",150,500,(255,255,255),2);
        Expect("明暗を逆にした緑",300,500,(255,0,255),2);
        Expect("写した後の青は入らない",700,500,(255,255,255),2);
        Expect("明暗を逆にした白",1050,500,(0,0,0),2);
        Expect("材質の外の白",1150,500,(255,255,255),1);
        Expect("色と濃さを掛けた材質",200,750,(127.5,64,0),3);
        return new(){["points"]=Points,["wrong"]=Wrong.Count,["wrongPoints"]=Wrong};
    });

    /// <summary>黒と白の境目から、標準偏差の <paramref name="K"/> 倍だけ白の側へ離れた所の明るさ。</summary>
    private static double Blurred(double K)=>255*Share(-Reach,Math.Clamp(K,-Reach,Reach))/Share(-Reach,Reach);

    /// <summary>正規分布の密度を足し合わせる（シンプソンの公式）。分母も同じ和なので、係数は要らない。</summary>
    private static double Share(double From,double To){
        const int Parts=1000;
        var Width=(To-From)/Parts;
        var Sum=0.0;
        for(var Index=0;Index<=Parts;Index++){
            var At=From+Width*Index;
            var Weight=2;
            if(Index%2==1){Weight=4;}
            if(Index is 0 or Parts){Weight=1;}
            Sum+=Weight*Math.Exp(-At*At/2);
        }
        return Sum*Width/3;
    }
}
