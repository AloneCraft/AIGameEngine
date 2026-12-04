namespace AIGameEngine.Cge.FontBaker;
/// <summary>
/// 正確なユークリッド距離変換 (Felzenszwalb と Huttenlocher, "Distance Transforms of Sampled Functions")。行と列を 2 回線形走査し、そこから符号付き距離場を構築する。
/// </summary>
internal static class DistanceTransform{
    private const float Infinity=1e20f;
    /// <summary><paramref name="Set"/> で指定した画素集合自身（集合上では 0）から、各画素までの距離の二乗をピクセル単位で表す。</summary>
    internal static float[]SquaredDistanceToSet(bool[]Set,int Width,int Height){
        if(Set.Length!=Width*Height){throw new ArgumentException("The mask must be width × height.",nameof(Set));}
        float[]Grid=new float[Set.Length];
        for(int Index=0;Index<Grid.Length;Index++){if(Set[Index]){
            Grid[Index]=0f;
        }else{
            Grid[Index]=Infinity;
        }}
        int Longest=Math.Max(Width,Height);
        float[]Column=new float[Longest];
        float[]Output=new float[Longest];
        int[]Parabolas=new int[Longest];
        float[]Boundaries=new float[Longest+1];
        for(int X=0;X<Width;X++){
            for(int Y=0;Y<Height;Y++){Column[Y]=Grid[(Y*Width)+X];}
            Transform(Column,Output,Parabolas,Boundaries,Height);
            for(int Y=0;Y<Height;Y++){Grid[(Y*Width)+X]=Output[Y];}
        }
        for(int Y=0;Y<Height;Y++){
            for(int X=0;X<Width;X++){Column[X]=Grid[(Y*Width)+X];}
            Transform(Column,Output,Parabolas,Boundaries,Width);
            for(int X=0;X<Width;X++){Grid[(Y*Width)+X]=Output[X];}
        }
        return Grid;
    }
    /// <summary>
    /// 内側と外側のピクセル間の輪郭までの符号付き距離（ピクセル単位）：内側は正、外側は負。輪郭の隣にあるピクセルでは ±0.5（輪郭は内側と外側のピクセルの中間に位置する）。
    /// </summary>
    internal static float[]Signed(bool[]Inside,int Width,int Height){
        bool[]Outside=new bool[Inside.Length];
        for(int Index=0;Index<Inside.Length;Index++){Outside[Index]=!Inside[Index];}
        float[]ToInside=SquaredDistanceToSet(Inside,Width,Height);
        float[]ToOutside=SquaredDistanceToSet(Outside,Width,Height);
        float[]Result=new float[Inside.Length];
        for(int Index=0;Index<Result.Length;Index++){
            if(Inside[Index]){
                Result[Index]=MathF.Min(MathF.Sqrt(ToOutside[Index]),1e6f)-0.5f;
            }else{
                Result[Index]=-(MathF.Min(MathF.Sqrt(ToInside[Index]),1e6f)-0.5f);
            }
        }
        return Result;
    }
    /// <summary>各サンプルを根とする放物線の下側包絡線を、それぞれの位置で評価したもの。</summary>
    private static void Transform(float[]Samples,float[]Output,int[]Parabolas,float[]Boundaries,int Count){
        int Last=0;
        Parabolas[0]=0;
        Boundaries[0]=-Infinity;
        Boundaries[1]=Infinity;
        for(int Position=1;Position<Count;Position++){
            float Crossing=Intersection(Samples,Position,Parabolas[Last]);
            while(Last>0&&Crossing<=Boundaries[Last]){
                Last--;
                Crossing=Intersection(Samples,Position,Parabolas[Last]);
            }
            Last++;
            Parabolas[Last]=Position;
            Boundaries[Last]=Crossing;
            Boundaries[Last+1]=Infinity;
        }
        int Current=0;
        for(int Position=0;Position<Count;Position++){
            while(Boundaries[Current+1]<Position){Current++;}
            float Offset=Position-Parabolas[Current];
            Output[Position]=(Offset*Offset)+Samples[Parabolas[Current]];
        }
    }
    /// <summary><paramref name="Position"/> を根とする放物線が、<paramref name="Previous"/> を根とする放物線を上回る位置（Previous &lt; Position）。</summary>
    private static float Intersection(float[]Samples,int Position,int Previous)=>
        ((Samples[Position]+((float)Position*Position))-(Samples[Previous]+((float)Previous*Previous)))/(2f*(Position-Previous));
}
