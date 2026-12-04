using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
namespace AIGameEngine.Authoring;
internal static class TemplateAssets{
    internal const string LocalFile=".aige.local.props";
    internal static void ApplyTopDownCollision(string Game){
        const string CollisionDirectory="Assets/Stage/Lvl_TopDown/Collision";
        var Directory=Path.Combine(Game,CollisionDirectory);
        var Manifest=Path.Combine(Directory,"bindings.json");
        if(!File.Exists(Manifest)){return;}
        var Bindings=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(Manifest));
        if(Bindings is null||Bindings.Count==0){throw new InvalidDataException("TopDown の衝突素材の対応表が空です。");}
        foreach(var FileName in Bindings.Values){
            if(string.IsNullOrEmpty(FileName)||FileName.IndexOfAny(['/','\\',':'])>=0||!FileName.EndsWith(".gltf",StringComparison.Ordinal)
                ||!File.Exists(Path.Combine(Directory,FileName))){
                throw new InvalidDataException($"TopDown の衝突素材が見つかりません。 {FileName}");
            }
        }
        var ScenePath=Path.Combine(Game,"Scenes","Lvl_TopDown.json");
        if(JsonNode.Parse(File.ReadAllText(ScenePath))is not JsonObject Scene||Scene["root"]is not JsonObject Root){
            throw new InvalidDataException("TopDown シーンを読み込めません。");
        }
        foreach(var(Node,_)in SceneEditing.Walk(Root)){
            if(Node["components"]is not JsonArray Components){continue;}
            var Mesh=Components.OfType<JsonObject>().FirstOrDefault(Component=>(string?)Component["type"]=="AIGameEngine.Runtime.Windows.StaticMesh");
            var Collider=Components.OfType<JsonObject>().FirstOrDefault(Component=>(string?)Component["type"]=="AIGameEngine.Runtime.Physics.StaticMeshCollider");
            if(Collider?["members"]is JsonObject Members&&!Members.ContainsKey("CollisionMeshPath")
                &&Mesh?["members"]?["AssetPath"]?.GetValue<string>()is{}AssetPath&&Bindings.TryGetValue(AssetPath,out var FileName)){
                Members["CollisionMeshPath"]=CollisionDirectory+"/"+FileName;
            }
        }
        File.WriteAllText(ScenePath,Scene.ToJsonString(new JsonSerializerOptions{WriteIndented=true})+"\n");
        File.Delete(Manifest);
    }
    internal static void Configure(string Game,string EngineRoot,string?Root){
        var Group=new XElement("PropertyGroup",new XElement("RestoreAdditionalProjectSources","$(RestoreAdditionalProjectSources);"+Path.Combine(EngineRoot,".artifacts","packages")));
        if(Root!=null){Group.Add(new XElement("AigeTemplateDirectory",Root));}
        var Settings=new XDocument(new XElement("Project",Group));
        var PathName=Path.Combine(Game,LocalFile);var Temporary=PathName+"."+Guid.NewGuid().ToString("N");
        try{Settings.Save(Temporary);File.Move(Temporary,PathName,true);}finally{File.Delete(Temporary);}
    }
    internal static bool Available(string Game){
        return SourceDirectory(Game)is{}Root&&Directory.Exists(Path.Combine(Root,"Assets"));
    }
    internal static string?SourceDirectory(string Game){
        var PathName=Path.Combine(Game,LocalFile);
        if(File.Exists(PathName)){
            return XDocument.Load(PathName).Descendants("AigeTemplateDirectory").SingleOrDefault()?.Value;
        }else{
            return null;
        }
    }
}
