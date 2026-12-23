namespace CSharpGameEngine.Numerics;

/// <summary>曲線の通り道の 1 点。<paramref name="Tangent"/> が null なら、両隣の点から滑らかな向きを決める。</summary>
public readonly record struct SplineKnot(int Order,Logical.Vector3 Position,Logical.Vector3?Tangent=null);

/// <summary>
/// 点を順に通る滑らかな曲線（3 次エルミート曲線）。道のりから場所と向きを求める。すべて論理座標で計算するので、どの PC でも同じ結果になる。
/// 点が変わらない間は、作り直さない。
/// </summary>
public sealed class SplineCurve {
    /// <summary>道のりの表を作るための、1 区間の刻み。</summary>
    private const int Steps=32;
    private readonly List<SplineKnot>Pending=[];
    private SplineKnot[] Knots=[];
    private Logical.Vector3[] Tangents=[];
    /// <summary>始まりから各刻みまでの道のり。</summary>
    private LogicalScalar[] Travelled=[LogicalScalar.Zero];
    private bool Closed;

    /// <summary>作り直すたびに増える。曲線から作る形を、変わったときだけ作り直すために使う。</summary>
    public int Version { get;private set; }
    public LogicalScalar Length=>this.Travelled[^1];
    public bool IsClosed=>this.Closed;
    public int Segments=>(this.Travelled.Length-1)/Steps;
    /// <summary>2 点以上あり、長さがあるか。</summary>
    public bool IsReady=>this.Length>LogicalScalar.Zero;

    public void Begin()=>this.Pending.Clear();
    public void Add(SplineKnot Knot)=>this.Pending.Add(Knot);

    /// <summary>集めた点を番号の順に並べ、前と違えば曲線を作り直す。</summary>
    public void End(bool Closed){
        this.Pending.Sort(static(Left,Right)=>Left.Order.CompareTo(Right.Order));
        if(Closed==this.Closed&&this.Version>0&&this.Pending.Count==this.Knots.Length){
            var Same=true;
            for(var Index=0;Index<this.Knots.Length&&Same;Index++){ Same=this.Knots[Index]==this.Pending[Index]; }
            if(Same){ return; }
        }
        this.Closed=Closed;
        this.Knots=[..this.Pending];
        this.Version++;
        var Count=this.Knots.Length;
        this.Tangents=new Logical.Vector3[Count];
        for(var Index=0;Index<Count;Index++){ this.Tangents[Index]=this.Knots[Index].Tangent??this.Smooth(Index); }
        var Segments=Math.Max(0,Count-1);
        if(Closed&&Count>2){ Segments=Count; }
        this.Travelled=new LogicalScalar[Segments*Steps+1];
        if(Segments==0){ return; }
        var Before=this.Knots[0].Position;
        for(var Step=1;Step<this.Travelled.Length;Step++){
            var Here=this.PositionAt(Step-1,LogicalScalar.One);
            this.Travelled[Step]=this.Travelled[Step-1]+Distance(Before,Here);
            Before=Here;
        }
    }

    private Logical.Vector3 Smooth(int Index){
        var Count=this.Knots.Length;
        if(Count<2){ return default; }
        var Wraps=this.Closed&&Count>2;
        if(!Wraps&&Index==0){ return this.Knots[1].Position-this.Knots[0].Position; }
        if(!Wraps&&Index==Count-1){ return this.Knots[Index].Position-this.Knots[Index-1].Position; }
        return (this.Knots[(Index+1)%Count].Position-this.Knots[(Index+Count-1)%Count].Position)*LogicalScalar.FromRatio(1,2);
    }

