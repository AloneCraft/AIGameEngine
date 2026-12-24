using System.Runtime.InteropServices;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Runtime.Physics;

/// <summary>
/// 一つの座標枠の、このティックの重力。<see cref="GravityMethod"/> と源の向きは作るときに数へ直しておくので、
/// <see cref="At(in Logical.Vector3)"/> はどの方法でも同じ計算をする。読むだけなら、いくつのスレッドから呼んでもよい。
/// </summary>
internal sealed class GravityField{
    private readonly struct Placed(ulong StableId,in GravitySource Source,in Logical.Vector3 Position,in LogicalQuaternion ToSource,in Logical.Vector3 Direction){
        internal readonly ulong StableId=StableId;
        internal readonly GravitySource Source=Source;
        internal readonly Logical.Vector3 Position=Position;
        internal readonly LogicalQuaternion ToSource=ToSource;
        /// <summary>一方向に引く源の、この座標枠の軸で表した引力。</summary>
        internal readonly Logical.Vector3 Direction=Direction;
    }
    /// <summary>選ぶ源。優先順位の高い順、同じなら StableId の順。</summary>
    private readonly List<Placed> Chosen=[];
    /// <summary>最後に足す源。StableId の順。</summary>
    private readonly List<Placed> Added=[];
    private Logical.Vector3 Outside=GravityQuery.Everywhere;
    private bool UsesSources=true;

    /// <summary>源を捨てて、作り直しを始める。</summary>
    internal void Begin(GravityMethod Method){
        this.Chosen.Clear();
        this.Added.Clear();
        this.UsesSources=Method!=GravityMethod.UniformOnly;
        this.Outside=GravityQuery.Everywhere;
        if(Method==GravityMethod.SourcesOnly){this.Outside=Logical.Vector3.Zero;}
    }

    /// <summary>この座標枠の位置と向きに直した源を加える。使えない値なら、加えずに理由を返す。</summary>
    internal PhysicsFaultType? Add(ulong StableId,in GravitySource Source,in Logical.Vector3 Position,in LogicalQuaternion Rotation){
        if(!Source.Enabled){return null;}
        if(!IsUsable(Source)){return PhysicsFaultType.InvalidShape;}
        if(!Rotation.TryNormalize(out var Turn)){return PhysicsFaultType.InvalidQuaternion;}
        if(!Turn.TryRotate(new(0,-Source.Acceleration,0),out var Direction)){return PhysicsFaultType.NumericOverflow;}
        if(!this.UsesSources){return null;}
        var Item=new Placed(StableId,Source,Position,Turn.Conjugate(),Direction);
        var Target=this.Chosen;
        if(Source.Mode==GravityMode.Add){Target=this.Added;}
        var Index=Target.Count;
        while(Index>0&&IsBefore(Item,Target[Index-1])){Index--;}
        Target.Insert(Index,Item);
        return null;
    }

    private static bool IsBefore(in Placed Left,in Placed Right){
        if(Left.Source.Mode==GravityMode.Replace&&Left.Source.Priority!=Right.Source.Priority){return Left.Source.Priority>Right.Source.Priority;}
        return Left.StableId<Right.StableId;
    }

    private static bool IsUsable(in GravitySource Source){
        if(Source.Shape>GravityShape.Direction||Source.Area>GravityArea.Box||Source.Mode>GravityMode.Add||Source.BlendDistance<LogicalScalar.Zero){return false;}
        if(Source.Shape==GravityShape.Center&&Source.SurfaceRadius<=LogicalScalar.Zero){return false;}
        var Size=Source.AreaHalfExtents;
        return Source.Area switch{
            GravityArea.Sphere=>Source.AreaRadius>LogicalScalar.Zero,
            GravityArea.Box=>Size.R>LogicalScalar.Zero&&Size.U>LogicalScalar.Zero&&Size.F>LogicalScalar.Zero,
            _=>true,
        };
    }

    internal Logical.Vector3 At(in Logical.Vector3 Position)=>this.At(Position,out _);

