using System.Numerics;

namespace CSharpGameEngine.Rendering;

/// <summary>断面を押し出す途中の 1 か所。向きは進む方向。</summary>
public readonly record struct SweepFrame(Vector3 Position,Vector3 Direction);

/// <summary>断面を道に沿って押し出した形（道、柵、管など）を作る。</summary>
public static class SweptMesh {
    /// <summary><paramref name="Sides"/> が 0 なら四角、3 以上なら丸い断面。<paramref name="Closed"/> なら最後と最初をつなぐ。</summary>
    public static StageMeshCreateInfo Build(ReadOnlySpan<SweepFrame>Frames,bool Closed,float Width,float Height,int Sides){
        ArgumentOutOfRangeException.ThrowIfLessThan(Frames.Length,2);
        List<Vector3>Positions=[];
        List<Vector3>Normals=[];
        List<Vector2>Uvs=[];
        List<uint>Indices=[];
        // 断面の辺ごとに、両端の点と、そこでの外向き。
        var Edges=Section(Width/2f,Height/2f,Sides);
        var Rings=Closed?Frames.Length+1:Frames.Length;
        foreach(var (From,To,FromNormal,ToNormal) in Edges){
            var Start=(uint)Positions.Count;
            var Along=0f;
            for(var Ring=0;Ring<Rings;Ring++){
                var Frame=Frames[Ring%Frames.Length];
                if(Ring>0){ Along+=Vector3.Distance(Frame.Position,Frames[Ring-1].Position); }
                var (Right,Up)=Axes(Frame.Direction);
                Positions.Add(Frame.Position+Right*From.X+Up*From.Y);
                Positions.Add(Frame.Position+Right*To.X+Up*To.Y);
                Normals.Add(Right*FromNormal.X+Up*FromNormal.Y);
                Normals.Add(Right*ToNormal.X+Up*ToNormal.Y);
                Uvs.Add(new(0f,Along));
                Uvs.Add(new(1f,Along));
                if(Ring==0){ continue; }
                var Here=Start+(uint)Ring*2u;
                AddTriangle(Positions,Normals,Indices,Here-2u,Here-1u,Here);
                AddTriangle(Positions,Normals,Indices,Here-1u,Here+1u,Here);
            }
        }
        if(!Closed){
            AddCap(Frames[0],-1f);
            AddCap(Frames[^1],1f);
        }
        var Tangents=StageMeshGeometry.TangentsFor(Positions,Normals,Uvs,Indices);
        return new StageMeshCreateInfo { Positions=Positions,Normals=Normals,Tangents=Tangents,Uvs=Uvs,Indices=Indices };

        void AddCap(SweepFrame Frame,float Side){
            var (Right,Up)=Axes(Frame.Direction);
            var Start=(uint)Positions.Count;
            foreach(var Edge in Edges){
                Positions.Add(Frame.Position+Right*Edge.From.X+Up*Edge.From.Y);
                Normals.Add(Vector3.Normalize(Frame.Direction)*Side);
                Uvs.Add(Edge.From);
            }
            for(var Index=2u;Index<Edges.Count;Index++){ AddTriangle(Positions,Normals,Indices,Start,Start+Index-1u,Start+Index); }
        }
    }

    private static List<(Vector2 From,Vector2 To,Vector2 FromNormal,Vector2 ToNormal)> Section(float HalfWidth,float HalfHeight,int Sides){
        List<(Vector2,Vector2,Vector2,Vector2)>Result=[];
        if(Sides<3){
            Vector2[]Corners=[new(-HalfWidth,-HalfHeight),new(HalfWidth,-HalfHeight),new(HalfWidth,HalfHeight),new(-HalfWidth,HalfHeight)];
            Vector2[]Outward=[-Vector2.UnitY,Vector2.UnitX,Vector2.UnitY,-Vector2.UnitX];
            for(var Index=0;Index<4;Index++){ Result.Add((Corners[Index],Corners[(Index+1)%4],Outward[Index],Outward[Index])); }
            return Result;
        }
        for(var Index=0;Index<Sides;Index++){
            var First=Vector2.Create(MathF.Cos(MathF.Tau*Index/Sides),MathF.Sin(MathF.Tau*Index/Sides));
            var Second=Vector2.Create(MathF.Cos(MathF.Tau*(Index+1)/Sides),MathF.Sin(MathF.Tau*(Index+1)/Sides));
            Result.Add((First*new Vector2(HalfWidth,HalfHeight),Second*new Vector2(HalfWidth,HalfHeight),First,Second));
        }
        return Result;
    }

    /// <summary>進む方向から見た右と上。真上や真下へ進む所では、+F を上の代わりにする。</summary>
    private static (Vector3 Right,Vector3 Up)Axes(Vector3 Direction){
        var Forward=Vector3.Normalize(Direction);
        var Right=Vector3.Cross(Vector3.UnitY,Forward);
        if(Right.LengthSquared()<1e-8f){ Right=Vector3.UnitX; }
        Right=Vector3.Normalize(Right);
        return (Right,Vector3.Normalize(Vector3.Cross(Forward,Right)));
    }

    /// <summary>法線の向きが表になる並びで三角形を足す。</summary>
    private static void AddTriangle(List<Vector3>Positions,List<Vector3>Normals,List<uint>Indices,uint A,uint B,uint C){
        var Face=Vector3.Cross(Positions[(int)B]-Positions[(int)A],Positions[(int)C]-Positions[(int)A]);
        if(Vector3.Dot(Face,Normals[(int)A]+Normals[(int)B]+Normals[(int)C])>0f){ (B,C)=(C,B); }
        Indices.Add(A);
        Indices.Add(B);
        Indices.Add(C);
    }
}
