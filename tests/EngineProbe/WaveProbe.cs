using System.Diagnostics;
using System.Text.Json.Nodes;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;

namespace AIGameEngine.EngineProbe;

/// <summary>物に押された水を、押しのけた体積、波の速さの式、勢いの式と比べる。物理の世界は使わず、物の置き方を直に渡す。</summary>
internal static class WaveProbe{
    private const int TickRate=60;
    private const double Gravity=9.80665;

    /// <summary>1 つの範囲と、その中で動く物。</summary>
    private sealed class Basin{
        internal readonly WaterFlowSolver Water;
        internal readonly WaterLoads Loads=new();
        internal readonly SortedDictionary<ulong,PlacedShape> Bodies=[];
        internal bool Backwards;
        internal Basin(int Columns,int Rows,double CellSize,double Depth,Func<int,int,double>? Ground=null){
            this.Water=new(new WaterFlowGrid(Columns,Rows,Fixed(CellSize),Fixed(2),Fixed(0.01),TickRate));
            for(var Row=0;Row<Rows;Row++){
                for(var Column=0;Column<Columns;Column++){
                    var Bed=Ground?.Invoke(Column,Row)??0;
                    this.Water.SetBed(Column,Row,Fixed(Bed));
                    if(Depth>Bed){this.Water.Add(Column,Row,Fixed(Depth-Bed));}
                }
            }
        }
        internal void Box(ulong Id,double R,double U,double F,double HalfR,double HalfU,double HalfF,LogicalQuaternion? Turn=null)=>
            this.Bodies[Id]=new(Id,ColliderShape.Box,default,At(HalfR,HalfU,HalfF),0,0,null,At(R,U,F),Turn??LogicalQuaternion.Identity);
        internal void Tick(){
            this.Read();
            this.Water.Tick();
        }
        internal void Read(){
            foreach(var Body in this.Backwards?this.Bodies.Values.Reverse():this.Bodies.Values){this.Loads.Add(in Body,LogicalAffineTransform.Identity,this.Water.Grid);}
            this.Loads.Apply(this.Water,false);
        }
        internal IEnumerable<int> Cells=>from Row in Enumerable.Range(0,this.Water.Grid.Rows) from Column in Enumerable.Range(0,this.Water.Grid.Columns) select this.Water.Index(Column,Row);
        internal double Level(int Column,int Row)=>Value(this.Water.Bed(Column,Row))+Value(this.Water.Height(this.Water.Index(Column,Row)));
        internal Int128 Total=>this.Cells.Aggregate((Int128)0,(Sum,Cell)=>Sum+this.Water.Depth[Cell].Raw.Value);
    }

    /// <summary>置いたままの物のまわりが静まった後の水面を、押しのけた体積から求めた高さと比べる。</summary>
    internal static JsonObject Rise(){
        var Result=new JsonObject();
        var (Uneven,Active,Wrong,Mirror)=(0.0,0,0,0.0);
        // 8 m×8 m、深さ 1 m。物は中心にあり、半回転しても同じ形になる。
        double Share(string Name,double Volume,Action<Basin> Place){
            var Basin=new Basin(32,32,0.25,1);
            var Before=Basin.Total;
            Place(Basin);
            for(var Tick=0;Tick<TickRate*90;Tick++){
                Basin.Tick();
                if(Tick<TickRate*2){Mirror=Math.Max(Mirror,Enumerable.Range(0,32).Max(Row=>Math.Abs(Value(Basin.Water.Depth[Basin.Water.Index(3,Row)])-Value(Basin.Water.Depth[Basin.Water.Index(28,31-Row)]))));}
            }
            if(Basin.Total!=Before||Basin.Water.Drained!=0){Wrong++;}
            var Levels=(from Row in Enumerable.Range(0,32) from Column in Enumerable.Range(0,32) select Basin.Level(Column,Row)).ToArray();
            Uneven=Math.Max(Uneven,Levels.Max()-Levels.Min());
            Active+=Basin.Water.ActiveBlocks;
            var Rise=(Levels.Average()-1)*64/Volume;
            Result[Name]=Rise;
            return Rise;
        }
        var Sunk=new[]{
            Share("sunk",0.25,static Basin=>Basin.Box(1,0,0.4,0,0.5,0.125,0.5)),
            Share("sunkTurned",0.25,static Basin=>Basin.Box(1,0,0.45,0,0.5,0.125,0.5,Rotate(Logical.Vector3.UnitU,0.6))),
            // 床に半分埋まった物は、床より上の分だけを押しのける。
            Share("buried",0.125,static Basin=>Basin.Box(1,0,0,0,0.5,0.125,0.5)),
        };
        // 水面より 0.25 m 下まで沈んで止まっている物。上がった水面の分も含めて、体積は約 0.25 m³。
        var Floating=new[]{
            Share("floating",0.25,static Basin=>Basin.Box(1,0,1.25,0,0.5,0.5,0.5)),
            Share("floatingNarrow",0.0225,static Basin=>Basin.Box(1,0,1.25,0,0.15,0.5,0.15)),
        };
        Result["sunkWorstErrorPercent"]=Sunk.Max(static Value=>Math.Abs(Value-1)*100);
        Result["floatingLowestShare"]=Floating.Min();
        Result["floatingHighestShare"]=Floating.Max();
        Result["unevenMetres"]=Uneven;
        Result["activeBlocks"]=Active;
        Result["wrongTotals"]=Wrong;
        Result["mirrorErrorMetres"]=Mirror;
        return Result;
    }

