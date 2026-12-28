using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

public readonly record struct DccFixedMillimeters3(long X,long Y,long Z) {
    public static DccFixedMillimeters3 FromMeters(Vector3 Meters)=>new((long)Math.Round(Meters.X*1000.0),(long)Math.Round(Meters.Y*1000.0),(long)Math.Round(Meters.Z*1000.0));
}

public sealed record DccVirtualCluster(int ClusterIndex,int FirstTriangle,int TriangleCount,Vector3 BoundsCenter,float BoundsRadius);

public sealed record DccVirtualGeometryOutput(IReadOnlyList<DccVirtualCluster> Clusters,int[] ProxyIndices);

public sealed record DccDistanceFieldOutput(Vector3 BoundsMin,Vector3 BoundsMax,int Resolution,float[] Distances) {
    public float Sample(Vector3 Point){
        var Grid=this.Resolution+1;
        var Size=this.BoundsMax-this.BoundsMin;
        var U=Math.Clamp((Point.X-this.BoundsMin.X)/Size.X,0f,1f)*this.Resolution;
        var V=Math.Clamp((Point.Y-this.BoundsMin.Y)/Size.Y,0f,1f)*this.Resolution;
        var W=Math.Clamp((Point.Z-this.BoundsMin.Z)/Size.Z,0f,1f)*this.Resolution;
        var X0=Math.Min((int)MathF.Floor(U),this.Resolution-1);
        var Y0=Math.Min((int)MathF.Floor(V),this.Resolution-1);
        var Z0=Math.Min((int)MathF.Floor(W),this.Resolution-1);
        var Fx=U-X0;
        var Fy=V-Y0;
        var Fz=W-Z0;
        float At(int X,int Y,int Z)=>this.Distances[(Z*Grid+Y)*Grid+X];
        var C00=At(X0,Y0,Z0)*(1f-Fx)+At(X0+1,Y0,Z0)*Fx;
        var C10=At(X0,Y0+1,Z0)*(1f-Fx)+At(X0+1,Y0+1,Z0)*Fx;
        var C01=At(X0,Y0,Z0+1)*(1f-Fx)+At(X0+1,Y0,Z0+1)*Fx;
        var C11=At(X0,Y0+1,Z0+1)*(1f-Fx)+At(X0+1,Y0+1,Z0+1)*Fx;
        var C0=C00*(1f-Fy)+C10*Fy;
        var C1=C01*(1f-Fy)+C11*Fy;
        return C0*(1f-Fz)+C1*Fz;
    }
}

public sealed record DccFixedBoxCollider(DccFixedMillimeters3 Min,DccFixedMillimeters3 Max) {
    public bool Contains(DccFixedMillimeters3 Point)=>Point.X>=this.Min.X&&Point.X<=this.Max.X&&Point.Y>=this.Min.Y&&Point.Y<=this.Max.Y&&Point.Z>=this.Min.Z&&Point.Z<=this.Max.Z;
}

public sealed record DccJointAxisHint(string Name,Vector3 LocalAnchorMeters,Vector3 AxisDirection,float MinDegrees,float MaxDegrees);

public sealed record DccFixedHingeJoint(string Name,DccFixedMillimeters3 Anchor,DccFixedMillimeters3 AxisScaled1000,int MinMilliDegrees,int MaxMilliDegrees);

public sealed record DccAutoOptimizeOutput(
    DccMeshData MeshWithAutoUv,
    DccVirtualGeometryOutput VirtualGeometry,
    DccDistanceFieldOutput DistanceField,
    IReadOnlyList<DccFixedBoxCollider> Colliders,
    IReadOnlyList<DccFixedHingeJoint> Joints);

public static class DccAutoOptimizePipeline {
    private const int MaxTrianglesPerCluster=128;

    public static DccAutoOptimizeOutput Run(DccSdfNode Sdf,Vector3 BoundsMin,Vector3 BoundsMax,int MeshResolution=16,int FieldResolution=12,IReadOnlyList<DccJointAxisHint>? JointHints=null){
        ArgumentNullException.ThrowIfNull(Sdf);
        var RawMesh=DccSdfMesher.ToMesh(Sdf,BoundsMin,BoundsMax,MeshResolution);
        var MeshWithUv=ApplyBoxProjectedAutoUv(RawMesh,BoundsMin,BoundsMax);
        var VirtualGeo=BuildVirtualGeometry(MeshWithUv);
        var Field=BuildDistanceField(Sdf,BoundsMin,BoundsMax,FieldResolution);
        var Colliders=BuildCompoundFixedColliders(Sdf,BoundsMin,BoundsMax,FieldResolution);
        var Joints=BuildFixedJoints(JointHints);
        return new DccAutoOptimizeOutput(MeshWithUv,VirtualGeo,Field,Colliders,Joints);
    }

