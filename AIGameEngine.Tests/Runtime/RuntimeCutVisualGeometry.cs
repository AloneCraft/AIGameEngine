using System.Numerics;
using AIGameEngine.Engine.Core.Geometry;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class RuntimeCutVisualGeometry{
    private static readonly StageMaterialCreateInfo Red=Material(new(1,.05f,.05f));
    private static readonly StageMaterialCreateInfo Blue=Material(new(.05f,.05f,1));
    private static readonly StageMaterialCreateInfo Brown=Material(new(.6f,.3f,.1f));
    private static readonly StageMaterialCreateInfo Green=Material(new(.05f,.7f,.05f));
    [Fact,Trait("Category","Unit")]public void ATranslatedMeshRetainsItsTwoMaterialsAndInterpolatedUvs(){
        var Offset=new Logical.Vector3(2,0,0);
        var Shape=CutBox();
        Assert.True(Runtime.Windows.RuntimeCutVisualGeometry.TryBuild(Box(Matrix4x4.CreateTranslation(2,0,0)),Shape,Offset,Offset,
            Logical.Vector3.UnitR,Brown,out var Pieces,out var Error),Error);
        for(int Side=0;Side<Pieces.Length;Side++){
            var Piece=Pieces[Side];
            Assert.Contains(Piece,Part=>Part.Material.Equals(Red));
            Assert.Contains(Piece,Part=>Part.Material.Equals(Blue));
            Assert.Single(Piece,Part=>Part.Material.Equals(Brown));
            PlaneCutPiece Physics;
            if(Side==0){
                Physics=Shape.Negative;
            }else{
                Physics=Shape.Positive;
            }
            Assert.True(Physics.Fragment.LocalCenter.TryToSingle(out var Center));
            foreach(var Part in Piece.Where(Part=>!Part.Material.Equals(Brown))){
                Assert.Equal(Matrix4x4.Identity,Part.Local);
                for(int Index=0;Index<Part.Mesh.Positions.Count;Index++){
                    var Original=Part.Mesh.Positions[Index]+Center;
                    Assert.InRange(Vector2.Distance(Uv(Original),Part.Mesh.Uvs[Index]),0,1e-6f);
                }
            }
            var Cap=Piece.Single(Part=>Part.Material.Equals(Brown));
            Assert.All(Cap.Mesh.Positions,Position=>Assert.InRange(MathF.Abs(Position.X+Center.X),0,1e-6f));
        }
    }
    [Fact,Trait("Category","Unit")]public void RecutKeepsThePriorCutMaterialAndCreatesANewOne(){
        var First=CutBox();
        Assert.True(Runtime.Windows.RuntimeCutVisualGeometry.TryBuild(Box(Matrix4x4.Identity),First,default,default,
            Logical.Vector3.UnitR,Brown,out var Pieces,out var Error),Error);
        var Half=First.Positive;
        Assert.True(PrefractureCooker.TryCutConvex(Half.Collision,"recut",default,Logical.Vector3.UnitF,1,
            out var Recut,out Error,Half.Mesh),Error);
        Assert.True(Runtime.Windows.RuntimeCutVisualGeometry.TryBuild(Pieces[1],Recut!,default,default,Logical.Vector3.UnitF,Green,
            out var PiecesAgain,out Error),Error);
        Assert.All(PiecesAgain,Piece=>{
            Assert.Single(Piece,Part=>Part.Material.Equals(Brown));
            Assert.Single(Piece,Part=>Part.Material.Equals(Green));
        });
    }
    [Fact,Trait("Category","Unit")]public void AColliderThatDoesNotMatchTheRenderMeshDoesNotProduceParts(){
        Assert.False(Runtime.Windows.RuntimeCutVisualGeometry.TryBuild(Box(Matrix4x4.CreateScale(.9f)),CutBox(),default,default,
            Logical.Vector3.UnitR,Brown,out var Pieces,out var Error));
        Assert.Empty(Pieces);
        Assert.StartsWith("CUT009:",Error);
    }
    [Fact,Trait("Category","Unit")]public void ConcavePiecesKeepTheirMaterialsUvsAndThePriorCap(){
        var Collider=RuntimeMeshSurfaceCut.Extrude([(0,0),(1,0),(2,0),(0,1),(2,1),(0,2),(2,2)]);
        var Point=new Logical.Vector3(0,0,LogicalScalar.FromRatio(3,2));
        Assert.True(RuntimeMeshSolidCut.TryCut(Collider,"concave",Point,Logical.Vector3.UnitF,1,out var Cut,out var Error),Error);
        PlaneCutPiece[]Pieces=[..Cut!.Negative,..Cut.Positive];
        var Source=VisualsFrom(Cut.SourceBoundary);
        Assert.True(Runtime.Windows.RuntimeCutVisualGeometry.TryBuildSolid(Source,Cut.SourceBoundary,Pieces,Cut.SourceTriangles,default,
            Brown,out var Draws,out Error),Error);
        Assert.Equal(3,Draws.Length);
        for(var I=0;I<Draws.Length;I++){
            var Draw=Draws[I];
            Assert.Contains(Draw,Part=>Part.Material.Equals(Red));
            Assert.Contains(Draw,Part=>Part.Material.Equals(Blue));
            Assert.Single(Draw,Part=>Part.Material.Equals(Brown));
            Assert.True(Pieces[I].Fragment.LocalCenter.TryToSingle(out var Center));
            foreach(var Part in Draw.Where(Part=>!Part.Material.Equals(Brown))){
                for(var V=0;V<Part.Mesh.Positions.Count;V++){
                    Assert.InRange(Vector2.Distance(Uv(Part.Mesh.Positions[V]+Center),Part.Mesh.Uvs[V]),0,1e-5f);
                }
            }
        }
        var Bridge=Pieces[0];
        Assert.True(RuntimeMeshSolidCut.TryCut(Bridge.Collision,Bridge.Mesh,"recut",default,Logical.Vector3.UnitR,
            1,out var Recut,out Error),Error);
        Assert.True(Runtime.Windows.RuntimeCutVisualGeometry.TryBuildSolid(Draws[0],Recut!.SourceBoundary,
            [..Recut.Negative,..Recut.Positive],Recut.SourceTriangles,default,Green,out var Again,out Error),Error);
        Assert.All(Again,Part=>{
            Assert.Single(Part,Draw=>Draw.Material.Equals(Brown));
            Assert.Single(Part,Draw=>Draw.Material.Equals(Green));
        });
        var Mismatch=Source.Select(Part=>Part with{Local=Matrix4x4.CreateTranslation(.1f,0,0)}).ToArray();
        Assert.False(Runtime.Windows.RuntimeCutVisualGeometry.TryBuildSolid(Mismatch,Cut.SourceBoundary,Pieces,Cut.SourceTriangles,default,
            Brown,out var Failed,out Error));
        Assert.Empty(Failed);
        Assert.StartsWith("CUT018:",Error);
    }
    private static CutVisualPart[]VisualsFrom(FractureMesh Boundary){
        var RedMesh=MakePart(0);
        var BlueMesh=MakePart(1);
        return[new(RedMesh,Red,Matrix4x4.Identity),new(BlueMesh,Blue,Matrix4x4.Identity)];
        StageMeshCreateInfo MakePart(int First){
            List<Vector3>Points=[],Normals=[];
            for(var Triangle=First;Triangle<Boundary.Slots.Count;Triangle+=2){
                var A=Position(0);var B=Position(1);var C=Position(2);
                var Normal=Vector3.Normalize(Vector3.Cross(B-A,C-A));
                Points.AddRange([A,B,C]);Normals.AddRange([Normal,Normal,Normal]);
                Vector3 Position(int Corner){
                    Assert.True(Boundary.Vertices[Boundary.Indices[Triangle*3+Corner]].TryToSingle(out var Value));
                    return Value;
                }
            }
            return new(){
                Positions=Points,Normals=Normals,Uvs=Points.Select(Uv).ToArray(),
                Tangents=Normals.Select(Normal=>{Vector3 選んだ値;
                if(MathF.Abs(Normal.Y)<.9f){
                    選んだ値=Vector3.UnitY;
                }else{
                    選んだ値=Vector3.UnitZ;
                }
                return new Vector4(
                    Vector3.Normalize(Vector3.Cross(選んだ値,Normal)),1);}).ToArray(),
                Indices=Enumerable.Range(0,Points.Count).Select(Index=>(uint)Index).ToArray()
            };
        }
    }
    private static StageMaterialCreateInfo Material(Vector3 Color)=>new(){
        BaseColorFactor=new(Color,1),RoughnessFactor=.7f,MetallicFactor=0};
    private static Vector2 Uv(Vector3 Position)=>new(.45f+Position.X*.25f,.5f+Position.Z*.17f+Position.Y*.07f);
    private static PlaneCutResult CutBox(){
        Assert.True(PrefractureCooker.TryCutBox(new(1,1,1),"visual",default,Logical.Vector3.UnitR,1,out var Result,out var Error),Error);
        return Result!;
    }
    private static CutVisualPart[]Box(Matrix4x4 Local){
        var Mesh=ProceduralMeshFactory.CreateBox(new(2,2,2));
        var Tangents=Mesh.Normals.Select(Normal=>{Vector3 選んだ値2;
        if(MathF.Abs(Normal.Y)<.9f){
            選んだ値2=Vector3.UnitY;
        }else{
            選んだ値2=Vector3.UnitZ;
        }
        return new Vector4(Vector3.Normalize(Vector3.Cross(
            選んだ値2,Normal)),1);}).ToArray();
        var Uvs=Mesh.Positions.Select(Uv).ToArray();
        var Indices=Mesh.Indices;
        StageMeshCreateInfo Side(uint[]FaceIndices)=>new(){Positions=Mesh.Positions,Normals=Mesh.Normals,Tangents=Tangents,Uvs=Uvs,Indices=FaceIndices};
        return[new(Side([..Indices.Take(18)]),Red,Local),new(Side([..Indices.Skip(18)]),Blue,Local)];
    }
}
