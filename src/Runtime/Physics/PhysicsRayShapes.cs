using CSharpGameEngine.Entities;
namespace CSharpGameEngine.Runtime.Physics;
/// <summary>
/// 線と、三角形メッシュ以外の形の交わりを、囲む箱ではなく形そのもので求める。
/// 線の始まりが形の中にあるときは、距離 0、法線なしで当たりとする。
/// </summary>
internal static class PhysicsRayShapes {
    /// <returns>形そのもので判定できたら true。このとき当たったかどうかは <paramref name="Hit"/>。面の無い凸の形などでは false。</returns>
    internal static bool TryCast(in PhysicsRay Ray,in PhysicsCollisionShape Shape,out bool Hit,out LogicalScalar Distance,out Logical.Vector3 Normal){
        Hit=false;
        Distance=default;
        Normal=default;
        var Inverse=Shape.Rotation.Conjugate();
        if(!Inverse.TryRotate(Ray.Origin-Shape.Position,out var Origin)||!Inverse.TryRotate(Ray.Direction,out var Direction)){ return false; }
        Origin-=Shape.Collider.Center;
        switch(Shape.Collider.Shape){
            case ColliderShape.Box:Hit=Box(Shape.Collider.HalfExtents,Origin,Direction,Ray.MaxDistance,out Distance,out Normal);break;
            case ColliderShape.Sphere:Hit=Sphere(default,Shape.Collider.Radius,Origin,Direction,Ray.MaxDistance,out Distance,out Normal);break;
            case ColliderShape.Capsule:Hit=Capsule(Shape.Collider.Radius,Shape.Collider.HalfHeight,Origin,Direction,Ray.MaxDistance,out Distance,out Normal);break;
            case ColliderShape.ConvexAsset when Shape.Asset is { Kind:PhysicsShapeAssetKind.Convex,PlaneCount:>0 } Asset:Hit=Convex(Asset,Origin,Direction,Ray.MaxDistance,out Distance,out Normal);break;
            case ColliderShape.Compound when Shape.Asset is { Kind:PhysicsShapeAssetKind.Compound } Whole:
                foreach(var Child in Whole.Children){
                    if(Child.PlaneCount==0){ return false; }
                }
                foreach(var Child in Whole.Children){
                    if(!Convex(Child,Origin,Direction,Ray.MaxDistance,out var ChildDistance,out var ChildNormal)||Hit&&ChildDistance>=Distance){ continue; }
                    (Hit,Distance,Normal)=(true,ChildDistance,ChildNormal);
                }
                break;
            default:return false;
        }
        return !Hit||Shape.Rotation.TryRotate(Normal,out Normal);
    }
    private static bool Box(in Logical.Vector3 Half,in Logical.Vector3 Origin,in Logical.Vector3 Direction,LogicalScalar Limit,out LogicalScalar Distance,out Logical.Vector3 Normal){
        Distance=LogicalScalar.Zero;
        Normal=default;
        var Far=Limit;
        return Clip(Direction.R,Half.R-Origin.R,Logical.Vector3.UnitR,ref Distance,ref Far,ref Normal)
            &&Clip(-Direction.R,Half.R+Origin.R,-Logical.Vector3.UnitR,ref Distance,ref Far,ref Normal)
            &&Clip(Direction.U,Half.U-Origin.U,Logical.Vector3.UnitU,ref Distance,ref Far,ref Normal)
            &&Clip(-Direction.U,Half.U+Origin.U,-Logical.Vector3.UnitU,ref Distance,ref Far,ref Normal)
            &&Clip(Direction.F,Half.F-Origin.F,Logical.Vector3.UnitF,ref Distance,ref Far,ref Normal)
            &&Clip(-Direction.F,Half.F+Origin.F,-Logical.Vector3.UnitF,ref Distance,ref Far,ref Normal);
    }
    private static bool Convex(PhysicsShapeAsset Asset,in Logical.Vector3 Origin,in Logical.Vector3 Direction,LogicalScalar Limit,out LogicalScalar Distance,out Logical.Vector3 Normal){
        Distance=LogicalScalar.Zero;
        Normal=default;
        var Far=Limit;
        for(var Plane=0;Plane<Asset.PlaneCount;Plane++){
            var Face=Asset.PlaneNormal(Plane);
            if(!Clip(Logical.Vector3.Dot(Face,Direction),Asset.PlaneDistance(Plane)-Logical.Vector3.Dot(Face,Origin),Face,ref Distance,ref Far,ref Normal)){ return false; }
        }
        return true;
    }
    /// <summary>面 1 枚の内側にある区間だけを残す。</summary>
    /// <param name="Speed">線が 1 進む間に、面の外側へ進む量。</param>
    /// <param name="Room">線の始まりから面までの、内側に残っている量。外にいるときは負。</param>
    private static bool Clip(LogicalScalar Speed,LogicalScalar Room,in Logical.Vector3 Face,ref LogicalScalar Near,ref LogicalScalar Far,ref Logical.Vector3 Normal){
        if(Speed.IsZero){ return Room>=LogicalScalar.Zero; }
        if(Speed<LogicalScalar.Zero){
            if(Room>=LogicalScalar.Zero){ return true; }
            // 面とほとんど平行で、届く長さの中では面を越えない線。割り算のあふれも防ぐ。
            if(Room<Speed*Far){ return false; }
            var Entry=Room/Speed;
            if(Entry>Near){ (Near,Normal)=(Entry,Face); }
        } else {
            if(Room<LogicalScalar.Zero){ return false; }
            if(Room<Speed*Far){ Far=Room/Speed; }
        }
        return Near<=Far;
    }
    private static bool Sphere(in Logical.Vector3 Center,LogicalScalar Radius,in Logical.Vector3 Origin,in Logical.Vector3 Direction,LogicalScalar Limit,out LogicalScalar Distance,out Logical.Vector3 Normal){
        Distance=LogicalScalar.Zero;
        Normal=default;
        var From=Origin-Center;
        if(From.LengthSquared<=Radius*Radius){ return true; }
        if(!Enter(Direction.LengthSquared,Logical.Vector3.Dot(From,Direction),From,Direction,Radius,out Distance)||Distance>Limit){ return false; }
        return (From+Direction*Distance).TryNormalize(out Normal);
    }
    /// <summary>
    /// 半径 <paramref name="Radius"/> の球（または円）に外から入る距離。始まりから中心までの距離の 2 乗どうしを引くと、遠い球で桁が落ちるので、
    /// 線が中心に最も近づく点を先に求める。
    /// </summary>
    private static bool Enter(LogicalScalar SpeedSquared,LogicalScalar Along,in Logical.Vector3 From,in Logical.Vector3 Direction,LogicalScalar Radius,out LogicalScalar Distance){
        Distance=default;
        if(SpeedSquared.IsZero||Along>=LogicalScalar.Zero){ return false; }
        var Closest=-Along/SpeedSquared;
        var Room=Radius*Radius-(From+Direction*Closest).LengthSquared;
        if(Room<LogicalScalar.Zero||!LogicalScalar.TrySquareRoot(Room/SpeedSquared,out var Back)){ return false; }
        Distance=Closest-Back;
        return Distance>=LogicalScalar.Zero;
    }
    private static bool Capsule(LogicalScalar Radius,LogicalScalar HalfHeight,in Logical.Vector3 Origin,in Logical.Vector3 Direction,LogicalScalar Limit,out LogicalScalar Distance,out Logical.Vector3 Normal){
        Distance=LogicalScalar.Zero;
        Normal=default;
        var Height=Origin.U;
        if(Height>HalfHeight){ Height=HalfHeight; } else if(Height<-HalfHeight){ Height=-HalfHeight; }
        if((Origin-Logical.Vector3.UnitU*Height).LengthSquared<=Radius*Radius){ return true; }
        // 横の面は、高さを無視した円。
        var From=new Logical.Vector3(Origin.R,LogicalScalar.Zero,Origin.F);
        var Flat=new Logical.Vector3(Direction.R,LogicalScalar.Zero,Direction.F);
        if(Enter(Flat.LengthSquared,Logical.Vector3.Dot(From,Flat),From,Flat,Radius,out Distance)&&Distance<=Limit){
            var Level=Origin.U+Direction.U*Distance;
            if(Level<=HalfHeight&&Level>=-HalfHeight){ return (From+Flat*Distance).TryNormalize(out Normal); }
        }
        var Top=Sphere(Logical.Vector3.UnitU*HalfHeight,Radius,Origin,Direction,Limit,out Distance,out Normal);
        if(!Sphere(Logical.Vector3.UnitU*-HalfHeight,Radius,Origin,Direction,Limit,out var Lower,out var LowerNormal)||Top&&Distance<=Lower){ return Top; }
        (Distance,Normal)=(Lower,LowerNormal);
        return true;
    }
}
