using System.Text.Json.Nodes;
using AIGameEngine.Contracts;
namespace AIGameEngine.Authoring;
internal sealed partial class AssetGltf{
    private JsonObject?UnityAvatar{
        get{
            if(Model["extras"]is JsonObject Extras){
                return Extras[HumanoidBones.UnityGltfExtras]as JsonObject;
            }else{
                return null;
            }
        }
    }
    private void IncludeUnityAvatar(string PathName){
        var Companion=PathName+".unity-avatar.json";
        if(File.Exists(Companion)){
            var Info=new FileInfo(Companion);
            if(Info.Length>4*1024*1024||(Info.Attributes&FileAttributes.ReparsePoint)!=0){
                throw new InvalidDataException("Unity Avatar の対応表には 4 MiB 以下の通常ファイルを使用してください。");
            }
            using var Input=Info.OpenRead();
            if(JsonNode.Parse(Input)is not JsonObject Description||(int?)Description["version"]!=1||
                Description["bones"]is not JsonArray Entries){
                throw new InvalidDataException("Unity Avatar の対応表がバージョン1の形式ではありません。");
            }
            var Nodes=ArrayOf(Model,"nodes").Select((Node,Index)=>(Node,Index))
                .Where(Entry=>Entry.Node?["name"]is not null)
                .ToLookup(Entry=>(string)Entry.Node!["name"]!,Entry=>Entry.Index,StringComparer.Ordinal);
            var Map=new JsonObject();
            foreach(var Entry in Entries){
                var RoleName=(string?)Entry?["humanName"];
                var Name=(string?)Entry?["boneName"];
                if(RoleName is null||Name is null||UnityRole(RoleName)is not{}Role){
                    throw new InvalidDataException($"Unity Avatar の人型ボーン名が不明です: {RoleName ?? "(未指定)"}");
                }
                var Matches=Nodes[Name].ToArray();
                if(Matches.Length!=1){throw new InvalidDataException($"Unity Avatar の {RoleName} に対応する glTF ノードを1件に特定できません: {Name}");}
                var Key=RoleNames[(int)Role];
                if(Map.ContainsKey(Key)){throw new InvalidDataException($"Unity Avatar の人型ボーンが重複しています: {RoleName}");}
                Map.Add(Key,new JsonObject{["node"]=Matches[0]});
            }
            if((Model["extras"]??=new JsonObject())is not JsonObject Extras){
                throw new InvalidDataException("Unity Avatar を追加する glTF の extras はオブジェクトである必要があります。");
            }
            Extras[HumanoidBones.UnityGltfExtras]=new JsonObject{
                ["version"]=1,["humanoid"]=new JsonObject{["humanBones"]=Map},["unityDescription"]=Description
            };
        }
        if(this.UnityAvatar is not null&&this.FindAvatarBones()is null){
            throw new InvalidDataException("Unity Avatar の人型ボーンが、シーン内の同じ骨格を参照するスキンに揃っていません。");
        }
    }
    private Dictionary<HumanoidBone,int>?ReadUnityAvatarBones(){
        if(this.UnityAvatar is not{}Avatar){return null;}
        if((int?)Avatar["version"]!=1||Avatar["humanoid"]?["humanBones"]is not JsonObject Map){
            throw new InvalidDataException("埋め込み Unity Avatar の形式が不正です。");
        }
        Dictionary<HumanoidBone,int>Result=[];
        HashSet<int>Nodes=[];
        foreach(var(Name,Entry)in Map){
            var Role=Array.IndexOf(RoleNames,Name);
            if(Role<0||(int?)Entry?["node"]is not{}Node||!Nodes.Add(Node)){
                throw new InvalidDataException($"Unity Avatar のノード対応が不正です: {Name}");
            }
            Result.Add((HumanoidBone)Role,Node);
        }
        var Missing=HumanoidBones.Required.Where(Role=>!Result.ContainsKey(Role)).ToArray();
        if(Missing.Length!=0){throw new InvalidDataException("Unity Avatar に必要なボーンがありません: "+string.Join(", ",Missing));}
        return Result;
    }
    private static HumanoidBone?UnityRole(string RawName){
        var Name=RawName.Replace(" ","",StringComparison.Ordinal);
        Name=Name switch{
            "LeftThumbProximal"=>nameof(HumanoidBone.LeftThumbMetacarpal),
            "LeftThumbIntermediate"=>nameof(HumanoidBone.LeftThumbProximal),
            "RightThumbProximal"=>nameof(HumanoidBone.RightThumbMetacarpal),
            "RightThumbIntermediate"=>nameof(HumanoidBone.RightThumbProximal),
            _=>Name
        };
        if(Enum.TryParse<HumanoidBone>(Name,out var Role)&&Name==Role.ToString()){
            return Role;
        }else{
            return null;
        }
    }
}
