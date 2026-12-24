using System.Diagnostics;
using System.Text.Json.Nodes;
using CSharpGameEngine.Runtime.Physics;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;

namespace AIGameEngine.EngineProbe;

/// <summary>流れる水を、エンジンの計算を使わない理論の式と、守るべき決まりで調べる。</summary>
internal static class WaterProbe{
    private const double Gravity=9.80665;
    private const int TickRate=60;

    /// <summary>
    /// 深さ 1 m の水をせき止めた板を外し、2.5 秒後を Stoker の理論解と比べる。
    /// 向きを変えた 4 通りが、最後の 1 ビットまで同じになることも調べる。
    /// </summary>
    internal static JsonObject Dam(){
        const int Length=160;
        const double Seconds=2.5;
        var DepthError=0.0;
        var FrontError=0.0;
        var DirectionsMatch=true;
        foreach(var Low in (double[])[0.2,0.05]){
            long[]? First=null;
            for(var Direction=0;Direction<4;Direction++){
                var Across=Direction>=2;
                var Backward=Direction%2==1;
                var Water=Create(Across?5:Length,Across?Length:5,0.25,2,0);
                int At(int Along,int Side){
                    if(Backward){Along=Length-1-Along;}
                    if(Across){return Water.Index(Side,Along);}
                    return Water.Index(Along,Side);
                }
                Set(Water,(Column,Row)=>{
                    var Along=Across?Row:Column;
                    if(Backward){Along=Length-1-Along;}
                    return (0,Along<Length/2?1:Low);
                });
                for(var Tick=0;Tick<Seconds*TickRate;Tick++){Water.Tick();}
                var Depths=Enumerable.Range(0,Length).Select(Along=>Water.Depth[At(Along,2)].Raw.Value).ToArray();
                First??=Depths;
                DirectionsMatch&=First.SequenceEqual(Depths);
                var (Middle,Speed,Shock)=Stoker(1,Low);
                double Read(int Along)=>Depths[Along]/4294967296.0;
                var Sample=(int)((Length*0.125+Speed*Seconds*0.7)/0.25);
                DepthError=Math.Max(DepthError,Math.Abs(Read(Sample)/Middle-1)*100);
                var Front=Enumerable.Range(0,Length).LastOrDefault(Along=>Read(Along)>(Middle+Low)/2);
                FrontError=Math.Max(FrontError,Math.Abs((Halfway(Front)*0.25-Length*0.125)/(Shock*Seconds)-1)*100);
                // 深さが真ん中になる場所。隣のマスとの間を補う。マス 1 つは、進んだ距離の 3 % ほどある。
                double Halfway(int Along)=>Along+0.5+(Read(Along)-(Middle+Low)/2)/Math.Max(Read(Along)-Read(Along+1),1e-9);
            }
        }
        return new(){["maxDepthErrorPercent"]=DepthError,["maxFrontErrorPercent"]=FrontError,["directionsMatch"]=DirectionsMatch};
    }

    /// <summary>
    /// 縁から流れ出る水が、マスを細かくするほど Ritter の理論（幅 1 m あたり 8/27・h√(gh)）へ近づくことを確かめる。
    /// 奥の壁で跳ね返った波が縁へ戻るのは 9.39 秒なので、9 秒の時点で比べる。
    /// </summary>
    internal static JsonObject Edge(){
        const double Length=16,Seconds=9;
        var Expected=1-8/27.0*Math.Sqrt(9.80665)*Seconds/Length;
        double Error(int Columns){
            var Cell=Length/Columns;
            var Water=new WaterFlowSolver(new WaterFlowGrid(Columns,3,Fixed(Cell),Fixed(2),Fixed(0),TickRate,OpenRight:true));
            Set(Water,(_,_)=>(0,1));
            for(var Tick=0;Tick<Seconds*TickRate;Tick++){ Water.Tick(); }
            var Left=0.0;
            for(var Column=0;Column<Columns;Column++){ Left+=Water.Depth[Water.Index(Column,1)].Raw.Value/4294967296.0; }
            return Math.Abs(Left/Columns/Expected-1)*100;
        }
        var Coarse=Error(64);
        var Fine=Error(256);
        return new(){ ["coarseErrorPercent"]=Coarse,["fineErrorPercent"]=Fine,["timesCloser"]=Coarse/Fine };
    }

