using System.Diagnostics;
using System.Text.Json.Nodes;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;

namespace AIGameEngine.EngineProbe;

/// <summary>水をせき止める物を、形の式、漏れた量、総量、すき間を通る量と比べる。物理の世界は使わず、物の置き方を直に渡す。</summary>
internal static class GateProbe{
    private const int TickRate=60;
    private const double Gravity=9.80665;

    /// <summary>1 つの範囲と、その中の物。</summary>
    private sealed class Tank{
        internal readonly WaterFlowSolver Water;
        internal readonly WaterBlocks Blocks=new();
        internal readonly SortedDictionary<ulong,PlacedShape> Bodies=[];
        internal LogicalAffineTransform Place=LogicalAffineTransform.Identity;
        internal Tank(int Columns,int Rows,double CellSize,Func<int,int,double>? Ground=null,double Friction=0.01){
            this.Water=new(new WaterFlowGrid(Columns,Rows,Fixed(CellSize),Fixed(2),Fixed(Friction),TickRate));
            this.Blocks.Reset(Columns,Rows);
            for(var Row=0;Row<Rows;Row++){
                for(var Column=0;Column<Columns;Column++){this.Blocks.SetGround(Column,Row,Fixed(Ground?.Invoke(Column,Row)??0));}
            }
        }
        internal void Box(ulong Id,double R,double U,double F,double HalfR,double HalfU,double HalfF,LogicalQuaternion? Turn=null)=>
            this.Bodies[Id]=new(Id,ColliderShape.Box,default,At(HalfR,HalfU,HalfF),0,0,null,At(R,U,F),Turn??LogicalQuaternion.Identity);
        internal bool Read(){
            foreach(var Body in this.Bodies.Values){this.Blocks.Add(in Body,in this.Place,this.Water.Grid);}
            return this.Blocks.Apply(this.Water,false);
        }
        /// <summary>決めた高さまで水を入れる。</summary>
        internal void Fill(double Level,Func<int,int,bool> Inside){
            for(var Row=0;Row<this.Water.Grid.Rows;Row++){
                for(var Column=0;Column<this.Water.Grid.Columns;Column++){
                    var Depth=Fixed(Level)-this.Water.Bed(Column,Row);
                    if(Inside(Column,Row)&&Depth.Raw.Value>0){this.Water.Add(Column,Row,Depth);}
                }
            }
        }
        internal Int128 Total(Func<int,int,bool>? Inside=null){
            Int128 Sum=0;
            for(var Row=0;Row<this.Water.Grid.Rows;Row++){
                for(var Column=0;Column<this.Water.Grid.Columns;Column++){
                    if(Inside?.Invoke(Column,Row)??true){Sum+=this.Water.Depth[this.Water.Index(Column,Row)].Raw.Value;}
                }
            }
            return Sum;
        }
    }

