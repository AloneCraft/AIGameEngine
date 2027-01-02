using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Studio;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>植物を、シーンの地面に合わせて散らして置く。同じ名前の植物は 1 つの森として扱い、置き直しても増えない。</summary>
public static class DccFoliageScene{
    private const string PlacedType="AIGameEngine.Runtime.Windows.PlacedMeshes";
    private const string MaterialsType="AIGameEngine.Runtime.Windows.MeshMaterials";
    private const string ColliderType="AIGameEngine.Runtime.Physics.StaticMeshCollider";

    /// <summary>シーンに置いてある、この植物の形のファイル。置いていなければ null。別の季節で置いてあるかを調べるのに使う。</summary>
    public static string? PlacedModel(string SceneText,DccFoliageRecipe Recipe){
        ArgumentNullException.ThrowIfNull(SceneText);
        var Files=DccFoliageFiles.Of(Recipe);
        if(Find(SceneText,Files).Node is not {} Node){return null;}
        return (string?)SceneEditing.MembersOf(Node,PlacedType)?["AssetPath"];
    }

    /// <summary>植える場所の元になる、森の場所と、シーンの当たり。自分の木の上には次の木を植えないように、この森は除く。</summary>
    public static (Matrix4x4 World,DccSceneSolids Solids) Ground(string SceneText,DccFoliageRecipe Recipe,string GameDirectory){
        ArgumentNullException.ThrowIfNull(SceneText);
        var Files=DccFoliageFiles.Of(Recipe);
        var Solids=DccSceneSolids.Read(SceneText,GameDirectory,Node=>IsSame(Node,Files));
        var (Node,World)=Find(SceneText,Files);
        if(Node==null){World=Matrix4x4.CreateTranslation(FirstPlace(World,Solids))*World;}
        return (World,Solids);
    }

    /// <summary>初めて置く場所。当たりのある物全体の真ん中にする。なければ、シーンの一番外の物の場所。</summary>
    private static Vector3 FirstPlace(Matrix4x4 Home,DccSceneSolids Solids){
        if(Solids.Bounds() is not {} Whole||!Matrix4x4.Invert(Home,out var ToLocal)){return Vector3.Zero;}
        var Place=Vector3.Transform(new((Whole.Low.X+Whole.High.X)*0.5f,Home.Translation.Y,(Whole.Low.Z+Whole.High.Z)*0.5f),ToLocal);
        return new(MathF.Round(Place.X,2),MathF.Round(Place.Y,2),MathF.Round(Place.Z,2));
    }

