using AIGameEngine.Entities;
namespace AIGameEngine.Runtime.Physics;
public sealed partial class DeterministicPhysicsWorld{
    internal sealed record PreparedBodyCut(PlaneCutResult Geometry,PhysicsBodyDescription Negative,PhysicsBodyDescription Positive,
        Logical.Vector3 ColliderCenter,Logical.Vector3 LocalPoint,Logical.Vector3 LocalNormal);
    internal sealed record PreparedSolidCut(PlaneCutPiece[]Pieces,PhysicsBodyDescription[]Bodies,int NegativeCount,
        FractureMesh SourceBoundary,int[][]SourceTriangles,Logical.Vector3 ColliderCenter);
    /// <summary>物理ステップの間に、現在の形状を領域座標の平面で切り、新しい2つの動的ボディに置き換える。</summary>
    /// <remarks>独立して管理する物理ワールド用。ECS がボディを管理するゲームは切断結果からコンポーネントを生成する。</remarks>
    public bool TryCutConvexBody(Entity Source,Entity Negative,Entity Positive,Logical.Vector3 Point,Logical.Vector3 Normal,
        LogicalScalar Density,out PlaneCutResult?Result,out string Error){
        Result=null;
        Error="CUT005: Both destination entities must have distinct, unused physics identifiers.";
        if(Negative.Id<=0||Positive.Id<=0||Negative.Generation==0||Positive.Generation==0||Negative.Id==Positive.Id||
            this.StableIdByEntity.ContainsKey(Negative)||this.StableIdByEntity.ContainsKey(Positive)){return false;}
        var NegativeId=(ulong)Negative.Id;
        var PositiveId=(ulong)Positive.Id;
        if(this.Bodies.ContainsKey(NegativeId)||this.Bodies.ContainsKey(PositiveId)){return false;}
        var Id=FormattableString.Invariant($"runtime.cut.{NegativeId:X16}.{PositiveId:X16}.{Negative.Generation:X8}.{Positive.Generation:X8}");
        if(!this.TryPrepareBodyCut(Source,Id,Point,Normal,Density,out var Cut,out Error)){return false;}
        var Left=Cut.Negative with{Entity=Negative,StableId=NegativeId};
        var Right=Cut.Positive with{Entity=Positive,StableId=PositiveId};
        if(!this.TryRegisterCutShapes(Cut.Geometry,out Error)){return false;}
        try{
            if(this.ValidateAndCalculateBounds(Left,out _,out _)!=PhysicsUpdateStatus.Success||
                this.ValidateAndCalculateBounds(Right,out _,out _)!=PhysicsUpdateStatus.Success){
                Error="CUT006: A cut fragment has invalid physical properties.";
                return false;
            }
            if(this.Upsert(Left)!=PhysicsUpdateStatus.Success||this.Upsert(Right)!=PhysicsUpdateStatus.Success){
                Error="CUT006: The generated bodies could not be added.";
                return false;
            }
            this.Remove(Source);
            Result=Cut.Geometry;
            return true;
        }finally{
            if(Result is null){
                this.Remove(Negative);
                this.Remove(Positive);
                this.Shapes.Remove(Cut.Geometry.Negative.Collision.Id);
                this.Shapes.Remove(Cut.Geometry.Positive.Collision.Id);
            }
        }
    }
    private bool TryGetCuttableBody(Entity Entity,out Body Source){
        Source=null!;
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong StableId)||!this.Bodies.TryGetValue(StableId,out var Body)||
            Body.Collider.IsTrigger||Body.Faulted||Body.IsSynchronizedTerrain||Body.TerrainOwner is not null||
            Body.AttachedTerrain is not null||Body.RigidBody is{MotionType:PhysicsMotionType.Kinematic}){return false;}
        Source=Body;
        return true;
    }
    internal bool TryBuildImpactCutPlane(Entity Entity,Logical.Vector3 Contact,Logical.Vector3 Outward,
        out Logical.Vector3 Point,out Logical.Vector3 Normal){
        Point=Normal=default;
        if(!this.TryGetCuttableBody(Entity,out var Source)||!Outward.TryNormalize(out var FaceNormal)){return false;}
        try{
            var Interior=Source.Collider.Center;
            if(Source.Collider.Shape!=ColliderShape.Box){
                if(Source.Asset is not{Kind:PhysicsShapeAssetKind.Convex or PhysicsShapeAssetKind.StaticTriangleMesh}Asset||
                    Asset.Vertices.Count<4){return false;}
                var Anchor=Asset.Vertices[0];
                var Sum=Logical.Vector3.Zero;
                foreach(var Vertex in Asset.Vertices){Sum+=Vertex-Anchor;}
                Interior+=Anchor+Sum/LogicalScalar.FromInt64(Asset.Vertices.Count);
            }
            if(!Source.Rotation.TryRotate(Interior,out var Offset)){return false;}
            var Center=Source.Position+Offset;
            var Radial=Contact-Center;
            if(!Radial.TryNormalize(out var RadialUnit)){return false;}
            var Tangent=RadialUnit-FaceNormal*Logical.Vector3.Dot(RadialUnit,FaceNormal);
            // Move the contact plane into the solid, and tilt it toward the struck edge.
            if(!(FaceNormal+Tangent).TryNormalize(out Normal)){return false;}
            Point=Center+Radial/LogicalScalar.FromInt64(2);
            return true;
        }catch(OverflowException){
            return false;
        }
    }
    internal bool TryBuildSolidImpactCutPlane(Entity Entity,Logical.Vector3 Contact,Logical.Vector3 Outward,
        LogicalScalar Penetration,FractureMesh?SourceMesh,out Logical.Vector3 Point,
        out Logical.Vector3 Normal,out Logical.Vector3 SurfaceNormal){
        Point=Normal=SurfaceNormal=default;
        if(!this.TryGetCuttableBody(Entity,out var Source)||Source.Asset is not{}Asset||
            Asset.Kind==PhysicsShapeAssetKind.Compound&&SourceMesh is null||!Outward.TryNormalize(out SurfaceNormal)){return false;}
        try{
            var Inverse=Source.Rotation.Conjugate();
            if(!Inverse.TryRotate(Contact-Source.Position,out var LocalContact)||
                !Inverse.TryRotate(-SurfaceNormal,out var Inward)){return false;}
            LocalContact-=Source.Collider.Center;
            if(!RuntimeMeshSolidCut.TryFindImpactInterior(SourceMesh?.Vertices??Asset.Vertices,SourceMesh?.Indices??Asset.Indices,
                LocalContact,Inward,Penetration,out var Interior)||
                !Source.Rotation.TryRotate(Interior+Source.Collider.Center,out var Offset)){return false;}
            Point=Source.Position+Offset;
            var Bounds=Asset.Bounds;
            var Center=Bounds.Min+(Bounds.Max-Bounds.Min)/2;
            Normal=SurfaceNormal;
            if(Source.Rotation.TryRotate(LocalContact-Center,out var Relative)&&Relative.TryNormalize(out var Radial)){
                var Tangent=Radial-SurfaceNormal*Logical.Vector3.Dot(Radial,SurfaceNormal);
                if((SurfaceNormal+Tangent/2).TryNormalize(out var Tilted)){Normal=Tilted;}
            }
            return true;
        }catch(OverflowException){
            return false;
        }
    }
    internal bool TryPrepareBodyCut(Entity Entity,string CutId,Logical.Vector3 Point,Logical.Vector3 Normal,
        LogicalScalar Density,out PreparedBodyCut Cut,out string Error,FractureMesh?SourceMesh=null,LogicalScalar SeparationImpulse=default){
        Cut=null!;
        if(!this.TryGetCuttableBody(Entity,out var Source)){
            Error="CUT007: The source must be a synchronized static or dynamic solid body.";
            return false;
        }
        try{
            var Inverse=Source.Rotation.Conjugate();
            if(!Inverse.TryRotate(Point-Source.Position,out var LocalPoint)||!Inverse.TryRotate(Normal,out var LocalNormal)){
                Error="CUT004: The cut plane does not fit in body-local coordinates.";
                return false;
            }
            LocalPoint-=Source.Collider.Center;
            PlaneCutResult?Geometry;
            if(Source.Collider.Shape==ColliderShape.Box){
                if(!PrefractureCooker.TryCutBox(Source.Collider.HalfExtents,CutId,LocalPoint,LocalNormal,Density,out Geometry,out Error)){return false;}
            }else if(Source.Asset is{}Asset){
                if(!PrefractureCooker.TryCutConvex(Asset,CutId,LocalPoint,LocalNormal,Density,out Geometry,out Error,SourceMesh)){return false;}
            }else{
                Error="CUT001: Only box and closed convex mesh colliders can be cut.";
                return false;
            }
            var Body=Source.RigidBody??new RigidBody();
            var NegativeMass=Geometry!.Negative.Fragment.Mass;
            var PositiveMass=Geometry.Positive.Fragment.Mass;
            if(Source.RigidBody is not null){
                NegativeMass=Body.Mass*(NegativeMass/(NegativeMass+PositiveMass));
                PositiveMass=Body.Mass-NegativeMass;
            }
            if(NegativeMass<=LogicalScalar.Zero||PositiveMass<=LogicalScalar.Zero){
                Error="CUT006: A cut fragment has no representable mass.";
                return false;
            }
            var Negative=DescribeCutBody(Source,Geometry.Negative,NegativeMass);
            var Positive=DescribeCutBody(Source,Geometry.Positive,PositiveMass);
            var(NegativeDelta,PositiveDelta)=CutSeparation(Normal,SeparationImpulse,NegativeMass,PositiveMass);
            Negative=AddCutVelocity(Negative,NegativeDelta);
            Positive=AddCutVelocity(Positive,PositiveDelta);
            Cut=new(Geometry,Negative,Positive,Source.Collider.Center,LocalPoint+Source.Collider.Center,LocalNormal);
            Error=string.Empty;
            return true;
        }catch(Exception Exception)when(Exception is OverflowException or ArgumentException or InvalidOperationException){
            Error="CUT004: "+Exception.Message;
            return false;
        }
    }
    internal bool TryPrepareSolidBodyCut(Entity Entity,string CutId,Logical.Vector3 Point,Logical.Vector3 Normal,
        LogicalScalar Density,FractureMesh?SourceMesh,out PreparedSolidCut Cut,out string Error,
        LogicalScalar SeparationImpulse=default,Logical.Vector3 GeometryOrigin=default){
        Cut=null!;
        if(!this.TryGetCuttableBody(Entity,out var Source)||Source.Asset is not{}Asset||
            Asset.Kind==PhysicsShapeAssetKind.Compound&&SourceMesh is null){
            Error="CUT007: The source must be a synchronized closed mesh or a fragment from a previous solid cut.";
            return false;
        }
        try{
            var Inverse=Source.Rotation.Conjugate();
            if(!Inverse.TryRotate(Point-Source.Position,out var LocalPoint)||!Inverse.TryRotate(Normal,out var LocalNormal)){
                Error="CUT004: The cut plane does not fit in body-local coordinates.";
                return false;
            }
            if(!RuntimeMeshSolidCut.TryCut(Asset,SourceMesh,CutId,LocalPoint-Source.Collider.Center-GeometryOrigin,LocalNormal,Density,
                out var Split,out Error,GeometryOrigin)){return false;}
            PlaneCutPiece[]Pieces=[..Split!.Negative,..Split.Positive];
            var Total=LogicalScalar.Zero;
            foreach(var Piece in Pieces){Total+=Piece.Fragment.Mass;}
            var Bodies=new PhysicsBodyDescription[Pieces.Length];
            LogicalScalar Remaining;
            if(Source.RigidBody is{}Rigid){
                Remaining=Rigid.Mass;
            }else{
                Remaining=Total;
            }
            var NegativeMass=LogicalScalar.Zero;
            var PositiveMass=LogicalScalar.Zero;
            for(var Index=0;Index<Pieces.Length;Index++){
                var Piece=Pieces[Index];
                LogicalScalar Mass;
                if(Source.RigidBody is null){
                    Mass=Piece.Fragment.Mass;
                }else if(Index==Pieces.Length-1){
                    Mass=Remaining;
                }else{
                    Mass=Source.RigidBody.Value.Mass*(Piece.Fragment.Mass/Total);
                }
                if(Mass<=LogicalScalar.Zero){
                    Error="CUT006: A cut fragment has no representable mass.";
                    return false;
                }
                Bodies[Index]=DescribeCutBody(Source,Piece,Mass,GeometryOrigin);
                Remaining-=Mass;
                if(Index<Split.Negative.Count){NegativeMass+=Mass;}else{PositiveMass+=Mass;}
            }
            if(SeparationImpulse>LogicalScalar.Zero){
                var(NegativeDelta,PositiveDelta)=CutSeparation(Normal,SeparationImpulse,NegativeMass,PositiveMass);
                for(var Index=0;Index<Bodies.Length;Index++){
                    PhysicsBodyDescription 前の値=Bodies[Index];
                    Logical128.Vector3 選んだ値;
                    if(Index<Split.Negative.Count){
                        選んだ値=NegativeDelta;
                    }else{
                        選んだ値=PositiveDelta;
                    }
                    Bodies[Index]=AddCutVelocity(前の値,選んだ値);
                }
            }
            Cut=new(Pieces,Bodies,Split.Negative.Count,Split.SourceBoundary,Split.SourceTriangles,Source.Collider.Center);
            Error=string.Empty;
            return true;
        }catch(Exception Exception)when(Exception is OverflowException or ArgumentException or InvalidOperationException){
            Error="CUT004: "+Exception.Message;
            return false;
        }
    }
    private static(Logical.Vector3 Negative,Logical.Vector3 Positive)CutSeparation(Logical.Vector3 Normal,
        LogicalScalar Impulse,LogicalScalar NegativeMass,LogicalScalar PositiveMass){
        if(Impulse<=LogicalScalar.Zero||!Normal.TryNormalize(out var Axis)){return default;}
        var Total=NegativeMass+PositiveMass;
        var Speed=Impulse/Total;
        var Limit=LogicalScalar.FromInt64(4);
        LogicalScalar 選んだ値;
        if(Speed>Limit){
            選んだ値=Limit;
        }else{
            選んだ値=Speed;
        }
        var Relative=Axis*選んだ値;
        return(-Relative*(PositiveMass/Total),Relative*(NegativeMass/Total));
    }
    private static PhysicsBodyDescription AddCutVelocity(PhysicsBodyDescription Body,Logical.Vector3 Difference)=>
        Body with{Velocity=Body.Velocity with{Linear=Body.Velocity.Linear+Difference}};
    private static PhysicsBodyDescription DescribeCutBody(Body Source,PlaneCutPiece Piece,LogicalScalar Mass,Logical.Vector3 GeometryOrigin=default){
        if(!Source.Rotation.TryRotate(Source.Collider.Center+Piece.Fragment.LocalCenter+GeometryOrigin,out var Offset)){
            throw new OverflowException("The fragment position is outside the logical range.");
        }
        ColliderShape Shape;
        if(Piece.Collision.Kind==PhysicsShapeAssetKind.Compound){
            Shape=ColliderShape.Compound;
        }else{
            Shape=ColliderShape.ConvexAsset;
        }
        var Collider=Source.Collider with{Shape=Shape,Asset=Piece.Collision.Id,Center=default};
        var Velocity=new PhysicsVelocity{
            Angular=Source.Velocity.Angular,
            Linear=Source.Velocity.Linear+Logical.Vector3.Cross(Source.Velocity.Angular,Offset)
        };
        var RigidBody=(Source.RigidBody??new RigidBody())with{MotionType=PhysicsMotionType.Dynamic,Mass=Mass};
        return new(default,0,Collider,RigidBody,Source.Position+Offset,Source.Rotation,Velocity);
    }
    internal bool TryRegisterCutShapes(PlaneCutResult Geometry,out string Error)=>
        this.TryRegisterCutShapes([Geometry.Negative,Geometry.Positive],out Error);
    internal bool TryRegisterCutShapes(IReadOnlyList<PlaneCutPiece>Pieces,out string Error){
        if(Pieces.Any(Piece=>this.Shapes.TryGet(Piece.Collision.Id,out _))){
            Error="CUT005: The cut would reuse a generated collision shape identifier.";
            return false;
        }
        foreach(var Piece in Pieces){this.Shapes.Add(Piece.Collision);}
        Error=string.Empty;
        return true;
    }
}
