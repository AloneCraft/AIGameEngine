using System.Numerics;
namespace AIGameEngine.TemplateCharacter;

internal struct Vertex{
    public Vector3 Position;
    public Vector3 Normal;
    public Vector2 Uv;
    public Vector4 Weights;
    public int Joint0;
    public int Joint1;
    public int Joint2;
    public int Joint3;
}

/// <summary>三角形の網。</summary>
internal sealed class Mesh{
    public List<Vertex> Vertices{get;}=[];
    public List<int> Indices{get;}=[];

    public void Add(Mesh Other){
        var Offset=this.Vertices.Count;
        this.Vertices.AddRange(Other.Vertices);
        foreach(var Index in Other.Indices){
            this.Indices.Add(Index+Offset);
        }
    }

    /// <summary>3点とも式の内側にある面と、使わなくなった点を除いた網。</summary>
    public Mesh Without(Shape Hidden){
        var Covered=this.Vertices.ConvertAll(Vertex=>Hidden(Vertex.Position)<0);
        var Place=new int[this.Vertices.Count];
        Array.Fill(Place,-1);
        var Result=new Mesh();
        for(var Index=0;Index<this.Indices.Count;Index+=3){
            var Triangle=this.Indices.GetRange(Index,3);
            if(Triangle.TrueForAll(Old=>Covered[Old])){
                continue;
            }
            foreach(var Old in Triangle){
                if(Place[Old]<0){
                    Place[Old]=Result.Vertices.Count;
                    Result.Vertices.Add(this.Vertices[Old]);
                }
                Result.Indices.Add(Place[Old]);
            }
        }
        return Result;
    }
}
