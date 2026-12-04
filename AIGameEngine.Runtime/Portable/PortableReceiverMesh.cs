using System.Numerics;
namespace AIGameEngine.Runtime.Portable;
/// <summary>GPU に送る頂点とインデックスを共有し、受影面の最近接交点をメッシュのローカル座標で求める。</summary>
internal sealed class PortableReceiverMesh{
    private const int LeafSize=16;
    private readonly float[]Vertices;
    private readonly short[]?Indices16;
    private readonly int[]?Indices32;
    private readonly int[]Triangles;
    private readonly Node[]Nodes;
    private readonly record struct Node(Vector3 Min,Vector3 Max,int End,int First,int Count);
    internal PortableReceiverMesh(float[]Vertices,short[]?Indices16=null,int[]?Indices32=null){
        this.Vertices=Vertices;
        this.Indices16=Indices16;
        this.Indices32=Indices32;
        int Count=(Indices16?.Length??Indices32?.Length??Vertices.Length/6)/3;
        this.Triangles=new int[Count];
        var LeafCount=(Count+LeafSize-1)/LeafSize;
        if(LeafCount==0){
            this.Nodes=[];
        }else{
            this.Nodes=new Node[checked(LeafCount*2-1)];
        }
        if(Count==0){return;}
        for(int I=0;I<Count;I++){this.Triangles[I]=I;}
        if(LeafCount>1){
            // 描画の三角形順は材質やインデックス最適化で変わる。空間的に隣接した三角形を同じ葉に置く。
            var Centers=new Vector3[Count];
            var Min=new Vector3(float.PositiveInfinity);
            var Max=new Vector3(float.NegativeInfinity);
            for(int I=0;I<Count;I++){
                var Center=(this.Point(I*3)+this.Point(I*3+1)+this.Point(I*3+2))/3;
                Centers[I]=Center;
                Min=Vector3.Min(Min,Center);
                Max=Vector3.Max(Max,Center);
            }
            var Size=Max-Min;
            var Keys=new uint[Count];
            for(int I=0;I<Count;I++){
                var P=Centers[I]-Min;
                Keys[I]=MortonAxis(P.X,Size.X)|(MortonAxis(P.Y,Size.Y)<<1)|(MortonAxis(P.Z,Size.Z)<<2);
            }
            Array.Sort(Keys,this.Triangles);
        }
        this.Build(0,0,LeafCount);
    }
    private PortableReceiverMesh(float[]Vertices,PortableReceiverMesh Topology){
        this.Vertices=Vertices;
        this.Indices16=Topology.Indices16;
        this.Indices32=Topology.Indices32;
        this.Triangles=Topology.Triangles;
        this.Nodes=new Node[Topology.Nodes.Length];
        if(this.Nodes.Length!=0){this.Build(0,0,(this.Nodes.Length+1)/2);}
    }
    internal PortableReceiverMesh Refit(float[]Vertices)=>new(Vertices,this);
    private static uint MortonAxis(float Position,float Size){
        uint Bits;
        if(Size>0){
            Bits=(uint)Math.Clamp(Position/Size*1023,0,1023);
        }else{
            Bits=0;
        }
        Bits=(Bits|(Bits<<16))&0x030000ff;
        Bits=(Bits|(Bits<<8))&0x0300f00f;
        Bits=(Bits|(Bits<<4))&0x030c30c3;
        return(Bits|(Bits<<2))&0x09249249;
    }
    private int Build(int NodeIndex,int FirstLeaf,int LeafCount){
        int End=NodeIndex+1;
        if(LeafCount==1){
            int First=FirstLeaf*LeafSize,Count=Math.Min(LeafSize,this.Triangles.Length-First);
            var Min=new Vector3(float.PositiveInfinity);
            var Max=new Vector3(float.NegativeInfinity);
            for(int I=First;I<First+Count;I++){
                for(int Corner=0;Corner<3;Corner++){
                    var P=this.Point(this.Triangles[I]*3+Corner);
                    Min=Vector3.Min(Min,P);
                    Max=Vector3.Max(Max,P);
                }
            }
            this.Nodes[NodeIndex]=new(Min,Max,End,First,Count);
        }else{
            int Left=End,LeftCount=LeafCount/2;
            int Right=this.Build(Left,FirstLeaf,LeftCount);
            End=this.Build(Right,FirstLeaf+LeftCount,LeafCount-LeftCount);
            this.Nodes[NodeIndex]=new(Vector3.Min(this.Nodes[Left].Min,this.Nodes[Right].Min),
                Vector3.Max(this.Nodes[Left].Max,this.Nodes[Right].Max),End,0,0);
        }
        return End;
    }
    private Vector3 Point(int Corner){
        int Index;
        if(this.Indices16!=null){
            Index=(ushort)this.Indices16[Corner];
        }else if(this.Indices32!=null){
            Index=this.Indices32[Corner];
        }else{
            Index=Corner;
        }
        int Offset=Index*6;
        return new(this.Vertices[Offset],this.Vertices[Offset+1],this.Vertices[Offset+2]);
    }
    internal bool TryGetBounds(out Vector3 Min,out Vector3 Max){
        if(this.Nodes.Length==0){Min=Max=default;return false;}
        Min=this.Nodes[0].Min;
        Max=this.Nodes[0].Max;
        return true;
    }
    // 逆行列を持たない配置でも、面積が残っていれば描画される。その場合だけ境界と三角形を視空間へ移す。
    internal bool TryIntersect(Vector3 Origin,Vector3 Direction,float Near,float Far,Matrix4x4?Forward,out float Distance)=>
        this.Intersect(Origin,Direction,Near,Far,Forward,false,false,out Distance,out _);
    internal bool IntersectsAny(Vector3 Origin,Vector3 Direction,float Near,float Far,Matrix4x4?Forward)=>
        this.Intersect(Origin,Direction,Near,Far,Forward,false,true,out _,out _);
    internal bool TrySurface(Vector3 Origin,Vector3 Direction,float Near,float Far,Matrix4x4?Forward,
        out float Distance,out Vector3 Normal)=>this.Intersect(Origin,Direction,Near,Far,Forward,true,false,out Distance,out Normal);
    private bool Intersect(Vector3 Origin,Vector3 Direction,float Near,float Far,Matrix4x4?Forward,bool ReadNormal,bool StopAtFirst,
        out float Distance,out Vector3 Normal){
        Distance=Far;
        Normal=default;
        bool Found=false;
        Vector3 EdgeAB=default,EdgeAC=default;
        for(int I=0;I<this.Nodes.Length;){
            var Node=this.Nodes[I];
            var Min=Node.Min;
            var Max=Node.Max;
            if(Forward is{}Pose){
                var Center=Vector3.Transform(Min*.5f+Max*.5f,Pose);
                var E=Max*.5f-Min*.5f;
                var Extent=Vector3.Abs(new Vector3(Pose.M11,Pose.M12,Pose.M13))*E.X
                    +Vector3.Abs(new Vector3(Pose.M21,Pose.M22,Pose.M23))*E.Y+Vector3.Abs(new Vector3(Pose.M31,Pose.M32,Pose.M33))*E.Z;
                Min=Center-Extent;Max=Center+Extent;
            }
            float Start=Near,End=Distance;
            if(!InSlab(Origin.X,Direction.X,Min.X,Max.X,ref Start,ref End)||
                !InSlab(Origin.Y,Direction.Y,Min.Y,Max.Y,ref Start,ref End)||
                !InSlab(Origin.Z,Direction.Z,Min.Z,Max.Z,ref Start,ref End)){I=Node.End;continue;}
            for(int J=Node.First;J<Node.First+Node.Count;J++){
                int Index=this.Triangles[J]*3;
                var A=this.Point(Index);var B=this.Point(Index+1);var C=this.Point(Index+2);
                if(Forward is{}Model){A=Vector3.Transform(A,Model);B=Vector3.Transform(B,Model);C=Vector3.Transform(C,Model);}
                if(TriangleDepth(Origin,Direction,A,B,C,Near,Distance,out float T)){
                    if(StopAtFirst){return true;}
                    Found=true;
                    Distance=T;
                    if(ReadNormal){EdgeAB=B-A;EdgeAC=C-A;}
                }
            }
            I++;
        }
        if(Found&&ReadNormal){
            var A=Vector3.Abs(EdgeAB);
            var B=Vector3.Abs(EdgeAC);
            float ScaleAB=MathF.Max(A.X,MathF.Max(A.Y,A.Z)),ScaleAC=MathF.Max(B.X,MathF.Max(B.Y,B.Z));
            if(ScaleAB>0&&ScaleAC>0){
                var Cross=Vector3.Cross(EdgeAB/ScaleAB,EdgeAC/ScaleAC);
                var Abs=Vector3.Abs(Cross);
                var Scale=MathF.Max(Abs.X,MathF.Max(Abs.Y,Abs.Z));
                if(Scale>0&&float.IsFinite(Scale)){Normal=Vector3.Normalize(Cross/Scale);}
            }
        }
        return Found;
    }
    internal static bool InSlab(float Origin,float Direction,float Min,float Max,ref float Near,ref float Far){
        if(Direction==0){return Origin>=Min&&Origin<=Max;}
        float A=RayParameter(Min,Origin,Direction),B=RayParameter(Max,Origin,Direction);
        // AABB は保守的に丸め、最終の near/far 判定は三角形上の交点に対して行う。
        Near=MathF.Max(Near,MathF.BitDecrement(MathF.Min(A,B)));
        Far=MathF.Min(Far,MathF.BitIncrement(MathF.Max(A,B)));
        return Near<=Far;
    }
    private static float RayParameter(float Value,float Origin,float Direction){
        float Delta=Value-Origin;
        if(float.IsFinite(Delta)){
            return Delta/Direction;
        }else{
            return(Value*.5f-Origin*.5f)/(Direction*.5f);
        }
    }
    private static bool TriangleDepth(Vector3 O,Vector3 D,Vector3 A,Vector3 B,Vector3 C,float Near,float Far,out float T){
        // 光線の主軸に沿って投影する。同じ頂点の投影は隣接面でも同じなので、共有辺は両面で逆符号になる。
        T=0;
        var Abs=Vector3.Abs(D);
        int Z;
        if(Abs.X>Abs.Y){
            if(Abs.X>Abs.Z){
                Z=0;
            }else{
                Z=2;
            }
        }else if(Abs.Y>Abs.Z){
            Z=1;
        }else{
            Z=2;
        }
        if(D[Z]==0){return false;}
        int X=(Z+1)%3,Y=(Z+2)%3;
        float Sx=D[X]/D[Z],Sy=D[Y]/D[Z];
        Vector2 Project(Vector3 P)=>new((P[X]-O[X])-Sx*(P[Z]-O[Z]),(P[Y]-O[Y])-Sy*(P[Z]-O[Z]));
        var PA=Project(A);var PB=Project(B);var PC=Project(C);
        var Range=Vector2.Max(Vector2.Abs(PA),Vector2.Max(Vector2.Abs(PB),Vector2.Abs(PC)));
        if(!(Range.X>0&&Range.Y>0)||!float.IsFinite(Range.X)||!float.IsFinite(Range.Y)){return false;}
        // 2のべきで軸ごとに正規化し、微小面・巨大面でも辺関数の積がアンダーフロー・オーバーフローしないようにする。
        int ShiftX=-MathF.ILogB(Range.X),ShiftY=-MathF.ILogB(Range.Y);
        Vector2 Normalize(Vector2 P)=>new(MathF.ScaleB(P.X,ShiftX),MathF.ScaleB(P.Y,ShiftY));
        PA=Normalize(PA);PB=Normalize(PB);PC=Normalize(PC);
        static float Edge(Vector2 P,Vector2 Q)=>P.X*Q.Y-P.Y*Q.X;
        float Wa=Edge(PB,PC),Wb=Edge(PC,PA),Wc=Edge(PA,PB);
        if((Wa<0||Wb<0||Wc<0)&&(Wa>0||Wb>0||Wc>0)){return false;}
        float Sum=Wa+Wb+Wc;
        if(Sum==0){return false;}
        float Ta=RayParameter(A[Z],O[Z],D[Z]),Tb=RayParameter(B[Z],O[Z],D[Z]),Tc=RayParameter(C[Z],O[Z],D[Z]);
        float Hit;
        if(Ta==Tb&&Ta==Tc){
            Hit=Ta;
        }else{
            Hit=(Wa*Ta+Wb*Tb+Wc*Tc)/Sum;
        }
        if(!(Hit>=Near&&Hit<=Far&&float.IsFinite(Hit))){return false;}
        T=Hit;return true;
    }
}
