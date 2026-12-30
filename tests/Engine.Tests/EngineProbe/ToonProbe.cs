using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// トゥーンの影と輪郭線を、tests/ToonProbe を窓を出さずに動かした絵の点から調べる。期待値は機能票にある。
/// 場面には、骨で曲げた筒、球、計算の材質の球が、左から並ぶ。背景は青、輪郭線は赤、明るい所は灰色、影は紫になる。
/// </summary>
internal static class ToonProbe{
    /// <summary>物ごとの、絵の左右の範囲。</summary>
    private static readonly (string Name,int Left,int Right)[]Objects=[("bent",60,340),("ball",340,600),("program",600,860)];

    internal static JsonObject Windows(){
        var Folder=Directory.CreateTempSubdirectory("toon-probe-").FullName;
        try{
            var Names=new[]{"on","off","far","dark"};
            var Pictures=Names.ToDictionary(static Name=>Name,Name=>GameRun.Start(Folder,"ToonProbe",20,60,("TOON_PROBE",Name)).Picture());
            var On=Pictures["on"];
            var Result=new JsonObject();
            foreach(var (Name,Left,Right) in Objects){
                var Body=Points(On,Left,Right).Where(At=>KindOf(On.At(At.X,At.Y))==Kind.Body).ToArray();
                // 境目の真上の数画素は中間の色になるので、多い 2 色のほかの画素の割合で見る。
                Result[Name+"OffTonePercent"]=100.0-100.0*Body.GroupBy(At=>On.At(At.X,At.Y)).Select(static Group=>Group.Count()).OrderDescending().Take(2).Sum()/Math.Max(Body.Length,1);
                Result[Name+"ShadePercent"]=100.0*Body.Count(At=>IsShade(On.At(At.X,At.Y)))/Math.Max(Body.Length,1);
                Result[Name+"Gaps"]=Body.Count(At=>Around(1).Any(Step=>KindOf(On.At(At.X+Step.X,At.Y+Step.Y))==Kind.Background));
                Result[Name+"StrayLines"]=Points(On,Left,Right).Count(At=>KindOf(On.At(At.X,At.Y))==Kind.Line&&!Around(7).Any(Step=>KindOf(On.At(At.X+Step.X,At.Y+Step.Y))==Kind.Body));
            }
            // 曲がっていなければ、筒の幅は太さと同じ約 65 画素になる。
            var Bent=Points(On,60,340).Where(At=>KindOf(On.At(At.X,At.Y))==Kind.Body).ToArray();
            Result["bentWidthPixels"]=Bent.Length==0?0:Bent.Max(static At=>At.X)-Bent.Min(static At=>At.X)+1;
            // 球の輪郭線の太さは、線の面積を、線の真ん中の円周で割って求める。
            var Near=LineWidth(On,340,600);
            Result["ballLinePixels"]=Near;
            Result["farLineRatio"]=Near==0?0:LineWidth(Pictures["far"],408,552)/Near;
            Result["changedPixelsWhenOff"]=Changed(PngImage.Read(File.ReadAllBytes(Path.Combine(GameRun.Root(),"features","rendering.toon","off.png"))),Pictures["off"]);
            Result["brightPixelsWhenDark"]=Points(Pictures["dark"],60,860).Count(At=>{
                var (R,G,B)=Pictures["dark"].At(At.X,At.Y);
                return Math.Max(R,G)>4&&KindOf((R,G,B))!=Kind.Background;
            });
            return Result;
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    private enum Kind{Background,Line,Body}

    private static Kind KindOf((int R,int G,int B)Color){
        if(Color.R>Color.G+60&&Color.R>Color.B+60){return Kind.Line;}
        if(Color.B>Color.R+90){return Kind.Background;}
        return Kind.Body;
    }

    private static bool IsShade((int R,int G,int B)Color)=>Color.B>Color.G+20;

    private static IEnumerable<(int X,int Y)>Points(PngImage Image,int Left,int Right){
        for(var Y=10;Y<Image.Height-10;Y++){
            for(var X=Left;X<Right;X++){yield return (X,Y);}
        }
    }

    private static IEnumerable<(int X,int Y)>Around(int Size){
        for(var Y=-Size;Y<=Size;Y++){
            for(var X=-Size;X<=Size;X++){yield return (X,Y);}
        }
    }

    private static double LineWidth(PngImage Image,int Left,int Right){
        var Kinds=Points(Image,Left,Right).Select(At=>KindOf(Image.At(At.X,At.Y))).ToArray();
        double Line=Kinds.Count(static Value=>Value==Kind.Line);
        double Body=Kinds.Count(static Value=>Value==Kind.Body);
        // 内側の半径 r と外側の半径 R の差。
        return Math.Sqrt((Body+Line)/Math.PI)-Math.Sqrt(Body/Math.PI);
    }

    /// <summary>GPU の種類による丸めの差は、違いに数えない。</summary>
    private static int Changed(PngImage Before,PngImage After){
        if(Before.Width!=After.Width||Before.Height!=After.Height){return int.MaxValue;}
        return Points(Before,0,Before.Width).Count(At=>{
            var (A,B)=(Before.At(At.X,At.Y),After.At(At.X,At.Y));
            return Math.Abs(A.R-B.R)>8||Math.Abs(A.G-B.G)>8||Math.Abs(A.B-B.B)>8;
        });
    }
}