    /// <summary>でこぼこの底と、乾いた島がある静かな水は、いつまでも 1 ビットも変わらない。</summary>
    internal static JsonObject Still(){
        var Water=Create(48,40,0.25,2,0.01);
        Set(Water,(Column,Row)=>{
            var Bed=(Column*7+Row*13)%11/8.0;
            if((Column-24)*(Column-24)+(Row-20)*(Row-20)<30){Bed+=2;}
            return (Bed,Math.Max(1-Bed,0));
        });
        Water.SkipsResting=false;
        var Before=State(Water);
        var Changed=0;
        for(var Tick=0;Tick<600;Tick++){
            Water.Tick();
            if(!State(Water).SequenceEqual(Before)){Changed++;}
        }
        return new(){["ticks"]=600,["changedTicks"]=Changed,["wetCells"]=Water.Depth.Count(Depth=>Depth.Raw.Value>0)};
    }

    /// <summary>乱数で作った底、水、水源、出口で、水の合計が 1 ビットもずれず、深さが負にならず、速さが上限を超えないか。</summary>
    internal static JsonObject Conservation(){
        const int Worlds=24;
        const int Ticks=240;
        var Random=new Random(20261224);
        var Wrong=0;
        var Negative=0;
        var Fast=0;
        var Drained=0;
        var Sources=0;
        for(var World=0;World<Worlds;World++){
            var Columns=Random.Next(4,60);
            var Rows=Random.Next(4,60);
            var Steepness=Random.NextDouble()*3;
            var Open=Random.Next(16);
            if(World%3==0){Open=0;}
            var Water=new WaterFlowSolver(new WaterFlowGrid(Columns,Rows,Fixed(0.25),Fixed(2),Fixed(Random.NextDouble()*0.05),TickRate,(Open&1)!=0,(Open&2)!=0,(Open&4)!=0,(Open&8)!=0));
            Set(Water,(Column,Row)=>(Random.NextDouble()*Steepness,Random.Next(3)==0?Random.NextDouble()*2.5:0));
            // 半分の世界は、始めから上限に近い速さで流れている。4 方向へ一度に出ていくマスでは、水が足りなくなる。
            if(World%2==0){
                var (SpeedR,SpeedF)=(new Fixed64[Water.SpeedR.Length],new Fixed64[Water.SpeedF.Length]);
                var Most=2*Math.Sqrt(Gravity*2)*0.95;
                for(var Back=0;Back<Rows;Back++){
                    for(var Left=0;Left<Columns;Left++){
                        if(Left>0){SpeedR[Water.Index(Left,Back)]=Fixed((Random.NextDouble()*2-1)*Most);}
                        if(Back>0){SpeedF[Water.Index(Left,Back)]=Fixed((Random.NextDouble()*2-1)*Most);}
                    }
                }
                Water.Load([..Water.Depth],SpeedR,SpeedF);
            }
            var Expected=Total(Water);
            var Column=Random.Next(Columns);
            var Row=Random.Next(Rows);
            var Amount=Fixed((Random.NextDouble()-0.4)*0.2);
            // 理論上の最大の速さは 2√(gH)。丸めの分だけ余裕を見る。
            var Limit=(long)((2*Math.Sqrt(Gravity*2)+0.001)*4294967296);
            for(var Tick=0;Tick<Ticks;Tick++){
                var Added=Water.Add(Column,Row,Amount);
                Sources+=Added.Raw.Value==0?0:1;
                // 足す量は頼んだとおり。吸い出す量は、ある分まで。
                if(Amount.Raw.Value>0&&Added!=Amount||Amount.Raw.Value<0&&(Added.Raw.Value>0||Added.Raw.Value<Amount.Raw.Value)){Wrong++;}
                Expected+=Added.Raw.Value;
                Water.Tick();
                if(Total(Water)+Water.Drained!=Expected){Wrong++;}
                Negative+=Water.Depth.Count(Depth=>Depth.Raw.Value<0);
                Fast+=Water.SpeedR.Concat(Water.SpeedF).Count(Speed=>Math.Abs(Speed.Raw.Value)>Limit);
            }
            if(Water.Drained>0){Drained++;}
            if(Open==0&&Water.Drained!=0){Wrong++;}
        }
        return new(){["wrongTotals"]=Wrong,["negativeDepths"]=Negative,["tooFast"]=Fast,["worldsThatDrained"]=Drained,["ticksWithSource"]=Sources};
    }