    /// <summary>乱数で置いた形の中の点を細かく調べ、どのマスのどの高さにあるかを、切り分けた答えと比べる。</summary>
    internal static JsonObject Cells(){
        const int Worlds=80;
        const int Fine=48;
        var Random=new Random(20261225);
        double Between(double Low,double High)=>Low+Random.NextDouble()*(High-Low);
        var (Missing,Extra,Cells,Thin)=(0,0,0,0);
        var Loosest=0.0;
        var Raised=true;
        var Block=PhysicsShapeAsset.CreateConvex("gate-block",[..from R in (double[])[-0.5,0.5] from U in (double[])[-0.3,0.3] from F in (double[])[-0.2,0.2] select At(R,U,F)]);
        for(var World=0;World<Worlds;World++){
            var CellSize=Between(0.1,0.4);
            var Yaw=Between(-3,3);
            var Tank=new Tank(48,40,CellSize){Place=new(new(Number(Math.Cos(Yaw)),0,Number(Math.Sin(Yaw))),Logical.Vector3.UnitU,new(Number(-Math.Sin(Yaw)),0,Number(Math.Cos(Yaw))),At(700,-30,90))};
            var Shape=(ColliderShape)new[]{(int)ColliderShape.Box,(int)ColliderShape.Sphere,(int)ColliderShape.Capsule,(int)ColliderShape.ConvexAsset}[World%4];
            var (R,U,F)=(Between(0.05,2),Between(0.05,1.5),Between(0.01,0.6));
            // 8 個に 1 個は、どのマスより薄い板にする。
            if(World%8==0){F=Between(0.01,0.04);}
            var (Radius,Half)=(Between(0.1,1.2),Between(0.1,1.2));
            var Axis=new Logical.Vector3(Number(Between(-1,1)),Number(Between(-1,1)),Number(Between(-1,1)));
            Axis.TryNormalize(out Axis);
            var Turn=World%5==0?LogicalQuaternion.Identity:Rotate(Axis,Between(-3,3));
            var Centre=At(700+Between(-3,3),-30+Between(-1,2),90+Between(-3,3));
            var Offset=At(Between(-0.5,0.5),Between(-0.5,0.5),Between(-0.5,0.5));
            var Body=new PlacedShape(1,Shape,Offset,At(R,U,F),Number(Radius),Number(Half),Shape==ColliderShape.ConvexAsset?Block:null,Centre,Turn);
            // 上下に動いた物は、切り口を使い回す。2 回動かした答えが、その場所で切り直した答えと、1 ビットも違わないこと。
            var Kept=new WaterShapes();
            foreach(var Rise in (double[])[0,Between(-2,2),Between(-2,2)]){
                var Moved=Body with{Position=Centre+Logical.Vector3.UnitU*Number(Rise)};
                Kept.Add(in Moved,in Tank.Place,Tank.Water.Grid);
                Raised&=Kept.Of(1).SequenceEqual(WaterPieces.Cut(in Moved,in Tank.Place,Tank.Water.Grid));
            }
            var Pieces=WaterPieces.Cut(in Body,in Tank.Place,Tank.Water.Grid).ToDictionary(static Piece=>(Piece.Column,Piece.Row));
            Cells+=Pieces.Count;
            // 形の軸に沿った点を、範囲の格子の上へ移す。
            Turn.TryRotate(Logical.Vector3.UnitR,out var AxisR);
            Turn.TryRotate(Logical.Vector3.UnitU,out var AxisU);
            Turn.TryRotate(Logical.Vector3.UnitF,out var AxisF);
            Turn.TryRotate(Offset,out var Shift);
            double[] Middle=[Value(Centre.R+Shift.R)-700,Value(Centre.U+Shift.U)+30,Value(Centre.F+Shift.F)-90];
            var (ReachR,ReachU,ReachF)=Shape switch{
                ColliderShape.Box=>(R,U,F),ColliderShape.ConvexAsset=>(0.5,0.3,0.2),ColliderShape.Sphere=>(Radius,Radius,Radius),_=>(Radius,Radius+Half,Radius),
            };
            if(ReachF*2<CellSize){Thin++;}
            // 点と点の間の、一番遠い所までの長さ。
            var Gap=Math.Sqrt(ReachR*ReachR+ReachU*ReachU+ReachF*ReachF)/Fine;
            // 球とカプセルは多面体で表す。その分だけ、形の内側と外側へずれてよい。
            var Round=Shape is ColliderShape.Sphere or ColliderShape.Capsule?Radius*0.09:0;
            // 形の中のどの点からも、この長さの中に、調べた点が必ずある。
            var Slack=Gap*2+Round*2;
            var Around=(int)Math.Ceiling(Slack/CellSize);
            // マスごとに、Slack まで広げたマスの中にある点の、一番低い高さと高い高さ。
            var Seen=new Dictionary<(int,int),(double Bottom,double Top)>();
            for(var A=0;A<=Fine;A++){
                for(var B=0;B<=Fine;B++){
                    for(var C=0;C<=Fine;C++){
                        var (X,Y,Z)=((2.0*A/Fine-1)*ReachR,(2.0*B/Fine-1)*ReachU,(2.0*C/Fine-1)*ReachF);
                        var Straight=Shape==ColliderShape.Capsule?Math.Clamp(Y,-Half,Half):0;
                        if(Round>0&&X*X+(Y-Straight)*(Y-Straight)+Z*Z>(Radius-Round)*(Radius-Round)){continue;}
                        double Along(Func<Logical.Vector3,LogicalScalar> Part,int Index)=>Middle[Index]+X*Value(Part(AxisR))+Y*Value(Part(AxisU))+Z*Value(Part(AxisF));
                        var (PointR,PointU,PointF)=(Along(static V=>V.R,0),Along(static V=>V.U,1),Along(static V=>V.F,2));
                        var Column=(PointR*Math.Cos(Yaw)+PointF*Math.Sin(Yaw))/CellSize+24;
                        var Row=(-PointR*Math.Sin(Yaw)+PointF*Math.Cos(Yaw))/CellSize+20;
                        for(var Beside=-Around;Beside<=Around;Beside++){
                            for(var Ahead=-Around;Ahead<=Around;Ahead++){
                                var Wide=((int)Math.Floor(Column)+Beside,(int)Math.Floor(Row)+Ahead);
                                if(Outside(Column,Wide.Item1)*CellSize>Slack||Outside(Row,Wide.Item2)*CellSize>Slack){continue;}
                                if(!Seen.TryGetValue(Wide,out var Span)){Span=(PointU,PointU);}
                                Seen[Wide]=(Math.Min(Span.Bottom,PointU),Math.Max(Span.Top,PointU));
                            }
                        }
                        // 境目から 1/500 マスの中は、どちらのマスでもよい。
                        if(Math.Abs(Column-Math.Round(Column))<0.002||Math.Abs(Row-Math.Round(Row))<0.002||Column<0||Row<0||Column>=48||Row>=40){continue;}
                        var Cell=((int)Column,(int)Row);
                        if(!Pieces.TryGetValue(Cell,out var Piece)||PointU<Value(Piece.Bottom)-1e-4||PointU>Value(Piece.Top)+1e-4){Missing++;}
                    }
                }
            }
            foreach(var (Cell,Piece) in Pieces){
                if(!Seen.TryGetValue(Cell,out var Span)){Extra++;continue;}
                Loosest=Math.Max(Loosest,Math.Max(Span.Bottom-Value(Piece.Bottom),Value(Piece.Top)-Span.Top)-Slack);
            }
        }
        return new(){["missingPoints"]=Missing,["extraCells"]=Extra,["looserThanPointsMetres"]=Loosest,["cells"]=Cells,["thinnerThanCell"]=Thin,["raisedSame"]=Raised};
        // マスの端から、外へ何マス離れているか。
        static double Outside(double Point,int Cell)=>Math.Max(Math.Max(Cell-Point,Point-Cell-1),0);
    }

