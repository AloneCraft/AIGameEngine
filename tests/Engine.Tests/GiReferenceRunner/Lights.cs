namespace AIGameEngine.GiReference;

/// <summary>
/// 面のある場所から見た光。<c>Light</c> は、光に正面を向けた面が受ける照度（点と平行光）か、輝度 ÷ 向きを選んだ確率の密度（面の光）。
/// <c>Density</c> は面の光の、その向きを選ぶ確率の密度。点と平行光では 0。
/// </summary>
internal readonly record struct Incoming(Vector Direction,double Distance,Vector Light,double Density);

/// <summary>場面に置いた光。</summary>
internal abstract class Light(bool CastsShadow){
    internal bool CastsShadow{get;}=CastsShadow;
    /// <summary>その場所での、おおよその明るさ。光が多いときに、どれを調べるかを決める。0 なら届かない。</summary>
    internal abstract double Weight(Vector Position);
    internal abstract bool TryPick(Vector Position,double A,double B,out Incoming Result);
}

/// <summary>無限に遠い光。<paramref name="Travel"/> は光が進む向き、<paramref name="Illuminance"/> は lx。</summary>
internal sealed class ParallelLight(Vector Travel,Vector Illuminance,bool CastsShadow=true):Light(CastsShadow){
    private readonly Vector Toward=-Travel.Normalized;
    internal override double Weight(Vector Position)=>Illuminance.Luminance;
    internal override bool TryPick(Vector Position,double A,double B,out Incoming Result){
        Result=new(this.Toward,double.PositiveInfinity,Illuminance,0);
        return true;
    }
}

/// <summary>
/// 点の光とスポットの光。<paramref name="Intensity"/> は cd。届く範囲の端で 0 になる弱まり方は、エンジンの部品の決まりと同じ式にする。
/// </summary>
internal sealed class PointLight(Vector Position,Vector Intensity,double Range=double.PositiveInfinity,bool CastsShadow=true,Vector Forward=default,double InnerCosine=0,double OuterCosine=0):Light(CastsShadow){
    private bool Strength(Vector From,out Vector Toward,out double Distance,out Vector Illuminance){
        var Between=Position-From;
        Distance=Between.Length;
        Illuminance=default;
        Toward=default;
        if(Distance==0||Distance>=Range){return false;}
        Toward=Between/Distance;
        var Ratio=Distance/Range;
        var Window=1-Ratio*Ratio*Ratio*Ratio;
        var Factor=Window*Window;
        if(!Forward.IsZero){
            var Cone=Math.Clamp((-Vector.Dot(Toward,Forward)-OuterCosine)/Math.Max(InnerCosine-OuterCosine,1e-4),0,1);
            Factor*=Cone*Cone;
        }
        Illuminance=Intensity*Factor/Distance/Distance;
        return Factor>0;
    }

    internal override double Weight(Vector From){
        if(!this.Strength(From,out _,out _,out var Illuminance)){return 0;}
        return Illuminance.Luminance;
    }

    internal override bool TryPick(Vector From,double A,double B,out Incoming Result){
        var Reaches=this.Strength(From,out var Toward,out var Distance,out var Illuminance);
        Result=new(Toward,Distance,Illuminance,0);
        return Reaches;
    }
}

/// <summary>片側だけを照らす矩形の光。エンジンと同じく、目には見えず、光もさえぎらない。</summary>
internal sealed class PanelLight:Light{
    private readonly Vector Center,Forward,Luminance;
    private readonly double Range;
    private readonly Patch Panel;

    internal PanelLight(Vector Center,Vector Forward,Vector Up,double Width,double Height,Vector Luminance,double Range=double.PositiveInfinity,bool CastsShadow=true):base(CastsShadow){
        this.Center=Center;
        this.Forward=Forward;
        this.Luminance=Luminance;
        this.Range=Range;
        var Right=Vector.Cross(Up,Forward)*Width;
        Up*=Height;
        this.Panel=new(Center-Right/2-Up/2,Right,Up,false,Material.Lambert(Vector.Zero));
    }

    internal override double Weight(Vector Position){
        var Between=Position-this.Center;
        // 近すぎると、中心までの距離では明るさを表せない。面の大きさで頭打ちにする。
        if(Between.Length>=this.Range){return 0;}
        return this.Luminance.Luminance*this.Panel.Area/Math.Max(Between.LengthSquared,this.Panel.Area);
    }

