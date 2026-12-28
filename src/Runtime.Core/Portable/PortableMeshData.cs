using System.Numerics;

namespace CSharpGameEngine.Runtime.Windows;

/// <summary>ポータブル描画バックエンド（Android / Browser）共通のメッシュ形状データ。</summary>
public sealed record PortableMeshData(float[]Vertices,short[]?Indices16,int[]?Indices32,
    DirectionalShadowProjection.MeshBounds Bounds) {
    private float[]?FlatCache;

    public static PortableMeshData Create(IReadOnlyList<Vector3>Positions,IReadOnlyList<Vector3>Normals,IReadOnlyList<uint>Indices){
        var Vertices=new float[checked(Positions.Count*6)];
        for(int I=0;I<Positions.Count;I++){
            var Position=Positions[I];
            var Normal=Normals[I];
            int Offset=I*6;
            Vertices[Offset]=Position.X;Vertices[Offset+1]=Position.Y;Vertices[Offset+2]=Position.Z;
            Vertices[Offset+3]=Normal.X;Vertices[Offset+4]=Normal.Y;Vertices[Offset+5]=Normal.Z;
        }

        var Minimum=new Vector3(float.PositiveInfinity);
        var Maximum=new Vector3(float.NegativeInfinity);
        bool Fits16=Positions.Count<=ushort.MaxValue+1;
        var Indices16=Fits16?new short[Indices.Count]:null;
        var Indices32=Fits16?null:new int[Indices.Count];
        for(int I=0;I<Indices.Count;I++){
            int Index=checked((int)Indices[I]);
            var Point=Positions[Index];
            Minimum=Vector3.Min(Minimum,Point);
            Maximum=Vector3.Max(Maximum,Point);
            if(Indices16!=null){ Indices16[I]=unchecked((short)Index); }
            else { Indices32![I]=Index; }
        }
        var Bounds=Indices.Count==0?default:new DirectionalShadowProjection.MeshBounds((Minimum+Maximum)*.5f,(Maximum-Minimum)*.5f);
        return new(Vertices,Indices16,Indices32,Bounds);
    }

    /// <summary>非インデックス配列（WebGPU 等の展開頂点バッファ）向けのフラット配列を返す。</summary>
    public float[]ToFlatVertices(){
        if(this.FlatCache is { } Cached){ return Cached; }
        var Count=this.Indices16?.Length??this.Indices32?.Length??0;
        var Flat=new float[checked(Count*6)];
        var Source=this.Vertices;
        var OutOffset=0;
        if(this.Indices16 is { } Small){
            for(var I=0;I<Small.Length;I++){
                var SrcOffset=(ushort)Small[I]*6;
                Source.AsSpan(SrcOffset,6).CopyTo(Flat.AsSpan(OutOffset,6));
                OutOffset+=6;
            }
        }else if(this.Indices32 is { } Large){
            for(var I=0;I<Large.Length;I++){
                var SrcOffset=Large[I]*6;
                Source.AsSpan(SrcOffset,6).CopyTo(Flat.AsSpan(OutOffset,6));
                OutOffset+=6;
            }
        }
        this.FlatCache=Flat;
        return Flat;
    }
}