    /// <summary>左だけに水を入れ、板を 60 秒閉じておく。右へ漏れた量を測る。</summary>
    internal static JsonObject Closed(){
        var Result=new JsonObject();
        Int128 Worst=0;
        var Count=0;
        var Waves=0;
        void Check(string Name,Action<Tank> Close,Func<int,int,bool> Left,Func<int,int,bool> Right,double Yaw=0){
            var Tank=new Tank(40,24,0.25);
            Close(Tank);
            Tank.Read();
            Tank.Fill(1,Left);
            // 左の端を高くして、波を板へぶつける。
            for(var Row=0;Row<24;Row++){Tank.Water.Add(0,Row,Fixed(0.8));}
            var Before=Tank.Total();
            for(var Tick=0;Tick<TickRate*60;Tick++){
                Tank.Read();
                Tank.Water.Tick();
                if(Tick==60&&Tank.Water.ActiveBlocks>0){Waves++;}
            }
            var Leak=Tank.Total(Right);
            if(Tank.Total()!=Before||Tank.Water.Drained!=0){Leak=Int128.MaxValue;}
            Worst=Int128.Max(Worst,Leak);
            Result[Name]=(double)Leak/4294967296;
            Count++;
        }
        // マスは 0.25 m、範囲は -5～5 と -3～3 m。
        Check("thin",static Tank=>Tank.Box(1,0.6,1,0,0.01,1.5,4),static(Column,_)=>Column<22,static(Column,_)=>Column>22);
        Check("onEdge",static Tank=>Tank.Box(1,0.5,1,0,0.01,1.5,4),static(Column,_)=>Column<21,static(Column,_)=>Column>22);
        Check("diagonal",static Tank=>Tank.Box(1,0,1,0,0.01,1.5,8,Rotate(Logical.Vector3.UnitU,0.6)),
            static(Column,Row)=>Side(Column,Row,0.6)<-0.5,static(Column,Row)=>Side(Column,Row,0.6)>0.5);
        Check("nearFloor",static Tank=>Tank.Box(1,0.6,1.009,0,0.05,1,4),static(Column,_)=>Column<22,static(Column,_)=>Column>22);
        Check("stacked",static Tank=>{
            for(ulong Index=0;Index<4;Index++){Tank.Box(9-Index,0.6,0.25+0.5*Index,0,0.1,0.25,4);}
        },static(Column,_)=>Column<22,static(Column,_)=>Column>22);
        // 積んだ箱の間が 5 mm あいていても、着いているとみなす。
        Check("stackedLoosely",static Tank=>{
            for(ulong Index=0;Index<4;Index++){Tank.Box(9-Index,0.6,0.255+0.505*Index,0,0.1,0.25,4);}
        },static(Column,_)=>Column<22,static(Column,_)=>Column>22);
        Check("overlapping",static Tank=>{
            Tank.Box(1,0.6,1,-2,0.1,1,1.3);
            Tank.Box(2,0.6,1,0,0.1,1,1.3,Rotate(Logical.Vector3.UnitF,0.05));
            Tank.Box(3,0.6,1,2,0.1,1,1.3);
        },static(Column,_)=>Column<21,static(Column,_)=>Column>23);
        Result["worstLeakBits"]=(double)Worst;
        Result["gates"]=Count;
        Result["gatesHitByWaves"]=Waves;
        return Result;
        static double Side(int Column,int Row,double Angle){
            Rotate(Logical.Vector3.UnitU,Angle).TryRotate(Logical.Vector3.UnitR,out var Normal);
            return ((Column+0.5)*0.25-5)*Value(Normal.R)+((Row+0.5)*0.25-3)*Value(Normal.F);
        }
    }