    /// <summary>細長い器の水を傾けて放し、行き来の周期を、長い波の式（2L/√(gH)）と比べる。</summary>
    internal static JsonObject Seiche(){
        const int Columns=80;
        const double Length=Columns*0.25;
        var Water=Create(Columns,4,0.25,2,0);
        Set(Water,(Column,Row)=>(0,1+0.05*Math.Cos(Math.PI*(Column+0.5)/Columns)));
        var Crossings=new List<double>();
        var Before=0.0;
        for(var Tick=1;Crossings.Count<5&&Tick<TickRate*120;Tick++){
            Water.Tick();
            // 左右の水の量の差で見ると、短い波の影響を受けにくい。
            var Now=0.0;
            for(var Column=0;Column<Columns;Column++){Now+=Water.Depth[Water.Index(Column,1)].Raw.Value/4294967296.0*Math.Cos(Math.PI*(Column+0.5)/Columns);}
            if(Tick>1&&Before>0!=Now>0){Crossings.Add((Tick-Now/(Now-Before))/TickRate);}
            Before=Now;
        }
        if(Crossings.Count<5){return new(){["periodErrorPercent"]=100,["periodSeconds"]=0};}
        var Period=(Crossings[^1]-Crossings[0])/(Crossings.Count-1)*2;
        var Expected=2*Length/Math.Sqrt(Gravity);
        return new(){["periodErrorPercent"]=Math.Abs(Period/Expected-1)*100,["periodSeconds"]=Period};
    }

    /// <summary>坂の上から水を足し続け、流れが落ち着いた深さを、重さと底のざらつきの釣り合いの式と比べる。</summary>
    internal static JsonObject Slope(){
        const int Columns=200;
        const double Friction=0.02;
        // 流れの速さが波の速さに近くなる坂。出口の低い水面の影響が、真ん中まで届かない。
        const double Slope=0.015;
        const double FlowPerWidth=0.25;
        var Water=new WaterFlowSolver(new WaterFlowGrid(Columns,4,Fixed(0.25),Fixed(2),Fixed(Friction),TickRate,OpenRight:true));
        Set(Water,(Column,Row)=>((Columns-Column)*0.25*Slope,0));
        // 幅 1 マスあたりの流量を、左端のマスの深さに直す。
        var Amount=Fixed(FlowPerWidth/TickRate/0.25);
        for(var Tick=0;Tick<TickRate*180;Tick++){
            for(var Row=0;Row<4;Row++){Water.Add(0,Row,Amount);}
            Water.Tick();
        }
        var Expected=Math.Cbrt(Friction*FlowPerWidth*FlowPerWidth/(Gravity*Slope));
        var Actual=Water.Depth[Water.Index(Columns/2,2)].Raw.Value/4294967296.0;
        return new(){["depthErrorPercent"]=Math.Abs(Actual/Expected-1)*100,["depthMetres"]=Actual};
    }

    /// <summary>休んでいる区画を飛ばしても、全部を計算した場合と毎ティック同じになるか。揺れは最後に止まるか。</summary>
    internal static JsonObject Resting(){
        var Skipping=Pool();
        var Full=Pool();
        Full.SkipsResting=false;
        var FirstDifference=0;
        var Saved=0L;
        var Rested=0;
        var MovedAgain=false;
        for(var Tick=1;Tick<=TickRate*400;Tick++){
            // 落ち着いた後に、静かな池の隅へ水を足して起こす。
            if(Tick==TickRate*380){
                Rested=Skipping.ActiveBlocks;
                Skipping.Add(70,5,Fixed(0.3));
                Full.Add(70,5,Fixed(0.3));
            }
            Skipping.Tick();
            Full.Tick();
            // 起こした直後に見る。この後の 20 秒で、また止まってよい。
            if(Tick==TickRate*380){MovedAgain=Skipping.ActiveBlocks>0;}
            Saved+=Full.ActiveBlocks-Skipping.ActiveBlocks;
            if(FirstDifference==0&&!State(Skipping).SequenceEqual(State(Full))){FirstDifference=Tick;}
        }
        return new(){["firstDifferentTick"]=FirstDifference,["skippedBlocks"]=Saved,["activeBlocksAtRest"]=Rested,["movedAgain"]=MovedAgain};
    }

