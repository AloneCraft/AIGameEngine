using System.Numerics;
using System.Security.Cryptography;
using AIGameEngine.Contracts;

namespace AIGameEngine.Authoring.Dcc;

public abstract class DccSdfNode{
    public abstract float Sample(Vector3 Point);

    public static DccSdfNode Sphere(Vector3 Center,float Radius)=>new SphereSdf(Center,Radius);
    public static DccSdfNode Box(Vector3 Center,Vector3 HalfExtents)=>new BoxSdf(Center,HalfExtents);
    public static DccSdfNode Capsule(Vector3 Start,Vector3 End,float Radius)=>new CapsuleSdf(Start,End,Radius);
    public static DccSdfNode Union(DccSdfNode Left,DccSdfNode Right)=>new UnionSdf(Left,Right);
    public static DccSdfNode Subtract(DccSdfNode Base,DccSdfNode Cutter)=>new SubtractSdf(Base,Cutter);
    public static DccSdfNode SmoothUnion(DccSdfNode Left,DccSdfNode Right,float BlendRadius)=>new SmoothUnionSdf(Left,Right,BlendRadius);

    public Vector3 SampleNormal(Vector3 Point,float Epsilon=0.001f){
        var Dx=this.Sample(Point+new Vector3(Epsilon,0f,0f))-this.Sample(Point-new Vector3(Epsilon,0f,0f));
        var Dy=this.Sample(Point+new Vector3(0f,Epsilon,0f))-this.Sample(Point-new Vector3(0f,Epsilon,0f));
        var Dz=this.Sample(Point+new Vector3(0f,0f,Epsilon))-this.Sample(Point-new Vector3(0f,0f,Epsilon));
        var Grad=new Vector3(Dx,Dy,Dz);
        var Len=Grad.Length();
        if(Len<=1e-8f){
            return Vector3.UnitY;
        }
        return Grad/Len;
    }

    private sealed class SphereSdf(Vector3 Center,float Radius):DccSdfNode{
        public override float Sample(Vector3 Point)=>Vector3.Distance(Point,Center)-Radius;
    }

    private sealed class BoxSdf(Vector3 Center,Vector3 HalfExtents):DccSdfNode{
        public override float Sample(Vector3 Point){
            var Q=Vector3.Abs(Point-Center)-HalfExtents;
            var Outside=Vector3.Max(Q,Vector3.Zero).Length();
            var Inside=MathF.Min(MathF.Max(Q.X,MathF.Max(Q.Y,Q.Z)),0f);
            return Outside+Inside;
        }
    }

    private sealed class CapsuleSdf(Vector3 Start,Vector3 End,float Radius):DccSdfNode{
        public override float Sample(Vector3 Point){
            var Pa=Point-Start;
            var Ba=End-Start;
            var Denom=Vector3.Dot(Ba,Ba);
            var H=0f;
            if(Denom>1e-8f){
                H=Math.Clamp(Vector3.Dot(Pa,Ba)/Denom,0f,1f);
            }
            return (Pa-Ba*H).Length()-Radius;
        }
    }

    private sealed class UnionSdf(DccSdfNode Left,DccSdfNode Right):DccSdfNode{
        public override float Sample(Vector3 Point)=>MathF.Min(Left.Sample(Point),Right.Sample(Point));
    }

    private sealed class SubtractSdf(DccSdfNode Base,DccSdfNode Cutter):DccSdfNode{
        public override float Sample(Vector3 Point)=>MathF.Max(Base.Sample(Point),-Cutter.Sample(Point));
    }

    private sealed class SmoothUnionSdf(DccSdfNode Left,DccSdfNode Right,float BlendRadius):DccSdfNode{
        public override float Sample(Vector3 Point){
            var A=Left.Sample(Point);
            var B=Right.Sample(Point);
            if(BlendRadius<=1e-6f){
                return MathF.Min(A,B);
            }
            var H=Math.Clamp(0.5f+0.5f*(B-A)/BlendRadius,0f,1f);
            return B+(A-B)*H-BlendRadius*H*(1f-H);
        }
    }
}

