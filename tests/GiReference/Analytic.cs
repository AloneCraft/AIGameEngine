using System.Text.Json.Nodes;

namespace AIGameEngine.GiReference;

/// <summary>答えを式で計算できる場面。経路追跡そのものを、最初にここで確かめる。</summary>
internal static class Analytic{
    /// <summary>式の答え、測った値、差（答えに対する %）、測った値の標準誤差（%）。答えが 0 の場面では、差は測った値そのもの。</summary>
    internal readonly record struct Result(string Name,double Expected,double Measured,double Percent,double ErrorPercent);

    private static readonly Vector Color=new(0.2,0.5,0.8);
    private static readonly Dictionary<string,Func<ulong,IEnumerable<Result>>> Cases=new(){
        ["光の無い閉じた部屋"]=static Seed=>DarkRoom(Seed),
        ["一様に光る閉じた球の中"]=static Seed=>GlowingRoom(Seed,Size=>new Ball(Vector.Zero,Matrix.Scale(Vector.Gray(Size)),Glow())),
        ["一様に光る閉じた箱の中"]=static Seed=>GlowingRoom(Seed,Size=>new Box(Vector.Zero,Matrix.Scale(new(Size,Size/2,Size*2)),Glow())),
        ["一様な空の下の平らな床"]=OpenSky,
        ["一様な明るさの中の、すべて反射する球"]=Furnace,
        ["点の光と平らな床"]=PointOverFloor,
        ["平行光と平らな床"]=SunOverFloor,
        ["太陽の距離の点の光と平行光"]=FarPoint,
        ["矩形の光と平らな床"]=PanelOverFloor,
        ["光る板と平らな床"]=GlowingPatchOverFloor,
        ["光る球と平らな床"]=GlowingBallOverFloor,
        ["点の光を中心に置いた球の中の、跳ね返りの合計"]=IntegratingSphere,
        ["たくさんの点の光と平らな床"]=ManyLights,
        ["閉じた壁の裏"]=BehindWall,
        ["つやのある面が返す光の合計"]=GlossyAlbedo,
        ["磨いた金属の床に映る光る板"]=MirrorOfPatch,
        ["スポットの光と平らな床"]=SpotOverFloor
    };

    internal static IReadOnlyCollection<string> Names=>Cases.Keys;
    internal static Result[] Run(string Name,ulong Seed)=>[..Cases[Name](Seed)];

    internal static JsonObject Measure(ulong Seed){
        var Details=new JsonObject();
        double Worst=0,WorstError=0;
        foreach(var Name in Names){
            foreach(var Item in Run(Name,Seed)){
                Worst=Math.Max(Worst,Item.Percent);
                WorstError=Math.Max(WorstError,Item.ErrorPercent);
                Details[Item.Name]=new JsonObject{["expected"]=Item.Expected,["measured"]=Item.Measured,["percent"]=Math.Round(Item.Percent,4),["errorPercent"]=Math.Round(Item.ErrorPercent,4)};
            }
        }
        return new(){["cases"]=Names.Count,["values"]=Details.Count,["worstPercent"]=Math.Round(Worst,4),["worstErrorPercent"]=Math.Round(WorstError,4),["details"]=Details};
    }

    private static Material Glow()=>Material.Lambert(Color,Vector.One*3);
    private static Box Floor(Material Material,double Size=1e5)=>new(new(0,-0.5,0),Matrix.Scale(new(Size,1,Size)),Material);
    private static readonly Material Gray=Material.Lambert(Vector.Gray(0.5));

    /// <summary>床の点を、斜め上から見る光線。</summary>
    private static Ray LookAt(Vector Target,Vector Toward)=>new(Target+Toward.Normalized,-Toward.Normalized);
    private static readonly Vector Slant=new(0.3,1,-0.5);

    private static Result Of(string Name,double Expected,(Layers Mean,double Error) Value,Func<Layers,double>? Pick=null){
        var Error=Value.Error;
        // 誤差は明るさについて求めてあるので、選んだ値の大きさに合わせる。
        if(Expected!=0&&Value.Mean.Total.Luminance!=0){Error*=Expected/Value.Mean.Total.Luminance;}
        return Of(Name,Expected,(Pick??(static Item=>Item.Total.Luminance))(Value.Mean),Error);
    }
    private static Result Of(string Name,double Expected,double Measured,double Error){
        if(Expected==0){return new(Name,0,Measured,Math.Abs(Measured),Error);}
        return new(Name,Expected,Measured,100*Math.Abs(Measured/Expected-1),100*Error/Expected);
    }

