using AIGameEngine.Entities;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.CodeAnalysis.Tests;
/// <summary>描く物を、いつまで描き続けるか。</summary>
[Collection("GeneratedWorldBackend")]
public sealed class RenderRosterSpec{
    /// <summary>場面に置ける、形を作る部品。1 つでも付いていれば描き続ける。判定から漏れた部品は、次のコマで消える。</summary>
    private static readonly string[]Drawn=["StaticMesh","PrimitiveMesh","PlacedMeshes","WorldText","SplineMesh","BentMesh","Hair","Cloth","SkinnedCloth","WaterSurface","WaterFlow","Trail","Sprite","TileMap"];
    private const string Source="""
        using AIGameEngine.Entities;
        namespace Sample;
        public struct Mark { public int Value; }
        public static class Runner {
            public static World Made(){
                var World=new World();
                Scenes.Level.Instantiate(World);
                return World;
            }
            public static int Number(World World,Entity Entity)=>World.IsAlive(Entity)&&World.TryGetComponent(Entity,out Mark Mark)?Mark.Value:0;
        }
        """;
    [Fact,Trait("Category","Unit")]
    public void IsDrawnSource(){
        //最後の 1 つは、形を作らない部品だけを持つ。
        string[]Parts=[..Drawn,"MeshVisibility"];
        var Nodes=string.Join(",",Parts.Select(static (Part,Index)=>
            $"{{\"id\":\"00000000-0000-0000-0002-{Index:d12}\",\"name\":\"{Part}\",\"components\":[{{\"type\":\"AIGameEngine.Entities.Transform\",\"members\":{{}}}},{{\"type\":\"Sample.Mark\",\"members\":{{\"Value\":{Index+1}}}}},{{\"type\":\"AIGameEngine.Runtime.Windows.{Part}\",\"members\":{{}}}}],\"children\":[]}}"));
        var Json="{\"schemaVersion\":3,\"namespace\":\"Sample.Scenes\",\"className\":\"Level\",\"root\":{\"id\":\"00000000-0000-0000-0000-000000000001\",\"name\":\"Level\",\"components\":[],\"children\":["+Nodes+"]}}";
        var Runner=SceneInstantiateEmitterSpec.CompileWith(Source,Json,0).GetType("Sample.Runner")!;
        var World=(Entities.World)Runner.GetMethod("Made")!.Invoke(null,null)!;
        var Number=Runner.GetMethod("Number")!.CreateDelegate<Func<Entities.World,Entity,int>>();
        List<string>Found=[];
        List<string>Shown=[];
        for(var Index=0;Index<64;Index++){
            for(var Generation=0U;Generation<4;Generation++){
                var Entity=new Entity(Index,Generation);
                var At=Number(World,Entity);
                if(At==0){continue;}
                Found.Add(Parts[At-1]);
                if(RenderRoster.IsDrawnSource(Entity,World)){Shown.Add(Parts[At-1]);}
            }
        }
        Assert.Equal(Parts.Order(),Found.Order());
        Assert.Equal(Drawn.Order(),Shown.Order());
    }
}