public sealed record DccMeshValidation(bool IsClosedManifold,int OpenEdgeCount,int NonManifoldEdgeCount,double SignedVolume);

/// <summary>1 つの色で塗る形。<see cref="LinearColor"/> は線形の色。</summary>
public sealed record DccMeshPart(string Name,DccMeshData Mesh,Vector3 LinearColor,float Roughness=0.9f);

public sealed class DccMeshData{
    public required Vector3[] Positions{get;init;}
    public required Vector3[] Normals{get;init;}
    public required Vector2[] Uvs{get;init;}
    public required int[] Indices{get;init;}

    public int TriangleCount=>this.Indices.Length/3;

    /// <summary>指定した三角形と、それが使う頂点だけの形。</summary>
    public DccMeshData Subset(IReadOnlyList<int> Chosen){
        var Slots=new Dictionary<int,int>();
        var Sources=new List<int>();
        var Kept=new int[Chosen.Count];
        for(var I=0;I<Chosen.Count;I++){
            if(!Slots.TryGetValue(Chosen[I],out var Slot)){
                Slot=Sources.Count;
                Slots.Add(Chosen[I],Slot);
                Sources.Add(Chosen[I]);
            }
            Kept[I]=Slot;
        }
        return new DccMeshData{
            Positions=[..Sources.Select(Source=>this.Positions[Source])],
            Normals=[..Sources.Select(Source=>this.Normals[Source])],
            Uvs=[..Sources.Select(Source=>this.Uvs[Source])],
            Indices=Kept
        };
    }

    public DccMeshValidation ValidateManifold(){
        var EdgeCounts=new Dictionary<(int A,int B),int>();
        var SignedVolume6=0.0;
        for(var Index=0;Index<this.Indices.Length;Index+=3){
            var I0=this.Indices[Index];
            var I1=this.Indices[Index+1];
            var I2=this.Indices[Index+2];
            CountEdge(EdgeCounts,I0,I1);
            CountEdge(EdgeCounts,I1,I2);
            CountEdge(EdgeCounts,I2,I0);
            var P0=this.Positions[I0];
            var P1=this.Positions[I1];
            var P2=this.Positions[I2];
            var CrossX=(double)P1.Y*P2.Z-(double)P1.Z*P2.Y;
            var CrossY=(double)P1.Z*P2.X-(double)P1.X*P2.Z;
            var CrossZ=(double)P1.X*P2.Y-(double)P1.Y*P2.X;
            SignedVolume6+=(double)P0.X*CrossX+(double)P0.Y*CrossY+(double)P0.Z*CrossZ;
        }
        var OpenEdges=0;
        var NonManifoldEdges=0;
        foreach(var Count in EdgeCounts.Values){
            if(Count==1){
                OpenEdges++;
            }else{
                if(Count>2){
                    NonManifoldEdges++;
                }
            }
        }
        var Volume=SignedVolume6/6.0;
        var IsClosed=this.TriangleCount>0&&OpenEdges==0&&NonManifoldEdges==0&&Volume>0.0;
        return new DccMeshValidation(IsClosed,OpenEdges,NonManifoldEdges,Volume);
    }

    public string ComputeDeterministicHash(){
        using var Stream=new MemoryStream();
        using(var Writer=new BinaryWriter(Stream)){
            Writer.Write(this.Positions.Length);
            foreach(var P in this.Positions){
                Writer.Write(BitConverter.SingleToInt32Bits(NormalizeZero(P.X)));
                Writer.Write(BitConverter.SingleToInt32Bits(NormalizeZero(P.Y)));
                Writer.Write(BitConverter.SingleToInt32Bits(NormalizeZero(P.Z)));
            }
            Writer.Write(this.Indices.Length);
            foreach(var Index in this.Indices){
                Writer.Write(Index);
            }
        }
        return Convert.ToHexStringLower(SHA256.HashData(Stream.ToArray()));
    }

    private static float NormalizeZero(float Value){
        if(Value==0f){
            return 0f;
        }
        return Value;
    }

    private static void CountEdge(Dictionary<(int A,int B),int> Counts,int U,int V){
        (int A,int B) Key;
        if(U<V){
            Key=(U,V);
        }else{
            Key=(V,U);
        }
        Counts[Key]=Counts.GetValueOrDefault(Key,0)+1;
    }
}

