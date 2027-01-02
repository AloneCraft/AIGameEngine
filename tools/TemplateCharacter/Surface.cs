using System.Numerics;
using System.Runtime.InteropServices;
namespace AIGameEngine.TemplateCharacter;

/// <summary>人形の部品1つ。式を調べる範囲と格子の細かさ、付ける骨を持つ。</summary>
/// <param name="Softness">骨の境目のなじませ方。大きいほど広くなじむ。</param>
/// <param name="Hidden">この式の内側に埋まる面を除く。頭の中に置く一人称のカメラから、部品の裏側が見えないようにする。</param>
internal sealed record Part(string Material,Shape Shape,Vector3 Minimum,Vector3 Maximum,float Cell,BoneSpan[] Bones,float Softness,Shape? Hidden=null);

/// <summary>距離の式を格子で調べ、表面を四角形の網にする（surface nets）。</summary>
internal sealed class Surface{
    private readonly Part part;
    private readonly Vector3 origin;
    private readonly int countX;
    private readonly int countY;
    private readonly int countZ;
    /// <summary>X・Y・Z の向きに1つ進むと、格子の番号がいくつ増えるか。</summary>
    private readonly int[] strides;
    private readonly float[] values;
    /// <summary>格子のます目ごとの、点の番号。表面が通らないます目は -1。</summary>
    private readonly int[] owner;
    private readonly Mesh mesh=new();

    private Surface(Part Part){
        this.part=Part;
        var Margin=new Vector3(Part.Cell*2);
        this.origin=Part.Minimum-Margin;
        var Size=(Part.Maximum+Margin-this.origin)/Part.Cell;
        (this.countX,this.countY,this.countZ)=((int)Size.X+2,(int)Size.Y+2,(int)Size.Z+2);
        this.strides=[1,this.countX,this.countX*this.countY];
        this.values=new float[this.countX*this.countY*this.countZ];
        this.owner=new int[this.values.Length];
        Array.Fill(this.owner,-1);
    }

    public static Mesh Build(Part Part){
        var Surface=new Surface(Part);
        Surface.Sample();
        Surface.PlacePoints();
        Surface.ConnectPoints();
        foreach(ref var Vertex in CollectionsMarshal.AsSpan(Surface.mesh.Vertices)){
            Finish(ref Vertex,Part);
        }
        return Part.Hidden==null?Surface.mesh:Surface.mesh.Without(Part.Hidden);
    }

    private int At(int X,int Y,int Z)=>X+this.countX*(Y+this.countY*Z);

    private void Sample()=>Parallel.For(0,this.countZ,Z=>{
        for(var Y=0;Y<this.countY;Y++){
            for(var X=0;X<this.countX;X++){
                this.values[this.At(X,Y,Z)]=this.part.Shape(this.origin+new Vector3(X,Y,Z)*this.part.Cell);
            }
        }
    });

    /// <summary>表面が通るます目ごとに、辺と表面の交わりの平均へ点を置く。</summary>
    private void PlacePoints(){
        for(var Z=0;Z<this.countZ-1;Z++){
            for(var Y=0;Y<this.countY-1;Y++){
                for(var X=0;X<this.countX-1;X++){
                    var Here=this.At(X,Y,Z);
                    if(this.Crossing(Here) is {} Crossing){
                        this.owner[Here]=this.mesh.Vertices.Count;
                        this.mesh.Vertices.Add(new(){Position=this.origin+(new Vector3(X,Y,Z)+Crossing)*this.part.Cell});
                    }
                }
            }
        }
    }

    /// <summary>ます目の12本の辺と表面の交わりの平均。角の番号は、X・Y・Z の順に1ビットずつ使う。</summary>
    private Vector3? Crossing(int Here){
        var Sum=Vector3.Zero;
        var Count=0;
        for(var Corner=0;Corner<8;Corner++){
            var From=new Vector3(Corner&1,Corner>>1&1,Corner>>2&1);
            var Start=Here+(Corner&1)*this.strides[0]+(Corner>>1&1)*this.strides[1]+(Corner>>2&1)*this.strides[2];
            for(var Axis=0;Axis<3;Axis++){
                if((Corner>>Axis&1)!=0){
                    continue;
                }
                var A=this.values[Start];
                var B=this.values[Start+this.strides[Axis]];
                if(A<0==B<0){
                    continue;
                }
                var To=From;
                To[Axis]=1;
                Sum+=Vector3.Lerp(From,To,A/(A-B));
                Count++;
            }
        }
        return Count==0?null:Sum/Count;
    }

    /// <summary>表面をまたぐ辺ごとに、その辺を囲む4つのます目の点を四角形でつなぐ。</summary>
    private void ConnectPoints(){
        for(var Z=1;Z<this.countZ-1;Z++){
            for(var Y=1;Y<this.countY-1;Y++){
                for(var X=1;X<this.countX-1;X++){
                    var Here=this.At(X,Y,Z);
                    var Inside=this.values[Here]<0;
                    for(var Axis=0;Axis<3;Axis++){
                        if(Inside==this.values[Here+this.strides[Axis]]<0){
                            continue;
                        }
                        var U=this.strides[(Axis+1)%3];
                        var V=this.strides[(Axis+2)%3];
                        this.AddQuad(Inside,this.owner[Here-U-V],this.owner[Here-V],this.owner[Here],this.owner[Here-U]);
                    }
                }
            }
        }
    }

    private void AddQuad(bool Forward,int A,int B,int C,int D){
        if(Forward){
            this.mesh.Indices.AddRange([A,B,C,A,C,D]);
        }else{
            this.mesh.Indices.AddRange([A,C,B,A,D,C]);
        }
    }

    private static void Finish(ref Vertex Vertex,Part Part){
        // 格子の平均で少し内側に寄った点を、式の表面へ戻す。角では動きすぎないように幅を抑える。
        for(var Step=0;Step<3;Step++){
            var Move=Slope(Part.Shape,Vertex.Position,Part.Cell*0.25f)*Part.Shape(Vertex.Position);
            if(Move.Length()>Part.Cell*0.4f){
                Move*=Part.Cell*0.4f/Move.Length();
            }
            Vertex.Position-=Move;
        }
        Vertex.Normal=Slope(Part.Shape,Vertex.Position,Part.Cell*0.3f);
        Vertex.Uv=new(Vertex.Position.X+Vertex.Position.Z*0.5f,1-Vertex.Position.Y*0.5f);
        Skin.Attach(ref Vertex,Part.Bones,Part.Softness);
    }

    /// <summary>距離が一番速く増える向き。表面の上では外向きの法線になる。</summary>
    private static Vector3 Slope(Shape Shape,Vector3 Point,float Step){
        var Slope=new Vector3(
            Shape(Point+new Vector3(Step,0,0))-Shape(Point-new Vector3(Step,0,0)),
            Shape(Point+new Vector3(0,Step,0))-Shape(Point-new Vector3(0,Step,0)),
            Shape(Point+new Vector3(0,0,Step))-Shape(Point-new Vector3(0,0,Step)));
        return Slope.LengthSquared()<1e-12f?Vector3.UnitY:Vector3.Normalize(Slope);
    }
}
