using System.Text.Json;
using System.Text.Json.Serialization;
using static AIGameEngine.Contracts.UiText;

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
        編集.実行(Workspace,Game,Plan.Deserialize<変更案>(Json)??throw new InvalidDataException(T("変更案が必要です。","A change proposal is required.","Se necesita una propuesta de cambios.","需要更改方案。","변경안이 필요합니다.")),Apply);

    /// <summary>企画書の上位と実装の版を比べ、合わせ直しが要る関係を上の文書から順に返す。ファイルは変えない。</summary>
    public static TraceResult Trace(GameWorkspace Workspace,string Game)=>追跡.実行(Workspace,Game);

    /// <summary>C# が標準ルールに合わない場所と、機械的に直せるものを直した変更案を返す。ファイルは変えない。</summary>
    public static (LintResult Result,LintPlan Plan) Lint(GameWorkspace Workspace,string Game)=>標準ルール.実行(Workspace,Game);

    /// <summary>整理の前に、ビルドの警告、ゲームの試験、試遊の結果を記録する。request は {build,scenarios}。</summary>
    public static Task<RefactorStart> StartRefactor(GameWorkspace Workspace,string Game,JsonElement Request,CancellationToken Token)=>
        整理の確認.始める(Workspace,Game,Request.Deserialize<整理条件>(Json)??throw new InvalidDataException(T("整理の条件が必要です。","Refactoring conditions are required.","Se necesitan las condiciones de la reorganización.","需要整理条件。","정리 조건이 필요합니다.")),動かし方.本物(Workspace,Game,Token));

    /// <summary>整理の後の結果を、<see cref="StartRefactor"/> の記録と比べる。</summary>
    public static Task<RefactorResult> CheckRefactor(GameWorkspace Workspace,string Game,CancellationToken Token)=>
        整理の確認.比べる(Workspace,Game,動かし方.本物(Workspace,Game,Token));

    public static Task<ScenarioResult> Play(GameWorkspace Workspace,string Game,JsonElement Scenario,CancellationToken Token)=>
        試遊.実行(Workspace,Game,Scenario.Deserialize<試遊条件>(Json)??throw new InvalidDataException(T("試遊条件が必要です。","Playtest conditions are required.","Se necesitan las condiciones de prueba de juego.","需要试玩条件。","시연 조건이 필요합니다.")),Token);
}