    /// <summary>乱数で動く門、開け閉め、増える板、消える板があっても、総量は変わらない。</summary>
    internal static JsonObject Moving(){
        const int Worlds=16;
        const int Ticks=600;
        var Random=new Random(20261226);
        double Between(double Low,double High)=>Low+Random.NextDouble()*(High-Low);
        var (Wrong,Negative,Fast,Changes,Passed,Different)=(0,0,0,0,0,0);
        // 理論上の最大の速さは 2√(gH)。丸めの分だけ余裕を見る。
        var Limit=(long)((2*Math.Sqrt(Gravity*2)+0.001)*4294967296);
        for(var World=0;World<Worlds;World++){
            var Rough=Between(0,0.6);
            var Beds=Enumerable.Range(0,40*24).Select(_=>Between(0,Rough)).ToArray();
            var Tank=new Tank(40,24,0.25,(Column,Row)=>Beds[Row*40+Column]);
            // 同じ物を逆の順番で渡しても、同じ答えになる。
            var Other=new Tank(40,24,0.25,(Column,Row)=>Beds[Row*40+Column]);
            var Doors=Enumerable.Range(0,4).Select(Index=>(Id:(ulong)Index+1,R:Between(-3,3),F:Between(-2,2),Turn:Between(-3,3),Speed:Between(0.5,4),Slide:Between(-1,1),Wide:Between(0.3,3))).ToArray();
            Tank.Fill(1.2,static(Column,_)=>Column<20);
            Other.Fill(1.2,static(Column,_)=>Column<20);
            var Before=Tank.Total();
            for(var Tick=0;Tick<Ticks;Tick++){
                var Time=Tick/60.0;
                void Set(Tank To,IEnumerable<(ulong Id,double R,double F,double Turn,double Speed,double Slide,double Wide)> From){
                    foreach(var Door in From){
                        // 4 枚目の板は、途中で現れて、途中で消える。
                        if(Door.Id==4&&(Tick<150||Tick>450)){To.Bodies.Remove(4);continue;}
                        To.Box(Door.Id,Door.R+Door.Slide*Math.Sin(Time),1+Math.Sin(Time*Door.Speed),Door.F,0.05,1,Door.Wide,Rotate(Logical.Vector3.UnitU,Door.Turn));
                    }
                    if(To.Read()){Changes++;}
                }
                Set(Tank,Doors);
                Set(Other,Doors.Reverse());
                Tank.Water.Tick();
                Other.Water.Tick();
                if(Tank.Total()!=Before||Tank.Water.Drained!=0){Wrong++;}
                Negative+=Tank.Water.Depth.Count(Depth=>Depth.Raw.Value<0);
                Fast+=Tank.Water.SpeedR.Concat(Tank.Water.SpeedF).Count(Speed=>Math.Abs(Speed.Raw.Value)>Limit);
                if(!Tank.Water.Depth.AsSpan().SequenceEqual(Other.Water.Depth)){Different++;}
            }
            if(Tank.Total(static(Column,_)=>Column>=20)>Before/20){Passed++;}
        }
        // 静かな水へ板を下ろすと、板の上には水が残らず、板の左右へ同じだけ移る。
        var Still=new Tank(40,24,0.25);
        Still.Read();
        Still.Fill(1,static(_,_)=>true);
        var All=Still.Total();
        Still.Box(1,0.1,1,0,0.01,1,4);
        Still.Read();
        var OnTop=Still.Total(static(Column,_)=>Column==20);
        if(Still.Total()!=All||Still.Total(static(Column,_)=>Column<20)-Still.Total(static(Column,_)=>Column==0)!=Still.Total(static(Column,_)=>Column>20)){Wrong++;}
        return new(){["wrongTotals"]=Wrong,["negativeDepths"]=Negative,["tooFast"]=Fast,["changes"]=Changes,["worldsWhereWaterPassed"]=Passed,["orderDifferentTicks"]=Different,["bitsLeftOnTop"]=(double)OnTop};
    }