    /// <summary>その場所の重力。<paramref name="Remaining"/> は、源に覆われずに残った割合（0～1）。</summary>
    internal Logical.Vector3 At(in Logical.Vector3 Position,out LogicalScalar Remaining){
        Remaining=LogicalScalar.One;
        var Result=Logical.Vector3.Zero;
        var Items=CollectionsMarshal.AsSpan(this.Chosen);
        for(var Index=0;Index<Items.Length&&!Remaining.IsZero;){
            var Priority=Items[Index].Source.Priority;
            var Group=Logical.Vector3.Zero;
            var Cover=LogicalScalar.Zero;
            for(;Index<Items.Length&&Items[Index].Source.Priority==Priority;Index++){
                ref readonly var Item=ref Items[Index];
                var Weight=WeightAt(Item,Position);
                if(Weight.IsZero){continue;}
                Group+=PullAt(Item,Position)*Weight;
                if(Weight>Cover){Cover=Weight;}
            }
            Result+=Group*Remaining;
            Remaining*=LogicalScalar.One-Cover;
        }
        Result+=this.Outside*Remaining;
        foreach(ref readonly var Item in CollectionsMarshal.AsSpan(this.Added)){
            var Weight=WeightAt(Item,Position);
            if(!Weight.IsZero){Result+=PullAt(Item,Position)*Weight;}
        }
        return Result;
    }

    /// <summary>その場所の答えに、どこでも同じ重力が混ざっているか。</summary>
    internal bool UsesEverywhere(in Logical.Vector3 Position){
        _=this.At(Position,out var Remaining);
        return this.Outside*Remaining!=Logical.Vector3.Zero;
    }

    /// <summary>範囲の外は 0、端から <c>BlendDistance</c> だけ入った所より内側は 1、間は端からの深さに比例する。</summary>
    private static LogicalScalar WeightAt(in Placed Item,in Logical.Vector3 Position){
        ref readonly var Source=ref Item.Source;
        if(Source.Area==GravityArea.Unlimited){return LogicalScalar.One;}
        // 差や距離を表せないほど遠い所は、必ず範囲の外にある。
        if(!TryOffset(Position,Item.Position,out var Offset)){return LogicalScalar.Zero;}
        LogicalScalar Depth;
        if(Source.Area==GravityArea.Sphere){
            if(!TryLength(Offset,out var Distance,out _)){return LogicalScalar.Zero;}
            Depth=Source.AreaRadius-Distance;
        }else{
            if(!Item.ToSource.TryRotate(Offset,out var Local)){return LogicalScalar.Zero;}
            Depth=Min(DepthOn(Local.R,Source.AreaHalfExtents.R),Min(DepthOn(Local.U,Source.AreaHalfExtents.U),DepthOn(Local.F,Source.AreaHalfExtents.F)));
        }
        if(Depth<LogicalScalar.Zero){return LogicalScalar.Zero;}
        if(Depth>=Source.BlendDistance){return LogicalScalar.One;}
        return Depth/Source.BlendDistance;
    }

    /// <summary>範囲を見ない、源の引力。中心へ引く源は、表面の外では距離の 2 乗に反比例し、内側では距離に比例する。</summary>
    private static Logical.Vector3 PullAt(in Placed Item,in Logical.Vector3 Position){
        ref readonly var Source=ref Item.Source;
        if(Source.Shape==GravityShape.Direction){return Item.Direction;}
        if(!TryOffset(Item.Position,Position,out var Offset)||!TryLength(Offset,out var Distance,out var Inward)){throw new OverflowException();}
        if(Distance<Source.SurfaceRadius){return Inward*(Source.Acceleration*(Distance/Source.SurfaceRadius));}
        // 距離を先に 2 乗すると、太陽ほど遠い源であふれる。
        var Ratio=Source.SurfaceRadius/Distance;
        return Inward*(Source.Acceleration*Ratio*Ratio);
    }

    /// <summary>箱の一つの軸で、面からどれだけ内側にいるか。外なら負。</summary>
    private static LogicalScalar DepthOn(LogicalScalar Place,LogicalScalar HalfExtent){
        if(Place<LogicalScalar.Zero){return HalfExtent+Place;}
        return HalfExtent-Place;
    }

