using System.Numerics;
namespace AIGameEngine.Runtime.Portable;
internal sealed class PortableShadowReceivers{
    private readonly record struct Instance(int Id,uint MeshRevision,PortableReceiverMesh Mesh,Matrix4x4 Pose,Matrix4x4 Inverse,bool Invertible);
    private Instance[]Instances=[];
    private PortableScene?Scene;
    private int Count;
    internal void Prepare(PortableScene Scene,ReadOnlySpan<PortableDraw>Draws){
        if(this.Instances.Length<Draws.Length){Array.Resize(ref this.Instances,Draws.Length);}
        for(int I=0;I<Draws.Length;I++){
            var Draw=Draws[I];
            ref var Entry=ref this.Instances[I];
            if(this.Scene==Scene&&I<this.Count&&Entry.Id==Draw.Mesh&&Entry.MeshRevision==Draw.MeshRevision&&Entry.Pose==Draw.Pose){continue;}
            bool Invertible=Matrix4x4.Invert(Draw.Pose,out var Inverse);
            Entry=new(Draw.Mesh,Draw.MeshRevision,Scene.ReceiverMesh(Draw),Draw.Pose,Inverse,Invertible);
        }
        if(this.Count>Draws.Length){Array.Clear(this.Instances,Draws.Length,this.Count-Draws.Length);}
        this.Scene=Scene;
        this.Count=Draws.Length;
    }
    internal bool TryDepth(Vector3 ViewRay,float NearZ,float FarZ,out float DepthZ){
        DepthZ=FarZ;
        if(ViewRay.Z!=1||!float.IsFinite(ViewRay.X)||!float.IsFinite(ViewRay.Y)||!(NearZ>=0&&FarZ>=NearZ)){return false;}
        bool Found=false;
        for(int I=0;I<this.Count;I++){
            ref readonly var Entry=ref this.Instances[I];
            var Origin=Vector3.Zero;
            // 方向の大きさを保つと、ローカル空間でもレイのパラメーター t が視空間の Z のままになる。
            var Direction=ViewRay;
            Matrix4x4?姿勢=null;
            if(Entry.Invertible){
                Origin=Entry.Inverse.Translation;
                Direction=Vector3.TransformNormal(ViewRay,Entry.Inverse);
            }else{
                姿勢=Entry.Pose;
            }
            if(Entry.Mesh.TryIntersect(Origin,Direction,NearZ,DepthZ,姿勢,out float Hit)){
                DepthZ=Hit;Found=true;
            }
        }
        return Found;
    }
}
