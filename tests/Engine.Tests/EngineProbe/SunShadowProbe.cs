using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 太陽の段付きの影の、届く距離と 1 段の細かさ。tests/SunShadowProbe を窓を出さずに動かし、絵の点を手計算と比べる。
/// 太陽の高さは 72 度で、影は画面の上へ伸びる。梁は厚さ 0.1 m、幅 4 m で、高さ 3 m の所に 10 度回して置いてある。
/// </summary>
internal static class SunShadowProbe{
    private const int Frames=30;
    private const double Height=9,Turn=10*Math.PI/180,Cotangent=0.3249197;
    /// <summary>画面の中央の列で、影の縁がある前後の位置[m]。梁の上の面の縁が落とす影の端。</summary>
    private static readonly double Edge=2/Math.Cos(Turn)+3.05*Cotangent;

    internal static JsonObject Windows(){
        var Folder=Directory.CreateTempSubdirectory("sun-shadow-probe-").FullName;
        try{
            var Result=new JsonObject{["expectedEdgeMeters"]=Math.Round(Edge,4)};
            foreach(var (Name,Soft) in new[]{("hard","0"),("soft","1")}){
                foreach(var Resolution in (int[])[512,1024,2048]){
                    var (Place,Width)=Measure(Run(Folder,("SUN_SHADOW_RESOLUTION",Text(Resolution)),("SUN_SHADOW_SOFT",Soft)).Picture());
                    Result[$"{Name}{Resolution}EdgeErrorMeters"]=Math.Round(Place-Edge,4);
                    Result[$"{Name}{Resolution}EdgeWidthMeters"]=Math.Round(Width,4);
                }
            }
            var Plain=Run(Folder).Picture();
            Result["changedPixelsWhenDefault"]=Changed(Plain,Run(Folder,("SUN_SHADOW_DISTANCE","200"),("SUN_SHADOW_RESOLUTION","512")).Picture());
            // 動いている途中で細かさを変えても、初めからその細かさだったときと同じ絵になる。
            var Fine=Run(Folder,("SUN_SHADOW_RESOLUTION","2048")).Picture();
            Result["changedPixelsWhenSwitched"]=Changed(Fine,Run(Folder,("SUN_SHADOW_RESOLUTION","2048"),("SUN_SHADOW_AFTER","10")).Picture());
            Result["farShadowDefault"]=Far(Run(Folder,("SUN_SHADOW_VIEW","far")).Picture());
            Result["farShadow1000"]=Far(Run(Folder,("SUN_SHADOW_VIEW","far"),("SUN_SHADOW_DISTANCE","1000")).Picture());
            // 使えない値は、影の設定をまとめて既定に戻して動き続ける。
            Result["changedPixelsWhenInvalid"]=Changed(Plain,Run(Folder,("SUN_SHADOW_RESOLUTION","700")).Picture());
            return Result;
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    private static string Text(int Value)=>Value.ToString(CultureInfo.InvariantCulture);
    private static GameRun Run(string Folder,params (string Name,string Value)[]Settings)=>GameRun.Start(Folder,"SunShadowProbe",Frames,Frames,Settings);
    private static double Light(PngImage Image,double X,double Y){
        var (R,G,B)=Image.At((int)X,(int)Y);
        return R+G+B;
    }

    /// <summary>影の縁の前後の位置と、縁に直角な幅（明るさが 1 割から 9 割へ変わる間）[m]。中央から左右に同じ数の列で平均する。</summary>
    private static (double Place,double Width)Measure(PngImage Image){
        var Metre=Image.Height/Height;
        var (Place,Width,Columns)=(0.0,0.0,0);
        for(var X=Image.Width/2-200;X<Image.Width/2+200;X++){
            // 列ごとの縁の、手計算の位置。梁は左右のどちらへ回っていてもよいように、暗い側から明るい側へ探す。
            var Values=Enumerable.Range(0,Image.Height).Select(Y=>Light(Image,X,Y)).ToArray();
            var Bright=Values[2];
            var Top=Array.FindIndex(Values,Value=>Value<Bright*0.5);
            if(Top<0){throw new InvalidDataException("影がありません。");}
            var Dark=Values[Top..Math.Min(Values.Length,Top+(int)(0.6*Metre))].Min();
            double Cross(double Share){
                var Level=Dark+(Bright-Dark)*Share;
                var Y=Array.FindIndex(Values,Value=>Value<=Level);
                return Y-1+(Values[Y-1]-Level)/(Values[Y-1]-Values[Y]);
            }
            Place+=(Image.Height/2.0-0.5-Cross(0.5))/Metre;
            Width+=(Cross(0.1)-Cross(0.9))/Metre*Math.Cos(Turn);
            Columns++;
        }
        return (Place/Columns,Width/Columns);
    }

    /// <summary>高さ 60 m の塔の影の中の明るさを、日なたの明るさで割った値。影が無ければ 1。</summary>
    private static double Far(PngImage Image){
        var Metre=Image.Height/240.0;
        double At(double Right,double Forward)=>Light(Image,Image.Width/2.0+Right*Metre,Image.Height/2.0-Forward*Metre);
        return Math.Round(At(-100,24)/At(100,24),3);
    }

    private static int Changed(PngImage A,PngImage B){
        var Count=0;
        for(var Y=0;Y<A.Height;Y++){
            for(var X=0;X<A.Width;X++){if(A.At(X,Y)!=B.At(X,Y)){Count++;}}
        }
        return Count;
    }
}