    private static bool TryOffset(in Logical.Vector3 To,in Logical.Vector3 From,out Logical.Vector3 Offset){
        Offset=default;
        if(!LogicalScalar.TrySubtract(To.R,From.R,out var R)||!LogicalScalar.TrySubtract(To.U,From.U,out var U)||!LogicalScalar.TrySubtract(To.F,From.F,out var F)){return false;}
        Offset=new(R,U,F);
        return true;
    }

    private static bool TryLength(in Logical.Vector3 Value,out LogicalScalar Length,out Logical.Vector3 Direction){
        Direction=default;
        if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Value.R,Value.U,Value.F),out Length,out var Unit)){return false;}
        Direction=new(Unit.R,Unit.U,Unit.F);
        return true;
    }

    private static LogicalScalar Min(LogicalScalar Left,LogicalScalar Right)=>Left<Right?Left:Right;

    /// <summary>重力の決め方と源を、<paramref name="Hash"/> に混ぜる。源も設定も無ければ、そのまま返す。</summary>
    internal ulong AddTo(ulong Hash,Func<ulong,LogicalScalar,ulong> Mix){
        if(this.Outside==GravityQuery.Everywhere&&this.Chosen.Count==0&&this.Added.Count==0){return Hash;}
        Hash=Mix3(Hash,this.Outside);
        foreach(var Item in this.Chosen.Concat(this.Added)){
            ref readonly var Source=ref Item.Source;
            Hash=Mix(Hash,LogicalScalar.FromInt64((long)(Item.StableId>>32)));
            Hash=Mix(Hash,LogicalScalar.FromInt64((long)(Item.StableId&uint.MaxValue)));
            Hash=Mix(Hash,LogicalScalar.FromInt64((int)Source.Shape*16+(int)Source.Area*4+(int)Source.Mode));
            Hash=Mix(Hash,LogicalScalar.FromInt64(Source.Priority));
            Hash=Mix(Mix(Mix(Mix(Hash,Source.Acceleration),Source.SurfaceRadius),Source.AreaRadius),Source.BlendDistance);
            Hash=Mix3(Mix3(Mix3(Hash,Source.AreaHalfExtents),Item.Position),Item.Direction);
            Hash=Mix(Mix(Mix(Mix(Hash,Item.ToSource.R),Item.ToSource.U),Item.ToSource.F),Item.ToSource.W);
        }
        return Hash;
        ulong Mix3(ulong Value,Logical.Vector3 Vector)=>Mix(Mix(Mix(Value,Vector.R),Vector.U),Vector.F);
    }

    /// <summary>重力の強さ。どこでも同じ重力なら、決めた値と最後の桁まで同じ。</summary>
    internal static LogicalScalar StrengthOf(in Logical.Vector3 Gravity){
        if(Gravity==GravityQuery.Everywhere){return GravityQuery.RestingStrength;}
        if(!TryLength(Gravity,out var Strength,out _)){throw new OverflowException();}
        return Strength;
    }
}

internal static partial class GravityQuery{
    /// <summary>源も設定も無いときの、どこでも同じ重力。</summary>
    internal static Logical.Vector3 Everywhere=>Down;

    /// <summary>剛体が受ける加速度（m/s²）。場所に合わせない物は、源と設定に関係なく、どこでも同じ重力を受ける。</summary>
    internal static Logical.Vector3 At(GravityField Field,in Logical.Vector3 Position,GravityResponse Response){
        if(Response==GravityResponse.Uniform){return Down;}
        return Field.At(Position);
    }

    /// <summary>剛体が受ける重力に、どこでも同じ重力が混ざっているか。混ざる物は、上の向きが違う座標枠へ移せない。</summary>
    internal static bool UsesEverywhere(GravityField Field,in Logical.Vector3 Position,GravityResponse Response)=>
        Response==GravityResponse.Uniform||Field.UsesEverywhere(Position);
}
