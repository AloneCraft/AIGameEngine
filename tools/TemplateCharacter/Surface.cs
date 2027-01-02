using System.Numerics;
namespace AIGameEngine.TemplateCharacter;

/// <summary>骨の重みを決めるための、骨に沿った棒。</summary>
internal readonly record struct BoneSpan(int Bone,Vector3 A,Vector3 B,float Radius);

internal sealed record Part(string Material,Shape Shape,Vector3 Minimum,Vector3 Maximum,float Cell,BoneSpan[] Bones,float Softness,Shape? Hidden=null);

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
}

/// <summary>距離の式を格子で調べ、表面を四角形の網にする（surface nets）。</summary>
internal static class Surface{
    public static Mesh Build(Part Part){
        var Margin=new Vector3(Part.Cell*2);
        var Origin=Part.Minimum-Margin;
        var Size=(Part.Maximum+Margin-Origin)/Part.Cell;
        int Nx=(int)Size.X+2,Ny=(int)Size.Y+2,Nz=(int)Size.Z+2;
        var Values=new float[Nx*Ny*Nz];
        Parallel.For(0,Nz,Z=>{
            for(var Y=0;Y<Ny;Y++){
                for(var X=0;X<Nx;X++){
                    Values[X+Nx*(Y+Ny*Z)]=Part.Shape(Origin+new Vector3(X,Y,Z)*Part.Cell);
                }
            }
        });
        var Mesh=new Mesh();
        var Owner=new int[Values.Length];
        Array.Fill(Owner,-1);
        for(var Z=0;Z<Nz-1;Z++){
            for(var Y=0;Y<Ny-1;Y++){
                for(var X=0;X<Nx-1;X++){
                    var Sum=Vector3.Zero;
                    var Count=0;
                    for(var Corner=0;Corner<8;Corner++){
                        for(var Axis=1;Axis<8;Axis<<=1){
                            if((Corner&Axis)!=0){
                                continue;
                            }
                            var From=new Vector3(Corner&1,Corner>>1&1,Corner>>2&1);
                            var To=From+new Vector3(Axis&1,Axis>>1&1,Axis>>2&1);
                            var A=Values[At(X,Y,Z,Corner)];
                            var B=Values[At(X,Y,Z,Corner|Axis)];
                            if(A<0==B<0){
                                continue;
                            }
                            Sum+=Vector3.Lerp(From,To,A/(A-B));
                            Count++;
                        }
                    }
                    if(Count==0){
                        continue;
                    }
                    Owner[At(X,Y,Z,0)]=Mesh.Vertices.Count;
                    Mesh.Vertices.Add(new(){Position=Origin+(new Vector3(X,Y,Z)+Sum/Count)*Part.Cell});
                }
            }
        }
        for(var Z=1;Z<Nz-1;Z++){
            for(var Y=1;Y<Ny-1;Y++){
                for(var X=1;X<Nx-1;X++){
                    var Inside=Values[At(X,Y,Z,0)]<0;
                    if(Inside!=Values[At(X,Y,Z,1)]<0){
                        Quad(Mesh,Inside,Owner[At(X,Y-1,Z-1,0)],Owner[At(X,Y,Z-1,0)],Owner[At(X,Y,Z,0)],Owner[At(X,Y-1,Z,0)]);
                    }
                    if(Inside!=Values[At(X,Y,Z,2)]<0){
                        Quad(Mesh,Inside,Owner[At(X-1,Y,Z-1,0)],Owner[At(X-1,Y,Z,0)],Owner[At(X,Y,Z,0)],Owner[At(X,Y,Z-1,0)]);
                    }
                    if(Inside!=Values[At(X,Y,Z,4)]<0){
                        Quad(Mesh,Inside,Owner[At(X-1,Y-1,Z,0)],Owner[At(X,Y-1,Z,0)],Owner[At(X,Y,Z,0)],Owner[At(X-1,Y,Z,0)]);
                    }
                }
            }
        }
        var Vertices=System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Mesh.Vertices);
        for(var Index=0;Index<Vertices.Length;Index++){
            Finish(ref Vertices[Index],Part);
        }
        if(Part.Hidden!=null){
            RemoveHidden(Mesh,Part.Hidden);
        }
        return Mesh;

