using System.Numerics;
using AIGameEngine.Runtime.Portable;
namespace AIGameEngine.Runtime.Android;
internal sealed record AndroidIndexedMesh(float[]Vertices,short[]?Indices16,int[]?Indices32,
    DirectionalShadowProjection.MeshBounds Bounds){
    internal static AndroidIndexedMesh Create(IReadOnlyList<Vector3>Positions,IReadOnlyList<Vector3>Normals,IReadOnlyList<uint>Indices){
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
        short[]?Indices16;
        if(Fits16){
            Indices16=new short[Indices.Count];
        }else{
            Indices16=null;
        }
        int[]?Indices32;
        if(Fits16){
            Indices32=null;
        }else{
            Indices32=new int[Indices.Count];
        }
        for(int I=0;I<Indices.Count;I++){
            int Index=checked((int)Indices[I]);
            var Point=Positions[Index];
            Minimum=Vector3.Min(Minimum,Point);
            Maximum=Vector3.Max(Maximum,Point);
            // Java の ShortBuffer に渡すため、符号付き配列に 16 ビットのパターンを保持する。
            if(Indices16!=null){Indices16[I]=unchecked((short)Index);}else{Indices32![I]=Index;}
        }
        DirectionalShadowProjection.MeshBounds Bounds;
        if(Indices.Count==0){
            Bounds=default;
        }else{
            Bounds=new DirectionalShadowProjection.MeshBounds((Minimum+Maximum)*.5f,(Maximum-Minimum)*.5f);
        }
        return new(Vertices,Indices16,Indices32,Bounds);
    }
}
