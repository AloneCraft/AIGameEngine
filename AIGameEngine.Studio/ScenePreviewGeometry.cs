using System.Numerics;
namespace AIGameEngine.Studio;
internal sealed partial record ScenePreviewGeometry(float[]Vertices,string[]Nodes,Vector3 Center,float Radius,int MissingAssets,
    Vector3 TowardLight,Vector3 SunRadiance,Vector3 SkyRadiance,float?ShadowBiasMeters,Vector3?AtmosphereRadiance,
    bool UseUnrealFilmic){
    internal const int VertexStride=23;
    internal AIGameEngine.Engine.Rendering.PhysicalHeightFogSettings?HeightFog{get;init;}
    internal AIGameEngine.Engine.Rendering.VolumetricCloudSettings?Clouds{get;init;}
    internal Vector2 CloudWind{get;init;}
    internal float Exposure{get;init;}=1;
    internal bool ExplicitSun{get;init;}
    internal Matrix4x4 ShadowProjection(){
        Vector3 Up;
        if(MathF.Abs(Vector3.Dot(this.TowardLight,Vector3.UnitY))>.95f){
            Up=Vector3.UnitZ;
        }else{
            Up=Vector3.UnitY;
        }
        var Extent=this.Radius*1.05f;
        var View=Matrix4x4.CreateLookAt(this.Center+this.TowardLight*Extent,this.Center,Up);
        return View*Matrix4x4.CreateOrthographic(2*Extent,2*Extent,0,2*Extent);
    }
    internal string?Pick(Vector3 Origin,Vector3 Direction,float Near,float Far)=>this.PickHit(Origin,Direction,Near,Far)?.Id;
    internal Vector3?PickPosition(Vector3 Origin,Vector3 Direction,float Near,float Far){
        if(this.PickHit(Origin,Direction,Near,Far)is{}Hit){
            return Origin+Direction*Hit.Distance;
        }else{
            return null;
        }
    }
    internal(string Id,float Distance)?PickHit(Vector3 Origin,Vector3 Direction,float Near,float Far){
        var Nearest=Far;
        var Selected=-1;
        Vector3 Vertex(int Index)=>new(this.Vertices[Index],this.Vertices[Index+1],this.Vertices[Index+2]);
        for(var I=0;I<this.Vertices.Length;I+=3*VertexStride){
            var A=Vertex(I);var B=Vertex(I+VertexStride)-A;var C=Vertex(I+2*VertexStride)-A;
            var Cross=Vector3.Cross(Direction,C);
            var Determinant=Vector3.Dot(B,Cross);
            if(MathF.Abs(Determinant)<1e-7f){continue;}
            var From=Origin-A;
            var U=Vector3.Dot(From,Cross)/Determinant;
            if(U<0||U>1){continue;}
            var Q=Vector3.Cross(From,B);
            var V=Vector3.Dot(Direction,Q)/Determinant;
            if(V<0||U+V>1){continue;}
            var Distance=Vector3.Dot(C,Q)/Determinant;
            if(Distance>=Near&&Distance<Nearest){Nearest=Distance;Selected=(int)this.Vertices[I+6];}
        }
        if(Selected>=0){
            return(this.Nodes[Selected],Nearest);
        }else{
            return null;
        }
    }
}
