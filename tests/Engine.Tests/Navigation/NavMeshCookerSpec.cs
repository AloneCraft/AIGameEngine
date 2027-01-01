using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Cooking;
using AIGameEngine.Navigation;
using AIGameEngine.Navigation.Cook;
using AIGameEngine.Numerics;
using Xunit;
namespace NavMeshCookerTests;
/// <summary>物理で当たる動かない物を、道の面も避けること。床は一辺 12m、上の面が高さ 0。歩く人は (-4,0,0) から (4,0,0) へ行く。</summary>
public sealed class NavMeshCookerSpec:IDisposable{
    private const string Physics="AIGameEngine.Runtime.Physics.";
    private const string Windows="AIGameEngine.Runtime.Windows.";
    private const string Cube="""{"convex":[{"vertices":[-0.5,-0.5,-0.5,0.5,-0.5,-0.5,0.5,0.5,-0.5,-0.5,0.5,-0.5,-0.5,-0.5,0.5,0.5,-0.5,0.5,0.5,0.5,0.5,-0.5,0.5,0.5]}]}""";
    private readonly string Root=Directory.CreateTempSubdirectory("道の面").FullName;
    public void Dispose()=>Directory.Delete(this.Root,recursive:true);
    private static JsonObject Vector(double R,double U,double F)=>new(){["R"]=R,["U"]=U,["F"]=F};
    private static JsonObject Part(string Type,params (string Name,JsonNode Value)[]Members){
        var Values=new JsonObject();
        foreach(var (Name,Value) in Members){Values[Name]=Value;}
        return new(){["type"]=Type,["members"]=Values};
    }
    private static JsonObject Node(string Name,JsonObject Position,JsonObject Scale,params JsonObject[]Parts)=>new(){
        ["id"]=Name,["name"]=Name,["children"]=new JsonArray(),
        ["components"]=new JsonArray([Part("AIGameEngine.Entities.Transform",("Position",Position),("Scale",Scale)),.. Parts]),
    };
    private static JsonObject Solid()=>Part(Physics+"StaticMeshCollider");
    private static JsonObject Floor()=>Node("床",Vector(0,-0.5,0),Vector(12,1,12),Part(Physics+"Collider"));
    private void Write(string Path_,byte[]Bytes){
        var Full=Path.Combine(this.Root,Path_);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllBytes(Full,Bytes);
    }
    private void WritePlaces(string Path_,params float[]Values){
        var Bytes=new byte[Values.Length*sizeof(float)];
        for(var Index=0;Index<Values.Length;Index++){BinaryPrimitives.WriteSingleLittleEndian(Bytes.AsSpan(Index*sizeof(float)),Values[Index]);}
        this.Write(Path_,Bytes);
    }
    private CookResult Bake(params JsonObject[]Nodes){
        var Bounds=Node("範囲",Vector(0,2,0),Vector(1,1,1),Part("AIGameEngine.Navigation.NavMeshBounds",("Id","Room"),("HalfExtents",Vector(6,3,6))));
        // 範囲は最後に置く。先に読んだ物も、範囲に入るかを正しく選べること。
        var Scene=new JsonObject{["schemaVersion"]=3,["namespace"]="Rooms",["className"]="Room",["startupOrder"]=0,
            ["root"]=new JsonObject{["id"]="room",["name"]="room",["components"]=new JsonArray(),["children"]=new JsonArray([.. Nodes,Bounds])}};
        this.Write("Scenes/Room.json",JsonSerializer.SerializeToUtf8Bytes(Scene));
        return new NavMeshCooker().Cook(new(Path.Combine(this.Root,"Scenes/Room.json"),Path.Combine(this.Root,"out"),this.Root));
    }
    private NavMesh Read(CookResult Result){
        Assert.True(Result.Succeeded,string.Join("\n",Result.Messages));
        Assert.True(NavMesh.TryRead(File.ReadAllBytes(Path.Combine(this.Root,"out",Assert.Single(Result.Outputs))),out var Mesh,out var Error),Error);
        return Mesh!;
    }
    /// <summary>道が、点 (<paramref name="R"/>,<paramref name="F"/>) へ一番近づく距離。</summary>
    private static double Clearance(NavMesh Mesh,double R=0,double F=0){
        static Logical.Vector3 At(int R)=>new(LogicalScalar.FromInt64(R),LogicalScalar.Zero,LogicalScalar.Zero);
        Assert.True(Mesh.TryFindRoute(At(-4),At(4),out var Route));
        Assert.False(Route.IsPartial);
        var Nearest=double.MaxValue;
        var (FromR,FromF)=(-4d,0d);
        foreach(var Point in Route.Points){
            Assert.True(Point.TryToSingle(out var To));
            var (AlongR,AlongF)=(To.X-FromR,To.Z-FromF);
            var Length=AlongR*AlongR+AlongF*AlongF;
            var Part=0d;
            if(Length>0){Part=Math.Clamp(((R-FromR)*AlongR+(F-FromF)*AlongF)/Length,0,1);}
            Nearest=Math.Min(Nearest,Math.Sqrt(Math.Pow(FromR+AlongR*Part-R,2)+Math.Pow(FromF+AlongF*Part-F,2)));
            (FromR,FromF)=(To.X,To.Z);
        }
        return Nearest;
    }
    private static void Avoids(NavMesh Mesh,double Radius,string Name)=>Assert.True(Clearance(Mesh)>=Radius,$"{Name}: 道が {Clearance(Mesh):F2}m まで近づく。{Radius:F2}m 以上離れるはず。");
    [Fact,Trait("Category","Unit")]public void Cook(){
        {
            //何も無ければ、まっすぐ通る
            Assert.Equal(0,Clearance(this.Read(this.Bake(Floor()))),0.2);
        }
        {
            //並べた物は、1 つずつ避ける。裏返しの大きさ、親の移動、範囲の外の物も扱う
            this.Write("Assets/Box.json",System.Text.Encoding.UTF8.GetBytes(Cube));
            this.WritePlaces("Assets/Trees.cgeplaces",0,0,0, 0,0,0,1, 2,4,2, 100,0,0, 0,0,0,1, 2,4,2, 2,0,0, 0,0,0,1, -2,4,2);
            JsonObject Trees(params JsonObject[]More)=>Node("木",Vector(-1,2,0),Vector(1,1,1),[Part(Windows+"PlacedMeshes",("AssetPath","Assets/Tree.glb"),("PlacementsPath","Assets/Trees.cgeplaces")),.. More]);
            var Mesh=this.Read(this.Bake(Floor(),Trees(Part(Physics+"StaticMeshCollider",("CollisionMeshPath","Assets/Box.json")))));
            Assert.True(Clearance(Mesh,-1)>=1,$"{Clearance(Mesh,-1)}");
            Assert.True(Clearance(Mesh,1)>=1,$"{Clearance(Mesh,1)}");
            //当たりの無い並べた物は、物理と同じく通れる
            Assert.Equal(0,Clearance(this.Read(this.Bake(Floor(),Trees()))),0.2);
        }
        {
            //基本の形。箱の底は床と重なるので、内側の床は歩ける面に残らない
            foreach(var (Type,Scale,Radius) in new[]{("Box",Vector(2,4,2),1d),("Cylinder",Vector(2,2,2),0.9),("Capsule",Vector(2,2,2),0.9),("Cone",Vector(3,2,3),0.9),("Sphere",Vector(4,4,4),1.2)}){
                var Mesh=this.Read(this.Bake(Floor(),Node(Type,Vector(0,2,0),Scale,Part(Windows+"PrimitiveMesh",("Type",Type)),Solid())));
                Avoids(Mesh,Radius,Type);
                if(Type=="Box"){
                    //範囲の底は -1m で、1 段は 0.1m。床は 10 段目
                    var Centre=Mesh.GridWidth/2;
                    Assert.DoesNotContain(Mesh.Polygons,Polygon=>Polygon.MinX<=Centre&&Polygon.MaxX>Centre&&Polygon.MinZ<=Centre&&Polygon.MaxZ>Centre&&Polygon.Y<15);
                }
            }
            //種類を書かない板は、床になる
            Assert.Equal(0,Clearance(this.Read(this.Bake(Node("板",Vector(0,0,0),Vector(12,1,12),Part(Windows+"PrimitiveMesh"),Solid())))),0.2);
        }
        {
            //球、カプセル、ファイルに書いた凸の形の当たり
            this.Write("Assets/Box.json",System.Text.Encoding.UTF8.GetBytes(Cube));
            foreach(var (Shape,More) in new (string,(string,JsonNode)[])[]{("Sphere",[("Radius",1.5)]),("Capsule",[("Radius",1),("HalfHeight",1)]),("Capsule",[("Radius",1.5),("HalfHeight",0)])}){
                Avoids(this.Read(this.Bake(Floor(),Node(Shape,Vector(0,1,0),Vector(1,1,1),Part(Physics+"Collider",[("Shape",Shape),.. More])))),0.9,Shape);
            }
            foreach(var Shape in new[]{"ConvexAsset","Compound"}){
                Avoids(this.Read(this.Bake(Floor(),Node(Shape,Vector(0,1,0),Vector(2,4,2),Part(Physics+"Collider",("Shape",Shape),("Asset","Assets/Box.json"))))),1,Shape);
            }
        }
        {
            //読めない当たりは、必ず知らせる
            var Result=this.Bake(Floor(),
                Node("番号の形",Vector(0,1,0),Vector(1,1,1),Part(Physics+"Collider",("Shape","ConvexAsset"),("Asset","hull"))),
                Node("地形",Vector(0,1,0),Vector(1,1,1),Part(Windows+"TerrainCollider")),
                Node("絵の壁",Vector(0,1,0),Vector(1,1,1),Part(Windows+"TileMapCollider")));
            Assert.True(Result.Succeeded);
            Assert.Contains(Result.Messages,static Message=>Message.Contains("warning NAV008")&&Message.Contains("番号の形"));
            Assert.Contains(Result.Messages,static Message=>Message.Contains("warning NAV015")&&Message.Contains("地形"));
            Assert.Contains(Result.Messages,static Message=>Message.Contains("warning NAV015")&&Message.Contains("絵の壁"));
        }
        {
            //置き方のファイルが無い、壊れている、形の名前が違うときは、失敗にする
            JsonObject Trees(string Places)=>Node("木",Vector(0,0,0),Vector(1,1,1),Part(Windows+"PlacedMeshes",("AssetPath","Assets/Box.json"),("PlacementsPath",Places)),Solid());
            this.Write("Assets/Short.cgeplaces",[1,2,3]);
            var Missing=this.Bake(Floor(),Trees("Assets/None.cgeplaces"));
            Assert.False(Missing.Succeeded);
            Assert.Contains("NAV003",Missing.Messages[0]);
            var Broken=this.Bake(Floor(),Trees("Assets/Short.cgeplaces"));
            Assert.False(Broken.Succeeded);
            Assert.Contains("NAV006",Broken.Messages[0]);
            var Unknown=this.Bake(Floor(),Node("形",Vector(0,0,0),Vector(1,1,1),Part(Windows+"PrimitiveMesh",("Type","Star")),Solid()));
            Assert.False(Unknown.Succeeded);
            Assert.Contains("NAV005",Unknown.Messages[0]);
        }
    }
}