    private static DccMeshData ApplyBoxProjectedAutoUv(DccMeshData Mesh,Vector3 BoundsMin,Vector3 BoundsMax){
        var Size=Vector3.Max(BoundsMax-BoundsMin,new Vector3(1e-4f));
        var Uvs=new Vector2[Mesh.Positions.Length];
        for(var Index=0;Index<Mesh.Positions.Length;Index++){
            var P=(Mesh.Positions[Index]-BoundsMin)/Size;
            var N=Mesh.Normals[Index];
            var Ax=MathF.Abs(N.X);
            var Ay=MathF.Abs(N.Y);
            var Az=MathF.Abs(N.Z);
            float LocalU;
            float LocalV;
            int Chart;
            if(Ax>=Ay&&Ax>=Az){
                LocalU=P.Z;
                LocalV=P.Y;
                if(N.X>=0f){
                    Chart=0;
                }else{
                    Chart=1;
                }
            }else{
                if(Ay>=Az){
                    LocalU=P.X;
                    LocalV=P.Z;
                    if(N.Y>=0f){
                        Chart=2;
                    }else{
                        Chart=3;
                    }
                }else{
                    LocalU=P.X;
                    LocalV=P.Y;
                    if(N.Z>=0f){
                        Chart=4;
                    }else{
                        Chart=5;
                    }
                }
            }
            var Col=Chart%3;
            var Row=Chart/3;
            var U=Math.Clamp((Col+Math.Clamp(LocalU,0f,1f))/3f,0f,1f);
            var V=Math.Clamp((Row+Math.Clamp(LocalV,0f,1f))/2f,0f,1f);
            Uvs[Index]=new Vector2(U,V);
        }
        return new DccMeshData{
            Positions=Mesh.Positions,
            Normals=Mesh.Normals,
            Uvs=Uvs,
            Indices=Mesh.Indices
        };
    }

    private static DccVirtualGeometryOutput BuildVirtualGeometry(DccMeshData Mesh){
        var TotalTriangles=Mesh.TriangleCount;
        var Clusters=new List<DccVirtualCluster>();
        var Proxy=new List<int>();
        var ClusterIndex=0;
        for(var Start=0;Start<TotalTriangles;Start+=MaxTrianglesPerCluster){
            var Count=Math.Min(MaxTrianglesPerCluster,TotalTriangles-Start);
            var Min=new Vector3(float.PositiveInfinity);
            var Max=new Vector3(float.NegativeInfinity);
            for(var Tri=0;Tri<Count;Tri++){
                var Base=(Start+Tri)*3;
                for(var Corner=0;Corner<3;Corner++){
                    var P=Mesh.Positions[Mesh.Indices[Base+Corner]];
                    Min=Vector3.Min(Min,P);
                    Max=Vector3.Max(Max,P);
                }
            }
            var Center=(Min+Max)*0.5f;
            var Radius=MathF.Max((Max-Center).Length(),1e-4f);
            Clusters.Add(new DccVirtualCluster(ClusterIndex,Start,Count,Center,Radius));
            var ProxyStep=Math.Max(1,Count/16);
            for(var Tri=0;Tri<Count;Tri+=ProxyStep){
                var Base=(Start+Tri)*3;
                Proxy.Add(Mesh.Indices[Base]);
                Proxy.Add(Mesh.Indices[Base+1]);
                Proxy.Add(Mesh.Indices[Base+2]);
            }
            ClusterIndex++;
        }
        return new DccVirtualGeometryOutput(Clusters,[..Proxy]);
    }

    private static DccDistanceFieldOutput BuildDistanceField(DccSdfNode Sdf,Vector3 BoundsMin,Vector3 BoundsMax,int Resolution){
        var Grid=Resolution+1;
        var Step=(BoundsMax-BoundsMin)/Resolution;
        var Distances=new float[Grid*Grid*Grid];
        for(var Z=0;Z<Grid;Z++){
            for(var Y=0;Y<Grid;Y++){
                for(var X=0;X<Grid;X++){
                    var Pos=BoundsMin+new Vector3(X*Step.X,Y*Step.Y,Z*Step.Z);
                    Distances[(Z*Grid+Y)*Grid+X]=Sdf.Sample(Pos);
                }
            }
        }
        return new DccDistanceFieldOutput(BoundsMin,BoundsMax,Resolution,Distances);
    }