    private static IEnumerable<Result> DarkRoom(ulong Seed){
        var Room=new Scene([new Box(Vector.Zero,Matrix.Scale(Vector.Gray(4)),Gray),new Ball(new(1,-1,1),Matrix.Identity,new(Color,0.3,1))]);
        var Image=PathTracer.Render(Room,new(Vector.Zero,Matrix.Identity,1),32,32,new(Seed,2,16)).Image(static Item=>Item.Total);
        yield return Of("光の無い閉じた部屋: 一番明るい画素",0,Enumerable.Range(0,Image.Count).Max(I=>Image[I].Largest),0);
    }

    /// <summary>どこを見ても、発光 ÷（1 − 反射率）になる。色ごとに反射率を変え、混ざらないことも確かめる。</summary>
    private static IEnumerable<Result> GlowingRoom(ulong Seed,Func<double,Shape> Shape){
        var Room=Shape(4);
        var Name=Room.GetType().Name;
        var Value=PathTracer.Estimate(new([Room]),new(new(0.3,0.2,-0.4),new Vector(0.5,0.3,0.8).Normalized),new(Seed,64,4096));
        yield return Of(Name+" 発光 3、反射率 0.2",3/0.8,Value.Mean.Total.X,Value.Error);
        yield return Of(Name+" 発光 3、反射率 0.5",3/0.5,Value.Mean.Total.Y,Value.Error);
        yield return Of(Name+" 発光 3、反射率 0.8",3/0.2,Value.Mean.Total.Z,Value.Error);
    }

    private static IEnumerable<Result> OpenSky(ulong Seed){
        var Value=PathTracer.Estimate(new([Floor(Gray)],null,Vector.Gray(100)),LookAt(Vector.Zero,Slant),new(Seed,8,1024));
        yield return Of("空の輝度 100 の床の照度",Math.PI*100,Value,static Item=>Item.Irradiance.X);
        yield return Of("空の輝度 100 の床の輝度",0.5*100,Value);
    }

    /// <summary>入った光をすべて返す球は、同じ明るさの背景に溶ける。一番違う画素を調べる。</summary>
    private static IEnumerable<Result> Furnace(ulong Seed){
        foreach(var (Name,Material) in new[]{("拡散",Material.Lambert(Vector.One)),("磨いた金属",new Material(Vector.One,0,1))}){
            var Room=new Scene([new Ball(new(0,0,3),Matrix.Scale(Vector.Gray(2)),Material)],null,Vector.Gray(100));
            var Image=PathTracer.Render(Room,new(Vector.Zero,Matrix.Identity,1),48,48,new(Seed,4,256)).Image(static Item=>Item.Total);
            var Worst=Enumerable.Range(0,Image.Count).Select(I=>Image[I].Luminance).MaxBy(static Value=>Math.Abs(Value-100));
            yield return Of($"輝度 100 の中の球（{Name}）: 一番違う画素",100,Worst,0);
        }
    }

    /// <summary>照度 = 光度 × 高さ ÷ 距離の 3 乗。</summary>
    private static IEnumerable<Result> PointOverFloor(ulong Seed){
        var Room=new Scene([Floor(Gray)],[new PointLight(new(0,2,0),Vector.Gray(1000))]);
        foreach(var Side in new[]{0d,1,3,10}){
            var Distance=Math.Sqrt(4+Side*Side);
            yield return Of($"光度 1000 の点の光から横へ {Side} m",0.5/Math.PI*1000*2/(Distance*Distance*Distance),PathTracer.Estimate(Room,LookAt(new(Side,0,0),Slant),new(Seed,2,16)));
        }
    }

    /// <summary>照度 = 正面の照度 × 傾きの余弦。</summary>
    private static IEnumerable<Result> SunOverFloor(ulong Seed){
        foreach(var Degrees in new[]{0d,45,80}){
            var (Sin,Cos)=Math.SinCos(Degrees*Math.PI/180);
            var Room=new Scene([Floor(Gray)],[new ParallelLight(new(Sin,-Cos,0),Vector.Gray(100_000))]);
            yield return Of($"10 万 lx の平行光、真上から {Degrees} 度",0.5/Math.PI*100_000*Cos,PathTracer.Estimate(Room,LookAt(new(2,0,1),Slant),new(Seed,2,16)));
        }
    }

