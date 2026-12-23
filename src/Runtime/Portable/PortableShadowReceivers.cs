using System.Numerics;

namespace CSharpGameEngine.Runtime.Windows;

internal sealed class PortableShadowReceivers {
    private readonly record struct Instance(int Id,PortableReceiverMesh Mesh,Matrix4x4 Pose,Matrix4x4 Inverse,bool Invertible);
    private Instance[] Instances=[];
    private PortableScene? Scene;
    private int Count;

    internal void Prepare(PortableScene Scene,ReadOnlySpan<PortableDraw> Draws){
        if(this.Instances.Length<Draws.Length){Array.Resize(ref this.Instances,Draws.Length);}
        for(int I=0;I<Draws.Length;I++){
            var Draw=Draws[I];
            ref var Entry=ref this.Instances[I];
            if(this.Scene==Scene&&I<this.Count&&Entry.Id==Draw.Mesh&&Entry.Pose==Draw.Pose){continue;}
            bool Invertible=Matrix4x4.Invert(Draw.Pose,out var Inverse);
            Entry=new(Draw.Mesh,Scene.ReceiverMesh(Draw.Mesh),Draw.Pose,Inverse,Invertible);
        }
        if(this.Count>Draws.Length){Array.Clear(this.Instances,Draws.Length,this.Count-Draws.Length);}
        this.Scene=Scene;
        this.Count=Draws.Length;
    }
    internal bool TryDepth(Vector3 ViewOrigin,Vector3 ViewRay,float NearZ,float FarZ,out float DepthZ){
        DepthZ=FarZ;
        if(ViewRay.Z!=1||!float.IsFinite(ViewRay.X)||!float.IsFinite(ViewRay.Y)||!float.IsFinite(ViewOrigin.X)||!float.IsFinite(ViewOrigin.Y)||!float.IsFinite(ViewOrigin.Z)||!(NearZ>=0&&FarZ>=NearZ)){return false;}
        bool Found=false;
        for(int I=0;I<this.Count;I++){
            ref readonly var Entry=ref this.Instances[I];
            var Origin=ViewOrigin;
            if(Entry.Invertible){Origin=Vector3.Transform(ViewOrigin,Entry.Inverse);}
            // 方向の大きさを保つと、ローカル空間でもレイのパラメーター t が視空間の Z のままになる。
            var Direction=Entry.Invertible?Vector3.TransformNormal(ViewRay,Entry.Inverse):ViewRay;
            if(Entry.Mesh.TryIntersect(Origin,Direction,NearZ,DepthZ,Entry.Invertible?null:Entry.Pose,out float Hit)){
                DepthZ=Hit;Found=true;
            }
        }
        return Found;
    }
}