    private static IReadOnlyList<DccFixedBoxCollider> BuildCompoundFixedColliders(DccSdfNode Sdf,Vector3 BoundsMin,Vector3 BoundsMax,int Resolution){
        var Step=(BoundsMax-BoundsMin)/Resolution;
        var Solid=new bool[Resolution,Resolution,Resolution];
        for(var Z=0;Z<Resolution;Z++){
            for(var Y=0;Y<Resolution;Y++){
                for(var X=0;X<Resolution;X++){
                    var Center=BoundsMin+new Vector3((X+0.5f)*Step.X,(Y+0.5f)*Step.Y,(Z+0.5f)*Step.Z);
                    if(Sdf.Sample(Center)<0f){
                        Solid[X,Y,Z]=true;
                    }
                }
            }
        }
        var Visited=new bool[Resolution,Resolution,Resolution];
        var Colliders=new List<DccFixedBoxCollider>();
        for(var Z=0;Z<Resolution;Z++){
            for(var Y=0;Y<Resolution;Y++){
                for(var X=0;X<Resolution;X++){
                    if(!Solid[X,Y,Z]||Visited[X,Y,Z]){
                        continue;
                    }
                    var XEnd=X;
                    while(XEnd+1<Resolution&&Solid[XEnd+1,Y,Z]&&!Visited[XEnd+1,Y,Z]){
                        XEnd++;
                    }
                    var YEnd=Y;
                    while(YEnd+1<Resolution&&CanExpandY(Solid,Visited,X,XEnd,YEnd+1,Z)){
                        YEnd++;
                    }
                    var ZEnd=Z;
                    while(ZEnd+1<Resolution&&CanExpandZ(Solid,Visited,X,XEnd,Y,YEnd,ZEnd+1)){
                        ZEnd++;
                    }
                    for(var Iz=Z;Iz<=ZEnd;Iz++){
                        for(var Iy=Y;Iy<=YEnd;Iy++){
                            for(var Ix=X;Ix<=XEnd;Ix++){
                                Visited[Ix,Iy,Iz]=true;
                            }
                        }
                    }
                    var BoxMin=BoundsMin+new Vector3(X*Step.X,Y*Step.Y,Z*Step.Z);
                    var BoxMax=BoundsMin+new Vector3((XEnd+1)*Step.X,(YEnd+1)*Step.Y,(ZEnd+1)*Step.Z);
                    Colliders.Add(new DccFixedBoxCollider(
                        DccFixedMillimeters3.FromMeters(BoxMin),
                        DccFixedMillimeters3.FromMeters(BoxMax)));
                }
            }
        }
        return Colliders;
    }

    private static bool CanExpandY(bool[,,] Solid,bool[,,] Visited,int XStart,int XEnd,int Y,int Z){
        for(var X=XStart;X<=XEnd;X++){
            if(!Solid[X,Y,Z]||Visited[X,Y,Z]){
                return false;
            }
        }
        return true;
    }

    private static bool CanExpandZ(bool[,,] Solid,bool[,,] Visited,int XStart,int XEnd,int YStart,int YEnd,int Z){
        for(var Y=YStart;Y<=YEnd;Y++){
            for(var X=XStart;X<=XEnd;X++){
                if(!Solid[X,Y,Z]||Visited[X,Y,Z]){
                    return false;
                }
            }
        }
        return true;
    }

    private static IReadOnlyList<DccFixedHingeJoint> BuildFixedJoints(IReadOnlyList<DccJointAxisHint>? Hints){
        if(Hints is null||Hints.Count==0){
            return [];
        }
        var Result=new List<DccFixedHingeJoint>(Hints.Count);
        foreach(var Hint in Hints){
            var Axis=Hint.AxisDirection;
            if(Axis.LengthSquared()<=1e-8f){
                Axis=Vector3.UnitY;
            }else{
                Axis=Vector3.Normalize(Axis);
            }
            Result.Add(new DccFixedHingeJoint(
                Hint.Name,
                DccFixedMillimeters3.FromMeters(Hint.LocalAnchorMeters),
                DccFixedMillimeters3.FromMeters(Axis),
                (int)Math.Round(Hint.MinDegrees*1000.0),
                (int)Math.Round(Hint.MaxDegrees*1000.0)));
        }
        return Result;
    }
}