    /// <summary>太陽の距離に置き、床で同じ照度になる強さにした点の光は、平行光と同じ絵になる。影のある所も比べる。</summary>
    private static IEnumerable<Result> FarPoint(ulong Seed){
        const double Distance=1.495978707e11,Lux=200;
        var Toward=new Vector(0,1,-1).Normalized;
        Shape[] Shapes=[Floor(Gray),new Box(new(0,0.5,2),Matrix.Identity,Gray)];
        LinearImage Render(Light Light)=>PathTracer.Render(new(Shapes,[Light]),new(new(0,2,-3),Matrix.EulerTurns(new(0.06,0,0)),0.8),48,32,new(Seed,2,64)).Image(static Item=>Item.Total);
        var Far=Render(new PointLight(Toward*Distance,Vector.Gray(Lux*Distance*Distance)));
        var Near=Render(new ParallelLight(-Toward,Vector.Gray(Lux)));
        var Middle=Far.Count/2+Far.Width/2;
        yield return Of("太陽の距離の点の光: 画面の中央",Near[Middle].X,Far[Middle].X,0);
        var Worst=Enumerable.Range(0,Far.Count).Where(I=>Near[I].X>0).Select(I=>Math.Abs(Far[I].X/Near[I].X-1)).DefaultIfEmpty(1).Max();
        yield return new("太陽の距離の点の光: 一番違う画素（割合）",0,Worst,100*Worst,0);
    }

    /// <summary>真下から見た矩形（幅 2a、奥行き 2b、高さ h）の照度 = 輝度 × 4 × 角の形の係数（Lambert の式）。</summary>
    private static double UnderRectangle(double Luminance,double A,double B,double H){
        var (X,Y)=(A/H,B/H);
        var Corner=(X/Math.Sqrt(1+X*X)*Math.Atan(Y/Math.Sqrt(1+X*X))+Y/Math.Sqrt(1+Y*Y)*Math.Atan(X/Math.Sqrt(1+Y*Y)))/2;
        return Luminance*4*Corner;
    }

    private static IEnumerable<Result> PanelOverFloor(ulong Seed){
        foreach(var Height in new[]{0.3,2,10}){
            var Room=new Scene([Floor(Gray)],[new PanelLight(new(0,Height,0),-Vector.Up,Vector.Forward,2,1,Vector.Gray(500))]);
            yield return Of($"輝度 500 の矩形の光の {Height} m 下",0.5/Math.PI*UnderRectangle(500,1,0.5,Height),PathTracer.Estimate(Room,LookAt(Vector.Zero,Slant),new(Seed,16,1024)));
        }
    }

    private static IEnumerable<Result> GlowingPatchOverFloor(ulong Seed){
        foreach(var Height in new[]{0.3,2}){
            // 黒い板は光を返さないので、床との間の跳ね返りは起きない。
            var Glow=Material.Lambert(Vector.Zero,Vector.Gray(500));
            var Room=new Scene([Floor(Gray),new Patch(new(-1,Height,-0.5),new(2,0,0),new(0,0,1),false,Glow)]);
            yield return Of($"輝度 500 の光る板の {Height} m 下",0.5/Math.PI*UnderRectangle(500,1,0.5,Height),PathTracer.Estimate(Room,LookAt(Vector.Zero,new(5,1,0)),new(Seed,16,1024)));
        }
    }

    /// <summary>球全体が床より上にあるとき、照度 = π × 輝度 ×（半径 ÷ 距離）² × 傾きの余弦。</summary>
    private static IEnumerable<Result> GlowingBallOverFloor(ulong Seed){
        var Ball=new Ball(new(0,1.5,0),Matrix.Scale(Vector.Gray(2)),Material.Lambert(Vector.Zero,Vector.Gray(500)));
        foreach(var Side in new[]{0d,2,8}){
            var Square=1.5*1.5+Side*Side;
            yield return Of($"輝度 500、半径 1 の光る球から横へ {Side} m",0.5*500/Square*1.5/Math.Sqrt(Square),PathTracer.Estimate(new([Floor(Gray),Ball]),LookAt(new(Side,0,0),new(4,1,0)),new(Seed,16,1024)));
        }
    }

