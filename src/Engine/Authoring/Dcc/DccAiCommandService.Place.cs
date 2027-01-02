using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring.Dcc;

/// <summary>画面で開いているシーンに置く。ファイルには書かないので、保存していない編集が消えない。</summary>
/// <returns>置いたシーン。開いているシーンがなければ null。</returns>
public delegate string? DccOpenScenePlacer(Func<Document,(string Text,string Id)> Place);

public static partial class DccAiCommandService{
    /// <summary>作った物をシーンに置いて保存する。シーンを指定しなければ、主になるシーンに置く。画面で開いているシーンがあれば、そちらに置く。</summary>
    /// <returns>置いたシーン。シーンがなければ null で、何も置いていない。</returns>
    internal static string? PlaceInto(GameWorkspace Workspace,string GameName,string? ScenePath,Func<Document,(string Text,string Id)> Place,DccOpenScenePlacer? OpenScene=null){
        if(OpenScene?.Invoke(Place) is {} Opened){return Opened;}
        var Files=Workspace.Inspect(GameName).Files;
        var Target=GameWorkspace.MainScene(Files);
        if(!string.IsNullOrWhiteSpace(ScenePath)){
            if(!Files.Contains(ScenePath)){throw new InvalidOperationException(T($"シーン「{ScenePath}」が見つかりません。",$"Scene “{ScenePath}” was not found.",$"No se encuentra la escena «{ScenePath}».",$"找不到场景“{ScenePath}”。",$"씬 ‘{ScenePath}’을(를) 찾을 수 없습니다."));}
            Target=ScenePath;
        }
        if(Target==null){return null;}
        var Doc=Workspace.Read(GameName,Target);
        var Text=Place(Doc).Text;
        DccFileLog.BeforeWrite(Path.Combine(Workspace.GameDirectory(GameName),Target));
        Workspace.Save(GameName,Target,Text,Doc.Revision);
        return Target;
    }

    /// <summary>返事の最後に付ける、置いたかどうかの文。</summary>
    internal static string PlacedText(bool Requested,string? PlacedScene){
        if(PlacedScene!=null){return T($" · {PlacedScene} に置きました",$" · placed in {PlacedScene}",$" · colocado en {PlacedScene}",$" · 已放置到 {PlacedScene}",$" · {PlacedScene}에 배치했습니다");}
        if(Requested){return T(" · シーンがないため、置いていません"," · not placed because there is no scene"," · no se colocó porque no hay escena"," · 没有场景，因此未放置"," · 씬이 없어 배치하지 않았습니다");}
        return "";
    }
}
