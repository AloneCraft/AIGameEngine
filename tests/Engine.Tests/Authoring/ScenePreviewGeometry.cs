using System.Numerics;
using Editing=AIGameEngine.Authoring.SceneEditing;
using Target=AIGameEngine.Studio.ScenePreviewGeometry;

namespace AIGameEngine.Authoring.Tests;

public sealed class ScenePreviewGeometry{
    private const string Material="AIGameEngine.Runtime.Windows.PrimitiveMaterial";
    private const string Mesh="""{"type":"AIGameEngine.Runtime.Windows.PrimitiveMesh","members":{"Type":"Box"}}""";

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
            var Sky=Target.Read(Scene(Node("root",$$"""{"type":"AIGameEngine.Runtime.Lighting.SkyAtmosphere"{{Members}}}""")),static _=>null,CancellationToken.None);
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

    [Fact,Trait("Category","Unit")]public void ReadPlacedMeshes(){
        var Positions=new Vector3[]{new(0,0,0),new(1,0,0),new(0,1,0)};
        var Normals=new Vector3[]{Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ};
        var Indices=new uint[]{0,1,2};
        var Model=new AIGameEngine.Import.Gltf.ImportedScene{
            Meshes=[new(){Positions=Positions,Normals=Normals,Tangents=[],Uvs=[],Indices=Indices}],
            Materials=[new(){BaseColorFactor=new(0.2f,0.6f,0.9f,1),MetallicFactor=0,RoughnessFactor=0.5f}],
            Nodes=[new(){Name="node",WorldTransform=Matrix4x4.Identity,MeshIndex=0,MaterialIndex=0}],
            Lights=[]
        };
        var Bytes=new byte[2*10*sizeof(float)];
        void WritePlace(int Offset,Vector3 Position,Quaternion Rotation,Vector3 Scale){
            float[] Values=[Position.X,Position.Y,Position.Z,Rotation.X,Rotation.Y,Rotation.Z,Rotation.W,Scale.X,Scale.Y,Scale.Z];
            for(var I=0;I<Values.Length;I++){
                System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(Bytes.AsSpan(Offset+I*sizeof(float)),Values[I]);
            }
        }
        WritePlace(0,new(2,0,0),Quaternion.Identity,Vector3.One);
        WritePlace(10*sizeof(float),new(-3,4,5),Quaternion.Identity,new(2,2,2));
        var Text="""
            {"root":{"id":"root","components":[
              {"type":"AIGameEngine.Runtime.Windows.PlacedMeshes","members":{"AssetPath":"Assets/tri.glb","PlacementsPath":"Assets/places.cgeplaces"}}
            ]}}
            """;
        Assert.Empty(Target.MeshAssets(Text));
        var Geometry=Target.Read(Text,Path=>Path=="Assets/tri.glb"?Model:null,CancellationToken.None,Path=>Path=="Assets/places.cgeplaces"?Bytes:null);
        Assert.Equal(0,Geometry.MissingAssets);
        Assert.Equal(6,Geometry.Vertices.Length/Target.VertexStride);
        Assert.Equal(new Vector3(2,0,0),new(Geometry.Vertices[0],Geometry.Vertices[1],Geometry.Vertices[2]));
        Assert.Equal(new Vector3(3,0,0),new(Geometry.Vertices[Target.VertexStride],Geometry.Vertices[Target.VertexStride+1],Geometry.Vertices[Target.VertexStride+2]));
        var Second=3*Target.VertexStride;
        Assert.Equal(new Vector3(-3,4,5),new(Geometry.Vertices[Second],Geometry.Vertices[Second+1],Geometry.Vertices[Second+2]));
        Assert.Equal(new Vector3(-1,4,5),new(Geometry.Vertices[Second+Target.VertexStride],Geometry.Vertices[Second+Target.VertexStride+1],Geometry.Vertices[Second+Target.VertexStride+2]));
        // ResolveBytes が null または不正な配置データはクラッシュせず MissingAssets に計上する。
        var Missing=Target.Read(Text,Path=>Path=="Assets/tri.glb"?Model:null,CancellationToken.None,_=>null);
        Assert.Equal(1,Missing.MissingAssets);
        Assert.Empty(Missing.Vertices);
        byte[] MakePlace(float[] Values){
            var Buf=new byte[Values.Length*sizeof(float)];
            for(var I=0;I<Values.Length;I++){System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(Buf.AsSpan(I*sizeof(float)),Values[I]);}
            return Buf;
        }
        foreach(var Bad in new byte[][]{[0],new byte[39],new byte[41],
            MakePlace([float.NaN,0,0,0,0,0,1,1,1,1]),
            MakePlace([0,0,0,0,0,0,1,float.PositiveInfinity,1,1]),
            MakePlace([0,0,0,0,0,0,0,1,1,1])}){
            var Invalid=Target.Read(Text,Path=>Path=="Assets/tri.glb"?Model:null,CancellationToken.None,_=>Bad);
            Assert.Equal(1,Invalid.MissingAssets);
            Assert.Empty(Invalid.Vertices);
        }
        var Empty=Target.Read(Text,Path=>Path=="Assets/tri.glb"?Model:null,CancellationToken.None,_=>[]);
        Assert.Equal(0,Empty.MissingAssets);
        Assert.Empty(Empty.Vertices);
    }
}