        int At(int X,int Y,int Z,int Corner)=>X+(Corner&1)+Nx*(Y+(Corner>>1&1)+Ny*(Z+(Corner>>2&1)));
    }

    /// <summary>ほかの物の中に埋まる面を除く。頭の中に置いた一人称のカメラから、部品の裏側が見えないようにする。</summary>
    private static void RemoveHidden(Mesh Mesh,Shape Hidden){
        var Covered=Mesh.Vertices.ConvertAll(Vertex=>Hidden(Vertex.Position)<0);
        var Place=new int[Mesh.Vertices.Count];
        Array.Fill(Place,-1);
        var Vertices=new List<Vertex>();
        var Indices=new List<int>();
        for(var Index=0;Index<Mesh.Indices.Count;Index+=3){
            if(Covered[Mesh.Indices[Index]]&&Covered[Mesh.Indices[Index+1]]&&Covered[Mesh.Indices[Index+2]]){
                continue;
            }
            for(var Corner=0;Corner<3;Corner++){
                var Old=Mesh.Indices[Index+Corner];
                if(Place[Old]<0){
                    Place[Old]=Vertices.Count;
                    Vertices.Add(Mesh.Vertices[Old]);
                }
                Indices.Add(Place[Old]);
            }
        }
        Mesh.Vertices.Clear();
        Mesh.Vertices.AddRange(Vertices);
        Mesh.Indices.Clear();
        Mesh.Indices.AddRange(Indices);
    }

    private static void Quad(Mesh Mesh,bool Forward,int A,int B,int C,int D){
        if(Forward){
            Mesh.Indices.AddRange([A,B,C,A,C,D]);
        }else{
            Mesh.Indices.AddRange([A,C,B,A,D,C]);
        }
    }

    private static void Finish(ref Vertex Vertex,Part Part){
        // 格子の平均で少し内側に寄った点を、式の表面へ戻す。角では動きすぎないように幅を抑える。
        for(var Step=0;Step<3;Step++){
            var Move=Gradient(Part.Shape,Vertex.Position,Part.Cell*0.25f)*Part.Shape(Vertex.Position);
            if(Move.Length()>Part.Cell*0.4f){
                Move*=Part.Cell*0.4f/Move.Length();
            }
            Vertex.Position-=Move;
        }
        Vertex.Normal=Gradient(Part.Shape,Vertex.Position,Part.Cell*0.3f);
        Vertex.Uv=new(Vertex.Position.X+Vertex.Position.Z*0.5f,1-Vertex.Position.Y*0.5f);
        Skin(ref Vertex,Part);
    }

    private static Vector3 Gradient(Shape Shape,Vector3 Point,float Step){
        var Slope=new Vector3(
            Shape(Point+new Vector3(Step,0,0))-Shape(Point-new Vector3(Step,0,0)),
            Shape(Point+new Vector3(0,Step,0))-Shape(Point-new Vector3(0,Step,0)),
            Shape(Point+new Vector3(0,0,Step))-Shape(Point-new Vector3(0,0,Step)));
        if(Slope.LengthSquared()<1e-12f){
            return Vector3.UnitY;
        }
        return Vector3.Normalize(Slope);
    }

    private static void Skin(ref Vertex Vertex,Part Part){
        Span<float> Weight=stackalloc float[4];
        Span<int> Joint=stackalloc int[4];
        var Nearest=float.MaxValue;
        foreach(var Bone in Part.Bones){
            Nearest=MathF.Min(Nearest,Distance(Bone,Vertex.Position));
        }
        foreach(var Bone in Part.Bones){
            var Value=MathF.Exp((Nearest-Distance(Bone,Vertex.Position))/Part.Softness);
            var Same=-1;
            for(var Slot=0;Slot<4;Slot++){
                if(Weight[Slot]>0&&Joint[Slot]==Bone.Bone){
                    Same=Slot;
                }
            }
            if(Same>=0){
                Weight[Same]=MathF.Max(Weight[Same],Value);
                continue;
            }
            var Lowest=0;
            for(var Slot=1;Slot<4;Slot++){
                if(Weight[Slot]<Weight[Lowest]){
                    Lowest=Slot;
                }
            }
            if(Value>Weight[Lowest]){
                Weight[Lowest]=Value;
                Joint[Lowest]=Bone.Bone;
            }
        }
        var Total=Weight[0]+Weight[1]+Weight[2]+Weight[3];
        Vertex.Weights=new Vector4(Weight[0],Weight[1],Weight[2],Weight[3])/Total;
        (Vertex.Joint0,Vertex.Joint1,Vertex.Joint2,Vertex.Joint3)=(Joint[0],Joint[1],Joint[2],Joint[3]);
    }

    private static float Distance(BoneSpan Bone,Vector3 Point)=>Shapes.Cone(Bone.A,Bone.B,Bone.Radius,Bone.Radius)(Point);
}
