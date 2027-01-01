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
        // 物の色をインスタンスと InstanceBuffer の両方から確認する。
        static Vector3 ColorOf(string Text,string Id){
            var Geometry=Target.Read(Text,static _=>null,CancellationToken.None);
            var NodeIndex=Array.IndexOf(Geometry.Nodes,Id);
            var InstIdx=Array.FindIndex(Geometry.Instances,Inst=>Inst.NodeIndex==NodeIndex);
            Assert.True(InstIdx>=0);
            var Color=Geometry.Instances[InstIdx].Color;
            var At=InstIdx*Target.InstanceStride+16;
            Assert.Equal(Color,new Vector3(Geometry.InstanceBuffer[At],Geometry.InstanceBuffer[At+1],Geometry.InstanceBuffer[At+2]));
            return Color;
        }
        {
            // 横スクロール見本の地面と草の色。同じ Box メッシュは 1 つに共有し、1 バッチで 2 インスタンス描画する。
            var Text=Scene(Node("root","",Node("ground",Mesh+","+Paint("""{"ColorR":0.35,"ColorG":0.2,"ColorB":0.08,"Roughness":0.9}"""))+","+
                Node("grass",Mesh+","+Paint("""{"ColorR":0.15,"ColorG":0.55,"ColorB":0.1,"Roughness":0.9}"""))));
            Assert.Equal(new(.35f,.2f,.08f),ColorOf(Text,"ground"));
            Assert.Equal(new(.15f,.55f,.1f),ColorOf(Text,"grass"));
            var Shared=Target.Read(Text,static _=>null,CancellationToken.None);
            Assert.Single(Shared.Meshes);
            Assert.Equal(2,Shared.Instances.Length);
            Assert.Single(Shared.Batches);
            Assert.Equal(2,Shared.Batches[0].InstanceCount);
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
        {
            // 地形は描く形と同じ場所で選べて、視点を寄せられる。全体の大きさには含めない。
            const string Ground="""{"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":0,"U":0,"F":500}}},{"type":"AIGameEngine.Runtime.Windows.Terrain","members":{"Shape":"Sphere","SizeMeters":100}}""";
            var Geometry=Target.Read(Scene(Node("root","",Node("box",Mesh)+","+Node("star",Ground))),static _=>null,CancellationToken.None);
            Assert.Equal("star",Geometry.Pick(Vector3.Zero,Vector3.UnitZ,new HashSet<int>{Array.IndexOf(Geometry.Nodes,"box")}));
            var Hit=Geometry.PickPosition(Vector3.Zero,Vector3.UnitZ,new HashSet<int>{Array.IndexOf(Geometry.Nodes,"box")});
            Assert.InRange(Hit!.Value.Z,399f,402f);
            Assert.True(Geometry.TryNodeBounds("star",out var Center,out var Radius));
            Assert.InRange(Center.Z,499f,501f);
            Assert.InRange(Radius,100f,180f);
            Assert.InRange(Geometry.Radius,.5f,2f);
        }
    }

    [Fact,Trait("Category","Unit")]public void ReadPlacedMeshesAndPick(){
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
        // メッシュは 1 回だけ登録され、2 インスタンスを 1 バッチで描く。
        Assert.Single(Geometry.Meshes);
        Assert.Equal(2,Geometry.Instances.Length);
        Assert.Single(Geometry.Batches);
        Assert.Equal(2,Geometry.Batches[0].InstanceCount);
        Assert.Equal(2,Geometry.TriangleCount);
        // インスタンス行列の検証（位置・スケール）。
        var FirstWorld=Geometry.Instances[0].World;
        Assert.Equal(new Vector3(2,0,0),Vector3.Transform(Vector3.Zero,FirstWorld));
        Assert.Equal(new Vector3(3,0,0),Vector3.Transform(new Vector3(1,0,0),FirstWorld));
        var SecondWorld=Geometry.Instances[1].World;
        Assert.Equal(new Vector3(-3,4,5),Vector3.Transform(Vector3.Zero,SecondWorld));
        Assert.Equal(new Vector3(-1,4,5),Vector3.Transform(new Vector3(1,0,0),SecondWorld));
        // ピッキングがスケール済みインスタンスに正しく命中し、ワールド距離が正しいこと。
        Assert.Equal("root",Geometry.Pick(new(-2.5f,4.5f,0),Vector3.UnitZ));
        var Hit=Geometry.PickPosition(new(-2.5f,4.5f,0),Vector3.UnitZ);
        Assert.NotNull(Hit);
        Assert.True(Vector3.Distance(new(-2.5f,4.5f,5),Hit!.Value)<1e-4f,$"Unexpected hit: {Hit}");
        Assert.Null(Geometry.Pick(new(100,100,0),Vector3.UnitZ));
        // ResolveBytes が null または不正な配置データはクラッシュせず MissingAssets に計上し、実メッシュなし（仮マーカー表示）になる。
        var Missing=Target.Read(Text,Path=>Path=="Assets/tri.glb"?Model:null,CancellationToken.None,_=>null);
        Assert.Equal(1,Missing.MissingAssets);
        Assert.True(Missing.IsPlaceholder);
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
            Assert.True(Invalid.IsPlaceholder);
        }
        var Empty=Target.Read(Text,Path=>Path=="Assets/tri.glb"?Model:null,CancellationToken.None,_=>[]);
        Assert.Equal(0,Empty.MissingAssets);
        Assert.True(Empty.IsPlaceholder);
        // ゼロスケールは行列式 0 としてスキップされる。
        var ZeroScale=Target.Read(Text,Path=>Path=="Assets/tri.glb"?Model:null,CancellationToken.None,_=>MakePlace([0,0,0,0,0,0,1,0,0,0]));
        Assert.Equal(0,ZeroScale.MissingAssets);
        Assert.True(ZeroScale.IsPlaceholder);
    }

    [Fact,Trait("Category","Unit")]public void ReadMeshlessPlaceholders(){
        // 実メッシュを持たない各種 JSON でも、役割に応じた仮マーカーが表示され、空画面にならないこと。
        var Cases=new (string Json,string ExpectedPart)[]{
            ("""{"root":{"id":"r","children":[{"id":"c","components":[{"type":"AIGameEngine.Runtime.Audio.AudioSource","members":{}}]}]}}""","AudioSource"),
            ("""{"root":{"id":"r","children":[{"id":"c","components":[{"type":"AIGameEngine.Runtime.Windows.StaticMesh","members":{}}]}]}}""","StaticMesh"),
            ("""{"root":{"id":"r","children":[{"id":"c","components":[{"type":"AIGameEngine.Runtime.Lighting.SpotLight","members":{}}]}]}}""","SpotLight"),
            ("""{"root":{"id":"r","children":[{"id":"c","components":[{"type":"AIGameEngine.Runtime.Windows.Camera","members":{}}]}]}}""","Camera"),
            ("""{"root":{"id":"r","children":[{"id":"c","components":[{"type":"UE見本.UE.UE粒子","members":{}}]}]}}""","UE粒子"),
            ("""{"root":{"id":"r","children":[{"id":"c","components":[{"type":"AIGameEngine.Runtime.Windows.WorldText","members":{}}]}]}}""","WorldText"),
            ("""{"root":{"id":"r","components":[{"type":"AIGameEngine.Entities.Transform","members":{}}]}}""",""),
        };
        foreach(var (Json,ExpectedPart) in Cases){
            var G=Target.Read(Json,static _=>null,CancellationToken.None);
            Assert.True(G.HasGeometry,$"Missing placeholder geometry for {ExpectedPart}");
            Assert.True(G.IsPlaceholder);
            Assert.NotEmpty(G.Meshes);
            Assert.NotEmpty(G.Batches);
            if(ExpectedPart.Length>0){Assert.Contains(ExpectedPart,G.PlaceholderSummary);}
        }
    }

    [Fact,Trait("Category","Unit")]public void PortableIndexPacking(){
        var Small=AIGameEngine.Runtime.Windows.PortableMeshData.Create(
            [new(0,0,0),new(1,0,0),new(0,1,0)],[Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ],[0u,1u,2u]);
        Assert.NotNull(Small.Indices16);
        Assert.Equal(3,Small.Indices16!.Length);
        // 奇数要素の uint16 インデックス列でも 4 バイト倍数へパディングされること。
        var Raw=System.Runtime.InteropServices.MemoryMarshal.AsBytes(Small.Indices16.AsSpan());
        Assert.Equal(6,Raw.Length);
        var Padded=(Raw.Length+3)&~3;
        Assert.Equal(8,Padded);
    }

    [Fact,Trait("Category","Unit")]public void CameraFlightMovesAlongPitch(){
        // Pitch=0（水平）では 4 引数版と 5 引数版が一致し、Y 方向移動は 0。
        var Flat=AIGameEngine.Studio.CameraFlight.Step(AIGameEngine.Studio.FlightKeys.Forward,0,.05f,10);
        var Flat5=AIGameEngine.Studio.CameraFlight.Step(AIGameEngine.Studio.FlightKeys.Forward,0,0,.05f,10);
        Assert.True(Vector3.Distance(Flat,Flat5)<1e-6f);
        Assert.Equal(0,Flat.Y,5);
        // Pitch > 0（下向き）では W で斜め下前方へ進む。
        var Down=AIGameEngine.Studio.CameraFlight.Step(AIGameEngine.Studio.FlightKeys.Forward,0,MathF.PI/4,.05f,10);
        Assert.True(Down.Y<0&&Down.Z>0);
        Assert.True(MathF.Abs(Down.Length()-0.5f)<1e-5f);
        // Pitch < 0（上向き）では W で斜め上前方へ進む。
        var Up=AIGameEngine.Studio.CameraFlight.Step(AIGameEngine.Studio.FlightKeys.Forward,0,-MathF.PI/4,.05f,10);
        Assert.True(Up.Y>0&&Up.Z>0);
        Assert.True(MathF.Abs(Up.Length()-0.5f)<1e-5f);
        // 斜め（Yaw + Pitch）でも速度ベクトル長が一定であること。
        var Diag=AIGameEngine.Studio.CameraFlight.Step(AIGameEngine.Studio.FlightKeys.Forward|AIGameEngine.Studio.FlightKeys.Right,MathF.PI/3,-0.4f,.05f,10);
        Assert.True(MathF.Abs(Diag.Length()-0.5f)<1e-5f);
    }

    [Fact,Trait("Category","Unit")]public void ReadParticleBurst(){
        var Model=new AIGameEngine.Import.Gltf.ImportedScene{
            Meshes=[new(){Positions=[new(0,0,0),new(1,0,0),new(0,1,0)],Normals=[Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ],Tangents=[],Uvs=[],Indices=[0,1,2]}],
            Materials=[new(){BaseColorFactor=Vector4.One,MetallicFactor=0,RoughnessFactor=0.5f}],
            Nodes=[new(){Name="root",WorldTransform=Matrix4x4.Identity,MeshIndex=0,MaterialIndex=0}],
            Lights=[]
        };
        const string WithAsset="""{"root":{"id":"r","components":[{"type":"AIGameEngine.Runtime.Windows.ParticleBurst","members":{"AssetPath":"Assets/Cursor/SM_CursorMesh.glb","Count":1,"StartScale":2}}]}}""";
        var G=Target.Read(WithAsset,Path=>Path=="Assets/Cursor/SM_CursorMesh.glb"?Model:null,CancellationToken.None);
        Assert.True(G.HasGeometry);
        Assert.False(G.IsPlaceholder);
        Assert.Equal(0,G.MissingAssets);
        Assert.Single(G.Instances);
        Assert.Equal(2,G.Instances[0].World.M11,5);

        const string WithShape="""{"root":{"id":"r","components":[{"type":"AIGameEngine.Runtime.Windows.ParticleBurst","members":{"Shape":"Box","Count":2,"StartScale":0.5}}]}}""";
        var ShapeG=Target.Read(WithShape,static _=>null,CancellationToken.None);
        Assert.True(ShapeG.HasGeometry);
        Assert.False(ShapeG.IsPlaceholder);
        Assert.Equal(0,ShapeG.MissingAssets);
        Assert.Single(ShapeG.Instances);
        Assert.Equal(0.5f,ShapeG.Instances[0].World.M11,5);

        const string ZeroCount="""{"root":{"id":"r","components":[{"type":"AIGameEngine.Runtime.Windows.ParticleBurst","members":{"AssetPath":"Assets/Cursor/SM_CursorMesh.glb","Count":0}}]}}""";
        var ZeroG=Target.Read(ZeroCount,Path=>Path=="Assets/Cursor/SM_CursorMesh.glb"?Model:null,CancellationToken.None);
        Assert.True(ZeroG.IsPlaceholder);
    }

    [Fact,Trait("Category","Unit")]public void ReadMeshMaterialsAndSurfaceDefaults(){
        var Model=new AIGameEngine.Import.Gltf.ImportedScene{
            Meshes=[new(){Positions=[new(0,0,0),new(1,0,0),new(0,1,0)],Normals=[Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ],Tangents=[],Uvs=[],Indices=[0,1,2]}],
            Materials=[new(){BaseColorFactor=new(0,0,0,1),MetallicFactor=0,RoughnessFactor=0.5f}],
            Nodes=[new(){Name="wall",WorldTransform=Matrix4x4.Identity,MeshIndex=0,MaterialIndex=0}],
            Lights=[]
        };
        const string Scene="""
            {"root":{"id":"root","children":[
              {"id":"a","components":[
                {"type":"AIGameEngine.Runtime.Windows.StaticMesh","members":{"AssetPath":"Assets/wall.glb"}},
                {"type":"AIGameEngine.Runtime.Windows.MeshMaterials","members":{"Paths":"Assets/demo.material.json"}}
              ]},
              {"id":"b","components":[
                {"type":"AIGameEngine.Runtime.Windows.StaticMesh","members":{"AssetPath":"Assets/wall.glb"}},
                {"type":"AIGameEngine.Runtime.Windows.MeshMaterials","members":{"Paths":"Assets/demo.material.json?Colour=0.2,0.4,0.8"}}
              ]},
              {"id":"c","components":[
                {"type":"AIGameEngine.Runtime.Windows.StaticMesh","members":{"AssetPath":"Assets/wall.glb"}},
                {"type":"AIGameEngine.Runtime.Windows.MeshMaterials","members":{"Paths":"Assets/plain.material.json"}}
              ]}
            ]}}
            """;
        var Files=new Dictionary<string,byte[]>(StringComparer.Ordinal){
            ["Assets/demo.material.json"]="""{"ColorR":0,"ColorG":0,"ColorB":0,"Program":"Assets/demo.cgesurface"}"""u8.ToArray(),
            ["Assets/demo.cgesurface"]="""
                //@value V0 "Colour" = 0.9,0.8,0.7,1
                void MaterialSurface(MaterialInputs m, inout MaterialOutputs o) { o.BaseColor = (V0).xyz; }
                """u8.ToArray(),
            ["Assets/plain.material.json"]="""{"ColorR":0.1,"ColorG":0.5,"ColorB":0.3}"""u8.ToArray(),
        };
        var G=Target.Read(Scene,Path=>Path=="Assets/wall.glb"?Model:null,CancellationToken.None,Path=>Files.GetValueOrDefault(Path));
        Vector3 ColorOf(string Id){
            var NodeIdx=Array.IndexOf(G.Nodes,Id);
            return G.Instances.Single(I=>I.NodeIndex==NodeIdx).Color;
        }
        Assert.Equal(new(0.9f,0.8f,0.7f),ColorOf("a"));
        Assert.Equal(new(0.2f,0.4f,0.8f),ColorOf("b"));
        Assert.Equal(new(0.1f,0.5f,0.3f),ColorOf("c"));
    }

    [Fact,Trait("Category","Unit")]public void TryNodeBounds(){
        const string Scene="""
            {"root":{"id":"root","children":[
              {"id":"group","children":[
                {"id":"a","components":[
                  {"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":0,"U":0,"F":0}}},
                  {"type":"AIGameEngine.Runtime.Windows.PrimitiveMesh","members":{"Type":"Box"}}
                ]},
                {"id":"b","components":[
                  {"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":4,"U":0,"F":0}}},
                  {"type":"AIGameEngine.Runtime.Windows.PrimitiveMesh","members":{"Type":"Box"}}
                ]}
              ]},
              {"id":"empty","components":[
                {"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":10,"U":2,"F":-3}}}
              ]}
            ]}}
            """;
        var G=Target.Read(Scene,static _=>null,CancellationToken.None);
        Assert.True(G.TryNodeBounds("a",out var CenterA,out var RadiusA));
        Assert.Equal(Vector3.Zero,CenterA);
        Assert.True(RadiusA>0.5f);
        Assert.True(G.TryNodeBounds("group",out var CenterGroup,out var RadiusGroup));
        Assert.Equal(new Vector3(2,0,0),CenterGroup);
        Assert.True(RadiusGroup>RadiusA);
        Assert.False(G.TryNodeBounds("empty",out _,out _));
        Assert.False(G.TryNodeBounds("missing",out _,out _));
    }
}