    /// <summary>4 マスずつの計算と 1 マスずつの計算が、毎ティック最後の 1 ビットまで同じになるか。幅は 4 で割り切れない数も含む。</summary>
    internal static JsonObject Lanes(){
        const int Ticks=240;
        var Random=new Random(20261225);
        var Different=0;
        var Moving=0;
        foreach(var (Columns,Rows) in ((int,int)[])[(64,48),(37,29),(18,51),(7,5),(3,34)]){
            for(var Kind=0;Kind<4;Kind++){
                var Grid=new WaterFlowGrid(Columns,Rows,Fixed(0.25),Fixed(2),Fixed(Kind*0.02),TickRate,Kind==1,Kind==2,Kind==3,Kind==1);
                var Beds=Enumerable.Range(0,Columns*Rows).Select(_=>Random.NextDouble()*Kind).ToArray();
                var Depths=Beds.Select(_=>Random.Next(3)==0?0:Random.NextDouble()*2.5).ToArray();
                var Together=new WaterFlowSolver(Grid);
                var Single=new WaterFlowSolver(Grid){UsesLanes=false};
                foreach(var Water in (WaterFlowSolver[])[Together,Single]){Set(Water,(Column,Row)=>(Beds[Row*Columns+Column],Depths[Row*Columns+Column]));}
                for(var Tick=0;Tick<Ticks;Tick++){
                    // 途中でも向きと深さの違う流れを作る。
                    var Amount=Fixed((Random.NextDouble()-0.3)*0.2);
                    var (Column,Row)=(Random.Next(Columns),Random.Next(Rows));
                    var Before=State(Single);
                    Together.Add(Column,Row,Amount);
                    Single.Add(Column,Row,Amount);
                    Together.Tick();
                    Single.Tick();
                    if(!State(Together).SequenceEqual(State(Single))||Together.Drained!=Single.Drained){Different++;}
                    if(!State(Single).SequenceEqual(Before)){Moving++;}
                }
            }
        }
        return new(){["differentTicks"]=Different,["movingTicks"]=Moving,["lanesAvailable"]=System.Runtime.Intrinsics.X86.Avx2.IsSupported};
    }

    /// <summary>80×48 マスの、壁で分かれた 2 つの池。左の池だけが揺れ、右の池は静か。</summary>
    private static WaterFlowSolver Pool(){
        var Water=Create(80,48,0.25,2,0.02);
        Set(Water,(Column,Row)=>{
            if(Column==20){return (3,0);}
            if(Column>20){return ((Column*5+Row*3)%7*0.05,0.6-(Column*5+Row*3)%7*0.05);}
            return (0,Row<24?0.6:0.3);
        });
        return Water;
    }

    /// <summary>128×128 マス全部が動いている水の、1 ティックの時間。</summary>
    internal static JsonObject Speed(){
        const int Size=128;
        var Water=Create(Size,Size,0.25,2,0.01);
        Set(Water,(Column,Row)=>((Column*7+Row*13)%11/40.0,1+0.3*Math.Sin(Column*0.2)*Math.Cos(Row*0.15)));
        Water.SkipsResting=false;
        for(var Started=Stopwatch.GetTimestamp();Stopwatch.GetElapsedTime(Started).TotalSeconds<2;){Water.Tick();}
        var Times=new double[300];
        for(var Index=0;Index<Times.Length;Index++){
            var Started=Stopwatch.GetTimestamp();
            Water.Tick();
            Times[Index]=Stopwatch.GetElapsedTime(Started).TotalMilliseconds;
        }
        Array.Sort(Times);
        var Middle=Times[Times.Length/2];
        // 1 マスずつの時間も書き出す。合否には使わない。
        Water.UsesLanes=false;
        for(var Index=0;Index<Times.Length;Index++){
            var Started=Stopwatch.GetTimestamp();
            Water.Tick();
            Times[Index]=Stopwatch.GetElapsedTime(Started).TotalMilliseconds;
        }
        Array.Sort(Times);
        return new(){["millisecondsPerTick"]=Middle,["millisecondsOneByOne"]=Times[Times.Length/2],["steps"]=Water.Steps,["activeBlocks"]=Water.ActiveBlocks};
    }

