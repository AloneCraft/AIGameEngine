using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Import.Gltf;

namespace AIGameEngine.Tests.Authoring;

public sealed class DccModelOptimizerTests:IDisposable{
    private readonly string Game=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"cge-optimize-"+Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()=>Directory.Delete(this.Game,recursive:true);

    private string Full(string Relative)=>Path.Combine(this.Game,Relative);

    /// <summary>左右で材質が違う、なだらかな起伏のある板。</summary>
    private static byte[] Hill(float Scale,bool WithBones){
        const int Side=33;
        var Model=new DccGlbFile();
        var Primitives=new JsonArray();
        for(var Half=0;Half<2;Half++){
            var Positions=new Vector3[Side*Side];
            var Uvs=new Vector2[Side*Side];
            for(var Index=0;Index<Positions.Length;Index++){
                var (X,Z)=(Index%Side/(float)(Side-1)+Half,Index/Side/(float)(Side-1));
                Positions[Index]=new Vector3(X,0.1f*MathF.Sin(X*3f)*MathF.Cos(Z*3f),Z)*Scale;
                Uvs[Index]=new(X,Z);
            }
            var Indices=new List<int>();
            for(var Row=0;Row<Side-1;Row++){
                for(var Column=0;Column<Side-1;Column++){
                    var First=Row*Side+Column;
                    Indices.AddRange([First,First+Side,First+1,First+1,First+Side,First+Side+1]);
                }
            }
            int[] Corners=[..Indices];
            var Attributes=new JsonObject{["POSITION"]=Model.AddVectors(Positions),["NORMAL"]=Model.AddVectors(DccCharacterModel.Smooth(Positions,Corners)),["TEXCOORD_0"]=Model.AddVectors(Uvs)};
            if(WithBones){
                Attributes["JOINTS_0"]=Model.AddJoints([..Positions.SelectMany(static _=>new ushort[]{0,0,0,0})]);
                Attributes["WEIGHTS_0"]=Model.AddVectors([..Positions.Select(static _=>new Vector4(1f,0f,0f,0f))]);
            }
            Primitives.Add((JsonNode)new JsonObject{["attributes"]=Attributes,["indices"]=Model.AddIndices(Corners),["material"]=Half});
            Model.Add("materials",new JsonObject{["name"]="材質"+Half});
        }
        Model.Add("meshes",new JsonObject{["primitives"]=Primitives});
        var Node=new JsonObject{["mesh"]=0};
        Model.Add("nodes",Node);
        if(WithBones){
            Node["skin"]=0;
            Model.Add("nodes",new JsonObject{["name"]="骨"});
            Model.Add("skins",new JsonObject{["joints"]=new JsonArray(1),["inverseBindMatrices"]=Model.AddMatrices([Matrix4x4.Identity])});
        }
        Model.Add("scenes",new JsonObject{["nodes"]=WithBones?new JsonArray(0,1):new JsonArray(0)});
        Model.Root["scene"]=0;
        return Model.ToBytes();
    }

    private string Put(string Relative,byte[] Bytes){
        Directory.CreateDirectory(Path.GetDirectoryName(this.Full(Relative))!);
        File.WriteAllBytes(this.Full(Relative),Bytes);
        return Relative;
    }

