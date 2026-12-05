using System.Numerics;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Runtime.Windows;
internal readonly record struct CutVisualPart(StageMeshCreateInfo Mesh,StageMaterialCreateInfo Material,Matrix4x4 Local);
/// <summary>切断した凸コライダーの外面に元の描画面を対応させ、UV と材質を残す。</summary>
internal static partial class RuntimeCutVisualGeometry{
    private readonly record struct Vertex(Vector3 Position,Vector3 Normal,Vector4 Tangent,Vector2 Uv){
        internal static Vertex Interpolate(Vertex A,Vertex B,float T)=>new(Vector3.Lerp(A.Position,B.Position,T),
            Vector3.Lerp(A.Normal,B.Normal,T),Vector4.Lerp(A.Tangent,B.Tangent,T),Vector2.Lerp(A.Uv,B.Uv,T));
    }
    private readonly record struct Face(Vector3 Normal,Vector3 Origin);
    private struct AreaSum{
        internal float Total;
        private float Correction;
        internal void Add(float Area){
            var Adjusted=Area-this.Correction;
            var Next=this.Total+Adjusted;
            this.Correction=(Next-this.Total)-Adjusted;
            this.Total=Next;
        }
    }
    internal static bool TryBuild(IReadOnlyList<CutVisualPart>Source,PlaneCutResult Cut,Logical.Vector3 BodyCenter,
        Logical.Vector3 LocalPoint,Logical.Vector3 LocalNormal,StageMaterialCreateInfo CapMaterial,
        out CutVisualPart[][]Pieces,out string Error){
        Pieces=[];
        Error="CUT009: The rendered surface must match the closed convex collider on both sides of the cut.";
        if(Source.Count==0||!LocalPoint.TryToSingle(out var Point)||!LocalNormal.TryToSingle(out var Normal)||
            !BodyCenter.TryToSingle(out var ColliderCenter)){return false;}
        Face CuttingPlane=new(Vector3.Normalize(Normal),Point);
        if(!TryBuildPiece(Source,Cut.Negative,ColliderCenter,CuttingPlane,false,CapMaterial,out var Negative)||
            !TryBuildPiece(Source,Cut.Positive,ColliderCenter,CuttingPlane,true,CapMaterial,out var Positive)){return false;}
        Pieces=[Negative,Positive];
        Error="";
        return true;
    }
    private static bool TryBuildPiece(IReadOnlyList<CutVisualPart>Source,PlaneCutPiece Cut,Vector3 ColliderCenter,
        Face Plane,bool KeepPositive,StageMaterialCreateInfo CapMaterial,out CutVisualPart[]Parts){
        Parts=[];
        if(!Cut.Fragment.LocalCenter.TryToSingle(out var FragmentCenter)){return false;}
        var Center=FragmentCenter+ColliderCenter;
        Vector3 選んだ値;
        if(KeepPositive){
            選んだ値=-Plane.Normal;
        }else{
            選んだ値=Plane.Normal;
        }
        var CutFace=new Face(選んだ値,Plane.Origin-Center);
        var Extent=Cut.Collision.Bounds.Max-Cut.Collision.Bounds.Min;
        if(!Extent.TryToSingle(out var Size)){return false;}
        var Tolerance=MathF.Max(2e-6f,MathF.Max(Size.X,MathF.Max(Size.Y,Size.Z))*2e-5f);
        var Hull=Cut.Mesh;
        var Faces=new List<Face>{CutFace};
        var ExpectedArea=new List<AreaSum>{default};
        var Cap=new MeshOutput();
        for(int Index=0;Index<Hull.Indices.Count;Index+=3){
            if(!Hull.Vertices[Hull.Indices[Index]].TryToSingle(out var A)||
                !Hull.Vertices[Hull.Indices[Index+1]].TryToSingle(out var B)||
                !Hull.Vertices[Hull.Indices[Index+2]].TryToSingle(out var C)){return false;}
            var Cross=Vector3.Cross(B-A,C-A);
            var Area=Cross.Length()*.5f;
            if(Area<=0){continue;}
            var Normal=Vector3.Normalize(Cross);
            var Existing=FindFace(Faces,Normal,A,B,C,Tolerance);
            if(Existing<0){
                Existing=Faces.Count;Faces.Add(new(Normal,A));ExpectedArea.Add(default);
            }
            var Sum=ExpectedArea[Existing];
            Sum.Add(Area);
            ExpectedArea[Existing]=Sum;
            if(Existing==0){
                var T=TangentOf(Normal);
                var V=Vector3.Cross(Normal,T);
                Vertex Corner(Vector3 P)=>new(P,Normal,new(T,1),new(Vector3.Dot(P+Center,T),Vector3.Dot(P+Center,V)));
                Cap.Add(Corner(A),Corner(B),Corner(C));
            }
        }
        if(Cap.Count==0){return false;}
        var ActualArea=new AreaSum[Faces.Count];
        List<CutVisualPart>Output=[];
        Span<Vertex>Triangle=stackalloc Vertex[3];
        Span<Vertex>Polygon=stackalloc Vertex[4];
        foreach(var Part in Source){
            if(!TryGetVisualTransform(Part,out var NormalMatrix,out var Mirror)){return false;}
            var Mesh=Part.Mesh;
            var Clipped=new MeshOutput();
            for(int Index=0;Index<Mesh.Indices.Count;Index+=3){
                if(!TryReadVisualTriangle(Part,Index,Center,NormalMatrix,Mirror,Triangle)){return false;}
                var Count=Clip(Triangle,Polygon,CutFace,Tolerance);
                for(int VertexIndex=1;VertexIndex+1<Count;VertexIndex++){
                    var A=Polygon[0];
                    var B=Polygon[VertexIndex];
                    var C=Polygon[VertexIndex+1];
                    var Cross=Vector3.Cross(B.Position-A.Position,C.Position-A.Position);
                    var Area=Cross.Length()*.5f;
                    if(Area<=Tolerance*Tolerance){continue;}
                    var FaceIndex=FindFace(Faces,Vector3.Normalize(Cross),A.Position,B.Position,C.Position,Tolerance);
                    if(FaceIndex<=0||!Inside(A.Position,Faces,Tolerance)||!Inside(B.Position,Faces,Tolerance)||
                        !Inside(C.Position,Faces,Tolerance)){return false;}
                    ActualArea[FaceIndex].Add(Area);
                    Clipped.Add(A,B,C);
                }
            }
            if(Clipped.Count!=0){Output.Add(new(Clipped.ToMesh(),Part.Material,Matrix4x4.Identity));}
        }
        for(int FaceIndex=1;FaceIndex<ExpectedArea.Count;FaceIndex++){
            var Expected=ExpectedArea[FaceIndex].Total;
            if(MathF.Abs(ActualArea[FaceIndex].Total-Expected)>Expected*.001f+Tolerance*Tolerance){return false;}
        }
        Output.Add(new(Cap.ToMesh(),CapMaterial,Matrix4x4.Identity));
        Parts=[..Output];
        return true;
    }
    private static bool TryGetVisualTransform(CutVisualPart Part,out Matrix4x4 NormalMatrix,out bool Mirror){
        NormalMatrix=default;Mirror=false;
        var Mesh=Part.Mesh;
        if(Mesh.Skin is not null||Mesh.Indices.Count%3!=0||Mesh.Normals.Count!=Mesh.Positions.Count||
            Mesh.Tangents.Count!=Mesh.Positions.Count||Mesh.Uvs.Count!=Mesh.Positions.Count||
            !Matrix4x4.Invert(Part.Local,out var Inverse)){return false;}
        NormalMatrix=Matrix4x4.Transpose(Inverse);
        Mirror=Part.Local.GetDeterminant()<0;
        return true;
    }
    private static bool TryReadVisualTriangle(CutVisualPart Part,int Index,Vector3 Center,Matrix4x4 NormalMatrix,
        bool Mirror,Span<Vertex>Triangle){
        var Mesh=Part.Mesh;
        for(int Corner=0;Corner<3;Corner++){
            int 選んだ値2;
            if(Mirror&&Corner>0){
                選んだ値2=3-Corner;
            }else{
                選んだ値2=Corner;
            }
            var VertexIndex=(int)Mesh.Indices[Index+選んだ値2];
            if((uint)VertexIndex>=(uint)Mesh.Positions.Count){return false;}
            var Tangent=Mesh.Tangents[VertexIndex];
            var Position=Vector3.Transform(Mesh.Positions[VertexIndex],Part.Local)-Center;
            var Normal=Normalize(Vector3.TransformNormal(Mesh.Normals[VertexIndex],NormalMatrix),Vector3.UnitY);
            var SurfaceTangent=Vector3.TransformNormal(new(Tangent.X,Tangent.Y,Tangent.Z),Part.Local);
            var Uv=Mesh.Uvs[VertexIndex];
            if(!float.IsFinite(Position.LengthSquared())||!float.IsFinite(Uv.LengthSquared())||
                !float.IsFinite(SurfaceTangent.LengthSquared())||!float.IsFinite(Tangent.W)){return false;}
            float 選んだ値;
            if(Mirror){
                選んだ値=-Tangent.W;
            }else{
                選んだ値=Tangent.W;
            }
            Triangle[Corner]=new(Position,Normal,new(SurfaceTangent,選んだ値),Uv);
        }
        return true;
    }
    private static int Clip(ReadOnlySpan<Vertex>Triangle,Span<Vertex>Polygon,Face Plane,float Tolerance){
        int Count=0;
        var Previous=Triangle[^1];
        var PreviousDistance=Distance(Previous.Position,Plane);
        foreach(var Current in Triangle){
            var CurrentDistance=Distance(Current.Position,Plane);
            if((PreviousDistance>0)!=(CurrentDistance>0)){
                Polygon[Count++]=Vertex.Interpolate(Previous,Current,PreviousDistance/(PreviousDistance-CurrentDistance));
            }
            if(CurrentDistance<=0){Polygon[Count++]=Current;}
            Previous=Current;
            PreviousDistance=CurrentDistance;
        }
        return Count;
        float Distance(Vector3 Position,Face Face){
            var Value=SignedDistance(Position,Face);
            if(MathF.Abs(Value)<=Tolerance){
                return 0;
            }else{
                return Value;
            }
        }
    }
    private static float SignedDistance(Vector3 Position,Face Face)=>Vector3.Dot(Position-Face.Origin,Face.Normal);
    private static bool Inside(Vector3 Position,List<Face>Faces,float Tolerance){
        foreach(var Face in Faces){
            if(SignedDistance(Position,Face)>Tolerance){return false;}
        }
        return true;
    }
    private static int FindFace(List<Face>Faces,Vector3 Normal,Vector3 A,Vector3 B,Vector3 C,float Tolerance){
        for(int Index=0;Index<Faces.Count;Index++){
            var Face=Faces[Index];
            if(Vector3.Dot(Face.Normal,Normal)>.9999f&&MathF.Abs(SignedDistance(A,Face))<=Tolerance&&
                MathF.Abs(SignedDistance(B,Face))<=Tolerance&&MathF.Abs(SignedDistance(C,Face))<=Tolerance){return Index;}
        }
        return-1;
    }
    private static Vector3 Normalize(Vector3 Value,Vector3 Fallback){
        var Length=Value.LengthSquared();
        if(float.IsFinite(Length)&&Length>1e-20f){
            return Value/MathF.Sqrt(Length);
        }else{
            return Fallback;
        }
    }
    private static Vector3 TangentOf(Vector3 Normal){
        Vector3 選んだ値;
        if(MathF.Abs(Normal.Y)<.9f){
            選んだ値=Vector3.UnitY;
        }else{
            選んだ値=Vector3.UnitZ;
        }
        return Vector3.Normalize(Vector3.Cross(
        選んだ値,Normal));
    }
    private sealed class MeshOutput{
        private readonly List<Vector3>Positions=[],Normals=[];
        private readonly List<Vector4>Tangents=[];
        private readonly List<Vector2>Uvs=[];
        private readonly List<uint>Indices=[];
        internal int Count=>Indices.Count;
        internal void Add(Vertex A,Vertex B,Vertex C){Append(A);Append(B);Append(C);}
        private void Append(Vertex Vertex){
            var N=Normalize(Vertex.Normal,Vector3.UnitY);
            var T=new Vector3(Vertex.Tangent.X,Vertex.Tangent.Y,Vertex.Tangent.Z);
            T=Normalize(T-N*Vector3.Dot(N,T),TangentOf(N));
            Indices.Add((uint)Positions.Count);
            Positions.Add(Vertex.Position);Normals.Add(N);float 選んだ値3;
            if(Vertex.Tangent.W<0){
                選んだ値3=-1;
            }else{
                選んだ値3=1;
            }
            Tangents.Add(new(T,選んだ値3));Uvs.Add(Vertex.Uv);
        }
        internal StageMeshCreateInfo ToMesh()=>new(){Positions=Positions.ToArray(),Normals=Normals.ToArray(),
            Tangents=Tangents.ToArray(),Uvs=Uvs.ToArray(),Indices=Indices.ToArray()};
    }
}