    internal override bool TryPick(Vector Position,double A,double B,out Incoming Result){
        Result=default;
        this.Panel.TryPick(A,B,out var Point);
        var Between=Point.Position-Position;
        var Distance=Between.Length;
        if(Distance==0||(Position-this.Center).Length>=this.Range){return false;}
        var Direction=Between/Distance;
        var Cosine=-Vector.Dot(Direction,this.Forward);
        if(Cosine<=0){return false;}
        var Density=Point.PerArea*Distance*Distance/Cosine;
        Result=new(Direction,Distance,this.Luminance/Density,Density);
        return true;
    }

    /// <summary>光線がこの面を通るときの輝度と、<see cref="TryPick"/> がその向きを選ぶ確率の密度。</summary>
    internal bool TryMeet(in Ray Ray,double Nearest,out Vector Light,out double Density){
        Light=default;
        Density=0;
        var Part=0;
        var Cosine=-Vector.Dot(Ray.Direction,this.Forward);
        if(Cosine<=0||(Ray.Origin-this.Center).Length>=this.Range||!this.Panel.Intersect(Ray,ref Nearest,ref Part)){return false;}
        Light=this.Luminance;
        Density=Nearest*Nearest/(Cosine*this.Panel.Area);
        return true;
    }
}

/// <summary>場面の中にある、発光する形。</summary>
internal sealed class GlowingShape(Shape Shape):Light(true){
    private readonly Vector Middle=(Shape.Bounds.Low+Shape.Bounds.High)/2;

    internal override double Weight(Vector Position)=>Shape.Material.Emission.Luminance*Shape.Area/Math.Max((Position-this.Middle).LengthSquared,Shape.Area);

    internal override bool TryPick(Vector Position,double A,double B,out Incoming Result){
        Result=default;
        if(Shape is Ball{Radius:>0} Ball){return this.TryPickBall(Ball,Position,A,B,out Result);}
        if(!Shape.TryPick(A,B,out var Point)){return false;}
        var Between=Point.Position-Position;
        var Distance=Between.Length;
        if(Distance==0){return false;}
        var Direction=Between/Distance;
        var Density=this.Density(Position,Direction,Distance,Point.Normal,0);
        if(Density==0){return false;}
        Result=new(Direction,Distance,Shape.Material.Emission/Density,Density);
        return true;
    }

    /// <summary>外から見える側だけを、見かけの大きさ（円すい）の中で選ぶ。中にいるときは選ばない。</summary>
    private bool TryPickBall(Ball Ball,Vector Position,double A,double B,out Incoming Result){
        Result=default;
        var Between=Ball.Middle-Position;
        var Cap=Cap2(Ball,Position);
        if(Cap==0){return false;}
        var Axis=Between.Normalized;
        var (X,Y)=Axis.Tangents();
        var Down=A*Cap;
        var Around=Math.Sqrt(Math.Max(0,Down*(2-Down)));
        var (Sin,Cos)=Precise.SinCosTurns(B);
        var Direction=(X*(Around*Cos)+Y*(Around*Sin)+Axis*(1-Down)).Normalized;
        var Distance=double.PositiveInfinity;
        var Part=0;
        // ふちでは、丸めの誤差で外れることがある。外れた光線は光に届かないので数えない。
        if(!Ball.Intersect(new(Position,Direction),ref Distance,ref Part)){return false;}
        var Density=1/(2*Math.PI*Cap);
        Result=new(Direction,Distance,Shape.Material.Emission/Density,Density);
        return true;
    }

    /// <summary>球の見かけの半径を θ とした 1 − cos θ。球の中では 0。遠くて小さい球でも桁が落ちない形で求める。</summary>
    private static double Cap2(Ball Ball,Vector Position){
        var Ratio=Ball.Radius*Ball.Radius/(Ball.Middle-Position).LengthSquared;
        if(Ratio>=1-1e-9){return 0;}
        return Ratio/(1+Math.Sqrt(1-Ratio));
    }

    /// <summary>光線がこの形に当たったとき、<see cref="TryPick"/> がその向きを選ぶ確率の密度。</summary>
    internal double Density(Vector From,Vector Direction,double Distance,Vector Normal,int Part){
        if(Shape is Ball{Radius:>0} Ball){
            var Cap=Cap2(Ball,From);
            if(Cap==0){return 0;}
            return 1/(2*Math.PI*Cap);
        }
        var Cosine=Math.Abs(Vector.Dot(Normal,Direction));
        if(Cosine==0){return 0;}
        return Shape.PickedPerArea(Part)*Distance*Distance/Cosine;
    }
}