    /// <summary>球の中では、跳ね返った光がどこにも同じだけ届く。照度の合計 = 直接の照度 ÷（1 − 反射率）。</summary>
    private static IEnumerable<Result> IntegratingSphere(ulong Seed){
        var Room=new Scene([new Ball(Vector.Zero,Matrix.Scale(Vector.Gray(6)),Material.Lambert(Vector.Gray(0.7)))],[new PointLight(Vector.Zero,Vector.Gray(900))]);
        var Value=PathTracer.Estimate(Room,new(new(0.5,0,0),new Vector(1,2,3).Normalized),new(Seed,64,8192));
        yield return Of("球の中: 直接の光の輝度",0.7/Math.PI*100,Value,static Item=>Item.Direct.X);
        yield return Of("球の中: 間接光の照度",100*0.7/0.3,Value,static Item=>Item.Irradiance.X);
        yield return Of("球の中: 合計の輝度",0.7/Math.PI*100/0.3,Value);
    }

    /// <summary>光が多いと 1 つだけ選んで調べる。合計は、1 つずつ足した値と同じになる。</summary>
    private static IEnumerable<Result> ManyLights(ulong Seed){
        var Lights=new List<Light>();
        double Expected=0;
        for(var I=0;I<12;I++){
            var Place=new Vector(I%4*2-3,1+I%3,I/4*2-2);
            var Strength=200d*(I+1);
            Lights.Add(new PointLight(Place,Vector.Gray(Strength)));
            Expected+=Strength*Place.Y/(Place.LengthSquared*Place.Length);
        }
        yield return Of("12 個の点の光",0.5/Math.PI*Expected,PathTracer.Estimate(new([Floor(Gray)],Lights),LookAt(Vector.Zero,Slant),new(Seed,16,1024)));
    }

    /// <summary>厚さ 1 cm の壁で閉じた部屋の中へは、外の強い光が届かない。</summary>
    private static IEnumerable<Result> BehindWall(ulong Seed){
        Box Wall(Vector Center,Vector Size)=>new(Center,Matrix.Scale(Size),Gray);
        const double T=0.01;
        var Room=new Scene([Wall(new(0,-1,0),new(2+T,T,2+T)),Wall(new(0,1,0),new(2+T,T,2+T)),Wall(new(-1,0,0),new(T,2+T,2+T)),Wall(new(1,0,0),new(T,2+T,2+T)),Wall(new(0,0,-1),new(2+T,2+T,T)),Wall(new(0,0,1),new(2+T,2+T,T))],
            [new PointLight(new(3,0.2,0.1),Vector.Gray(1e6)),new ParallelLight(new(1,-1,0.3),Vector.Gray(1e5))],Vector.Gray(1000));
        var Image=PathTracer.Render(Room,new(Vector.Zero,Matrix.EulerTurns(new(0,0.1,0)),2),64,64,new(Seed,2,64)).Image(static Item=>Item.Total);
        yield return Of("閉じた壁の裏: 一番明るい画素",0,Enumerable.Range(0,Image.Count).Max(I=>Image[I].Largest),0);
    }

    /// <summary>
    /// 一様な明るさの中で、つやのある面が返す割合。経路追跡とは別に、向きを細かく区切った足し算（数値積分）で答えを出す。
    /// </summary>
    private static IEnumerable<Result> GlossyAlbedo(ulong Seed){
        foreach(var (Roughness,Metallic) in new[]{(0.2,1d),(0.5,1),(1,1),(0.4,0),(1,0)}){
            foreach(var Degrees in new[]{0d,60}){
                var (Sin,Cos)=Math.SinCos(Degrees*Math.PI/180);
                var Surface=new Material(Color,Roughness,Metallic);
                var Value=PathTracer.Estimate(new([Floor(Surface)],null,Vector.Gray(100)),LookAt(Vector.Zero,new(Sin,Cos,0)),new(Seed,16,2048));
                yield return Of($"粗さ {Roughness}、金属 {Metallic}、{Degrees} 度から見た面",100*Quadrature(Color.Y,Roughness,Metallic,Sin,Cos),Value,static Item=>Item.Total.Y);
            }
        }
    }

