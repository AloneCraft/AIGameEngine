namespace AIGameEngine.GiReference;

/// <summary>
/// 1 本の光線、または 1 画素が受け取る光。単位は nit。<c>Irradiance</c> だけは lx。
/// <list type="bullet">
/// <item><c>Emission</c>: 目に直接見える、光る面と空。</item>
/// <item><c>Direct</c>: 光源と光る面から、間に 1 つの面だけを挟んで届く光。</item>
/// <item><c>Diffuse</c>: それより多く跳ね返った光と空の光のうち、最後の面で拡散した分。</item>
/// <item><c>Specular</c>: 同じく、最後の面でつやとして反射した分。</item>
/// <item><c>Irradiance</c>: 最後の面が受ける間接光の照度。面の色を掛ける前の値。拡散の無い金属では 0。</item>
/// </list>
/// </summary>
internal record struct Layers(Vector Emission,Vector Direct,Vector Diffuse,Vector Specular,Vector Irradiance){
    internal readonly Vector Total=>this.Emission+this.Direct+this.Diffuse+this.Specular;
    internal readonly Vector Indirect=>this.Diffuse+this.Specular;
    public static Layers operator+(in Layers A,in Layers B)=>new(A.Emission+B.Emission,A.Direct+B.Direct,A.Diffuse+B.Diffuse,A.Specular+B.Specular,A.Irradiance+B.Irradiance);
    public static Layers operator*(in Layers A,double B)=>new(A.Emission*B,A.Direct*B,A.Diffuse*B,A.Specular*B,A.Irradiance*B);
}

/// <summary>
/// 計算の量。組ごとに別の混ぜ方をするので、組どうしのばらつきから、残った雑音の大きさが分かる。
/// 同じ値なら、<paramref name="Threads"/> を変えても結果は 1 ビットも変わらない。
/// </summary>
internal sealed record TraceOptions(ulong Seed=1,int Batches=8,int SamplesPerBatch=16,int FirstBatch=0,int Threads=0){
    internal int Samples=>this.Batches*this.SamplesPerBatch;
}

/// <summary>
/// 経路追跡。光源の向きを選ぶ方法と、面の反射の向きを選ぶ方法の両方を使い、確率の密度で重みを付けて混ぜる（Veach）。
/// 光が弱くなった道筋は、確率で打ち切り、残した分を強める。平均はどちらの処理でも変わらない。
/// </summary>
internal static class PathTracer{
    /// <summary>この回数までは打ち切らない。</summary>
    private const int CertainBounces=3;
    private const double MaximumSurvival=0.98;
    /// <summary>終わらない場面で止まらなくなるのを防ぐ。届いたら結果が偏るので、例外にする。</summary>
    private const int MaximumBounces=5000;

    /// <summary>絵を 1 枚作る。</summary>
    internal static Picture Render(Scene Scene,Camera Camera,int Width,int Height,TraceOptions Options){
        var Result=new Picture(Width,Height);
        var Aspect=(double)Width/Height;
        var Parallel=new ParallelOptions{MaxDegreeOfParallelism=-1};
        if(Options.Threads>0){Parallel.MaxDegreeOfParallelism=Options.Threads;}
        System.Threading.Tasks.Parallel.For(0,Height,Parallel,Y=>{
            for(var X=0;X<Width;X++){
                var Pixel=Y*Width+X;
                for(var Batch=0;Batch<Options.Batches;Batch++){
                    Layers Sum=default;
                    for(var Index=0;Index<Options.SamplesPerBatch;Index++){
                        var Random=new Sampler(Options.Seed,Pixel,Options.FirstBatch+Batch,Index);
                        var (A,B)=Random.Next2();
                        Sum+=Trace(Scene,Camera.Through((X+A)/Width,(Y+B)/Height,Aspect),ref Random);
                    }
                    Result.Add(Pixel,Sum*(1d/Options.SamplesPerBatch));
                }
            }
        });
        Result.CountBatches(Options.Batches,Options.SamplesPerBatch);
        return Result;
    }

    /// <summary>
    /// 画素の中のどこを見ても物に当たる画素。それ以外の画素に、エンジンは光と関係のない背景の色を塗るので、光の差を測るときに除く。
    /// </summary>
    internal static int[] Covered(Scene Scene,Camera Camera,int Width,int Height){
        var Aspect=(double)Width/Height;
        var Corners=new bool[(Width+1)*(Height+1)];
        System.Threading.Tasks.Parallel.For(0,Height+1,Y=>{
            for(var X=0;X<=Width;X++){Corners[Y*(Width+1)+X]=Scene.Hit(Camera.Through((double)X/Width,(double)Y/Height,Aspect),out _,out _,out _,out _,out _);}
        });
        return [..Enumerable.Range(0,Width*Height).Where(I=>{
            var Corner=I/Width*(Width+1)+I%Width;
            return Corners[Corner]&&Corners[Corner+1]&&Corners[Corner+Width+1]&&Corners[Corner+Width+2];
        })];
    }

