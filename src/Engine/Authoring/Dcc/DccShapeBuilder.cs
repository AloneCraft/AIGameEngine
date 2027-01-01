using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>管・箱・面をつないで、簡単な形を作る。三角形は、外側から見て反時計回り。</summary>
internal sealed class DccShapeBuilder{
    internal readonly List<Vector3> Points=[];
    internal readonly List<Vector2> Uvs=[];
    internal readonly List<int> Indices=[];
    /// <summary><see cref="Patch"/> で作った頂点ごとの、変えた形の場所。</summary>
    internal readonly List<Vector3[]> Moved=[];

    /// <summary>折れ線に沿った管。両端はふさぐ。<paramref name="Radius"/> は、縦の線なら横と奥行きの太さ。</summary>
    internal void Tube(Vector3[] Path,Func<float,Vector2> Radius,int Rings,int Sides){
        var First=this.Points.Count;
        var Across=MathF.Abs(Vector3.Normalize(Path[^1]-Path[0]).Z)>0.9f?Vector3.UnitX:Vector3.UnitZ;
        for(var Ring=0;Ring<=Rings;Ring++){
            var Along=Ring/(float)Rings;
            var Place=Along*(Path.Length-1);
            var Part=Math.Min((int)Place,Path.Length-2);
            var Center=Vector3.Lerp(Path[Part],Path[Part+1],Place-Part);
            var Line=Vector3.Normalize(Path[Part+1]-Path[Part]);
            var Wide=Vector3.Normalize(Vector3.Cross(Line,Across));
            var Deep=Vector3.Cross(Wide,Line);
            var Size=Radius(Along);
            for(var Side=0;Side<=Sides;Side++){
                var (Sin,Cos)=MathF.SinCos(Side*MathF.Tau/Sides);
                this.Points.Add(Center+Wide*Cos*Size.X+Deep*Sin*Size.Y);
                this.Uvs.Add(new(Side/(float)Sides,Along));
            }
        }
        for(var Ring=0;Ring<Rings;Ring++){
            for(var Side=0;Side<Sides;Side++){
                var A=First+Ring*(Sides+1)+Side;
                this.Quad(A,A+Sides+1,A+Sides+2,A+1);
            }
        }
        this.Cap(First,Sides,Path[0],Bottom:true);
        this.Cap(First+Rings*(Sides+1),Sides,Path[^1],Bottom:false);
    }

    private void Cap(int Ring,int Sides,Vector3 Center,bool Bottom){
        var Middle=this.Points.Count;
        this.Points.Add(Center);
        this.Uvs.Add(new(0.5f,0.5f));
        for(var Side=0;Side<Sides;Side++){
            if(Bottom){this.Indices.AddRange([Middle,Ring+Side,Ring+Side+1]);}else{this.Indices.AddRange([Middle,Ring+Side+1,Ring+Side]);}
        }
    }

    private void Quad(int A,int B,int C,int D)=>this.Indices.AddRange([A,B,C,A,C,D]);

    internal void Box(Vector3 Low,Vector3 High){
        foreach(var (Axis,Sign) in new[]{(0,1f),(0,-1f),(1,1f),(1,-1f),(2,1f),(2,-1f)}){
            var First=this.Points.Count;
            foreach(var (U,V) in new[]{(0f,0f),(1f,0f),(1f,1f),(0f,1f)}){
                var Value=Vector3.Zero;
                Value[Axis]=Sign>0f?High[Axis]:Low[Axis];
                var (Right,Up)=((Axis+1)%3,(Axis+2)%3);
                Value[Right]=float.Lerp(Low[Right],High[Right],U);
                Value[Up]=float.Lerp(Low[Up],High[Up],V);
                this.Points.Add(Value);
                this.Uvs.Add(new(U,V));
            }
            if(Sign>0f){this.Quad(First,First+1,First+2,First+3);}else{this.Quad(First,First+3,First+2,First+1);}
        }
    }

    /// <summary>縦横の割合から場所を決める、厚みのある面。<paramref name="Place"/> の 3 つ目は、内側なら真。同じ場所に重ねると、裏の暗い面が見えてしまう。</summary>
    internal void Sheet(Func<float,float,bool,Vector3> Place,int Columns,int Rows){
        for(var Side=0;Side<2;Side++){
            var First=this.Points.Count;
            for(var Row=0;Row<=Rows;Row++){
                for(var Column=0;Column<=Columns;Column++){
                    this.Points.Add(Place(Column/(float)Columns,Row/(float)Rows,Side==0));
                    this.Uvs.Add(new(Column/(float)Columns,Row/(float)Rows));
                }
            }
            for(var Row=0;Row<Rows;Row++){
                for(var Column=0;Column<Columns;Column++){
                    var A=First+Row*(Columns+1)+Column;
                    if(Side==0){this.Quad(A,A+1,A+Columns+2,A+Columns+1);}else{this.Quad(A,A+Columns+1,A+Columns+2,A+1);}
                }
            }
        }
    }

    /// <summary>円い一片。<paramref name="Place"/> は、円の中の場所（-1～1）と、変えた形の番号（元の形は -1）から場所を決める。</summary>
    internal void Patch(Func<float,float,int,Vector3> Place,int Ways){
        const int Rings=3,Sides=18;
        var First=this.Points.Count;
        for(var Ring=0;Ring<=Rings;Ring++){
            for(var Side=0;Side<Sides;Side++){
                var (Sin,Cos)=MathF.SinCos(Side*MathF.Tau/Sides);
                var (X,Y)=(Cos*Ring/Rings,Sin*Ring/Rings);
                this.Points.Add(Place(X,Y,-1));
                this.Uvs.Add(new(X*0.5f+0.5f,Y*0.5f+0.5f));
                this.Moved.Add([..Enumerable.Range(0,Ways).Select(Way=>Place(X,Y,Way))]);
            }
        }
        for(var Ring=0;Ring<Rings;Ring++){
            for(var Side=0;Side<Sides;Side++){
                var Next=(Side+1)%Sides;
                this.Quad(First+Ring*Sides+Side,First+(Ring+1)*Sides+Side,First+(Ring+1)*Sides+Next,First+Ring*Sides+Next);
            }
        }
    }

    /// <summary>エンジンの向き（前が +Z）で作った形を、GLB の向き（前が -Z）の部品にする。</summary>
    internal DccMeshPart ToGlbPart(string Name,Vector3 LinearColor,float Roughness){
        Vector3[] Places=[..this.Points.Select(static Value=>new Vector3(Value.X,Value.Y,-Value.Z))];
        var Corners=this.Indices.ToArray();
        for(var Corner=0;Corner<Corners.Length;Corner+=3){(Corners[Corner+1],Corners[Corner+2])=(Corners[Corner+2],Corners[Corner+1]);}
        return new(Name,new(){Positions=Places,Normals=DccCharacterModel.Smooth(Places,Corners),Uvs=[..this.Uvs],Indices=Corners},LinearColor,Roughness);
    }
}
