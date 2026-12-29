using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using Fixed64=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q32_32>;
namespace AIGameEngine.Runtime.Physics;
/// <summary>水の格子の設定。長さは m、速さは m/s。<paramref name="Gravity"/> 未指定時は標準重力を使用する。</summary>
/// <param name="MaximumDepth">想定する一番深い水。速さの上限と、1 ティックを何回に分けて計算するかを決める。</param>
/// <param name="Friction">底のざらつき（単位なし）。止める力は、速さの二乗に比例し、深さに反比例する。</param>
/// <param name="Gravity">重力の強さ（m/s²）。未指定時は <see cref="GravityQuery.RestingStrength"/> を用いる。</param>
public readonly record struct WaterFlowGrid(int Columns,int Rows,Fixed64 CellSize,Fixed64 MaximumDepth,Fixed64 Friction,int TickRate,
    bool OpenLeft=false,bool OpenRight=false,bool OpenBack=false,bool OpenFront=false,Fixed64? Gravity=null);
/// <summary>
/// 上から見た格子の上で、水を流す。マスの中心に深さ、境目に速さを置く浅い水の式で、勢いは保存する形で運ぶ（Stelling と Duinmeijer、2003 年）。
/// 値は小数 32 ビットの固定小数点の生の値で計算する。掛け算は 0 へ向けて丸めるので、向きを反転した流れは、値も反転するだけで変わらない。
/// </summary>
public sealed class WaterFlowSolver {
    private const int BlockShift=4;
    private const int BlockSize=1<<BlockShift;
    private const long One=1L<<32;
    /// <summary>既定の重力の強さ（m/s²）。</summary>
    private static readonly long DefaultStrength=Fixed64Math.Narrow(GravityQuery.RestingStrength).Raw.Value;
    /// <summary>これより浅い水（1 mm）は、動かない。</summary>
    private const long Dry=One/1000;
    /// <summary>流れをいつも少しずつ遅くする強さ（0.002 m/s²）。弱い揺れが止まる。</summary>
    private const long Calming=One/500;
    /// <summary>深さの上限（4096 m）。これを超えたら、計算を止める。</summary>
    private const int DepthBits=44;
    private readonly long Strength;
    private readonly long[]Beds;
    /// <summary>境目を 1 回に通る水。通った先のマスの深さが、この分だけ増える。</summary>
    private readonly long[]FlowR;
    private readonly long[]FlowF;
    /// <summary>出ていく水がマスの水より多いとき、出ていく分に掛ける割合。</summary>
    private readonly long[]Keep;
    private Fixed64[]NextR;
    private Fixed64[]NextF;
    private readonly int BlockColumns;
    private readonly int BlockRows;
    /// <summary>直前の計算で水が動いたか、外から変えられた区画。</summary>
    private readonly bool[]Moving;
    private readonly int[]Active;
    /// <summary>1 回の時間 ÷ マスの大きさ、重力 × その値、1 回の弱まり、ざらつき × 1 回の時間 × 2、速さの上限。</summary>
    private readonly long Ratio;
    private readonly long Pull;
    private readonly long Calm;
    private readonly long Drag;
    private readonly long Limit;
    private readonly List<Barrier>Barriers=[];
    /// <summary>水を押しのける物。同じマスの物が続けて並ぶ。</summary>
    private readonly List<WaterLoad>Loads=[];
    /// <summary>物に押しのけられた水が、水面を持ち上げている高さ。</summary>
    private readonly long[]Raised;
    /// <summary>物を渡し直す前の <see cref="Raised"/>。</summary>
    private readonly SortedDictionary<int,long>RaisedBefore=[];
    public WaterFlowSolver(in WaterFlowGrid Grid){
        if(Grid.Columns<=0){ throw new ArgumentOutOfRangeException(nameof(Grid),"Columns must be positive."); }
        if(Grid.Rows<=0){ throw new ArgumentOutOfRangeException(nameof(Grid),"Rows must be positive."); }
        if(Grid.CellSize.Raw.Value<=0){ throw new ArgumentOutOfRangeException(nameof(Grid),"CellSize must be positive."); }
        if(Grid.MaximumDepth.Raw.Value<0){ throw new ArgumentOutOfRangeException(nameof(Grid),"MaximumDepth must be non-negative."); }
        if(Grid.Friction.Raw.Value<0){ throw new ArgumentOutOfRangeException(nameof(Grid),"Friction must be non-negative."); }
        if(Grid.TickRate<=0){ throw new ArgumentOutOfRangeException(nameof(Grid),"TickRate must be positive."); }
        if(Grid.Gravity is { } CustomGravity){
            if(CustomGravity.Raw.Value<=0){ throw new ArgumentOutOfRangeException(nameof(Grid),"Gravity must be positive."); }
            this.Strength=CustomGravity.Raw.Value;
        } else {
            this.Strength=DefaultStrength;
        }
        this.Grid=Grid;
        this.Stride=Grid.Columns+2;
        var Count=this.Stride*(Grid.Rows+2);
        this.Depth=new Fixed64[Count];
        this.SpeedR=new Fixed64[Count];
        this.SpeedF=new Fixed64[Count];
        this.NextR=new Fixed64[Count];
        this.NextF=new Fixed64[Count];
        this.Beds=new long[Count];
        this.FlowR=new long[Count];
        this.FlowF=new long[Count];
        this.Keep=new long[Count];
        this.Raised=new long[Count];
        Array.Fill(this.Keep,One);
        this.BlockColumns=(Grid.Columns+BlockSize-1)>>BlockShift;
        this.BlockRows=(Grid.Rows+BlockSize-1)>>BlockShift;
        this.Moving=new bool[this.BlockColumns*this.BlockRows];
        this.Active=new int[this.Moving.Length];
        // 上限は、せき止めた水を放したときに先端が進む速さ 2√(gH)。
        var Wave=SquareRoot((UInt128)(ulong)Multiply(this.Strength,Grid.MaximumDepth.Raw.Value)<<32);
        this.Limit=Wave*2;
        // 流れと波を合わせても、1 回に 1 マスより先へ進まない回数に分ける。
        var Reach=(Int128)Wave*3*One/((Int128)Grid.CellSize.Raw.Value*Grid.TickRate);
        this.Steps=Math.Max(1,(int)((Reach+One-1)/One));
        var Rate=(long)Grid.TickRate*this.Steps;
        this.Ratio=(long)((Int128)One*One/((Int128)Grid.CellSize.Raw.Value*Rate));
        this.Pull=Multiply(this.Strength,this.Ratio);
        this.Calm=Calming/Rate;
        this.Drag=Grid.Friction.Raw.Value*2/Rate;
    }
    public WaterFlowGrid Grid { get; }
    public int Stride { get; }
    /// <summary>1 ティックを何回に分けて計算するか。</summary>
    public int Steps { get; }
    /// <summary>マスごとの深さ。まわりに 1 マスずつ、いつも 0 の縁がある。</summary>
    public Fixed64[]Depth { get;private set; }
    /// <summary>マスの -R 側の境目を、+R へ通る速さ。</summary>
    public Fixed64[]SpeedR { get;private set; }
    /// <summary>マスの -F 側の境目を、+F へ通る速さ。</summary>
    public Fixed64[]SpeedF { get;private set; }
    /// <summary>外へ流れ出た水の、深さの合計。</summary>
    public Int128 Drained { get;private set; }
    /// <summary>直前の計算で動かした区画の数。</summary>
    public int ActiveBlocks { get;private set; }
    /// <summary>深さが上限を超えた。もう進まない。</summary>
    public bool Overflowed { get;private set; }
    /// <summary>試験用。false なら、休んでいる区画も計算する。</summary>
    public bool SkipsResting { get;set; }=true;
    /// <summary>試験用。false なら、1 マスずつ計算する。</summary>
    public bool UsesLanes { get;set; }=true;
    public int Index(int Column,int Row)=>(Row+1)*this.Stride+Column+1;
    public Fixed64 Bed(int Column,int Row)=>new(new(this.Beds[this.Index(Column,Row)]));
    public void SetBed(int Column,int Row,Fixed64 Level){
        ref var Bed=ref this.Beds[this.Index(Column,Row)];
        if(Bed==Level.Raw.Value){ return; }
        Bed=Level.Raw.Value;
        // 開いた辺の外は、すぐ内側と同じ高さの、乾いた底とみなす。
        if(Column==0){ this.Beds[this.Index(-1,Row)]=Bed; }
        if(Column==this.Grid.Columns-1){ this.Beds[this.Index(Column+1,Row)]=Bed; }
        if(Row==0){ this.Beds[this.Index(Column,-1)]=Bed; }
        if(Row==this.Grid.Rows-1){ this.Beds[this.Index(Column,Row+1)]=Bed; }
        this.Wake(Column,Row);
    }
    /// <summary>
    /// 全部のマスの底を変える。せり上がった底に押しのけられた水は、水面の高さを変えずに、一番近い、せり上がっていないマスへ移る。
    /// 移る先が無ければ、底の上に乗ったままになる。どちらでも、水の総量は変わらない。
    /// </summary>
    public void SetBeds(ReadOnlySpan<Fixed64>Levels){
        this.Lifted.Clear();
        for(var Row=0;Row<this.Grid.Rows;Row++){
            var Line=Levels.Slice(Row*this.Grid.Columns,this.Grid.Columns);
            for(var Column=0;Column<Line.Length;Column++){
                var Cell=this.Index(Column,Row);
                var Before=this.Beds[Cell];
                if(Line[Column].Raw.Value==Before){ continue; }
                this.SetBed(Column,Row,Line[Column]);
                var Water=this.Depth[Cell].Raw.Value;
                if(Line[Column].Raw.Value>Before&&Water>0){ this.Lifted.Add(Cell,Before+Water); }
            }
        }
        foreach(var (Cell,Level) in this.Lifted){
            var Excess=Math.Min(this.Beds[Cell]+this.Depth[Cell].Raw.Value-Math.Max(Level,this.Beds[Cell]),this.Depth[Cell].Raw.Value);
            if(!this.FindBeside(Cell,Level)){ continue; }
            this.Depth[Cell]=new(new(this.Depth[Cell].Raw.Value-Excess));
            // 割り切れない分は、始めのマスへ 1 ビットずつ配る。
            var (Each,Rest)=Math.DivRem(Excess,this.Beside.Count);
            for(var Index=0;Index<this.Beside.Count;Index++){
                var Amount=Each;
                if(Index<Rest){ Amount++; }
                var To=this.Beside[Index];
                this.Depth[To]=new(new(this.Depth[To].Raw.Value+Amount));
                this.Overflowed|=!this.Accepts(this.Depth[To]);
                this.Wake(To%this.Stride-1,To/this.Stride-1);
            }
        }
    }
    /// <summary>せり上がったマスと、その場所の前の水面。</summary>
    private readonly SortedDictionary<int,long>Lifted=[];
    private readonly List<int>Beside=[];
    private readonly List<int>Edge=[];
    private readonly HashSet<int>Reached=[];
    /// <summary>せり上がったマスだけを通って、水面より底が低い、一番近いマスを全部探す。</summary>
    private bool FindBeside(int Cell,long Level){
        this.Beside.Clear();
        this.Edge.Clear();
        this.Reached.Clear();
        this.Edge.Add(Cell);
        this.Reached.Add(Cell);
        for(var From=0;From<this.Edge.Count&&this.Beside.Count==0;){
            for(var To=this.Edge.Count;From<To;From++){
                var Here=this.Edge[From];
                foreach(var Next in (ReadOnlySpan<int>)[Here-this.Stride,Here-1,Here+1,Here+this.Stride]){
                    var (Column,Row)=(Next%this.Stride-1,Next/this.Stride-1);
                    if((uint)Column>=(uint)this.Grid.Columns||(uint)Row>=(uint)this.Grid.Rows||!this.Reached.Add(Next)){ continue; }
                    if(this.Lifted.ContainsKey(Next)){ this.Edge.Add(Next); }
                    else if(this.Beds[Next]<Level){ this.Beside.Add(Next); }
                }
            }
        }
        return this.Beside.Count>0;
    }
    /// <summary>マスの、底から水面までの高さ。物が押しのけた水の分も入る。</summary>
    public Fixed64 Height(int Index)=>new(new(this.Depth[Index].Raw.Value+this.Raised[Index]));
    /// <summary>水を押しのける物を渡す。前に渡した物は忘れる。水面が変わる所だけを、計算し直す。</summary>
    public void SetLoads(ReadOnlySpan<WaterLoad>Loads){
        this.RaisedBefore.Clear();
        foreach(ref readonly var Load in CollectionsMarshal.AsSpan(this.Loads)){
            ref var Raised=ref this.Raised[this.Index(Load.Column,Load.Row)];
            this.RaisedBefore.TryAdd(this.Index(Load.Column,Load.Row),Raised);
            Raised=0;
        }
        this.Loads.Clear();
        this.Loads.AddRange(Loads);
        this.Loads.Sort(static(Left,Right)=>(Left.Row,Left.Column).CompareTo((Right.Row,Right.Column)));
        this.Thin();
        this.Raise();
        foreach(ref readonly var Load in CollectionsMarshal.AsSpan(this.Loads)){ this.RaisedBefore.TryAdd(this.Index(Load.Column,Load.Row),0); }
        foreach(var (Cell,Before) in this.RaisedBefore){
            if(this.Raised[Cell]!=Before){ this.Wake(Cell%this.Stride-1,Cell/this.Stride-1); }
        }
    }
    /// <summary>触れ合う物が同じマスの同じ高さを占めるとき、割合の合計がマスの面積を超えないように、同じ比で小さくする。</summary>
    private void Thin(){
        this.Shares.Clear();
        for(var From=0;From<this.Loads.Count;){
            var To=From+1;
            while(To<this.Loads.Count&&this.Loads[To].Column==this.Loads[From].Column&&this.Loads[To].Row==this.Loads[From].Row){ To++; }
            for(var Index=From;Index<To;Index++){
                var (Here,Sum)=(this.Loads[Index],0L);
                for(var Other=From;Other<To;Other++){
                    var There=this.Loads[Other];
                    if(There.Bottom<Here.Top&&Here.Bottom<There.Top){ Sum+=There.Share.Raw.Value; }
                }
                this.Shares.Add(Sum);
            }
            From=To;
        }
        for(var Index=0;Index<this.Loads.Count;Index++){
            if(this.Shares[Index]>One){ this.Loads[Index]=this.Loads[Index] with{ Share=new(new((long)((Int128)this.Loads[Index].Share.Raw.Value*One/this.Shares[Index]))) }; }
        }
    }
    private readonly List<long>Shares=[];
    /// <summary>物の、今の水面より下にある厚み。マスの面積で割った値。</summary>
    public Fixed64 Under(in WaterLoad Load){
        var Cell=this.Index(Load.Column,Load.Row);
        return new(new(this.Under(in Load,Cell,this.Beds[Cell]+this.Depth[Cell].Raw.Value+this.Raised[Cell])));
    }
    /// <summary>床に埋まっている分は、水を押しのけない。</summary>
    private long Under(in WaterLoad Load,int Cell,long Level){
        var (Bottom,Top)=(Math.Max(Load.Bottom.Raw.Value,this.Beds[Cell]),Load.Top.Raw.Value);
        return Multiply(Math.Clamp(Level-Bottom,0,Math.Max(Top-Bottom,0)),Load.Share.Raw.Value);
    }
    /// <summary>
    /// 物が押しのけた水の分だけ、水面を高くする。水面が上がると物はもっと沈むので、決まった回数だけ求め直す。
    /// 水面の一部だけを覆う物では正しい高さに近づき、マスを全部覆う浮いた物では、押しのけた高さの 3/4 で止まる。
    /// </summary>
    private void Raise(){
        for(var From=0;From<this.Loads.Count;){
            var (Column,Row)=(this.Loads[From].Column,this.Loads[From].Row);
            var Cell=this.Index(Column,Row);
            var To=From+1;
            while(To<this.Loads.Count&&this.Loads[To].Column==Column&&this.Loads[To].Row==Row){ To++; }
            var Deep=this.Depth[Cell].Raw.Value;
            var Higher=0L;
            for(var Again=0;Again<Tries&&Deep>0;Again++){
                var Sum=0L;
                for(var Index=From;Index<To;Index++){ Sum+=this.Under(this.Loads[Index],Cell,this.Beds[Cell]+Deep+Higher); }
                Higher=Math.Min(Sum,(1L<<DepthBits)-Deep);
            }
            this.Raised[Cell]=Higher;
            From=To;
        }
    }
    /// <summary>水面を持ち上げる高さを求め直す回数。増やすほど波が速くなり、1 回に分ける時間を短くしないと計算が荒れる。</summary>
    private const int Tries=3;
    /// <summary>持ち上げた高さを、深さへ足す（引く）。</summary>
    private void Lift(int Sign){
        var Last=-1;
        foreach(ref readonly var Load in CollectionsMarshal.AsSpan(this.Loads)){
            var Cell=this.Index(Load.Column,Load.Row);
            if(Cell==Last){ continue; }
            Last=Cell;
            this.Depth[Cell]=new(new(this.Depth[Cell].Raw.Value+Sign*this.Raised[Cell]));
        }
    }
    /// <summary>マスの水を、物が引きずる。勢いは、マスの両側の境目へ半分ずつ配る。</summary>
    /// <param name="PushR">水の速さ × 深さが変わる量。</param>
    /// <param name="BodyR">物の速さ。境目の水は、これに近づくだけで、追い越さない。</param>
    public void Drive(int Column,int Row,Fixed64 PushR,Fixed64 PushF,Fixed64 BodyR,Fixed64 BodyF){
        var Cell=this.Index(Column,Row);
        if(Column>0||this.Grid.OpenLeft){ this.Drive(this.SpeedR,Cell,1,PushR.Raw.Value,BodyR.Raw.Value); }
        if(Column<this.Grid.Columns-1||this.Grid.OpenRight){ this.Drive(this.SpeedR,Cell+1,1,PushR.Raw.Value,BodyR.Raw.Value); }
        if(Row>0||this.Grid.OpenBack){ this.Drive(this.SpeedF,Cell,this.Stride,PushF.Raw.Value,BodyF.Raw.Value); }
        if(Row<this.Grid.Rows-1||this.Grid.OpenFront){ this.Drive(this.SpeedF,Cell+this.Stride,this.Stride,PushF.Raw.Value,BodyF.Raw.Value); }
        this.Wake(Column,Row);
    }
    private void Drive(Fixed64[]Speeds,int Face,int Side,long Push,long Body){
        // 境目の水の厚みは、両側の平均。勢いも半分なので、厚みの合計で割る。
        var Thick=this.Depth[Face-Side].Raw.Value+this.Depth[Face].Raw.Value;
        if(Thick<=Dry*2){ return; }
        var Speed=Speeds[Face].Raw.Value;
        var Most=(Body-Speed)/2;
        var Change=(long)Int128.Clamp((Int128)Push*One/Thick,Math.Min(Most,0),Math.Max(Most,0));
        Speeds[Face]=new(new(Math.Clamp(Speed+Change,-this.Limit,this.Limit)));
    }
    public bool Accepts(Fixed64 Depth)=>Depth.Raw.Value>=0&&Depth.Raw.Value>>DepthBits==0;
    public bool AcceptsSpeed(Fixed64 Speed)=>Speed.Raw.Value<=this.Limit&&Speed.Raw.Value>=-this.Limit;
    /// <summary>保存した水から続ける。並びは写し、渡された物は後で変わってもよい。</summary>
    public void Load(Fixed64[]Depth,Fixed64[]SpeedR,Fixed64[]SpeedF){
        Depth.CopyTo(this.Depth,0);
        SpeedR.CopyTo(this.SpeedR,0);
        SpeedF.CopyTo(this.SpeedF,0);
        Array.Clear(this.NextR);
        Array.Clear(this.NextF);
        Array.Clear(this.FlowR);
        Array.Clear(this.FlowF);
        Array.Fill(this.Keep,One);
        Array.Fill(this.Moving,true);
        this.Overflowed=false;
    }
    /// <summary>水を足す。負なら吸い出す。実際に足した量を返す。</summary>
    public Fixed64 Add(int Column,int Row,Fixed64 Amount){
        ref var Depth=ref this.Depth[this.Index(Column,Row)];
        var Before=Depth.Raw.Value;
        // 上限までの残りは 2 の 44 乗以下なので、足してもあふれない。
        var Added=Math.Clamp(Amount.Raw.Value,-Before,(1L<<DepthBits)-Before);
        if(Added<Amount.Raw.Value){ this.Overflowed=true; }
        if(Added!=0){
            Depth=new(new(Before+Added));
            this.Wake(Column,Row);
        }
        return new(new(Added));
    }
    public void Tick(){
        for(var Step=0;Step<this.Steps&&!this.Overflowed;Step++){ this.Advance(); }
    }
    /// <summary>
    /// 床から浮いた物を渡す。物の下と上にすき間があれば、その厚みの分だけ水が通る。前に渡した物は忘れる。
    /// </summary>
    public void SetGates(ReadOnlySpan<WaterGate>Gates){
        this.Found.Clear();
        this.Order.Clear();
        foreach(ref readonly var Gate in Gates){
            var Here=this.Index(Gate.Column,Gate.Row);
            var (Bottom,Top)=(Gate.Bottom.Raw.Value,Gate.Top.Raw.Value);
            if(Gate.Column>0||this.Grid.OpenLeft){ this.Block(new(false,Here,Bottom,Top)); }
            if(Gate.Column<this.Grid.Columns-1||this.Grid.OpenRight){ this.Block(new(false,Here+1,Bottom,Top)); }
            if(Gate.Row>0||this.Grid.OpenBack){ this.Block(new(true,Here,Bottom,Top)); }
            if(Gate.Row<this.Grid.Rows-1||this.Grid.OpenFront){ this.Block(new(true,Here+this.Stride,Bottom,Top)); }
            this.Wake(Gate.Column,Gate.Row);
        }
        // 境目の番号の順に並べ、同じ境目の中では、下から順に並べる。渡された順番では、結果は変わらない。
        this.Order.Sort();
        this.Barriers.Clear();
        var First=0;
        foreach(var Key in this.Order){
            var Next=this.Found[(int)(Key&uint.MaxValue)];
            if(First==this.Barriers.Count||this.Barriers[First].Face!=Next.Face||this.Barriers[First].AlongF!=Next.AlongF){
                First=this.Barriers.Count;
                this.Barriers.Add(Next);
                continue;
            }
            // 同じ境目で重なる物は、つないで 1 つにする。
            var At=First;
            while(At<this.Barriers.Count&&this.Barriers[At].Top<Next.Bottom){ At++; }
            var Until=At;
            for(;Until<this.Barriers.Count&&this.Barriers[Until].Bottom<=Next.Top;Until++){
                Next=Next with{ Bottom=Math.Min(Next.Bottom,this.Barriers[Until].Bottom),Top=Math.Max(Next.Top,this.Barriers[Until].Top) };
            }
            this.Barriers.RemoveRange(At,Until-At);
            this.Barriers.Insert(At,Next);
        }
    }
    private readonly List<Barrier>Found=[];
    /// <summary>上の 32 ビットが境目の番号、下の 32 ビットが <see cref="Found"/> の番号。</summary>
    private readonly List<long>Order=[];
    private void Block(Barrier Next){
        var Face=(long)Next.Face;
        if(Next.AlongF){ Face+=this.Beds.Length; }
        this.Order.Add(Face<<32|(uint)this.Found.Count);
        this.Found.Add(Next);
    }
    /// <summary>境目をふさぐ物。<see cref="Bottom"/> から <see cref="Top"/> までの高さを、水は通れない。</summary>
    private readonly record struct Barrier(bool AlongF,int Face,long Bottom,long Top);
    /// <summary>
    /// 物に当たった水は、速さの上限を、水の持つ勢いから決める。すき間の先の水面は、流れ出た水の厚みより低くならない。
    /// 流れてくる側の水面との差と、流れてくる速さから、v² = u² + 2g × 差 になる。狭い所を押し通る力を、深さ全体の水で割り引かないためにある。
    /// </summary>
    private Fixed64 ThroughGap(Fixed64 Speed,Fixed64[]Before,int Face,int Side,long Near,long Far,long Jet){
        var Raw=Speed.Raw.Value;
        if(Raw==0){ return Speed; }
        var (Above,Below,Coming)=(Near,Far,Math.Max(Before[Face-Side].Raw.Value,0));
        if(Raw<0){ (Above,Below,Coming)=(Far,Near,Math.Max(-Before[Face+Side].Raw.Value,0)); }
        var Fall=Math.Max(Above-Math.Max(Below,Jet),0);
        var Fastest=SquareRoot((UInt128)(ulong)(Multiply(Strength*2,Fall)+Multiply(Coming,Coming))<<32);
        return new(new(Math.Clamp(Raw,-Fastest,Fastest)));
    }
    /// <summary>物がある境目の流量を、すき間の厚みから求め直す。<paramref name="Stops"/> なら、流量ではなく次の速さを抑える。</summary>
    private void PassGates(bool Stops){
        for(var From=0;From<this.Barriers.Count;){
            var First=this.Barriers[From];
            var (Speed,Flow,Next,Side)=(this.SpeedR,this.FlowR,this.NextR,1);
            if(First.AlongF){ (Speed,Flow,Next,Side)=(this.SpeedF,this.FlowF,this.NextF,this.Stride); }
            var (Near,Far)=(this.Beds[First.Face-Side]+this.Depth[First.Face-Side].Raw.Value,this.Beds[First.Face]+this.Depth[First.Face].Raw.Value);
            var Here=Speed[First.Face].Raw.Value;
            var Level=Far;
            if(Stops){ Level=Math.Max(Near,Far); }
            else if(Here>0){ Level=Near; }
            var Sill=Math.Max(this.Beds[First.Face-Side],this.Beds[First.Face]);
            var Whole=Math.Max(Level-Sill,0);
            var Open=Whole;
            for(;From<this.Barriers.Count&&this.Barriers[From] is var Barrier&&Barrier.AlongF==First.AlongF&&Barrier.Face==First.Face;From++){
                Open-=Math.Max(Math.Min(Level,Barrier.Top)-Math.Max(Sill,Barrier.Bottom),0);
            }
            if(!Stops){ Flow[First.Face]=Multiply(Multiply(Here,this.Ratio),Open); }
            else if(Open<Whole){ Next[First.Face]=this.ThroughGap(Next[First.Face],Speed,First.Face,Side,Near,Far,Sill+Open); }
        }
    }
    private void Wake(int Column,int Row)=>this.Moving[(Row>>BlockShift)*this.BlockColumns+(Column>>BlockShift)]=true;
    /// <summary>1 回分進める。読む値は、どのマスから計算しても同じになる。</summary>
    private void Advance(){
        var Blocks=this.SelectBlocks();
        this.ActiveBlocks=Blocks.Length;
        if(Blocks.Length==0){ return; }
        foreach(var Block in Blocks){ this.Flow(this.Area(Block)); }
        this.PassGates(false);
        var Short=false;
        foreach(var Block in Blocks){ Short|=this.Share(this.Area(Block)); }
        if(Short){
            foreach(var Block in Blocks){ this.Shrink(this.Area(Block)); }
        }
        Array.Clear(this.Moving);
        var Most=0L;
        foreach(var Block in Blocks){ Most|=this.Move(this.Area(Block),out this.Moving[Block]); }
        if(Most>>DepthBits!=0){
            this.Overflowed=true;
            return;
        }
        // 水面の高さの差だけに、物が押しのけた分を足す。水そのものは増えも減りもしない。
        this.Raise();
        this.Lift(1);
        foreach(var Block in Blocks){ this.Moving[Block]|=this.Push(this.Area(Block)); }
        this.PassGates(true);
        this.Lift(-1);
        (this.SpeedR,this.NextR)=(this.NextR,this.SpeedR);
        (this.SpeedF,this.NextF)=(this.NextF,this.SpeedF);
    }
    /// <summary>自分と隣の全部が静かな区画は、計算しても変わらないので飛ばす。</summary>
    private ReadOnlySpan<int>SelectBlocks(){
        var Count=0;
        for(var Row=0;Row<this.BlockRows;Row++){
            for(var Column=0;Column<this.BlockColumns;Column++){
                var Needed=!this.SkipsResting;
                for(var Near=Math.Max(Row-1,0);Near<=Math.Min(Row+1,this.BlockRows-1);Near++){
                    for(var Side=Math.Max(Column-1,0);Side<=Math.Min(Column+1,this.BlockColumns-1);Side++){ Needed|=this.Moving[Near*this.BlockColumns+Side]; }
                }
                if(Needed){ this.Active[Count++]=Row*this.BlockColumns+Column; }
            }
        }
        return this.Active.AsSpan(0,Count);
    }
    /// <summary>区画のマスの範囲と、受け持つ境目の範囲。境目は、マスの -R 側と -F 側を受け持つ。範囲の辺の境目は、開いているときだけ計算する。</summary>
    private readonly record struct Cells(int Left,int Right,int Back,int Front,int FaceLeft,int FaceRight,int FaceBack,int FaceFront);
    private Cells Area(int Block){
        var Left=(Block%this.BlockColumns)<<BlockShift;
        var Back=(Block/this.BlockColumns)<<BlockShift;
        var Right=Math.Min(Left+BlockSize,this.Grid.Columns);
        var Front=Math.Min(Back+BlockSize,this.Grid.Rows);
        var FaceLeft=Left;
        var FaceRight=Right;
        var FaceBack=Back;
        var FaceFront=Front;
        if(Left==0&&!this.Grid.OpenLeft){ FaceLeft++; }
        if(Back==0&&!this.Grid.OpenBack){ FaceBack++; }
        if(Right==this.Grid.Columns&&this.Grid.OpenRight){ FaceRight++; }
        if(Front==this.Grid.Rows&&this.Grid.OpenFront){ FaceFront++; }
        return new(Left,Right,Back,Front,FaceLeft,FaceRight,FaceBack,FaceFront);
    }
    /// <summary>境目を通る水を、流れてくる側の深さから求める。両側の高いほうの底より上の水だけが通る。</summary>
    private void Flow(in Cells Area){
        for(var Row=Area.Back;Row<Area.FaceFront;Row++){
            var Start=this.Index(0,Row);
            if(Row<Area.Front){ this.Flow(this.SpeedR,this.FlowR,Start+Area.FaceLeft,Start+Area.FaceRight,1); }
            if(Row>=Area.FaceBack){ this.Flow(this.SpeedF,this.FlowF,Start+Area.Left,Start+Area.Right,this.Stride); }
        }
    }
    private void Flow(Fixed64[]Speed,long[]Flow,int From,int To,int Side){
        if(this.UsesLanes&&Avx2.IsSupported){ From=this.Flow<FourLanes>(Speed,Flow,From,To,Side); }
        this.Flow<OneLane>(Speed,Flow,From,To,Side);
    }
    /// <summary>まとめて計算できる所まで進み、残りの始まりを返す。</summary>
    private int Flow<TLanes>(Fixed64[]Speed,long[]Flow,int From,int To,int Side)where TLanes:struct,IFixedLanes<TLanes> {
        ref var Depths=ref Raw(this.Depth);
        ref var Beds=ref Raw(this.Beds);
        ref var Speeds=ref Raw(Speed);
        ref var Flows=ref Raw(Flow);
        var Ratio=TLanes.All(this.Ratio);
        for(;From<=To-TLanes.Count;From+=TLanes.Count){
            var Here=TLanes.Read(ref Speeds,From);
            var NearBed=TLanes.Read(ref Beds,From-Side);
            var FarBed=TLanes.Read(ref Beds,From);
            var Sill=TLanes.Max(NearBed,FarBed);
            var Over=TLanes.Choose(Here,TLanes.Read(ref Depths,From-Side)+NearBed,TLanes.Read(ref Depths,From)+FarBed)-Sill;
            TLanes.Multiply(TLanes.Multiply(Here,Ratio),TLanes.Max(Over,default)).Write(ref Flows,From);
        }
        return From;
    }
    /// <summary>出ていく水が、マスの水より多くなる所を探す。</summary>
    private bool Share(in Cells Area){
        ref var Depth=ref Raw(this.Depth);
        ref var FlowR=ref Raw(this.FlowR);
        ref var FlowF=ref Raw(this.FlowF);
        ref var Keep=ref Raw(this.Keep);
        var Short=false;
        for(var Row=Area.Back;Row<Area.Front;Row++){
            var Start=this.Index(0,Row);
            for(var Index=Start+Area.Left;Index<Start+Area.Right;Index++){
                var Out=Math.Max(-Unsafe.Add(ref FlowR,Index),0)+Math.Max(Unsafe.Add(ref FlowR,Index+1),0)+Math.Max(-Unsafe.Add(ref FlowF,Index),0)+Math.Max(Unsafe.Add(ref FlowF,Index+this.Stride),0);
                var Here=Unsafe.Add(ref Depth,Index);
                var Rate=One;
                if(Out>Here){
                    Rate=(long)(((UInt128)(ulong)Here<<32)/(ulong)Out);
                    Short=true;
                }
                Unsafe.Add(ref Keep,Index)=Rate;
            }
        }
        return Short;
    }
    /// <summary>足りないマスから出ていく水を、どの向きも同じ割合で減らす。</summary>
    private void Shrink(in Cells Area){
        for(var Row=Area.Back;Row<Area.FaceFront;Row++){
            var Start=this.Index(0,Row);
            for(var Index=Start+Area.Left;Index<Start+Area.FaceRight;Index++){
                if(Row<Area.Front){ this.Shrink(ref this.FlowR[Index],Index,1); }
                if(Index<Start+Area.Right){ this.Shrink(ref this.FlowF[Index],Index,this.Stride); }
            }
        }
    }
    private void Shrink(ref long Flow,int Index,int Side){
        var Source=Index;
        if(Flow>0){ Source-=Side; }
        var Rate=this.Keep[Source];
        if(Rate!=One){ Flow=Multiply(Flow,Rate); }
    }
    /// <summary>同じ水を、片方のマスから引いて、もう片方へ足す。深さのビットを重ねた値を返す。</summary>
    private long Move(in Cells Area,out bool Moved){
        ref var Depth=ref Raw(this.Depth);
        ref var FlowR=ref Raw(this.FlowR);
        ref var FlowF=ref Raw(this.FlowF);
        var Bits=0L;
        var Changed=0L;
        for(var Row=Area.Back;Row<Area.Front;Row++){
            var Start=this.Index(0,Row);
            for(var Index=Start+Area.Left;Index<Start+Area.Right;Index++){
                ref var Here=ref Unsafe.Add(ref Depth,Index);
                var In=Unsafe.Add(ref FlowR,Index)-Unsafe.Add(ref FlowR,Index+1)+Unsafe.Add(ref FlowF,Index)-Unsafe.Add(ref FlowF,Index+this.Stride);
                Here+=In;
                Changed|=In;
                Bits|=Here;
            }
        }
        Moved=Changed!=0;
        // 外との境目を通るのは、外へ出る水だけ。
        if(Area.Left==0){ for(var Row=Area.Back;Row<Area.Front;Row++){ this.Drained-=this.FlowR[this.Index(0,Row)]; } }
        if(Area.Back==0){ for(var Column=Area.Left;Column<Area.Right;Column++){ this.Drained-=this.FlowF[this.Index(Column,0)]; } }
        if(Area.Right==this.Grid.Columns){ for(var Row=Area.Back;Row<Area.Front;Row++){ this.Drained+=this.FlowR[this.Index(Area.Right,Row)]; } }
        if(Area.Front==this.Grid.Rows){ for(var Column=Area.Left;Column<Area.Right;Column++){ this.Drained+=this.FlowF[this.Index(Column,Area.Front)]; } }
        return Bits;
    }
    /// <summary>水面の高さの差、運ばれてくる勢い、底のざらつきから、次の速さを求める。</summary>
    private bool Push(in Cells Area){
        var Changed=false;
        for(var Row=Area.Back;Row<Area.FaceFront;Row++){
            var Start=this.Index(0,Row);
            if(Row<Area.Front){ Changed|=this.Push(new(this.SpeedR,this.SpeedF,this.FlowR,this.FlowF,this.NextR,1,this.Stride),Start+Area.FaceLeft,Start+Area.FaceRight); }
            if(Row>=Area.FaceBack){ Changed|=this.Push(new(this.SpeedF,this.SpeedR,this.FlowF,this.FlowR,this.NextF,this.Stride,1),Start+Area.Left,Start+Area.Right); }
        }
        return Changed;
    }
    /// <summary>計算する向き。</summary>
    /// <param name="Side">境目をまたぐ向きの、番号の差。</param>
    /// <param name="Across">境目に沿う向きの、番号の差。</param>
    private readonly record struct Faces(Fixed64[]Speed,Fixed64[]Cross,long[]Flow,long[]CrossFlow,Fixed64[]Next,int Side,int Across);
    private bool Push(in Faces Faces,int From,int To){
        var Changed=false;
        if(this.UsesLanes&&Avx2.IsSupported){ From=this.Push<FourLanes>(in Faces,From,To,ref Changed); }
        this.Push<OneLane>(in Faces,From,To,ref Changed);
        return Changed;
    }
    /// <summary>まとめて計算できる所まで進み、残りの始まりを返す。</summary>
    private int Push<TLanes>(in Faces Faces,int From,int To,ref bool Changed)where TLanes:struct,IFixedLanes<TLanes> {
        ref var Depths=ref Raw(this.Depth);
        ref var Beds=ref Raw(this.Beds);
        ref var Speeds=ref Raw(Faces.Speed);
        ref var Crosses=ref Raw(Faces.Cross);
        ref var Flows=ref Raw(Faces.Flow);
        ref var CrossFlows=ref Raw(Faces.CrossFlow);
        ref var Nexts=ref Raw(Faces.Next);
        var (Side,Across)=(Faces.Side,Faces.Across);
        var (Pull,Drag,Calm,Limit)=(TLanes.All(this.Pull),TLanes.All(this.Drag),TLanes.All(this.Calm),TLanes.All(this.Limit));
        var DryDepth=TLanes.All(Dry);
        TLanes Zero=default;
        var Bits=Zero;
        for(;From<=To-TLanes.Count;From+=TLanes.Count){
            var Here=TLanes.Read(ref Speeds,From);
            var NearDepth=TLanes.Read(ref Depths,From-Side);
            var FarDepth=TLanes.Read(ref Depths,From);
            var NearBed=TLanes.Read(ref Beds,From-Side);
            var FarBed=TLanes.Read(ref Beds,From);
            // 段差の下の水面は、段の上から見えない。高いほうの底から測る。
            var Sill=TLanes.Max(NearBed,FarBed);
            var NearOver=TLanes.Max(NearDepth+NearBed-Sill,Zero);
            var FarOver=TLanes.Max(FarDepth+FarBed-Sill,Zero);
            var Wet=TLanes.Max(NearOver,FarOver)-DryDepth;
            if(!TLanes.Max(Wet,Zero).Any){
                Zero.Write(ref Nexts,From);
                Bits|=Here;
                continue;
            }
            // 境目を囲む 4 つの面から流れ込む水が、元の面の速さを運んでくる。重さは 2 倍した深さで持つ。
            var Middle=TLanes.Read(ref Flows,From);
            var FromNear=TLanes.Max(TLanes.Read(ref Flows,From-Side)+Middle,Zero);
            var FromFar=TLanes.Max(Zero-Middle-TLanes.Read(ref Flows,From+Side),Zero);
            var FromBack=TLanes.Max(TLanes.Read(ref CrossFlows,From-Side)+TLanes.Read(ref CrossFlows,From),Zero);
            var FromFront=TLanes.Max(Zero-TLanes.Read(ref CrossFlows,From-Side+Across)-TLanes.Read(ref CrossFlows,From+Across),Zero);
            // 薄い水へ多くの水が流れ込んでも、速さは元の速さの平均を超えない。
            var Mass=TLanes.Max(TLanes.Max(NearDepth+FarDepth,FromNear+FromFar+FromBack+FromFront),DryDepth);
            // 重力の差は 0 以上の数で掛ける。向きを入れ替えても、値が反転するだけになる。
            var Momentum=TLanes.Multiply(Here-TLanes.Multiply(FarOver-NearOver,Pull),Mass);
            if(FromNear.Any){ Momentum+=TLanes.Multiply(TLanes.Read(ref Speeds,From-Side)-Here,FromNear); }
            if(FromFar.Any){ Momentum+=TLanes.Multiply(TLanes.Read(ref Speeds,From+Side)-Here,FromFar); }
            if(FromBack.Any){ Momentum+=TLanes.Multiply(TLanes.Read(ref Speeds,From-Across)-Here,FromBack); }
            if(FromFront.Any){ Momentum+=TLanes.Multiply(TLanes.Read(ref Speeds,From+Across)-Here,FromFront); }
            var Straight=TLanes.Abs(Here);
            var Sideways=TLanes.ShiftRight(TLanes.Abs(TLanes.Read(ref Crosses,From-Side))+TLanes.Abs(TLanes.Read(ref Crosses,From))
                +TLanes.Abs(TLanes.Read(ref Crosses,From-Side+Across))+TLanes.Abs(TLanes.Read(ref Crosses,From+Across)),2);
            // 斜めの速さの近似。1 方向だけなら、ちょうどその速さになる。止める力は割る側に入れるので、流れの向きは逆にならない。
            var Slant=TLanes.Min(Straight,Sideways);
            Mass+=TLanes.Multiply(TLanes.Max(Straight,Sideways)+TLanes.ShiftRight(Slant+Slant+Slant,3),Drag);
            var Result=TLanes.Multiply(Momentum,TLanes.Inverse(Mass));
            Result-=TLanes.Max(TLanes.Min(Result,Calm),Zero-Calm);
            Result=TLanes.Choose(Wet,TLanes.Max(TLanes.Min(Result,Limit),Zero-Limit),Zero);
            Result.Write(ref Nexts,From);
            Bits|=Result|Here;
        }
        Changed|=Bits.Any;
        return From;
    }
    private static ref long Raw(long[]Values)=>ref MemoryMarshal.GetArrayDataReference(Values);
    private static ref long Raw(Fixed64[]Values)=>ref Unsafe.As<Fixed64,long>(ref MemoryMarshal.GetArrayDataReference(Values));
    /// <summary>掛けて、0 へ向けて丸める。<paramref name="Right"/> は 0 以上。</summary>
    private static long Multiply(long Left,long Right)=>(long)((Int128)Left*Right/One);
    private static long SquareRoot(UInt128 Value){
        var Root=0UL;
        for(var Bit=1UL<<62;Bit!=0;Bit>>=1){
            var Try=Root|Bit;
            if((UInt128)Try*Try<=Value){ Root=Try; }
        }
        return (long)Root;
    }
}