    /// <summary>GGX の式を、材質のクラスを使わずに書き、入る向き全体で足す。</summary>
    private static double Quadrature(double Base,double Roughness,double Metallic,double SinV,double CosV){
        var A2=Math.Pow(Math.Max(Roughness,0.045),4);
        var F0=0.04+(Base-0.04)*Metallic;
        const int Rings=1500,Steps=1500;
        double Sum=0;
        // つやの山は狭いので、細かい面の向き（H）で区切る。入る向きに直すときの広がりは 4 × (V・H)。
        for(var I=0;I<Rings;I++){
            var U=(I+0.5)/Rings;
            var CosH=Math.Sqrt((1-U)/(1+(A2-1)*U));
            var SinH=Math.Sqrt(1-CosH*CosH);
            var D=A2/(Math.PI*Math.Pow(CosH*CosH*(A2-1)+1,2));
            for(var J=0;J<Steps;J++){
                var Phi=2*Math.PI*(J+0.5)/Steps;
                var VH=SinV*SinH*Math.Cos(Phi)+CosV*CosH;
                var CosL=2*VH*CosH-CosV;
                if(VH<=0||CosL<=0){continue;}
                double Lambda(double Cosine)=>(Math.Sqrt(1+A2*(1/(Cosine*Cosine)-1))-1)/2;
                var G=1/(1+Lambda(CosL)+Lambda(CosV));
                var F=F0+(1-F0)*Math.Pow(1-VH,5);
                // この区切り方は、D × CosH を確率の密度とする向きの選び方と同じ。
                Sum+=D*G*F/(4*CosL*CosV)*CosL*4*VH/(D*CosH);
            }
        }
        var Specular=Sum/(Rings*(double)Steps);
        double Diffuse=0;
        for(var I=0;I<Rings;I++){
            var U=(I+0.5)/Rings;
            var (SinL,CosL)=(Math.Sqrt(U),Math.Sqrt(1-U));
            for(var J=0;J<Steps;J++){
                var Phi=2*Math.PI*(J+0.5)/Steps;
                var VL=SinV*SinL*Math.Cos(Phi)+CosV*CosL;
                Diffuse+=(1-F0)*(1-Math.Pow(1-Math.Sqrt((1+VL)/2),5));
            }
        }
        return Specular+Diffuse/(Rings*(double)Steps)*Base*(1-Metallic);
    }

    /// <summary>磨いた面は鏡になる。映った光る板の輝度 = 輝度 × フレネルの割合。</summary>
    private static IEnumerable<Result> MirrorOfPatch(ulong Seed){
        var Glow=Material.Lambert(Vector.Zero,Vector.Gray(500));
        var Room=new Scene([Floor(new(Color,0,1)),new Patch(new(-8,0,3),new(16,0,0),new(0,8,0),false,Glow)]);
        var Toward=new Vector(0,1,-1).Normalized;
        var Fresnel=Color.Y+(1-Color.Y)*Math.Pow(1-Math.Sqrt(0.5),5);
        yield return Of("磨いた金属に映る、輝度 500 の板",500*Fresnel,PathTracer.Estimate(Room,LookAt(Vector.Zero,Toward),new(Seed,16,1024)),static Item=>Item.Total.Y);
    }

    private static IEnumerable<Result> SpotOverFloor(ulong Seed){
        // 内側の角度の中では、点の光と同じ。内側と外側の間では、余弦で測った割合の 2 乗になる。
        var (Inner,Outer)=(Math.Cos(Math.PI/12),Math.Cos(Math.PI/6));
        var Room=new Scene([Floor(Gray)],[new PointLight(new(0,2,0),Vector.Gray(1000),Forward:-Vector.Up,InnerCosine:Inner,OuterCosine:Outer)]);
        foreach(var Side in new[]{0.2,0.8,2}){
            var Distance=Math.Sqrt(4+Side*Side);
            var Part=Math.Pow(Math.Clamp((2/Distance-Outer)/(Inner-Outer),0,1),2);
            yield return Of($"スポットの光の中心から横へ {Side} m",0.5/Math.PI*1000*2/(Distance*Distance*Distance)*Part,PathTracer.Estimate(Room,LookAt(new(Side,0,0),Slant),new(Seed,2,16)));
        }
    }
}