    [Fact,Trait("Category","Unit")]
    public void Run(){
        {
            //三角形が減り、材質の数と大きさは変わらない。元のファイルも変わらない
            var Source=this.Full(this.Put("Assets/丘.glb",Hill(1f,WithBones:false)));
            var Before=File.ReadAllBytes(Source);
            var Result=DccModelOptimizer.Run(Source,0.25f,100);
            Assert.Equal(Before,File.ReadAllBytes(Source));
            Assert.Equal(4096,Result.Before.Triangles);
            Assert.InRange(Result.After.Triangles,1,1600);
            Assert.True(Result.After.Bytes<Result.Before.Bytes);
            Assert.Equal(Result.After,DccModelOptimizer.Measure(Result.Glb));
            var (Old,New)=(DccCharacterModel.Parse(Before,""),DccCharacterModel.Parse(Result.Glb,""));
            Assert.Equal(Old.Parts.Select(static Part=>Part.Material),New.Parts.Select(static Part=>Part.Material));
            Assert.InRange(Vector3.Distance(Old.Minimum,New.Minimum),0f,0.02f);
            Assert.InRange(Vector3.Distance(Old.Maximum,New.Maximum),0f,0.02f);
            //材質の境目の頂点は、両側で同じまま残る
            HashSet<Vector3> Edge(int Part)=>[..New.Parts[Part].Positions.Where(static Place=>Place.X==1f)];
            Assert.Equal(33,Edge(0).Count);
            Assert.Equal(Edge(0),Edge(1));
            //当たり判定は、頼んだ数より多くならず、上を向いたまま
            Assert.InRange(Result.CollisionTriangles,1,100);
            var Shape=Assert.Single(DccCharacterModel.Parse(Result.Collision!,"").Parts);
            Assert.All(Shape.Normals,static Normal=>Assert.True(Normal.Y>0f));
            Assert.All(New.Parts.SelectMany(static Part=>Part.Normals),static Normal=>Assert.True(Normal.Y>0f));
        }
        {
            //大きさの違う同じ形は、同じくらい減る
            var Small=DccModelOptimizer.Run(this.Full(this.Put("Assets/小.glb",Hill(0.01f,WithBones:false))),0.25f,0);
            var Large=DccModelOptimizer.Run(this.Full(this.Put("Assets/大.glb",Hill(100f,WithBones:false))),0.25f,0);
            Assert.InRange(Small.After.Triangles/(float)Large.After.Triangles,0.9f,1.1f);
            Assert.Null(Small.Collision);
        }
        {
            //骨のある形は、骨と重みが残り、動かない当たり判定は作らない
            var Result=DccModelOptimizer.Run(this.Full(this.Put("Assets/骨.glb",Hill(1f,WithBones:true))),0.25f,100);
            var Model=DccCharacterModel.Parse(Result.Glb,"");
            Assert.NotNull(Model.Skeleton);
            Assert.All(Model.Parts,static Part=>Assert.Equal(Part.Positions.Length*4,Part.Weights.Length));
            Assert.Null(Result.Collision);
            Assert.NotEmpty(Result.Notes);
        }
        {
            Assert.Throws<ArgumentOutOfRangeException>(()=>DccModelOptimizer.Run(this.Full("Assets/丘.glb"),0f,100));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void SaveOptimizedModel(){
        var Source=this.Put("Assets/丘.glb",Hill(1f,WithBones:false));
        var Recipe=new DccModelOptimizeRecipe{Name="丘_軽い",Source=Source,Ratio=0.3f,CollisionTriangles=100};
        var Result=DccModelOptimizer.Run(this.Full(Source),Recipe.Ratio,Recipe.CollisionTriangles);
        var Saved=DccAssetBridge.SaveOptimizedModel(this.Game,Recipe,Result);
        {
            //ゲームの読み手で読め、設定も同じまま開ける
            Assert.True(GltfImporter.ImportScene(this.Full(Saved.ModelPath)).Success);
            Assert.True(GltfImporter.ImportScene(this.Full(Saved.CollisionPath)).Success);
            Assert.Equal(Recipe.ToJson(),DccModelOptimizeRecipe.ReadJson(File.ReadAllText(this.Full(Saved.RecipePath))).ToJson());
            DccAssetBridge.SaveOptimizedModel(this.Game,Recipe,Result);
        }
        {
            //手で直した物は上書きしない
            File.WriteAllText(this.Full(Saved.ModelPath),"人が直した");
            Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveOptimizedModel(this.Game,Recipe,Result));
            Assert.Equal("人が直した",File.ReadAllText(this.Full(Saved.ModelPath)));
        }
        {
            //元のモデルと同じ場所には書かない
            var Same=new DccModelOptimizeRecipe{Name="元",Source=this.Put("Assets/Models/元.glb",Hill(1f,WithBones:false))};
            Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveOptimizedModel(this.Game,Same,Result));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void SwapModel(){
        const string Scene="""
            {"schemaVersion":3,"root":{"id":"a","name":"場面","components":[],"children":[
            {"id":"b","name":"丘","components":[{"type":"AIGameEngine.Runtime.Windows.StaticMesh","members":{"AssetPath":"Assets/丘.glb"}},{"type":"AIGameEngine.Runtime.Physics.StaticMeshCollider","members":{}}],"children":[]},
            {"id":"c","name":"人","components":[{"type":"動き","members":{"Clips":["Assets/丘.glb:歩く","Assets/丘.glbx"]}}],"children":[]}]}}
            """;
        var (Text,Count)=SceneEditing.SwapModel(new("Scenes/Main.json",Scene,""),"Assets/丘.glb","Assets/軽い.glb","Assets/当たり.glb");
        Assert.Equal(2,Count);
        var Children=JsonNode.Parse(Text)!["root"]!["children"]!;
        Assert.Equal("Assets/軽い.glb",(string?)Children[0]!["components"]![0]!["members"]!["AssetPath"]);
        Assert.Equal("Assets/当たり.glb",(string?)Children[0]!["components"]![1]!["members"]!["CollisionMeshPath"]);
        Assert.Equal("Assets/軽い.glb:歩く",(string?)Children[1]!["components"]![0]!["members"]!["Clips"]![0]);
        Assert.Equal("Assets/丘.glbx",(string?)Children[1]!["components"]![0]!["members"]!["Clips"]![1]);
        {
            //2 回置いても増えず、当たりは初めの物のまま
            var First=SceneEditing.PlaceWithCollision(new("Scenes/Main.json",Text,""),"軽い丘","Assets/別.glb","Assets/当たり.glb");
            var Second=SceneEditing.PlaceWithCollision(new("Scenes/Main.json",First.Text,""),"軽い丘","Assets/別.glb","Assets/他.glb");
            Assert.Equal(First,Second);
        }
    }
}