public static class DccSdfMesher{
    private static readonly int[][] CubeEdges=[
        [0,1],[2,3],[4,5],[6,7],
        [0,2],[1,3],[4,6],[5,7],
        [0,4],[1,5],[2,6],[3,7]
    ];

    public static DccMeshData ToMesh(DccSdfNode Root,Vector3 BoundsMin,Vector3 BoundsMax,int Resolution=16){
        ArgumentNullException.ThrowIfNull(Root);
        if(Resolution<4){
            throw new ArgumentOutOfRangeException(nameof(Resolution));
        }
        var Grid=Resolution+1;
        var Size=BoundsMax-BoundsMin;
        var Step=Size/Resolution;
        var Samples=new float[Grid*Grid*Grid];
        int GridIndex(int X,int Y,int Z)=>(Z*Grid+Y)*Grid+X;
        for(var Z=0;Z<Grid;Z++){
            for(var Y=0;Y<Grid;Y++){
                for(var X=0;X<Grid;X++){
                    var Pos=BoundsMin+new Vector3(X*Step.X,Y*Step.Y,Z*Step.Z);
                    Samples[GridIndex(X,Y,Z)]=Root.Sample(Pos);
                }
            }
        }
        var CellVertex=new int[Resolution*Resolution*Resolution];
        Array.Fill(CellVertex,-1);
        int CellIndex(int X,int Y,int Z)=>(Z*Resolution+Y)*Resolution+X;
        var Positions=new List<Vector3>();
        var Normals=new List<Vector3>();
        var Uvs=new List<Vector2>();
        var CornerValues=new float[8];
        var CornerPos=new Vector3[8];
        for(var Z=0;Z<Resolution;Z++){
            for(var Y=0;Y<Resolution;Y++){
                for(var X=0;X<Resolution;X++){
                    var Mask=0;
                    for(var Corner=0;Corner<8;Corner++){
                        var Cx=X+(Corner&1);
                        var Cy=Y+((Corner>>1)&1);
                        var Cz=Z+((Corner>>2)&1);
                        var Val=Samples[GridIndex(Cx,Cy,Cz)];
                        CornerValues[Corner]=Val;
                        CornerPos[Corner]=BoundsMin+new Vector3(Cx*Step.X,Cy*Step.Y,Cz*Step.Z);
                        if(Val<0f){
                            Mask|=1<<Corner;
                        }
                    }
                    if(Mask==0||Mask==255){
                        continue;
                    }
                    var Sum=Vector3.Zero;
                    var Crossings=0;
                    foreach(var Edge in CubeEdges){
                        var A=Edge[0];
                        var B=Edge[1];
                        var Va=CornerValues[A];
                        var Vb=CornerValues[B];
                        if((Va<0f)==(Vb<0f)){
                            continue;
                        }
                        var Denom=Va-Vb;
                        var T=0.5f;
                        if(MathF.Abs(Denom)>1e-8f){
                            T=Math.Clamp(Va/Denom,0f,1f);
                        }
                        Sum+=Vector3.Lerp(CornerPos[A],CornerPos[B],T);
                        Crossings++;
                    }
                    var Pos=Sum/Crossings;
                    var Normal=Root.SampleNormal(Pos);
                    CellVertex[CellIndex(X,Y,Z)]=Positions.Count;
                    Positions.Add(Pos);
                    Normals.Add(Normal);
                    //画像の行は上から下へ進むので、形の上を 0 にする。逆にすると、画像が上下さかさまに貼られる
                    Uvs.Add(new Vector2((Pos.X-BoundsMin.X)/Size.X,(BoundsMin.Y+Size.Y-Pos.Y)/Size.Y));
                }
            }
        }
        var Indices=new List<int>();
        void EmitQuad(int A,int B,int C,int D,bool Flip){
            if(A<0||B<0||C<0||D<0){
                return;
            }
            if(!Flip){
                Indices.Add(A);Indices.Add(B);Indices.Add(C);
                Indices.Add(A);Indices.Add(C);Indices.Add(D);
            }else{
                Indices.Add(A);Indices.Add(C);Indices.Add(B);
                Indices.Add(A);Indices.Add(D);Indices.Add(C);
            }
        }
        //X-aligned interior edges: (x,y,z)->(x+1,y,z)
        for(var Z=1;Z<Resolution;Z++){
            for(var Y=1;Y<Resolution;Y++){
                for(var X=0;X<Resolution;X++){
                    var V0=Samples[GridIndex(X,Y,Z)]<0f;
                    var V1=Samples[GridIndex(X+1,Y,Z)]<0f;
                    if(V0==V1){
                        continue;
                    }
                    EmitQuad(
                        CellVertex[CellIndex(X,Y-1,Z-1)],
                        CellVertex[CellIndex(X,Y,Z-1)],
                        CellVertex[CellIndex(X,Y,Z)],
                        CellVertex[CellIndex(X,Y-1,Z)],
                        Flip:!V0);
                }
            }
        }
        //Y-aligned interior edges: (x,y,z)->(x,y+1,z)
        for(var Z=1;Z<Resolution;Z++){
            for(var Y=0;Y<Resolution;Y++){
                for(var X=1;X<Resolution;X++){
                    var V0=Samples[GridIndex(X,Y,Z)]<0f;
                    var V1=Samples[GridIndex(X,Y+1,Z)]<0f;
                    if(V0==V1){
                        continue;
                    }
                    EmitQuad(
                        CellVertex[CellIndex(X-1,Y,Z-1)],
                        CellVertex[CellIndex(X-1,Y,Z)],
                        CellVertex[CellIndex(X,Y,Z)],
                        CellVertex[CellIndex(X,Y,Z-1)],
                        Flip:!V0);
                }
            }
        }
        //Z-aligned interior edges: (x,y,z)->(x,y,z+1)
        for(var Z=0;Z<Resolution;Z++){
            for(var Y=1;Y<Resolution;Y++){
                for(var X=1;X<Resolution;X++){
                    var V0=Samples[GridIndex(X,Y,Z)]<0f;
                    var V1=Samples[GridIndex(X,Y,Z+1)]<0f;
                    if(V0==V1){
                        continue;
                    }
                    EmitQuad(
                        CellVertex[CellIndex(X-1,Y-1,Z)],
                        CellVertex[CellIndex(X,Y-1,Z)],
                        CellVertex[CellIndex(X,Y,Z)],
                        CellVertex[CellIndex(X-1,Y,Z)],
                        Flip:!V0);
                }
            }
        }
        return new DccMeshData{
            Positions=[..Positions],
            Normals=[..Normals],
            Uvs=[..Uvs],
            Indices=[..Indices]
        };
    }
}