    /// <summary>部品を置いたゲーム（tests/WaterFlowProbe）を窓なしで動かす。</summary>
    internal static JsonObject Game()=>Play(Path.Combine(Root(),"tests","WaterFlowProbe","bin"));

    /// <summary>論理座標が 192 ビットの構成でも、同じゲームの水が毎ティック同じになるかを比べる。</summary>
    internal static JsonObject Precision(){
        var Usual=Game()["digest"]!;
        var Wide=Play(Path.Combine(Root(),".artifacts","water192","bin","WaterFlowProbe"))["digest"]!;
        return new(){["logical192Same"]=JsonNode.DeepEquals(Usual,Wide),["digest"]=Usual.DeepClone(),["digest192"]=Wide.DeepClone()};
    }
    private static JsonObject Play(string Folder){
        var Program=Directory.EnumerateFiles(Folder,"WaterFlowProbe.dll",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var Output=Path.GetTempFileName();
        try{
            var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            Info.ArgumentList.Add(Program);
            Info.ArgumentList.Add(Output);
            using var Child=Process.Start(Info)!;
            var Errors=Child.StandardError.ReadToEndAsync();
            var Text=Child.StandardOutput.ReadToEndAsync();
            if(!Child.WaitForExit(TimeSpan.FromSeconds(100))){
                Child.Kill(true);
                throw new TimeoutException("水のゲームが終わりません。");
            }
            if(Child.ExitCode!=0){throw new InvalidOperationException($"水のゲームを実行できません。\n{Errors.Result}\n{Text.Result}");}
            return JsonNode.Parse(File.ReadAllText(Output))!.AsObject();
        }finally{
            File.Delete(Output);
        }
    }

    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("リポジトリの場所が分かりません。");
    }

    private static WaterFlowSolver Create(int Columns,int Rows,double CellSize,double MaximumDepth,double Friction)=>
        new(new WaterFlowGrid(Columns,Rows,Fixed(CellSize),Fixed(MaximumDepth),Fixed(Friction),TickRate));
    private static Fixed64 Fixed(double Value)=>new(new((long)Math.Round(Value*4294967296)));
    private static void Set(WaterFlowSolver Water,Func<int,int,(double Bed,double Depth)> Cell){
        for(var Row=0;Row<Water.Grid.Rows;Row++){
            for(var Column=0;Column<Water.Grid.Columns;Column++){
                var (Bed,Depth)=Cell(Column,Row);
                Water.SetBed(Column,Row,Fixed(Bed));
                Water.Add(Column,Row,Fixed(Depth));
            }
        }
    }
    private static Int128 Total(WaterFlowSolver Water){
        Int128 Sum=0;
        foreach(var Depth in Water.Depth){Sum+=Depth.Raw.Value;}
        return Sum;
    }
    private static Fixed64[] State(WaterFlowSolver Water)=>[..Water.Depth,..Water.SpeedR,..Water.SpeedF];

    /// <summary>板を外した後の、中間の深さ、中間の流れの速さ、波の先端の速さ。</summary>
    private static (double Depth,double Speed,double Shock) Stoker(double High,double Low){
        var Minimum=Low;
        var Maximum=High;
        for(var Index=0;Index<200;Index++){
            var Try=(Minimum+Maximum)/2;
            if(2*(Math.Sqrt(Gravity*High)-Math.Sqrt(Gravity*Try))>(Try-Low)*Math.Sqrt(Gravity/2*(1/Try+1/Low))){Minimum=Try;}else{Maximum=Try;}
        }
        var Depth=(Minimum+Maximum)/2;
        var Speed=2*(Math.Sqrt(Gravity*High)-Math.Sqrt(Gravity*Depth));
        return (Depth,Speed,Speed*Depth/(Depth-Low));
    }
}