    /// <summary>少し開けた門の下を通る量を、重さで落ちる速さの式と比べる。上まで開けた門は、門が無いのと同じ。</summary>
    internal static JsonObject Gap(){
        var Result=new JsonObject();
        var Shares=new List<double>();
        foreach(var Open in (double[])[0.05,0.1,0.2,0.3]){
            // 左の 20 m と右の 20 m。右は 5 m 低いので、出た水は戻らない。
            var Tank=new Tank(160,4,0.25,static(Column,_)=>Column<84?0:-5,0);
            Tank.Box(1,0.125,Open+1.5,0,0.05,1.5,4);
            Tank.Read();
            Tank.Fill(1.5,static(Column,_)=>Column<80);
            for(var Tick=0;Tick<TickRate*3;Tick++){Tank.Water.Tick();}
            var Before=Tank.Total(static(Column,_)=>Column<80);
            var Seconds=2;
            for(var Tick=0;Tick<TickRate*Seconds;Tick++){Tank.Water.Tick();}
            var After=Tank.Total(static(Column,_)=>Column<80);
            // 幅 1 m、1 秒あたりに通った量 ÷（すき間 × √(2g × 水の深さ)）。
            var Flow=(double)(Before-After)/4294967296*0.25/4/Seconds;
            var Level=Value(Tank.Water.Depth[Tank.Water.Index(70,1)]);
            Shares.Add(Flow/(Open*Math.Sqrt(2*Gravity*Level)));
            Result[$"share{Open}"]=Shares[^1];
        }
        Result["lowestShare"]=Shares.Min();
        Result["highestShare"]=Shares.Max();
        // 水面より上まで開けた門と、水の下に沈めた梁。
        var (Free,Raised,Sunk)=(Run(null),Run(3.0),Run(0.2));
        Result["raisedSame"]=Free.Text==Raised.Text;
        Result["beamPassesOverAndUnder"]=Sunk.Right>0.2*Free.Right&&Sunk.Right<Free.Right;
        return Result;
        static (string Text,double Right) Run(double? Height){
            var Tank=new Tank(80,4,0.25);
            if(Height is{ } Middle){Tank.Box(1,0.125,Middle+0.1,0,0.05,0.1,4);}
            Tank.Read();
            Tank.Fill(1.5,static(Column,_)=>Column<40);
            Tank.Fill(0.1,static(Column,_)=>Column>=40);
            var Start=Tank.Total(static(Column,_)=>Column>=41);
            for(var Tick=0;Tick<TickRate;Tick++){Tank.Water.Tick();}
            return (string.Join(',',Tank.Water.Depth.Select(static Depth=>Depth.Raw.Value)),(double)(Tank.Total(static(Column,_)=>Column>=41)-Start));
        }
    }

