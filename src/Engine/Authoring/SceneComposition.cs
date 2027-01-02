using AIGameEngine.SceneAnalysis.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <summary>場面の中に置いた場面を、ビルドと同じ規則で 1 つの木に展開する。下見のように、展開した後の物を見る側が使う。</summary>
public static class SceneComposition{
    /// <summary>ほかの場面を置いているか。文字だけを見るので、置いていないのに true になることがある。</summary>
    public static bool UsesScenes(string Text)=>Text.Contains("\"scene\"",StringComparison.Ordinal);
    /// <summary>
    /// ゲームのフォルダーにある場面を使って展開する。展開した物の id は「置いた物の id/中の id」になる。
    /// 見つからない場面は中身なしで残す。理由はビルドが報告する。
    /// </summary>
    public static string Expand(string Text,string GameDirectory){
        if(!UsesScenes(Text)){return Text;}
        return Expand(Text,SceneFolders(GameDirectory).SelectMany(Folder=>Directory.EnumerateFiles(Folder,"*.json",SearchOption.AllDirectories))
            .Select(File_=>new KeyValuePair<string,string>(File_,File.ReadAllText(File_))));
    }
    /// <param name="Scenes">場面のファイルのパスと中身。</param>
    public static string Expand(string Text,IEnumerable<KeyValuePair<string,string>> Scenes){
        if(!UsesScenes(Text)){return Text;}
        try{return SceneJsonComposer.ComposeText(Text,SceneJsonLibrary.Build(Scenes),static(_,_,_)=>{});}
        catch(SceneJsonException Error){throw new InvalidDataException(T("場面の JSON を読めません。","Cannot read the scene part JSON.","No se puede leer el JSON de la parte de escena.","无法读取场面的 JSON。","장면 JSON을 읽을 수 없습니다.")+Error.Message,Error);}
    }
    /// <summary>展開した物の id から、元の場面に書いてある物の id を求める。</summary>
    public static string Placed(string Id){
        var End=Id.IndexOf('/');
        if(End<0){return Id;}
        return Id[..End];
    }
    private static IEnumerable<string> SceneFolders(string GameDirectory){
        var Own=Path.Combine(GameDirectory,"Scenes");
        if(Directory.Exists(Own)){yield return Own;}
        var Plugins=Path.Combine(GameDirectory,"Plugins");
        if(!Directory.Exists(Plugins)){yield break;}
        foreach(var Plugin in Directory.EnumerateDirectories(Plugins)){
            var Folder=Path.Combine(Plugin,"Scenes");
            if(Directory.Exists(Folder)){yield return Folder;}
        }
    }
}