    /// <summary>道のり <paramref name="Along"/>（m）での場所と、進む向き。範囲の外は、輪なら続き、そうでなければ端にする。</summary>
    public bool TryEvaluate(LogicalScalar Along,out Logical.Vector3 Position,out Logical.Vector3 Direction){
        Position=default;
        Direction=Logical.Vector3.UnitF;
        if(!this.IsReady){
            if(this.Knots.Length>0){ Position=this.Knots[0].Position; }
            return false;
        }
        Along=this.Fit(Along);
        var Low=0;
        var High=this.Travelled.Length-1;
        while(High-Low>1){
            var Middle=(Low+High)/2;
            if(this.Travelled[Middle]<=Along){ Low=Middle; } else { High=Middle; }
        }
        var Span=this.Travelled[High]-this.Travelled[Low];
        var Part=LogicalScalar.Zero;
        if(Span>LogicalScalar.Zero){ Part=(Along-this.Travelled[Low])/Span; }
        Position=this.PositionAt(Low,Part);
        if(this.SlopeAt(Low,Part).TryNormalize(out var Slope)){ Direction=Slope; }
        return true;
    }

    /// <summary>道のりを 0 から長さまでに収める。輪なら回った分を引く。</summary>
    public LogicalScalar Fit(LogicalScalar Along){
        var Length=this.Length;
        if(Length<=LogicalScalar.Zero){ return LogicalScalar.Zero; }
        if(this.Closed&&(Along<LogicalScalar.Zero||Along>=Length)&&LogicalNumeric.TryDivRemFloor(Along,Length,out _,out var Rest)){ return Rest; }
        if(Along<LogicalScalar.Zero){ return LogicalScalar.Zero; }
        if(Along>Length){ return Length; }
        return Along;
    }

    private Logical.Vector3 PositionAt(int Step,LogicalScalar Part){
        var T=this.Locate(Step,Part,out var From,out var To);
        var Square=T*T;
        var Cube=Square*T;
        var Two=LogicalScalar.FromInt64(2);
        var Three=LogicalScalar.FromInt64(3);
        return this.Knots[From].Position*(Two*Cube-Three*Square+LogicalScalar.One)+this.Tangents[From]*(Cube-Two*Square+T)
            +this.Knots[To].Position*(Three*Square-Two*Cube)+this.Tangents[To]*(Cube-Square);
    }

    private Logical.Vector3 SlopeAt(int Step,LogicalScalar Part){
        var T=this.Locate(Step,Part,out var From,out var To);
        var Square=T*T;
        var Two=LogicalScalar.FromInt64(2);
        var Three=LogicalScalar.FromInt64(3);
        var Six=LogicalScalar.FromInt64(6);
        return (this.Knots[From].Position-this.Knots[To].Position)*(Six*Square-Six*T)
            +this.Tangents[From]*(Three*Square-LogicalScalar.FromInt64(4)*T+LogicalScalar.One)+this.Tangents[To]*(Three*Square-Two*T);
    }

    private LogicalScalar Locate(int Step,LogicalScalar Part,out int From,out int To){
        From=Step/Steps;
        To=(From+1)%this.Knots.Length;
        return (LogicalScalar.FromInt64(Step%Steps)+Part)/LogicalScalar.FromInt64(Steps);
    }

    private static LogicalScalar Distance(Logical.Vector3 From,Logical.Vector3 To){
        if(!LogicalScalar.TrySquareRoot((To-From).LengthSquared,out var Result)){ throw new OverflowException(); }
        return Result;
    }

    /// <summary>+F を <paramref name="Direction"/> へ向ける向き。頭は、できるだけ上（+U）を保つ。</summary>
    public static LogicalQuaternion Facing(Logical.Vector3 Direction){
        var Level=Direction.R*Direction.R+Direction.F*Direction.F;
        if(!LogicalScalar.TrySquareRoot(Level,out var Across)||!LogicalMath.TryAtan2(Direction.U,Across,out var Rise)){ return LogicalQuaternion.Identity; }
        var Heading=LogicalScalar.Zero;
        if(!Across.IsZero&&!LogicalMath.TryAtan2(Direction.R,Direction.F,out Heading)){ return LogicalQuaternion.Identity; }
        if(!LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,Heading,out var Yaw)||!LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitR,-Rise,out var Pitch)
            ||!LogicalQuaternion.TryMultiply(Yaw,Pitch,out var Turned)||!Turned.TryNormalize(out var Result)){ return LogicalQuaternion.Identity; }
        return Result;
    }
}