    /// <summary>長い水路の端に物を沈め、波の先が届く時刻を √(gH) と比べる。</summary>
    internal static JsonObject Spread(){
        var Basin=new Basin(200,4,0.25,1);
        // 水が全部休んでから沈める。物が、休んでいる水を起こすことも確かめる。
        for(var Tick=0;Tick<TickRate;Tick++){Basin.Tick();}
        var Awake=Basin.Water.ActiveBlocks;
        // 高い波は √(gH) より速いので、低い波にする。
        Basin.Box(1,-23,0.4,0,1,0.02,1);
        var Levels=new List<double>();
        const int Column=100;
        for(var Tick=1;Tick<=TickRate*12;Tick++){
            Basin.Tick();
            Levels.Add(Basin.Level(Column,1)-1);
        }
        if(Levels.Max()<=0){return new(){["speedShare"]=0,["waveMetres"]=0,["awakeBlocksBefore"]=Awake};}
        // 山の半分の高さは、始めは物の端にある。測点を通る時刻を見る。
        var Arrived=(Levels.FindIndex(Level=>Level>Levels.Max()/2)+1.0)/TickRate;
        var Distance=(Column+0.5)*0.25-25+22;
        return new(){["speedShare"]=Distance/Arrived/Math.Sqrt(Gravity),["waveMetres"]=Levels.Max(),["awakeBlocksBefore"]=Awake};
    }

    /// <summary>乱数で動く物、増える物、消える物があっても、総量は変わらず、止まれば静まる。</summary>
    internal static JsonObject Moving(){
        const int Worlds=8;
        const int Ticks=600;
        var Random=new Random(20261227);
        double Between(double Low,double High)=>Low+Random.NextDouble()*(High-Low);
        var (Wrong,Negative,Fast,Different,Stirred,Active)=(0,0,0,0,0,0);
        var Limit=(long)((2*Math.Sqrt(Gravity*2)+0.001)*4294967296);
        var Late=0.0;
        for(var World=0;World<Worlds;World++){
            var Rough=Between(0,0.6);
            var Beds=Enumerable.Range(0,40*24).Select(_=>Between(0,Rough)).ToArray();
            var Basin=new Basin(40,24,0.25,1,(Column,Row)=>Beds[Row*40+Column]);
            var Other=new Basin(40,24,0.25,1,(Column,Row)=>Beds[Row*40+Column]){Backwards=true};
            var Movers=Enumerable.Range(0,5).Select(Index=>(Id:(ulong)Index+1,R:Between(-3,3),F:Between(-2,2),Speed:Between(0.5,8),Slide:Between(0,2),Half:Between(0.05,0.9),Tall:Between(0.01,0.6))).ToArray();
            var Before=Basin.Total;
            for(var Tick=0;Tick<Ticks+TickRate*150;Tick++){
                var Time=Math.Min(Tick,Ticks)/60.0;
                foreach(var To in new[]{Basin,Other}){
                    foreach(var Body in Movers){
                        if(Body.Id==5&&(Tick<150||Tick>450)){To.Bodies.Remove(5);continue;}
                        To.Box(Body.Id,Body.R+Body.Slide*Math.Sin(Time*Body.Speed),0.9+0.8*Math.Sin(Time*Body.Speed+Body.R),Body.F,Body.Half,Body.Tall,Body.Half/2,Rotate(Logical.Vector3.UnitF,Time*Body.Slide));
                    }
                    // 逆の順番の世界は、物が動いている間だけ比べる。
                    if(To==Basin||Tick<Ticks){To.Tick();}
                }
                if(Tick%20==0||Tick<Ticks){
                    if(Basin.Total!=Before||Basin.Water.Drained!=0){Wrong++;}
                    Negative+=Basin.Water.Depth.Count(Depth=>Depth.Raw.Value<0);
                    Fast+=Basin.Water.SpeedR.Concat(Basin.Water.SpeedF).Count(Speed=>Math.Abs(Speed.Raw.Value)>Limit);
                    if(Tick<Ticks&&!Basin.Water.Depth.AsSpan().SequenceEqual(Other.Water.Depth)){Different++;}
                }
                if(Tick==Ticks&&Basin.Water.SpeedR.Max(static Speed=>Math.Abs(Value(Speed)))>0.1){Stirred++;}
            }
            Late=Math.Max(Late,Basin.Water.SpeedR.Concat(Basin.Water.SpeedF).Max(static Speed=>Math.Abs(Value(Speed))));
            Active+=Basin.Water.ActiveBlocks;
        }
        return new(){["wrongTotals"]=Wrong,["negativeDepths"]=Negative,["tooFast"]=Fast,["orderDifferentTicks"]=Different,["worldsStirred"]=Stirred,["lateSpeed"]=Late,["lateActiveBlocks"]=Active};
    }

