using System.Numerics;
using CSharpGameEngine.Geometry;
using CSharpGameEngine.Rendering;
using Xunit;
public sealed class MeshDistanceFieldSpec {
    /// <summary>式で書ける形なら、すべてのボクセルの距離が式と一致する。隣の答えから始める近道で、最も近い面を見落とさないこと。</summary>
    [Fact]
    public void EveryVoxelMatchesTheExactDistance(){
        var Size=new Vector3(1f,2f,.3f);
        var Mesh=ProceduralMeshFactory.CreateBox(Size);
        var Field=MeshDistanceFieldBuilder.Build(Mesh.Positions,Mesh.Indices)!;
        for(var Z=0;Z<Field.ResolutionZ;Z++){
            for(var Y=0;Y<Field.ResolutionY;Y++){
                for(var X=0;X<Field.ResolutionX;X++){
                    var Outside=Vector3.Abs(Field.BoundsMin+(new Vector3(X,Y,Z)+new Vector3(.5f))*Field.VoxelSize)-Size*.5f;
                    var Exact=Vector3.Max(Outside,Vector3.Zero).Length()+MathF.Min(MathF.Max(Outside.X,MathF.Max(Outside.Y,Outside.Z)),0f);
                    Assert.True(MathF.Abs(Field.VoxelDistance(X,Y,Z)-Exact)<Field.VoxelSize*.02f,$"({X},{Y},{Z}) {Field.VoxelDistance(X,Y,Z)} {Exact}");
                }
            }
        }
    }
    [Fact]
    public void FixedShapesAreBuiltOnce(){
        var (First,Second)=(ProceduralMeshFactory.CreateBox(Vector3.One),ProceduralMeshFactory.CreateBox(Vector3.One));
        Assert.Same(MeshDistanceFieldBuilder.BuildFixed(First.Positions,First.Indices),MeshDistanceFieldBuilder.BuildFixed(Second.Positions,Second.Indices));
        var Other=ProceduralMeshFactory.CreateBox(new Vector3(2f));
        Assert.NotSame(MeshDistanceFieldBuilder.BuildFixed(First.Positions,First.Indices),MeshDistanceFieldBuilder.BuildFixed(Other.Positions,Other.Indices));
    }
}