public static class DccCurveTube{
    public static DccMeshData Sweep(IReadOnlyList<Vector3> ControlPoints,float Radius,int RadialSegments=8){
        ArgumentNullException.ThrowIfNull(ControlPoints);
        if(ControlPoints.Count<2){
            throw new ArgumentException("At least 2 control points are required.",nameof(ControlPoints));
        }
        if(Radius<=0f||RadialSegments<3){
            throw new ArgumentOutOfRangeException(nameof(Radius));
        }
        ControlPoints=WithoutRepeats(ControlPoints,Radius*0.05f);
        if(ControlPoints.Count<2){
            throw new InvalidOperationException(UiText.T("カーブの点がすべて同じ場所にあります。離れた点を 2 つ以上置いてください。","All curve points are at the same place. Place at least two separate points.","Todos los puntos de la curva están en el mismo lugar. Coloca al menos dos puntos separados.","曲线的点全部位于同一位置。请放置至少 2 个分开的点。","커브의 점이 모두 같은 위치에 있습니다. 떨어진 점을 2개 이상 놓으세요."));
        }
        var Positions=new List<Vector3>();
        var Normals=new List<Vector3>();
        var Uvs=new List<Vector2>();
        var Indices=new List<int>();
        var Tangents=new Vector3[ControlPoints.Count];
        for(var Index=0;Index<ControlPoints.Count;Index++){
            Vector3 Tangent;
            if(Index==0){
                Tangent=Vector3.Normalize(ControlPoints[1]-ControlPoints[0]);
            }else{
                if(Index==ControlPoints.Count-1){
                    Tangent=Vector3.Normalize(ControlPoints[Index]-ControlPoints[Index-1]);
                }else{
                    var Across=ControlPoints[Index+1]-ControlPoints[Index-1];
                    if(Across.LengthSquared()<=1e-8f){
                        //来た道をそのまま戻る所は、来た向きを使う
                        Across=ControlPoints[Index]-ControlPoints[Index-1];
                    }
                    Tangent=Vector3.Normalize(Across);
                }
            }
            Tangents[Index]=Tangent;
        }
        var RefUp=Vector3.UnitY;
        if(MathF.Abs(Vector3.Dot(Tangents[0],RefUp))>0.9f){
            RefUp=Vector3.UnitX;
        }
        var NormalAxis=Vector3.Normalize(Vector3.Cross(RefUp,Tangents[0]));
        for(var Ring=0;Ring<ControlPoints.Count;Ring++){
            var T=Tangents[Ring];
            var Projected=NormalAxis-T*Vector3.Dot(NormalAxis,T);
            if(Projected.LengthSquared()>1e-6f){
                NormalAxis=Vector3.Normalize(Projected);
            }
            var Binormal=Vector3.Normalize(Vector3.Cross(T,NormalAxis));
            var V=(float)Ring/(ControlPoints.Count-1);
            for(var Seg=0;Seg<RadialSegments;Seg++){
                var Angle=2f*MathF.PI*Seg/RadialSegments;
                var Dir=NormalAxis*MathF.Cos(Angle)+Binormal*MathF.Sin(Angle);
                Positions.Add(ControlPoints[Ring]+Dir*Radius);
                Normals.Add(Dir);
                Uvs.Add(new Vector2((float)Seg/RadialSegments,V));
            }
        }
        for(var Ring=0;Ring<ControlPoints.Count-1;Ring++){
            var BaseA=Ring*RadialSegments;
            var BaseB=(Ring+1)*RadialSegments;
            for(var Seg=0;Seg<RadialSegments;Seg++){
                var Next=(Seg+1)%RadialSegments;
                var A0=BaseA+Seg;
                var A1=BaseA+Next;
                var B0=BaseB+Seg;
                var B1=BaseB+Next;
                Indices.Add(A0);Indices.Add(B1);Indices.Add(B0);
                Indices.Add(A0);Indices.Add(A1);Indices.Add(B1);
            }
        }
        //Start cap
        var StartCenter=Positions.Count;
        Positions.Add(ControlPoints[0]);
        Normals.Add(-Tangents[0]);
        Uvs.Add(new Vector2(0.5f,0f));
        for(var Seg=0;Seg<RadialSegments;Seg++){
            var Next=(Seg+1)%RadialSegments;
            Indices.Add(StartCenter);Indices.Add(Next);Indices.Add(Seg);
        }
        //End cap
        var EndCenter=Positions.Count;
        var LastRing=(ControlPoints.Count-1)*RadialSegments;
        Positions.Add(ControlPoints[^1]);
        Normals.Add(Tangents[^1]);
        Uvs.Add(new Vector2(0.5f,1f));
        for(var Seg=0;Seg<RadialSegments;Seg++){
            var Next=(Seg+1)%RadialSegments;
            Indices.Add(EndCenter);Indices.Add(LastRing+Seg);Indices.Add(LastRing+Next);
        }
        return new DccMeshData{
            Positions=[..Positions],
            Normals=[..Normals],
            Uvs=[..Uvs],
            Indices=[..Indices]
        };
    }

    /// <summary>続けて同じ場所にある点は、向きを決められないので 1 つにまとめる。</summary>
    private static List<Vector3> WithoutRepeats(IReadOnlyList<Vector3> Points,float Nearest){
        var Kept=new List<Vector3>(Points.Count);
        foreach(var Point in Points){
            if(Kept.Count==0||Vector3.Distance(Kept[^1],Point)>Nearest){Kept.Add(Point);}
        }
        return Kept;
    }
}