    /// <summary>1 本の光線が受け取る光の平均と、明るさの標準誤差。</summary>
    internal static (Layers Mean,double Error) Estimate(Scene Scene,Ray Ray,TraceOptions Options){
        var Batches=new Layers[Options.Batches];
        System.Threading.Tasks.Parallel.For(0,Options.Batches,Batch=>{
            Layers Sum=default;
            for(var Index=0;Index<Options.SamplesPerBatch;Index++){
                var Random=new Sampler(Options.Seed,0,Options.FirstBatch+Batch,Index);
                Sum+=Trace(Scene,Ray,ref Random);
            }
            Batches[Batch]=Sum*(1d/Options.SamplesPerBatch);
        });
        Layers Total=default;
        foreach(var Batch in Batches){Total+=Batch;}
        var Mean=Total*(1d/Batches.Length);
        double Spread=0;
        foreach(var Batch in Batches){
            var Difference=Batch.Total.Luminance-Mean.Total.Luminance;
            Spread+=Difference*Difference;
        }
        return (Mean,Math.Sqrt(Spread/(Batches.Length*Math.Max(1,Batches.Length-1))));
    }

    /// <summary>目から出た 1 本の光線をたどる。</summary>
    internal static Layers Trace(Scene Scene,Ray Ray,ref Sampler Random){
        Layers Result=default;
        if(!Scene.Hit(Ray,out _,out var Shape,out var Surface,out _,out _)){
            Result.Emission=Scene.Sky;
            return Result;
        }
        var Material=Shape!.Material;
        Result.Emission=Material.Emission;
        var Point=new Vertex(Surface,Material,-Ray.Direction);
        Result.Direct=FromLights(Scene,Point,ref Random);
        if(!Point.TryBounce(ref Random,out var Next)){return Result;}
        Follow(Scene,Next,ref Random,out var Direct,out var Indirect);
        Result.Direct+=(Next.Diffuse+Next.Specular)*Direct;
        Result.Diffuse=Next.Diffuse*Indirect;
        Result.Specular=Next.Specular*Indirect;
        if(Point.SpecularChance<1){Result.Irradiance=Indirect*(Next.Cosine/Next.Density);}
        return Result;
    }

    /// <summary>跳ね返った先をたどる。<paramref name="Direct"/> は、最初に出会った光源そのものの光。</summary>
    private static void Follow(Scene Scene,in Bounce First,ref Sampler Random,out Vector Direct,out Vector Indirect){
        Direct=Indirect=default;
        var Strength=(First.Diffuse+First.Specular).Largest;
        var Carried=Vector.One;
        var Step=First;
        for(var Count=1;Count<=MaximumBounces;Count++){
            var Found=Scene.Hit(Step.Ray,out var Distance,out var Shape,out var Surface,out var Index,out var Part);
            Vector Met=default;
            foreach(var (Panel,Place) in Scene.Panels){
                var Limit=Distance;
                if(!Panel.CastsShadow){Limit=double.PositiveInfinity;}
                if(!Panel.TryMeet(Step.Ray,Limit,out var Light,out var Density)){continue;}
                Met+=Light*Balance(Step.Density,Density*Scene.Chance(Place,Step.Ray.Origin));
            }
            if(Found&&!Shape!.Material.Emission.IsZero){
                Met+=Shape.Material.Emission*Balance(Step.Density,Scene.LightDensity(Index,Step.Ray.Origin,Step.Ray.Direction,Distance,Surface.Geometric,Part));
            }
            if(Count==1){Direct=Met;}else{Indirect+=Carried*Met;}
            if(!Found){
                Indirect+=Carried*Scene.Sky;
                return;
            }
            var Point=new Vertex(Surface,Shape!.Material,-Step.Ray.Direction);
            Indirect+=Carried*FromLights(Scene,Point,ref Random);
            if(Count>=CertainBounces){
                var Survival=Math.Min(Strength*Carried.Largest,MaximumSurvival);
                if(Random.Next()>=Survival){return;}
                Carried/=Survival;
            }
            if(!Point.TryBounce(ref Random,out Step)){return;}
            Carried*=Step.Diffuse+Step.Specular;
        }
        throw new InvalidOperationException("光が弱くならない場面です。反射率が 1 の面だけで閉じていないか確かめてください。");
    }