    /// <summary>物が水を引きずる勢いが、渡した量と合い、水が物を追い越さない。</summary>
    internal static JsonObject Push(){
        double Momentum(Basin Basin,bool AlongF){
            var (Speeds,Side)=(Basin.Water.SpeedR,1);
            if(AlongF){(Speeds,Side)=(Basin.Water.SpeedF,Basin.Water.Stride);}
            return Basin.Cells.Sum(Cell=>Value(Speeds[Cell])*(Value(Basin.Water.Depth[Cell-Side])+Value(Basin.Water.Depth[Cell]))/2);
        }
        var Worst=0.0;
        foreach(var (HalfR,HalfF,Turn) in ((double,double,double)[])[(0.5,0.5,0),(0.1,1,0.7),(0.05,0.05,0)]){
            var Basin=new Basin(32,32,0.25,1);
            Basin.Box(1,0.3,0.5,-0.4,HalfR,0.2,HalfF,Rotate(Logical.Vector3.UnitU,Turn));
            Basin.Read();
            // 押しのけた体積の水が、秒速 5 cm と -2 cm だけ速くなる勢い。
            Basin.Loads.Drive(1,Basin.Water,Fixed(0.05),Fixed(-0.02),Fixed(3),Fixed(-3));
            var Volume=8*HalfR*0.2*HalfF/0.0625;
            Worst=Math.Max(Worst,Math.Abs(Momentum(Basin,false)/(0.05*Volume)-1));
            Worst=Math.Max(Worst,Math.Abs(Momentum(Basin,true)/(-0.02*Volume)-1));
        }
        var Hard=new Basin(32,32,0.25,1);
        Hard.Box(1,0,0.5,0,1,0.4,1);
        Hard.Read();
        for(var Index=0;Index<100;Index++){Hard.Loads.Drive(1,Hard.Water,Fixed(50),Fixed(-50),Fixed(2),Fixed(-1));}
        return new(){["worstErrorPercent"]=Worst*100,["fastestR"]=Hard.Water.SpeedR.Max(static Speed=>Value(Speed)),["fastestF"]=-Hard.Water.SpeedF.Min(static Speed=>Value(Speed)),
            ["backwards"]=Hard.Water.SpeedR.Count(static Speed=>Speed.Raw.Value<0)+Hard.Water.SpeedF.Count(static Speed=>Speed.Raw.Value>0)};
    }

    /// <summary>128×128 マスの全部が動き、32 個の箱が毎ティック動くときの、1 ティックの時間。</summary>
    internal static JsonObject Speed(){
        var Basin=new Basin(128,128,0.25,1);
        var (Best,BestShapes)=(double.MaxValue,double.MaxValue);
        var Active=int.MaxValue;
        for(var Tick=0;Tick<600;Tick++){
            if(Tick%20==0){
                for(var Index=0;Index<128;Index+=5){Basin.Water.Add(Index,(Index*7+Tick)%128,Fixed(0.05));}
            }
            for(ulong Index=0;Index<32;Index++){
                Basin.Box(Index+1,(int)Index%8*4-14+Math.Sin(Tick*0.03),1+0.1*Math.Sin(Tick*0.05+Index),(int)Index/8*8.0-12,0.3,0.2,0.5,Rotate(Logical.Vector3.UnitU,Index*0.3+Tick*0.01));
            }
            var Started=Stopwatch.GetTimestamp();
            Basin.Read();
            var Shapes=Stopwatch.GetElapsedTime(Started).TotalMilliseconds;
            Basin.Water.Tick();
            if(Tick<60){continue;}
            BestShapes=Math.Min(BestShapes,Shapes);
            Best=Math.Min(Best,Stopwatch.GetElapsedTime(Started).TotalMilliseconds);
            Active=Math.Min(Active,Basin.Water.ActiveBlocks);
        }
        return new(){["millisecondsPerTick"]=Best,["millisecondsForShapes"]=BestShapes,["activeBlocks"]=Active};
    }

    /// <summary>箱を落とすゲーム（tests/WaterBodyProbe）を、窓なしで動かす。1 本と 8 本のスレッドで、結果を比べる。</summary>
    internal static JsonObject Game(){
        var Result=GameProcess.Play("WaterBodyProbe","waves",1);
        var Many=GameProcess.Play("WaterBodyProbe","waves",8);
        Result["threadsSame"]=JsonNode.DeepEquals(Result["digest"],Many["digest"]);
        return Result;
    }

    private static Fixed64 Fixed(double Value)=>new(new((long)Math.Round(Value*4294967296)));
    private static double Value(Fixed64 Number)=>Number.Raw.Value/4294967296.0;
    private static Logical.Vector3 At(double R,double U,double F)=>new(Number(R),Number(U),Number(F));
    private static LogicalScalar Number(double Value)=>LogicalScalar.ParseInvariant(Value.ToString("F12",System.Globalization.CultureInfo.InvariantCulture));
    private static LogicalQuaternion Rotate(Logical.Vector3 Axis,double Angle){
        LogicalQuaternion.TryCreateAxisAngle(Axis,Number(Angle),out var Result);
        return Result;
    }
}
