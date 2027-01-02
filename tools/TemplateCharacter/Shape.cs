using System.Numerics;
namespace AIGameEngine.TemplateCharacter;

/// <summary>表面までの距離の式。負が内側で、単位はメートル。</summary>
internal delegate float Shape(Vector3 Point);

internal static class Shapes{
    public static Shape Ellipsoid(Vector3 Center,Vector3 Radius)=>Point=>{
        var Local=Point-Center;
        var Scaled=(Local/Radius).Length();
        var Slope=(Local/(Radius*Radius)).Length();
        if(Slope<1e-6f){
            return -MathF.Min(Radius.X,MathF.Min(Radius.Y,Radius.Z));
        }
        return Scaled*(Scaled-1)/Slope;
    };

    /// <summary>両端の太さが違う棒。</summary>
    public static Shape Cone(Vector3 A,Vector3 B,float RadiusA,float RadiusB)=>Point=>ConeDistance(Point,A,B,RadiusA,RadiusB);

    public static float ConeDistance(Vector3 Point,Vector3 A,Vector3 B,float RadiusA,float RadiusB){
        var Along=Math.Clamp(Vector3.Dot(Point-A,B-A)/MathF.Max((B-A).LengthSquared(),1e-9f),0,1);
        return (Point-Vector3.Lerp(A,B,Along)).Length()-(RadiusA+(RadiusB-RadiusA)*Along);
    }

    public static Shape Box(Vector3 Center,Vector3 Half,float Round,Quaternion Turn)=>Point=>{
        var Local=Vector3.Abs(Vector3.Transform(Point-Center,Quaternion.Conjugate(Turn)))-Half+new Vector3(Round);
        return Vector3.Max(Local,Vector3.Zero).Length()+MathF.Min(MathF.Max(Local.X,MathF.Max(Local.Y,Local.Z)),0)-Round;
    };

    /// <summary>軸の向きに厚みのある円板。</summary>
    public static Shape Disc(Vector3 Center,Vector3 Axis,float Radius,float Half,float Round){
        var Direction=Vector3.Normalize(Axis);
        return Point=>{
            var Local=Point-Center;
            var Height=Vector3.Dot(Local,Direction);
            var Side=(Local-Direction*Height).Length()-Radius+Round;
            var Up=MathF.Abs(Height)-Half+Round;
            return new Vector2(MathF.Max(Side,0),MathF.Max(Up,0)).Length()+MathF.Min(MathF.Max(Side,Up),0)-Round;
        };
    }

    public static Shape Ring(Vector3 Center,Vector3 Axis,Vector2 Radius,float Thickness){
        var Direction=Vector3.Normalize(Axis);
        var Side=Vector3.Normalize(Vector3.Cross(MathF.Abs(Direction.Z)>0.9f?Vector3.UnitY:Vector3.UnitZ,Direction));
        var Front=Vector3.Cross(Direction,Side);
        return Point=>{
            var Local=Point-Center;
            var Flat=new Vector2(Vector3.Dot(Local,Side),Vector3.Dot(Local,Front));
            var Scaled=(Flat/Radius).Length();
            var Slope=MathF.Max((Flat/(Radius*Radius)).Length(),1e-4f);
            return new Vector2(Scaled*(Scaled-1)/Slope,Vector3.Dot(Local,Direction)).Length()-Thickness;
        };
    }

    /// <summary>法線の向きの側を切り落とす面。</summary>
    public static Shape Below(Vector3 Origin,Vector3 Normal){
        var Direction=Vector3.Normalize(Normal);
        return Point=>Vector3.Dot(Point-Origin,Direction);
    }

    /// <summary>形をなじませながら1つにつなぐ。</summary>
    public static Shape Join(float Blend,params Shape[] Parts)=>Point=>{
        var Distance=Parts[0](Point);
        for(var Index=1;Index<Parts.Length;Index++){
            Distance=Soft(Distance,Parts[Index](Point),Blend);
        }
        return Distance;
    };

    /// <summary>2つの形が重なる所だけを残す。</summary>
    public static Shape Both(Shape A,Shape B,float Blend)=>Point=>-Soft(-A(Point),-B(Point),Blend);

    /// <summary>面の外側を、順に切り落とす。</summary>
    public static Shape Trim(Shape A,float Blend,params Shape[] Planes)=>Planes.Aggregate(A,(Rest,Plane)=>Both(Rest,Plane,Blend));

    /// <summary>A から B をくり抜く。</summary>
    public static Shape Cut(Shape A,Shape B,float Blend)=>Point=>-Soft(-A(Point),B(Point),Blend);

    /// <summary>表面を外へ太らせる。負の値ならやせる。</summary>
    public static Shape Grow(Shape A,float Amount)=>Point=>A(Point)-Amount;

    private static float Soft(float A,float B,float Blend){
        if(Blend<=0){
            return MathF.Min(A,B);
        }
        var Near=MathF.Max(Blend-MathF.Abs(A-B),0)/Blend;
        return MathF.Min(A,B)-Near*Near*Blend*0.25f;
    }
}
