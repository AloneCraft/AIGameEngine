namespace AIGameEngine.GiReference;

/// <summary>計算した絵。層ごとの合計と、組ごとのばらつきを持つ。</summary>
internal sealed class Picture(int Width,int Height){
    private readonly Layers[] Sums=new Layers[Width*Height];
    private readonly (double Total,double Indirect)[] Squares=new(double,double)[Width*Height];
    internal int Width{get;}=Width;
    internal int Height{get;}=Height;
    internal int Batches{get;private set;}
    internal int Samples{get;private set;}

    internal void Add(int Pixel,in Layers BatchMean){
        this.Sums[Pixel]+=BatchMean;
        var (Total,Indirect)=(BatchMean.Total.Luminance,BatchMean.Indirect.Luminance);
        ref var Square=ref this.Squares[Pixel];
        Square=(Square.Total+Total*Total,Square.Indirect+Indirect*Indirect);
    }

    internal void CountBatches(int Batches,int SamplesPerBatch){
        this.Batches+=Batches;
        this.Samples+=Batches*SamplesPerBatch;
    }

    /// <summary>別の組で作った同じ場面の絵を足し、雑音を減らす。</summary>
    internal void Merge(Picture Other){
        for(var I=0;I<this.Sums.Length;I++){
            this.Sums[I]+=Other.Sums[I];
            this.Squares[I]=(this.Squares[I].Total+Other.Squares[I].Total,this.Squares[I].Indirect+Other.Squares[I].Indirect);
        }
        this.Batches+=Other.Batches;
        this.Samples+=Other.Samples;
    }

    internal Layers At(int Pixel)=>this.Sums[Pixel]*(1d/this.Batches);

    /// <summary>その画素の明るさの標準誤差（nit）。組が 2 つ以上のときだけ分かる。</summary>
    internal (double Total,double Indirect) ErrorAt(int Pixel){
        var Mean=this.At(Pixel);
        double Error(double Squares,double Mean)=>Math.Sqrt(Math.Max(0,Squares/this.Batches-Mean*Mean)/(this.Batches-1));
        return (Error(this.Squares[Pixel].Total,Mean.Total.Luminance),Error(this.Squares[Pixel].Indirect,Mean.Indirect.Luminance));
    }

    internal LinearImage Image(Func<Layers,Vector> Layer){
        var Result=new LinearImage(this.Width,this.Height);
        for(var I=0;I<this.Sums.Length;I++){Result[I]=Layer(this.At(I));}
        return Result;
    }
}