    /// <summary>選び方が二つあるとき、自分の側に付ける重み。</summary>
    private static double Balance(double Own,double Other){
        var (A,B)=(Own*Own,Other*Other);
        return A/(A+B);
    }

    /// <summary>光源から、この面に直接届き、目の側へ向かう光。</summary>
    private static Vector FromLights(Scene Scene,in Vertex Point,ref Sampler Random){
        if(Scene.Lights.Length==0){return default;}
        if(Scene.TestsAllLights){
            Vector Sum=default;
            for(var I=0;I<Scene.Lights.Length;I++){Sum+=FromLight(Scene,Scene.Lights[I],1,Point,ref Random);}
            return Sum;
        }
        double Total=0;
        foreach(var Light in Scene.Lights){Total+=Light.Weight(Point.Start);}
        if(Total<=0){return default;}
        var Target=Random.Next()*Total;
        var Chosen=-1;
        for(var I=0;I<Scene.Lights.Length;I++){
            var Weight=Scene.Lights[I].Weight(Point.Start);
            if(Weight<=0){continue;}
            Chosen=I;
            if(Target<Weight){break;}
            Target-=Weight;
        }
        return FromLight(Scene,Scene.Lights[Chosen],Scene.Lights[Chosen].Weight(Point.Start)/Total,Point,ref Random);
    }

    private static Vector FromLight(Scene Scene,Light Light,double Chance,in Vertex Point,ref Sampler Random){
        var (A,B)=Random.Next2();
        if(!Light.TryPick(Point.Start,A,B,out var Incoming)){return default;}
        var Direction=Incoming.Direction;
        var Cosine=Vector.Dot(Point.Normal,Direction);
        if(Cosine<=0||Vector.Dot(Point.Geometric,Direction)<=0){return default;}
        var (Diffuse,Specular)=Point.Material.Evaluate(Point.Normal,Point.Toward,Direction);
        var Result=(Diffuse+Specular)*Incoming.Light*(Cosine/Chance);
        if(Result.IsZero){return default;}
        if(Incoming.Density>0){
            Result*=Balance(Incoming.Density*Chance,Point.Material.Density(Point.Normal,Point.Toward,Direction,Point.SpecularChance));
        }
        // 光る面そのものに当たらないよう、少し手前まで調べる。
        if(Light.CastsShadow&&Scene.Blocked(new(Point.Start,Direction),Incoming.Distance*(1-1e-7)-Point.Margin)){return default;}
        return Result;
    }

    /// <summary>次の光線と、その道筋に掛ける重み。</summary>
    private readonly record struct Bounce(Ray Ray,Vector Diffuse,Vector Specular,double Cosine,double Density);

    /// <summary>光が跳ね返る点。法線は、光が来た側へ向けてある。</summary>
    private readonly struct Vertex{
        internal readonly Vector Position,Start,Geometric,Normal,Toward;
        internal readonly Material Material;
        internal readonly double SpecularChance,Margin;

        internal Vertex(in Surface Surface,Material Material,Vector Toward){
            this.Position=Surface.Position;
            this.Material=Material;
            this.Toward=Toward;
            this.Geometric=Surface.Geometric;
            this.Normal=Surface.Shading;
            if(Vector.Dot(this.Geometric,Toward)<0){this.Geometric=-this.Geometric;}
            if(Vector.Dot(this.Normal,this.Geometric)<0){this.Normal=-this.Normal;}
            if(Vector.Dot(this.Normal,Toward)<=0){this.Normal=this.Geometric;}
            // 同じ面にもう一度当たらないよう、面から少し離す。離す長さは、位置の大きさで決まる丸めの誤差より十分に長い。
            this.Margin=1e-8*(1+this.Position.LargestMagnitude);
            this.Start=this.Position+this.Geometric*this.Margin;
            this.SpecularChance=Material.SpecularChance(Vector.Dot(this.Normal,Toward));
        }

        internal bool TryBounce(ref Sampler Random,out Bounce Result){
            Result=default;
            var Direction=this.Material.Sample(this.Normal,this.Toward,this.SpecularChance,Random.Next(),Random.Next2());
            var Cosine=Vector.Dot(this.Normal,Direction);
            if(Cosine<=0||Vector.Dot(this.Geometric,Direction)<=0){return false;}
            var Density=this.Material.Density(this.Normal,this.Toward,Direction,this.SpecularChance);
            if(Density<=0){return false;}
            var (Diffuse,Specular)=this.Material.Evaluate(this.Normal,this.Toward,Direction);
            Result=new(new(this.Start,Direction),Diffuse*(Cosine/Density),Specular*(Cosine/Density),Cosine,Density);
            return true;
        }
    }
}
