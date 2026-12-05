using System.Text.Json.Nodes;
namespace AIGameEngine.Authoring;
public static partial class SceneEditing{
    private static IEnumerable<string>AiPartAssetReferences(JsonObject Part){
        foreach(var(Node,_)in Walk(Part)){
            foreach(var Component in Node["components"]!.AsArray().OfType<JsonObject>()){
                if(Component["members"]is not JsonObject Members){continue;}
                foreach(var(Member,Value)in Members){
                    if(Value is not JsonValue Text||!Text.TryGetValue<string>(out var PathName)||string.IsNullOrWhiteSpace(PathName)){continue;}
                    if(Member is not("AssetPath"or"CollisionMeshPath"or"SoundPath")&&
                        !PathName.StartsWith("Assets/",StringComparison.Ordinal)){continue;}
                    if(Member=="SoundPath"&&!PathName.EndsWith(".wav",StringComparison.OrdinalIgnoreCase)||
                        Member=="CollisionMeshPath"&&!IsCollisionMeshAssetPath(PathName)){
                        throw new InvalidDataException($"部品の {Member} に対応する形式の素材が必要です。{PathName}");
                    }
                    var Clip=PathName.IndexOf(".glb:",StringComparison.OrdinalIgnoreCase);
                    string 選んだ値;
                    if(Clip>=0){
                        選んだ値=PathName[..(Clip+4)];
                    }else{
                        選んだ値=PathName;
                    }
                    yield return 選んだ値;
                }
            }
        }
    }
}
public sealed partial class GameWorkspace{
    public bool IsAiSceneAssetAvailable(string Game,string Relative){
        if(!Relative.StartsWith("Assets/",StringComparison.Ordinal)){return false;}
        var Segments=Relative.Split('/');
        if(Segments.Skip(1).Any(Segment=>Segment is""or"."or".."||Segment.TrimEnd(' ','.')!=Segment||
            Segment.IndexOfAny(['\\',':','*','?','"','<','>','|'])>=0||Segment.Any(char.IsControl))){return false;}
        var PathName=Path.Combine(this.GameDirectory(Game),"Assets");
        foreach(var Segment in Segments.Skip(1)){
            PathName=Path.Combine(PathName,Segment);
            if(!Directory.Exists(PathName)&&!File.Exists(PathName)){return false;}
            try{
                if(!PathIsOrdinary(PathName)){return false;}
            }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){return false;}
        }
        return File.Exists(PathName);
    }
}
