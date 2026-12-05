using System.Numerics;
namespace AIGameEngine.Runtime.Portable;
internal sealed class PortableProbeInstanceTree{
    private const int LeafSize=4;
    private const int MinimumInstances=16;
    // 上位境界を単精度で比較できる範囲。範囲外は下位のメッシュ判定へ直接渡す。
    private const float CoordinateLimit=2048;
    private const float BoundsPadding=.25f;
    private static readonly Bounds Empty=new(new(float.PositiveInfinity),new(float.NegativeInfinity));
    private readonly record struct Bounds(Vector3 Min,Vector3 Max){
        internal bool Valid=>Min.X<=Max.X;
    }
    private record struct Node(Bounds Box,int End,int First,int Count);
    private Bounds[]InstanceBounds=[];
    private int[]Linear=[],Order=[],Matches=[],Unbounded=[];
    private Node[]Nodes=[];
    private int Count,UnboundedCount;
    private bool Rebuild,Dirty;
    internal void Resize(int Count){
        if(this.Count==Count){return;}
        if(this.Linear.Length<Count){
            int Previous=this.Linear.Length;
            Array.Resize(ref this.Linear,Count);
            Array.Resize(ref this.Order,Count);
            Array.Resize(ref this.Matches,Count);
            Array.Resize(ref this.Unbounded,Count);
            Array.Resize(ref this.InstanceBounds,Count);
            Array.Resize(ref this.Nodes,checked(2*Count));
            for(int Index=Previous;Index<Count;Index++){this.Linear[Index]=Index;}
        }
        if(Count>this.Count){this.InstanceBounds.AsSpan(this.Count,Count-this.Count).Fill(Empty);}
        this.Count=Count;
        this.Rebuild=true;
    }
    internal void Set(int Index,PortableReceiverMesh Mesh,Matrix4x4 Inverse,bool Invertible){
        if(Invertible&&Mesh.TryGetBounds(out var Min,out var Max)){
            this.InstanceBounds[Index]=Project(Min,Max,Inverse);
        }else{
            this.InstanceBounds[Index]=Empty;
        }
        this.Dirty=true;
    }
    private static Bounds Project(Vector3 Min,Vector3 Max,Matrix4x4 Inverse){
        if(!Matrix4x4.Invert(Inverse,out var Forward)||Inverse.M14!=0||Inverse.M24!=0||Inverse.M34!=0||Inverse.M44!=1){return Empty;}
        var Right=new Vector3(Forward.M11,Forward.M12,Forward.M13);
        var Up=new Vector3(Forward.M21,Forward.M22,Forward.M23);
        var Ahead=new Vector3(Forward.M31,Forward.M32,Forward.M33);
        float ForwardNorm=MaxAbs(Vector3.Abs(Right)+Vector3.Abs(Up)+Vector3.Abs(Ahead));
        float InverseNorm=MaxAbs(Vector3.Abs(new(Inverse.M11,Inverse.M12,Inverse.M13))
            +Vector3.Abs(new Vector3(Inverse.M21,Inverse.M22,Inverse.M23))+Vector3.Abs(new Vector3(Inverse.M31,Inverse.M32,Inverse.M33)));
        var Translation=new Vector3(Forward.M41,Forward.M42,Forward.M43);
        // 大きな相殺や悪条件の逆変換は候補から除外しない。
        if(!(ForwardNorm*InverseNorm<=16&&MaxAbs(Translation)+ForwardNorm*MathF.Max(MaxAbs(Min),MaxAbs(Max))<=CoordinateLimit)){return Empty;}
        var Center=Vector3.Transform(Min*.5f+Max*.5f,Forward);
        var Half=Max*.5f-Min*.5f;
        var Extent=Vector3.Abs(Right)*Half.X+Vector3.Abs(Up)*Half.Y+Vector3.Abs(Ahead)*Half.Z+new Vector3(BoundsPadding);
        return new(Center-Extent,Center+Extent);
    }
    private static float MaxAbs(Vector3 Value){
        var Abs=Vector3.Abs(Value);
        return MathF.Max(Abs.X,MathF.Max(Abs.Y,Abs.Z));
    }
    internal void Prepare(){
        if(this.Count<MinimumInstances||!(this.Rebuild||this.Dirty)){return;}
        this.UnboundedCount=0;
        for(int I=0;I<this.Count;I++){
            if(!this.InstanceBounds[I].Valid){this.Unbounded[this.UnboundedCount++]=I;}
        }
        if(this.Rebuild){
            this.Linear.AsSpan(0,this.Count).CopyTo(this.Order);
            this.Build(0,0,this.Count);
        }else if(this.Dirty){
            for(int Index=this.Nodes[0].End-1;Index>=0;Index--){
                ref var Node=ref this.Nodes[Index];
                if(Node.Count!=0){
                    Node.Box=this.Union(Node.First,Node.Count);
                }else{
                    Node.Box=Merge(this.Nodes[Index+1].Box,this.Nodes[this.Nodes[Index+1].End].Box);
                }
            }
        }
        this.Rebuild=this.Dirty=false;
    }
    private int Build(int Index,int First,int Count){
        var Box=this.Union(First,Count);
        var Extent=Box.Max-Box.Min;
        if(Count<=LeafSize){this.Nodes[Index]=new(Box,Index+1,First,Count);return Index+1;}
        int Axis;
        if(Extent.X>=Extent.Y&&Extent.X>=Extent.Z){
            Axis=0;
        }else if(Extent.Y>=Extent.Z){
            Axis=1;
        }else{
            Axis=2;
        }
        Array.Sort(this.Order,First,Count,Comparer<int>.Create((A,B)=>{
            var Left=this.InstanceBounds[A];var Right=this.InstanceBounds[B];
            float X;
            if(Left.Valid){
                X=Left.Min[Axis]+Left.Max[Axis];
            }else{
                X=0;
            }
            float Y;
            if(Right.Valid){
                Y=Right.Min[Axis]+Right.Max[Axis];
            }else{
                Y=0;
            }
            int Order=X.CompareTo(Y);
            if(Order!=0){
                return Order;
            }else{
                return A.CompareTo(B);
            }
        }));
        int Half=Count/2;
        int RightIndex=this.Build(Index+1,First,Half);
        int End=this.Build(RightIndex,First+Half,Count-Half);
        this.Nodes[Index]=new(Box,End,0,0);
        return End;
    }
    private Bounds Union(int First,int Count){
        var Box=Empty;
        for(int I=First;I<First+Count;I++){Box=Merge(Box,this.InstanceBounds[this.Order[I]]);}
        return Box;
    }
    private static Bounds Merge(Bounds A,Bounds B)=>new(Vector3.Min(A.Min,B.Min),Vector3.Max(A.Max,B.Max));
    internal ReadOnlySpan<int>Candidates(Vector3 Origin,Vector3 Direction,float Near,float Far){
        if(this.Count<MinimumInstances||!(MaxAbs(Origin)+Far*MaxAbs(Direction)<=CoordinateLimit)){
            return this.Linear.AsSpan(0,this.Count);
        }
        int Matched=this.UnboundedCount;
        this.Unbounded.AsSpan(0,Matched).CopyTo(this.Matches);
        for(int I=0;I<this.Nodes[0].End;){
            ref readonly var Node=ref this.Nodes[I];
            if(!Hits(Origin,Direction,Node.Box,Near,Far)){I=Node.End;continue;}
            for(int J=Node.First;J<Node.First+Node.Count;J++){
                int Candidate=this.Order[J];
                if(Hits(Origin,Direction,this.InstanceBounds[Candidate],Near,Far)){this.Matches[Matched++]=Candidate;}
            }
            I++;
        }
        var Result=this.Matches.AsSpan(0,Matched);
        Result.Sort();
        return Result;
    }
    private static bool Hits(Vector3 Origin,Vector3 Direction,Bounds Box,float Near,float Far)=>Box.Valid
        &&PortableReceiverMesh.InSlab(Origin.X,Direction.X,Box.Min.X,Box.Max.X,ref Near,ref Far)
        &&PortableReceiverMesh.InSlab(Origin.Y,Direction.Y,Box.Min.Y,Box.Max.Y,ref Near,ref Far)
        &&PortableReceiverMesh.InSlab(Origin.Z,Direction.Z,Box.Min.Z,Box.Max.Z,ref Near,ref Far);
}
