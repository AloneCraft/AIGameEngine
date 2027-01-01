using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 材質の計算で動かした頂点が、続くコマの重ね合わせで乱れないかを、tests/MaterialMotionProbe で測る。
/// 正解の絵は、重ねずに縦横 4 倍で描いた同じコマを、線形の明るさで平均して縮めたもの。同じ動きを物の位置で付けた絵とも比べる。
/// </summary>
internal static class MaterialMotionProbe{
    private const int Width=480,Height=270,Scale=4,Frames=75;

    internal static JsonObject Pictures()=>EffectVolumeProbe.InFolder(static Folder=>{
        string[]Modes=["still","object","material","wave"];
        var Shots=new PngImage[Modes.Length*2];
        Parallel.For(0,Shots.Length,new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount/2,1,4)},Index=>{
            var Large=Index%2;
            var Times=1+Large*(Scale-1);
            var Run=GameRun.Start(Folder,"MaterialMotionProbe",Frames,1,("MOTION_PROBE",Modes[Index/2]),("MOTION_PROBE_BLEND",$"{1-Large}"),("MOTION_PROBE_SIZE",$"{Width*Times}x{Height*Times}"));
            Shots[Index]=Run.Picture();
            if((Shots[Index].Width,Shots[Index].Height)!=(Width*Times,Height*Times)){throw new InvalidOperationException("窓の大きさが違います。");}
            var Keep=Environment.GetEnvironmentVariable("MOTION_PROBE_PICTURES");
            if(!string.IsNullOrEmpty(Keep)){File.Copy(Run.PicturePath,Path.Combine(Directory.CreateDirectory(Keep).FullName,$"{Modes[Index/2]}-{Large}.png"),true);}
        });
        var Result=new JsonObject();
        for(var Index=0;Index<Modes.Length;Index++){
            var Exact=Shrink(Shots[Index*2+1]);
            var (Inside,Outside,Worst)=Compare(Exact,Shots[Index*2]);
            Result[Modes[Index]+"BallPsnr"]=Inside;
            Result[Modes[Index]+"WallMeanLevels"]=Outside;
            Result[Modes[Index]+"WallMaximumLevels"]=Worst;
        }
        return Result;
    });

    /// <summary>球とその輪郭の PSNR（dB）と、輪郭の外の壁が正解から外れた量（256 段階の平均と最大）。壁は、球から 2～24 画素の所だけを見る。</summary>
    private static (double Ball,double WallMean,double WallMaximum)Compare(double[,]Exact,PngImage Shot){
        var Wall=Exact[2,2];
        var Near=new bool[Width,Height];
        var Around=new bool[Width,Height];
        for(var Y=0;Y<Height;Y++){
            for(var X=0;X<Width;X++){
                if(Exact[X,Y]-Wall<3){continue;}
                Mark(Near,X,Y,1);
                Mark(Around,X,Y,24);
            }
        }
        var (Squares,Pixels,Total,Count,Worst)=(0d,0,0d,0,0d);
        for(var Y=0;Y<Height;Y++){
            for(var X=0;X<Width;X++){
                var Difference=Math.Abs(Exact[X,Y]-Shot.At(X,Y).G);
                if(Near[X,Y]){
                    Squares+=Difference*Difference;
                    Pixels++;
                }else if(Around[X,Y]){
                    Total+=Difference;
                    Count++;
                    Worst=Math.Max(Worst,Difference);
                }
            }
        }
        if(Pixels<1000||Count==0){throw new InvalidDataException("球が写っていません。");}
        return (Math.Round(10*Math.Log10(255d*255d/Math.Max(Squares/Pixels,1e-9)),2),Math.Round(Total/Count,3),Math.Round(Worst,1));
    }
    private static void Mark(bool[,]Map,int X,int Y,int Reach){
        for(var V=Math.Max(Y-Reach,0);V<=Math.Min(Y+Reach,Height-1);V++){
            for(var U=Math.Max(X-Reach,0);U<=Math.Min(X+Reach,Width-1);U++){Map[U,V]=true;}
        }
    }

    private static double[,]Shrink(PngImage Image){
        var Result=new double[Width,Height];
        for(var Y=0;Y<Height;Y++){
            for(var X=0;X<Width;X++){
                var Total=0d;
                for(var V=0;V<Scale;V++){
                    for(var U=0;U<Scale;U++){Total+=Math.Pow(Image.At(X*Scale+U,Y*Scale+V).G/255d,2.2);}
                }
                Result[X,Y]=Math.Pow(Total/(Scale*Scale),1/2.2)*255d;
            }
        }
        return Result;
    }
}