    /// <summary>並びのファイルを書き、シーンに置く。置いてある森は、動かした場所のまま、今の条件で並べ直す。</summary>
    /// <param name="Scattered">植えた場所と、植えなかった理由。</param>
    public static (string Text,string Id) Place(Document Doc,DccFoliageRecipe Recipe,string GameDirectory,out DccFoliageScatterResult Scattered){
        ArgumentNullException.ThrowIfNull(Doc);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Files=DccFoliageFiles.Of(Recipe);
        var (World,Scene)=Ground(Doc.Text,Recipe,GameDirectory);
        Scattered=DccFoliageScatter.Scatter(Recipe,World,Scene);
        if(Scattered.Spots.Count==0){throw new InvalidOperationException(T("植えられる所がありません。","There is nowhere to plant. ","No hay ningún sitio donde plantar. ","没有可种植的地方。","심을 수 있는 곳이 없습니다. ")+string.Join(T("、",", ",", ","、",", "),Scattered.Skipped)+T("は植えません。場所か坂の条件を変えてください。"," were excluded. Change the location or slope conditions."," quedaron excluidos. Cambia el lugar o las condiciones de pendiente.","不会种植。请更改位置或坡度条件。","에는 심지 않습니다. 장소나 경사 조건을 바꾸세요."));}
        var Model=DccFoliageGenerator.Generate(Recipe);
        var First=FirstPlace(Find(Doc.Text,Files).World,Scene);
        List<JsonObject> Parts=[
            SceneEditing.TransformComponent((decimal)First.X,(decimal)First.Y,(decimal)First.Z),
            SceneEditing.GeneratedComponent(PlacedType,new(){["AssetPath"]=Files.Model,["PlacementsPath"]=Files.Placements}),
            SceneEditing.GeneratedComponent(MaterialsType,new(){["Paths"]=string.Join('|',Files.Materials.Take(Model.Parts.Count))})
        ];
        var HasCollision=Recipe.TrunkCollision&&Model.Collision!=null;
        if(HasCollision){Parts.Add(SceneEditing.GeneratedComponent(ColliderType,new(){["CollisionMeshPath"]=Files.Collision}));}
        var Placed=SceneEditing.PlaceOrMerge(Doc,Node=>IsSame(Node,Files),new(T("植物 ","Foliage ","Vegetación ","植被 ","식생 ")+Recipe.Name,Parts,[]),Node=>{
            if(!HasCollision&&SceneEditing.MembersOf(Node,ColliderType) is {} Old&&(string?)Old["CollisionMeshPath"]==Files.Collision){
                var All=Node["components"]!.AsArray();
                All.Remove(All.First(Part=>(string?)Part?["type"]==ColliderType));
            }
            return Parts[1..];
        });
        var Full=Path.Combine(GameDirectory,Files.Placements);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllBytes(Full,DccFoliageScatter.ToPlacements(Scattered.Spots));
        return Placed;
    }

    /// <summary>置いた結果の文。</summary>
    public static string Describe(DccFoliageScatterResult Scattered){
        ArgumentNullException.ThrowIfNull(Scattered);
        var Text=T($"{Scattered.Spots.Count} 本",$"{Scattered.Spots.Count} trees",$"{Scattered.Spots.Count} árboles",$"{Scattered.Spots.Count} 棵",$"{Scattered.Spots.Count}그루");
        if(!Scattered.HasGround){Text+=T("（当たりのある地面がないため、高さ 0 に置きました）"," (there is no ground with collision, so they were placed at height 0)"," (no hay suelo con colisión, así que se colocaron a altura 0)","（没有带碰撞的地面，因此放在高度 0 处）","(충돌이 있는 지면이 없어 높이 0에 배치했습니다)");}
        if(Scattered.Skipped.Count>0){Text+=T("（"," (not planted: "," (sin plantar: ","（未种植：","(심지 않은 곳: ")+string.Join(T("、",", ",", ","、",", "),Scattered.Skipped)+T("には植えていません）",")",")","）",")");}
        return Text;
    }

    private static bool IsSame(JsonObject Node,DccFoliageFiles Files)=>(string?)SceneEditing.MembersOf(Node,PlacedType)?["PlacementsPath"]==Files.Placements;

    /// <summary>置いてある森と、その場所。置いていなければ、シーンの一番外の物の場所。</summary>
    private static (JsonObject? Node,Matrix4x4 World) Find(string SceneText,DccFoliageFiles Files){
        var Root=JsonNode.Parse(SceneText)?["root"]?.AsObject()??throw new InvalidDataException(T("シーンにルートがありません。","The scene has no root.","La escena no tiene raíz.","场景没有根节点。","씬에 루트가 없습니다."));
        var Home=ScenePreviewGeometry.WorldOf(ScenePreviewGeometry.ComponentsOf(Root),Matrix4x4.Identity);
        (JsonObject?,Matrix4x4) Look(JsonObject Node,Matrix4x4 World){
            if(IsSame(Node,Files)){return (Node,World);}
            foreach(var Child in (Node["children"] as JsonArray??[]).OfType<JsonObject>()){
                var Found=Look(Child,ScenePreviewGeometry.WorldOf(ScenePreviewGeometry.ComponentsOf(Child),World));
                if(Found.Item1!=null){return Found;}
            }
            return (null,Home);
        }
        return Look(Root,Home);
    }
}
