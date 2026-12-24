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
        // 空の色は、背景に出す光、物を照らす光、太陽が低いときの減り方の 3 つで決まる。
        static void SkyIs(Vector3 Rayleigh,string Members){
            var Sky=Target.Read(Scene(Node("root",$$"""{"type":"CSharpGameEngine.Runtime.Lighting.SkyAtmosphere"{{Members}}}""")),static _=>null,CancellationToken.None);
            // 地球の大気の濃さ 0.0331／km と厚み 8 km。背景の光は、散乱の 2/3 乗に比例する。
            Near(new Vector3(MathF.Cbrt(Rayleigh.X*Rayleigh.X),MathF.Cbrt(Rayleigh.Y*Rayleigh.Y),MathF.Cbrt(Rayleigh.Z*Rayleigh.Z))*.2648f,Sky.AtmosphereRadiance!.Value);
            // 物を照らす光の色は、いちばん大きい成分を 1 にそろえてから、白を 3 割混ぜる。
            var Peak=MathF.Max(Rayleigh.X,MathF.Max(Rayleigh.Y,Rayleigh.Z));
            Near((new Vector3(.3f)+Rayleigh/Peak*.7f)*.36f,Sky.SkyRadiance);
            Near(Rayleigh*.2648f,Sky.SkyDepth);
        }
        static void Near(Vector3 Expected,Vector3 Actual)=>Assert.True(Vector3.Distance(Expected,Actual)<1e-5f,$"期待 {Expected}、実際 {Actual}");
        {
            // 空の値を書いていなければ、ゲームの既定値と同じ青い空にする。
            SkyIs(new(.175287f,.409607f,1),""","members":{}""");
            SkyIs(new(.175287f,.409607f,1),"");
        }
        {
            // 一部だけ書いた空は、書いた値を使い、残りを既定値にする。
            SkyIs(new(1,.409607f,1),""","members":{"RayleighScatteringR":1}""");
            SkyIs(new(.175287f,.8f,.5f),""","members":{"RayleighScatteringG":0.8,"RayleighScatteringB":0.5}""");
        }
    }
}
