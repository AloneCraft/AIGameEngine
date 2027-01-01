using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

public static partial class SceneEditing{
    private const string CollisionPathName="CollisionMeshPath";

    /// <summary>シーンの中で <paramref name="From"/> を使う所を、<paramref name="To"/> に替える。モデルの中の動きの名前（「:」の後ろ）は残す。</summary>
    /// <param name="Collision">当たり判定のモデル。空なら、当たりには触らない。自分で選んだ当たりがある物にも触らない。</param>
    /// <returns>替えたシーンと、替えた物の数。</returns>
    public static (string Text,int Count) SwapModel(Document Doc,string From,string To,string Collision=""){
        ArgumentException.ThrowIfNullOrWhiteSpace(From);
        ArgumentException.ThrowIfNullOrWhiteSpace(To);
        var Scene=Parse(Doc);
        var Count=0;
        foreach(var (Node,_) in Walk(Scene["root"]!.AsObject())){
            if(Node["components"] is not JsonArray Parts){continue;}
            if(!SwapText(Parts,From,To)){continue;}
            Count++;
            if(Collision.Length>0){SetCollision(Node,Collision);}
        }
        return (Format(Scene),Count);
    }

    /// <summary>モデルを置き、当たり判定のモデルを付ける。同じモデルを既に置いてあれば、増やさない。</summary>
    public static (string Text,string Id) PlaceWithCollision(Document Doc,string Name,string AssetPath,string Collision){
        var (Text,Id)=PlaceGenerated(Doc,Name,AssetPath);
        if(Collision.Length==0){return (Text,Id);}
        var Scene=Parse(Doc with{Text=Text});
        SetCollision(Find(Scene,Id),Collision);
        return (Format(Scene),Id);
    }

    private static void SetCollision(JsonObject Node,string Collision){
        if(PartOf(Node,StaticMeshColliderType) is {} Members&&string.IsNullOrEmpty((string?)Members[CollisionPathName])){Members[CollisionPathName]=Collision;}
    }

    private static bool SwapText(JsonNode Holder,string From,string To){
        var Swapped=false;
        string? Next(JsonNode? Value){
            if(Value is not JsonValue Leaf||!Leaf.TryGetValue<string>(out var Text)){return null;}
            if(Text==From){return To;}
            return Text.StartsWith(From+":",StringComparison.Ordinal)?To+Text[From.Length..]:null;
        }
        if(Holder is JsonObject Group){
            foreach(var (Key,Value) in Group.ToArray()){
                if(Next(Value) is {} Text){
                    Group[Key]=Text;
                    Swapped=true;
                }else if(Value is JsonObject or JsonArray){
                    Swapped|=SwapText(Value,From,To);
                }
            }
        }else if(Holder is JsonArray List){
            for(var Index=0;Index<List.Count;Index++){
                if(Next(List[Index]) is {} Text){
                    List[Index]=Text;
                    Swapped=true;
                }else if(List[Index] is JsonObject or JsonArray){
                    Swapped|=SwapText(List[Index]!,From,To);
                }
            }
        }
        return Swapped;
    }
}
