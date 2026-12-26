using System.Numerics;
using CSharpGameEngine.Runtime.Windows;

namespace CSharpGameEngine.Recipes.Cook;

/// <summary>点の動きを計算し、決めた幅に収まる、少ないコマに縮める。</summary>
internal static class MotionBaker {
    /// <summary>まとめて飛ばすコマの数の上限。長くすると、確かめる時間が増える。</summary>
    private const int LongestGap=32;
    /// <param name="Worst">再生した点と、元の点の、いちばん大きい差（m）。</param>
    internal static MotionClip Bake(IMotionRecipe Recipe,RecipeFile File,out float Worst){
        var Shape=new ProceduralShape();
        var Random=File.Random();
        Recipe.Start(Shape,ref Random);
        if(Shape.ToStage(false) is not { } Mesh){ throw new RecipeException("error RCP006: The recipe made no triangle."); }
        var Frames=Join(Record(Recipe,File,[..Mesh.Positions],ref Random),File);
        var Clip=Pack(Frames,File,[..Mesh.Uvs],[..Mesh.Indices]);
        Worst=0f;
        var Shown=new Vector3[Clip.PointCount];
        for(var Frame=0;Frame<Frames.Length;Frame++){
            Clip.Sample(Frame/Clip.FramesPerSecond,Shown);
            Worst=MathF.Max(Worst,Difference(Frames[Frame],Shown));
        }
        if(Worst>File.Tolerance){ throw new InvalidOperationException($"The packed motion is {Worst} m away from the calculation."); }
        return Clip;
    }
    /// <summary>始めからの、記録するコマの点。</summary>
    internal static Vector3[][]Record(IMotionRecipe Recipe,RecipeFile File,Vector3[]Points,ref Effects.EffectRandom Random){
        var Count=CountOf(File.Seconds+File.Blend,File);
        if((long)Count*Points.Length*3>MotionClip.MostValues){ throw new RecipeException($"error RCP007: {Count} frames of {Points.Length} points are too many. Lower 'seconds', 'framesPerSecond' or the points."); }
        var Result=new Vector3[Count][];
        Result[0]=[..Points];
        var Ticks=0;
        for(var Frame=1;Frame<Count;Frame++){
            var Before=Frame*60/File.FramesPerSecond;
            while(Ticks<Before){
                Recipe.Step(Points,Ticks*RecipeFile.Step,RecipeFile.Step,ref Random);
                Ticks++;
            }
            if(Array.FindIndex(Points,static Point=>!float.IsFinite(Point.X+Point.Y+Point.Z)) is >=0 and var Lost){ throw new RecipeException($"error RCP008: Point {Lost} is not a finite place at {Ticks*RecipeFile.Step:0.###} s."); }
            Result[Frame]=[..Points];
        }
        return Result;
    }
    private static int CountOf(float Seconds,RecipeFile File)=>Math.Max((int)MathF.Round(Seconds*File.FramesPerSecond),1)+1;
    /// <summary>終わりの続きを始めに混ぜて、最後のコマを最初のコマと同じにする。</summary>
    private static Vector3[][]Join(Vector3[][]Frames,RecipeFile File){
        var Last=CountOf(File.Seconds,File)-1;
        var Mixed=Frames.Length-1-Last;
        if(Mixed<=0){ return Frames; }
        for(var Frame=0;Frame<Mixed;Frame++){
            var Part=Frame/(float)Mixed;
            for(var Point=0;Point<Frames[Frame].Length;Point++){ Frames[Frame][Point]=Vector3.Lerp(Frames[Last+Frame][Point],Frames[Frame][Point],Part); }
        }
        var Result=Frames[..(Last+1)];
        Result[Last]=[..Result[0]];
        return Result;
    }
    private static MotionClip Pack(Vector3[][]Frames,RecipeFile File,Vector2[]Uvs,uint[]Indices){
        var Low=Frames[0][0];
        var High=Low;
        foreach(var Frame in Frames){
            foreach(var Point in Frame){
                Low=Vector3.Min(Low,Point);
                High=Vector3.Max(High,Point);
            }
        }
        // 目の半分の対角線は、幅の 0.44 倍になる。残りの幅で、間のコマを飛ばす。
        var Grid=File.Tolerance*0.5f;
        var Size=High-Low;
        if(MathF.Max(Size.X,MathF.Max(Size.Y,Size.Z))/Grid>ushort.MaxValue-1){
            throw new RecipeException($"error RCP009: 'tolerance' is too fine for a motion that covers {Size.X:0.#} x {Size.Y:0.#} x {Size.Z:0.#} m. Use {MathF.Max(Size.X,MathF.Max(Size.Y,Size.Z))*2f/(ushort.MaxValue-1):0.######} or more.");
        }
        Vector3 Round(Vector3 Place){
            var Cell=(Place-Low)/Grid+new Vector3(0.5f);
            return new(MathF.Floor(Cell.X),MathF.Floor(Cell.Y),MathF.Floor(Cell.Z));
        }
        var Rounded=Frames.Select(Frame=>Frame.Select(Round).ToArray()).ToArray();
        bool IsClose(int From,int To){
            for(var Frame=From+1;Frame<To;Frame++){
                var Part=(Frame-From)/(float)(To-From);
                for(var Point=0;Point<Frames[Frame].Length;Point++){
                    var Shown=Low+Vector3.Lerp(Rounded[From][Point],Rounded[To][Point],Part)*Grid;
                    // 読むときの計算の順が違う分の、わずかな余裕を残す。
                    if(Vector3.Distance(Shown,Frames[Frame][Point])>File.Tolerance*0.98f){ return false; }
                }
            }
            return true;
        }
        List<int>Keys=[0];
        while(Keys[^1]<Frames.Length-1){
            var From=Keys[^1];
            var To=From+1;
            while(To<Frames.Length-1&&To-From<LongestGap&&IsClose(From,To+1)){ To++; }
            Keys.Add(To);
        }
        var Places=new ushort[Keys.Count*Uvs.Length*3];
        var At=0;
        foreach(var Key in Keys){
            foreach(var Cell in Rounded[Key]){
                Places[At++]=(ushort)Cell.X;
                Places[At++]=(ushort)Cell.Y;
                Places[At++]=(ushort)Cell.Z;
            }
        }
        return new(File.FramesPerSecond,Frames.Length,Uvs,Indices,[..Keys],Low,Grid,Places);
    }
    internal static float Difference(Vector3[]Left,Vector3[]Right){
        var Worst=0f;
        for(var Point=0;Point<Left.Length;Point++){ Worst=MathF.Max(Worst,Vector3.Distance(Left[Point],Right[Point])); }
        return Worst;
    }
}
