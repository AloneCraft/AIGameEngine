using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>クエストをシーンに置く。</summary>
public static class DccQuestScene{
    public const string ComponentType="DccTools.Quest";

    /// <summary>同じクエストが既に置いてあれば増やさず、人が変えた設定も残す。字体だけは、空なら入れる。</summary>
    /// <param name="Note">気を付けること。なければ空。</param>
    public static (string Text,string Id) Place(Document Doc,DccQuestGraphRecipe Recipe,string GameDirectory,out string Note,string? EngineRoot=null){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Font=DccUiHudFiles.PrepareFont(GameDirectory,EngineRoot,LettersOf(Recipe),out Note);
        return SceneEditing.PlaceOrMerge(Doc,
            Node=>(string?)SceneEditing.MembersOf(Node,ComponentType)?["Story"]==Recipe.Name,
            new SceneGeneratedNode(T("クエスト ","Quest ","Misión ","任务 ","퀘스트 ")+Recipe.Name,[
                SceneEditing.TransformComponent(0,0,0),
                SceneEditing.GeneratedComponent(ComponentType,new(){["Story"]=Recipe.Name,["ReadSeconds"]=4,["ShowOnScreen"]=true,["Font"]=Font})
            ],[]),
            Node=>{
                if(SceneEditing.MembersOf(Node,ComponentType) is {} Members&&string.IsNullOrEmpty((string?)Members["Font"])){Members["Font"]=Font;}
                return Array.Empty<JsonObject>();
            });
    }
    /// <summary>ゲームの画面に出る字。道を選ぶ番号も含める。</summary>
    private static string LettersOf(DccQuestGraphRecipe Recipe)=>"0123456789. "
        +string.Concat(Recipe.Nodes.Select(static Node=>Node.Title+Node.Speaker+Node.TextJa))
        +string.Concat(Recipe.Edges.Select(static Edge=>Edge.ChoiceLabel));
}
