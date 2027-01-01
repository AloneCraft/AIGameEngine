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
            if(!Files.Contains(ScenePath)){throw new InvalidOperationException($"シーン「{ScenePath}」が見つかりません。");}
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
        if(PlacedScene!=null){return " · "+PlacedScene+" に置きました";}
        if(Requested){return " · シーンがないため、置いていません";}
        return "";
    }
}
