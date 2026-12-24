using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;
namespace CSharpGameEngine.Runtime.Physics;
/// <summary>水の格子の設定。長さは m、速さは m/s。</summary>
/// <param name="MaximumDepth">想定する一番深い水。速さの上限と、1 ティックを何回に分けて計算するかを決める。</param>
/// <param name="Friction">底のざらつき（単位なし）。止める力は、速さの二乗に比例し、深さに反比例する。</param>
internal readonly record struct WaterFlowGrid(int Columns,int Rows,Fixed64 CellSize,Fixed64 MaximumDepth,Fixed64 Friction,int TickRate,
    bool OpenLeft=false,bool OpenRight=false,bool OpenBack=false,bool OpenFront=false);
/// <summary>
/// 上から見た格子の上で、水を流す。マスの中心に深さ、境目に速さを置く浅い水の式で、勢いは保存する形で運ぶ（Stelling と Duinmeijer、2003 年）。
/// 値は小数 32 ビットの固定小数点の生の値で計算する。掛け算は 0 へ向けて丸めるので、向きを反転した流れは、値も反転するだけで変わらない。
/// </summary>
internal sealed class WaterFlowSolver {
    private const int BlockShift=4;
    private const int BlockSize=1<<BlockShift;
    private const long One=1L<<32;
    /// <summary>重力（m/s²）。</summary>
    private const long Gravity=42119241033L;
    /// <summary>これより浅い水（1 mm）は、動かない。</summary>
    private const long Dry=One/1000;
    /// <summary>流れをいつも少しずつ遅くする強さ（0.002 m/s²）。弱い揺れが止まる。</summary>
    private const long Calming=One/500;
    /// <summary>深さの上限（4096 m）。これを超えたら、計算を止める。</summary>
    private const int DepthBits=44;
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
    internal WaterFlowSolver(in WaterFlowGrid Grid){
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
        Array.Fill(this.Keep,One);
        this.BlockColumns=(Grid.Columns+BlockSize-1)>>BlockShift;
        this.BlockRows=(Grid.Rows+BlockSize-1)>>BlockShift;
        this.Moving=new bool[this.BlockColumns*this.BlockRows];
        this.Active=new int[this.Moving.Length];
        // 上限は、せき止めた水を放したときに先端が進む速さ 2√(gH)。
        var Wave=SquareRoot((UInt128)(ulong)Multiply(Gravity,Grid.MaximumDepth.Raw.Value)<<32);
        this.Limit=Wave*2;
        // 流れと波を合わせても、1 回に 1 マスより先へ進まない回数に分ける。
        var Reach=(Int128)Wave*3*One/((Int128)Grid.CellSize.Raw.Value*Grid.TickRate);
        this.Steps=(int)((Reach+One-1)/One);
        var Rate=(long)Grid.TickRate*this.Steps;
        this.Ratio=(long)((Int128)One*One/((Int128)Grid.CellSize.Raw.Value*Rate));
        this.Pull=Multiply(Gravity,this.Ratio);
        this.Calm=Calming/Rate;
        this.Drag=Grid.Friction.Raw.Value*2/Rate;
    }
    internal WaterFlowGrid Grid { get; }
    internal int Stride { get; }
    /// <summary>1 ティックを何回に分けて計算するか。</summary>
    internal int Steps { get; }
    /// <summary>マスごとの深さ。まわりに 1 マスずつ、いつも 0 の縁がある。</summary>
    internal Fixed64[]Depth { get;private set; }
    /// <summary>マスの -R 側の境目を、+R へ通る速さ。</summary>
    internal Fixed64[]SpeedR { get;private set; }
    /// <summary>マスの -F 側の境目を、+F へ通る速さ。</summary>
    internal Fixed64[]SpeedF { get;private set; }
    /// <summary>外へ流れ出た水の、深さの合計。</summary>
    internal Int128 Drained { get;private set; }
    /// <summary>直前の計算で動かした区画の数。</summary>
    internal int ActiveBlocks { get;private set; }
    /// <summary>深さが上限を超えた。もう進まない。</summary>
    internal bool Overflowed { get;private set; }
    /// <summary>試験用。false なら、休んでいる区画も計算する。</summary>
    internal bool SkipsResting { get;set; }=true;
    /// <summary>試験用。false なら、1 マスずつ計算する。</summary>
    internal bool UsesLanes { get;set; }=true;
    internal int Index(int Column,int Row)=>(Row+1)*this.Stride+Column+1;
    internal Fixed64 Bed(int Column,int Row)=>new(new(this.Beds[this.Index(Column,Row)]));
    internal void SetBed(int Column,int Row,Fixed64 Level){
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
    internal bool Accepts(Fixed64 Depth)=>Depth.Raw.Value>=0&&Depth.Raw.Value>>DepthBits==0;
    internal bool AcceptsSpeed(Fixed64 Speed)=>Speed.Raw.Value<=this.Limit&&Speed.Raw.Value>=-this.Limit;
    /// <summary>保存した水から続ける。並びは写し、渡された物は後で変わってもよい。</summary>
    internal void Load(Fixed64[]Depth,Fixed64[]SpeedR,Fixed64[]SpeedF){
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
    internal Fixed64 Add(int Column,int Row,Fixed64 Amount){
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
    internal void Tick(){
        for(var Step=0;Step<this.Steps&&!this.Overflowed;Step++){ this.Advance(); }
    }
    private void Wake(int Column,int Row)=>this.Moving[(Row>>BlockShift)*this.BlockColumns+(Column>>BlockShift)]=true;
    /// <summary>1 回分進める。読む値は、どのマスから計算しても同じになる。</summary>
    private void Advance(){
        var Blocks=this.SelectBlocks();
        this.ActiveBlocks=Blocks.Length;
        if(Blocks.Length==0){ return; }
        foreach(var Block in Blocks){ this.Flow(this.Area(Block)); }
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
        foreach(var Block in Blocks){ this.Moving[Block]|=this.Push(this.Area(Block)); }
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
