using System.Numerics;
using Editing=AIGameEngine.Authoring.SceneEditing;
using Target=AIGameEngine.Studio.ScenePreviewGeometry;

namespace AIGameEngine.Authoring.Tests;

public sealed class ScenePreviewGeometry{
    private const string Material="CSharpGameEngine.Runtime.Windows.PrimitiveMaterial";
    private const string Mesh="""{"type":"CSharpGameEngine.Runtime.Windows.PrimitiveMesh","members":{"Type":"Box"}}""";

    [Fact,Trait("Category","Unit")]public void Read(){
        static string Paint(string Members)=>$$"""{"type":"{{Material}}","members":{{Members}}}""";
        static string Node(string Id,string Components,string Children="")=>$$"""{"id":"{{Id}}","components":[{{Components}}],"children":[{{Children}}]}""";
        static string Scene(string Root)=>$$"""{"root":{{Root}}}""";
        // 物の色を頂点から集める。1 つの物の頂点は、どれも同じ色になる。
        static Vector3 ColorOf(string Text,string Id){
            var Geometry=Target.Read(Text,static _=>null,CancellationToken.None);
            var Span=Geometry.Spans[Array.IndexOf(Geometry.Nodes,Id)];
            Assert.True(Span.Own>0);
            return Assert.Single(Enumerable.Range(Span.First,Span.Own).Select(Vertex=>{
                var At=Vertex*Target.VertexStride+3;
                return new Vector3(Geometry.Vertices[At],Geometry.Vertices[At+1],Geometry.Vertices[At+2]);
            }).Distinct());
        }
        {
            // 横スクロール見本の地面と草の色。
            var Text=Scene(Node("root","",Node("ground",Mesh+","+Paint("""{"ColorR":0.35,"ColorG":0.2,"ColorB":0.08,"Roughness":0.9}"""))+","+
                Node("grass",Mesh+","+Paint("""{"ColorR":0.15,"ColorG":0.55,"ColorB":0.1,"Roughness":0.9}"""))));
            Assert.Equal(new(.35f,.2f,.08f),ColorOf(Text,"ground"));
            Assert.Equal(new(.15f,.55f,.1f),ColorOf(Text,"grass"));
        }
        {
            // 部品を書く順番は、色に関係しない。
            Assert.Equal(new(0,.5f,1),ColorOf(Scene(Node("box",Paint("""{"ColorR":0,"ColorG":0.5,"ColorB":1}""")+","+Mesh)),"box"));
        }
        {
            // 材質がない物と、書いていない値は、ゲームの既定値の灰色にする。親の材質は、子に移らない。
            Assert.Equal(new(.6f),ColorOf(Scene(Node("box",Mesh)),"box"));
            Assert.Equal(new(.6f),ColorOf(Scene(Node("box",Mesh+$$""",{"type":"{{Material}}"}""")),"box"));
            Assert.Equal(new(.6f,.1f,.6f),ColorOf(Scene(Node("box",Mesh+","+Paint("""{"ColorG":0.1}"""))),"box"));
            Assert.Equal(new(.6f),ColorOf(Scene(Node("root",Mesh+","+Paint("""{"ColorR":1,"ColorG":0,"ColorB":0}"""),Node("child",Mesh))),"child"));
        }
        {
            // 範囲の外の値は、ゲームと同じく 0 から 1 に収める。
            Assert.Equal(new(1,0,.25f),ColorOf(Scene(Node("box",Mesh+","+Paint("""{"ColorR":3,"ColorG":-1,"ColorB":0.25}"""))),"box"));
        }
        {
            // インスペクターと同じ書き換えの後に読むと、新しい色になる。
            var Before=new Document("Scenes/Lvl.json",Scene(Node("box",Mesh+","+Paint("""{"ColorR":0.35,"ColorG":0.2,"ColorB":0.08}"""))),"r1");
            var After=Editing.EditMembers(Before,"box",[new(Material,"ColorB",.08m,.9m)]);
            Assert.Equal(new(.35f,.2f,.9f),ColorOf(After,"box"));
        }
    }
}
