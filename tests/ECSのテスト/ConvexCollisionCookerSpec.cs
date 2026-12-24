using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>素材のファイルに書いた凸の形が、物の大きさに合わせた当たりになること。</summary>
public sealed class ConvexCollisionCookerSpec {
    private const string Cube="""{"vertices":[-0.5,-0.5,-0.5,0.5,-0.5,-0.5,0.5,0.5,-0.5,-0.5,0.5,-0.5,-0.5,-0.5,0.5,0.5,-0.5,0.5,0.5,0.5,0.5,-0.5,0.5,0.5],"indices":[0,2,1,0,3,2,4,5,6,4,6,7,0,1,5,0,5,4,3,6,2,3,7,6,0,7,3,0,4,7,1,2,6,1,6,5]}""";
    private const string Tetrahedron="""{"vertices":[0,0,0,1,0,0,0,1,0,0,0,1]}""";
    private static Collider Place(string Name,string Text){
        var Asset="Assets/当たりの試験/"+Name+".json";
        var Path_=ContentRoot.Resolve(Asset);
        Directory.CreateDirectory(Path.GetDirectoryName(Path_)!);
        File.WriteAllText(Path_,Text);
        return new Collider { Shape=ColliderShape.ConvexAsset,Asset=Asset,Center=new(1,0,0) };
    }
    [Fact]public void Handles(){
        Assert.True(ConvexCollisionCooker.Handles(new Collider { Shape=ColliderShape.ConvexAsset,Asset="Assets/a.json" }));
        Assert.False(ConvexCollisionCooker.Handles(new Collider { Shape=ColliderShape.ConvexAsset,Asset="hull" }));
        Assert.False(ConvexCollisionCooker.Handles(new Collider { Shape=ColliderShape.Box,Asset="Assets/a.json" }));
        Assert.False(ConvexCollisionCooker.Handles(new Collider { Shape=ColliderShape.ConvexAsset }));
    }
    [Fact]public void TryResolve(){
        var Cooker=new ConvexCollisionCooker();
        var Shapes=new PhysicsShapeCatalog();
        {
            // 大きさは、頂点と中心に掛かる。縦横の違う拡大と裏返しも作れる。
            var Collider=Place("箱","{\"convex\":["+Cube+"]}");
            Assert.True(Cooker.TryResolve(Shapes,new(-2,4,6),ref Collider));
            Assert.Equal(ColliderShape.ConvexAsset,Collider.Shape);
            Assert.Equal(new Logical.Vector3(-2,0,0),Collider.Center);
            Assert.True(Shapes.TryGet(Collider.Asset!,out var Shape));
            Assert.Equal(new Logical.Vector3(-1,-2,-3),Shape.Bounds.Min);
            Assert.Equal(new Logical.Vector3(1,2,3),Shape.Bounds.Max);
            Assert.Equal(6,Shape.PlaneCount);
        }
        {
            // 同じ大きさなら使い回し、違う大きさなら別に作る。
            var First=Place("箱","{\"convex\":["+Cube+"]}");
            var Second=First;
            var Count=Shapes.Count;
            Assert.True(Cooker.TryResolve(Shapes,new(-2,4,6),ref First));
            Assert.Equal(Count,Shapes.Count);
            Assert.True(Cooker.TryResolve(Shapes,Logical.Vector3.One,ref Second));
            Assert.Equal(Count+1,Shapes.Count);
            Assert.NotEqual(First.Asset,Second.Asset);
        }
        {
            // 2 つ以上は、1 つの物としてまとめる。
            var Collider=Place("箱と三角","{\"convex\":["+Cube+","+Tetrahedron+"]}");
            Assert.True(Cooker.TryResolve(Shapes,Logical.Vector3.One,ref Collider));
            Assert.Equal(ColliderShape.Compound,Collider.Shape);
            Assert.True(Shapes.TryGet(Collider.Asset!,out var Shape));
            Assert.Equal(2,Shape.Children.Count);
        }
        {
            // 面の並びが無くても、点を包む面を作る。
            var Collider=Place("点だけの箱","{\"convex\":[{\"vertices\":[0,0,0,1,0,0,0,1,0,1,1,0,0,0,1,1,0,1,0,1,1,1,1,1,0.5,0.5,0.5]}]}");
            Assert.True(Cooker.TryResolve(Shapes,Logical.Vector3.One,ref Collider));
            Assert.True(Shapes.TryGet(Collider.Asset!,out var Shape));
            Assert.Equal(6,Shape.PlaneCount);
            Assert.Equal(8,Shape.Vertices.Count);
        }
        {
            // 大きさ 0、無いファイル、中身の無いファイル、点の足りない形は使えない。
            var Collider=Place("箱","{\"convex\":["+Cube+"]}");
            Assert.False(Cooker.TryResolve(Shapes,new(1,0,1),ref Collider));
            Collider=new Collider { Shape=ColliderShape.ConvexAsset,Asset="Assets/無い.json" };
            Assert.False(Cooker.TryResolve(Shapes,Logical.Vector3.One,ref Collider));
            Collider=Place("空","{\"convex\":[]}");
            Assert.False(Cooker.TryResolve(Shapes,Logical.Vector3.One,ref Collider));
            Collider=Place("点が足りない","{\"convex\":[{\"vertices\":[0,0,0,1,0,0]}]}");
            Assert.False(Cooker.TryResolve(Shapes,Logical.Vector3.One,ref Collider));
        }
    }
}
