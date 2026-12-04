using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

public static partial class SceneEditing {
    public static Document SetMember(GameWorkspace Workspace,string Game,string Path,string Revision,string Id,string Component,string Member,JsonElement Value){
        var Doc=Workspace.Read(Game,Path);
        if(Doc.Revision!=Revision){throw new IOException("シーンが変更されました。再読込してください。");}
        var Scene=Parse(Doc);
        var Components=Find(Scene,Id)["components"]?.AsArray()??throw new InvalidDataException("コンポーネントがありません。");
        var Target=Components.OfType<JsonObject>().Single(c=>(string?)c["type"]==Component);
        var Members=Target["members"]?.AsObject()??throw new InvalidDataException("members が見つかりません。");
        ArgumentException.ThrowIfNullOrWhiteSpace(Member);
        SetMemberValue(Members,Member,Value);
        return Workspace.Save(Game,Path,Format(Scene),Revision);
    }

    private static void SetMemberValue(JsonObject Members,string Member,JsonElement Value){
        if(Value.ValueKind==JsonValueKind.String&&Members[Member]?.GetValueKind() is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False){
            throw new InvalidDataException(Member+" に JSON の数値または真偽値を指定してください。引用符は不要です。");
        }
        Members[Member]=JsonNode.Parse(Value.GetRawText());
    }
}
