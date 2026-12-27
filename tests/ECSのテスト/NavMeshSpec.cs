using CSharpGameEngine.Navigation;
using CSharpGameEngine.Numerics;
using Xunit;
namespace NavMeshTests;
public sealed class NavMesh {
    private static Logical.Vector3 At(int R,int U,int F)=>new(LogicalScalar.FromInt64(R),LogicalScalar.FromInt64(U),LogicalScalar.FromInt64(F));
    private static CSharpGameEngine.Navigation.NavMesh Make(NavPolygon[]Polygons,NavPortal[]Portals){
        var One=LogicalScalar.FromInt64(1);
        Assert.True(CSharpGameEngine.Navigation.NavMesh.TryCreate(new(LogicalScalar.Zero,One+One,One,LogicalScalar.FromInt64(45),One,One),Logical.Vector3.Zero,64,64,Polygons,Portals,out var Mesh,out var Error),Error);
        return Mesh!;
    }
    /// <summary>高さ 10 の床（R 0～10）と、離れた高さ 0 の床（R 20～30）。</summary>
    private static CSharpGameEngine.Navigation.NavMesh Two()=>Make([new(0,0,10,10,10),new(20,0,30,10,0)],[]);
    [Fact,Trait("Category","Unit")]public void TryFindRoute(){
        {
            //つながっていない床へは、行ける所までの経路になる
            Assert.True(Two().TryFindRoute(At(2,10,5),At(28,0,5),out var Route));
            Assert.True(Route.IsPartial);
        }
        {
            //境でつながった床は、近道を足しても、境を通る方が近ければそのまま
            var Mesh=Make([new(0,0,10,10,0),new(10,0,20,10,0)],[new(0,1,10,0,10,10)]);
            Mesh.SetPassages([new(At(1,0,9),At(19,0,9),true)]);
            Assert.True(Mesh.TryFindRoute(At(5,0,2),At(15,0,2),out var Route));
            Assert.Equal([At(15,0,2)],Route.Points);
        }
    }
    [Fact,Trait("Category","Unit")]public void SetPassages(){
        {
            //近道の両端を通って、別の床へ着く
            var Mesh=Two();
            Assert.Equal(1,Mesh.SetPassages([new(At(9,10,3),At(21,0,3),false)]));
            Assert.True(Mesh.TryFindRoute(At(2,10,5),At(28,0,5),out var Route));
            Assert.False(Route.IsPartial);
            Assert.Equal([At(9,10,3),At(21,0,3),At(28,0,5)],Route.Points);
            //片方だけの近道は、戻れない
            Assert.True(Mesh.TryFindRoute(At(28,0,5),At(2,10,5),out Route));
            Assert.True(Route.IsPartial);
        }
        {
            //両方の近道は、戻れる。始まりと終わりが近道の端と重なっても、同じ点は続かない
            var Mesh=Two();
            Mesh.SetPassages([new(At(9,10,3),At(21,0,3),true)]);
            Assert.True(Mesh.TryFindRoute(At(28,0,5),At(9,10,3),out var Route));
            Assert.False(Route.IsPartial);
            Assert.Equal([At(21,0,3),At(9,10,3)],Route.Points);
        }
        {
            //短い方の近道を選ぶ
            var Mesh=Two();
            Mesh.SetPassages([new(At(1,10,9),At(29,0,9),true),new(At(9,10,5),At(21,0,5),true)]);
            Assert.True(Mesh.TryFindRoute(At(8,10,5),At(22,0,5),out var Route));
            Assert.Equal(At(9,10,5),Route.Points[0]);
        }
        {
            //床の無い所の近道は使わない。入れ替えると、前の近道は消える
            var Mesh=Two();
            Assert.Equal(0,Mesh.SetPassages([new(At(9,10,3),At(50,0,50),true)]));
            Mesh.SetPassages([new(At(9,10,3),At(21,0,3),true)]);
            Mesh.SetPassages([]);
            Assert.True(Mesh.TryFindRoute(At(2,10,5),At(28,0,5),out var Route));
            Assert.True(Route.IsPartial);
        }
        {
            //近道の前後に境があっても、折れ線は全部の区間を通る
            var Mesh=Make([new(0,0,10,10,0),new(10,5,20,10,0),new(30,0,40,10,0),new(40,5,50,10,0)],[new(0,1,10,5,10,10),new(2,3,40,5,40,10)]);
            Mesh.SetPassages([new(At(19,0,9),At(31,0,1),true)]);
            Assert.True(Mesh.TryFindRoute(At(2,0,1),At(48,0,9),out var Route));
            Assert.False(Route.IsPartial);
            Assert.Contains(At(10,0,5),Route.Points);
            Assert.Contains(At(19,0,9),Route.Points);
            Assert.Contains(At(31,0,1),Route.Points);
            Assert.Equal(At(48,0,9),Route.Points[^1]);
        }
    }
}
