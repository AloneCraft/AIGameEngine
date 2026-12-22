using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIGameEngine.Authoring;

public static class GameDevelopment{
    internal static readonly JsonSerializerOptions Json=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations=true,
        RespectRequiredConstructorParameters=true,
        AllowDuplicateProperties=false
    };

    public static object Inspect(GameWorkspace Workspace,string Game,bool Outline=true){
        var Info=Workspace.Inspect(Game);
        var Files=Info.Files.Select(Path=>{
            var Doc=Workspace.Read(Game,Path);
            var Scene=ChangeDescription.IsScene(Path);
            if(Scene){SceneEditing.ValidateEntityIds(Doc);}
            return new{Path,Doc.Revision,Entities=Scene&&Outline?SceneEditing.Outline(Doc):null};
        }).ToArray();
        return new{Info.Name,Info.Template,Info.AssetsAvailable,Files};
    }

    public static object Edit(GameWorkspace Workspace,string Game,JsonElement Plan,bool Apply=false)=>
        編集.実行(Workspace,Game,Plan.Deserialize<変更案>(Json)??throw new InvalidDataException("変更案が必要です。"),Apply);

    public static Task<ScenarioResult> Play(GameWorkspace Workspace,string Game,JsonElement Scenario,CancellationToken Token)=>
        試遊.実行(Workspace,Game,Scenario.Deserialize<試遊条件>(Json)??throw new InvalidDataException("試遊条件が必要です。"),Token);
}
