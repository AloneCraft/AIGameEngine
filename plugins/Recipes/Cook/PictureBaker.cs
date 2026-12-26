using System.Numerics;

namespace CSharpGameEngine.Recipes.Cook;

/// <summary>コマを並べた絵。1 点は 4 バイト（赤、緑、青、濃さ）で、色は sRGB。</summary>
/// <param name="Glow">光る所の絵。光らなければ null。</param>
internal sealed record PictureSheet(int Width,int Height,byte[]Color,byte[]?Glow);

/// <summary>動く絵を計算し、左上から右へ、次の段へとコマを並べる。</summary>
internal static class PictureBaker {
    private const int Largest=8192;
    internal static PictureSheet Bake(IPictureRecipe Recipe,RecipeFile File){
        var Rows=(File.Frames+File.Columns-1)/File.Columns;
        var (Width,Height)=(File.Columns*File.Size,Rows*File.Size);
        if(Width>Largest||Height>Largest){ throw new RecipeException($"error RCP005: The sheet is {Width} x {Height} pixels; it can be {Largest} x {Largest}. Lower 'size', 'frames' or 'columns'."); }
        var Frames=Record(Recipe,File);
        var Color=new byte[Width*Height*4];
        var Glow=new byte[Width*Height*4];
        for(var Frame=0;Frame<File.Frames;Frame++){
            var (Left,Top)=(Frame%File.Columns*File.Size,Frame/File.Columns*File.Size);
            var Hidden=Average(Frames[Frame]);
            for(var Index=0;Index<Frames[Frame].Length;Index++){
                var Pixel=Frames[Frame][Index];
                var At=((Top+Index/File.Size)*Width+Left+Index%File.Size)*4;
                // 見えない点の色も、隣の点とにじむ。まわりから浮かない色にしておく。
                var Seen=Hidden;
                if(Pixel.Opacity>0f){ Seen=Pixel.Color; }
                Write(Color.AsSpan(At,4),Seen,Pixel.Opacity);
                Write(Glow.AsSpan(At,4),Pixel.Glow,1f);
            }
        }
        var HasGlow=Frames.Any(static Frame=>Frame.Any(static Pixel=>Pixel.Glow!=Vector3.Zero));
        if(!HasGlow){ return new(Width,Height,Color,null); }
        return new(Width,Height,Color,Glow);
    }
    /// <summary>コマごとの絵。終わりの続きを始めに混ぜて、くり返しをつなぐ。</summary>
    private static RecipePixel[][]Record(IPictureRecipe Recipe,RecipeFile File){
        var Random=File.Random();
        Recipe.Start(ref Random);
        var Mixed=(int)MathF.Round(File.Blend*File.Frames/File.Seconds);
        var Result=new RecipePixel[File.Frames+Mixed][];
        var Ticks=0;
        for(var Frame=0;Frame<Result.Length;Frame++){
            var Goal=(int)MathF.Round(Frame*File.Seconds/File.Frames/RecipeFile.Step);
            while(Ticks<Goal){
                Recipe.Step(Ticks*RecipeFile.Step,RecipeFile.Step,ref Random);
                Ticks++;
            }
            var Pixels=new RecipePixel[File.Size*File.Size];
            Parallel.For(0,Pixels.Length,Index=>Pixels[Index]=Recipe.At(new((Index%File.Size+0.5f)/File.Size,(Index/File.Size+0.5f)/File.Size)));
            if(Array.FindIndex(Pixels,static Pixel=>!float.IsFinite(Pixel.Opacity+Pixel.Color.X+Pixel.Color.Y+Pixel.Color.Z+Pixel.Glow.X+Pixel.Glow.Y+Pixel.Glow.Z))>=0){ throw new RecipeException($"error RCP008: The picture has a value that is not finite at {Ticks*RecipeFile.Step:0.###} s."); }
            Result[Frame]=Pixels;
        }
        for(var Frame=0;Frame<Mixed;Frame++){
            var Part=Frame/(float)Mixed;
            for(var Index=0;Index<Result[Frame].Length;Index++){ Result[Frame][Index]=Mix(Result[File.Frames+Frame][Index],Result[Frame][Index],Part); }
        }
        return Result;
    }
    /// <summary>薄い点の色が強く出ないように、色は濃さの割合で混ぜる。</summary>
    private static RecipePixel Mix(in RecipePixel From,in RecipePixel To,float Part){
        var Opacity=float.Lerp(From.Opacity,To.Opacity,Part);
        var Color=To.Color;
        if(Opacity>0f){ Color=(From.Color*(From.Opacity*(1f-Part))+To.Color*(To.Opacity*Part))/Opacity; }
        return new(Color,Opacity,Vector3.Lerp(From.Glow,To.Glow,Part));
    }
    private static Vector3 Average(RecipePixel[]Pixels){
        var Sum=Vector3.Zero;
        var Weight=0f;
        foreach(var Pixel in Pixels){
            Sum+=Pixel.Color*Pixel.Opacity;
            Weight+=Pixel.Opacity;
        }
        if(!(Weight>0f)){ return Vector3.Zero; }
        return Sum/Weight;
    }
    private static void Write(Span<byte>To,Vector3 Color,float Opacity){
        static byte Of(float Value)=>(byte)(Math.Clamp(Value,0f,1f)*255f+0.5f);
        static float Encode(float Value){
            if(Value<=0.0031308f){ return Value*12.92f; }
            return 1.055f*MathF.Pow(Value,1f/2.4f)-0.055f;
        }
        To[0]=Of(Encode(Color.X));
        To[1]=Of(Encode(Color.Y));
        To[2]=Of(Encode(Color.Z));
        To[3]=Of(Opacity);
    }
}