    /// <summary>128×128 マスの全部が動き、32 枚の門が毎ティック動くときの、1 ティックの時間。</summary>
    internal static JsonObject Speed(){
        var Tank=new Tank(128,128,0.25);
        Tank.Fill(1,static(Column,Row)=>true);
        var Best=double.MaxValue;
        var Active=int.MaxValue;
        for(var Tick=0;Tick<600;Tick++){
            // 休む区画が無いように、いつも全部の区画の水を揺らす。
            for(var Row=4;Row<128;Row+=16){
                for(var Column=4;Column<128;Column+=16){Tank.Water.Add(Column,Row,Fixed(Tick%2==0?0.05:-0.05));}
            }
            // 半分は上下に動く門、半分は回る扉。
            for(ulong Index=0;Index<32;Index++){
                var (Height,Turn)=(1.2+Math.Sin(Tick*0.05+Index),Index*0.3);
                if(Index%2==1){(Height,Turn)=(1.2,Index*0.3+Tick*0.02);}
                Tank.Box(Index+1,(int)Index%8*4-14,Height,(int)Index/8*8.0-12,0.05,1,1.5,Rotate(Logical.Vector3.UnitU,Turn));
            }
            var Started=Stopwatch.GetTimestamp();
            Tank.Read();
            Tank.Water.Tick();
            if(Tick<60){continue;}
            Best=Math.Min(Best,Stopwatch.GetElapsedTime(Started).TotalMilliseconds);
            Active=Math.Min(Active,Tank.Water.ActiveBlocks);
        }
        return new(){["millisecondsPerTick"]=Best,["activeBlocks"]=Active};
    }

    /// <summary>門のあるゲーム（tests/WaterBodyProbe）を、窓なしで動かす。1 本と 8 本のスレッドで、結果を比べる。</summary>
    internal static JsonObject Game(){
        var Result=GameProcess.Play("WaterBodyProbe","gates",1);
        var Many=GameProcess.Play("WaterBodyProbe","gates",8);
        Result["threadsSame"]=JsonNode.DeepEquals(Result["digest"],Many["digest"]);
        return Result;
    }

    private static Fixed64 Fixed(double Value)=>new(new((long)Math.Round(Value*4294967296)));
    private static double Value(Fixed64 Number)=>Number.Raw.Value/4294967296.0;
    private static double Value(LogicalScalar Number){
        Number.TryToSingle(out var Result);
        return Result;
    }
    private static Logical.Vector3 At(double R,double U,double F)=>new(Number(R),Number(U),Number(F));
    private static LogicalScalar Number(double Value)=>LogicalScalar.ParseInvariant(Value.ToString("F12",System.Globalization.CultureInfo.InvariantCulture));
    private static LogicalQuaternion Rotate(Logical.Vector3 Axis,double Angle){
        LogicalQuaternion.TryCreateAxisAngle(Axis,Number(Angle),out var Result);
        return Result;
    }
}
