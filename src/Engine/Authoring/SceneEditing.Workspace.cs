using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

public static partial class SceneEditing{
    public static Document SetMember(GameWorkspace Workspace,string Game,string Path,string Revision,string Id,string Component,string Member,JsonElement Value){
        var Doc=Workspace.Read(Game,Path);
        if(Doc.Revision!=Revision){throw new IOException(T("シーンが変更されました。再読込してください。","The scene was changed. Reload it.","La escena cambió. Vuelva a cargarla.","场景已被更改。请重新载入。","씬이 변경되었습니다. 다시 읽으세요."));}
        var Scene=Parse(Doc);
        var Components=Find(Scene,Id)["components"]?.AsArray()??throw new InvalidDataException(T("コンポーネントがありません。","The component is missing.","Falta el componente.","没有该组件。","컴포넌트가 없습니다."));
        var Target=Components.OfType<JsonObject>().Single(c=>(string?)c["type"]==Component);
        var Members=Target["members"]?.AsObject()??throw new InvalidDataException(T("members が見つかりません。","members was not found.","No se encontró members.","找不到 members。","members를 찾을 수 없습니다."));
        ArgumentException.ThrowIfNullOrWhiteSpace(Member);
        if(Value.ValueKind==JsonValueKind.String&&Members[Member]?.GetValueKind() is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False){
            throw new InvalidDataException(Member+T(" に JSON の数値または真偽値を指定してください。引用符は不要です。",": specify a JSON number or boolean. No quotes are needed.",": indique un número o booleano de JSON, sin comillas."," 请指定 JSON 的数值或布尔值。无需引号。","에는 JSON 숫자나 불리언을 지정하세요. 따옴표는 필요 없습니다."));
        }
        Members[Member]=JsonNode.Parse(Value.GetRawText());
        return Workspace.Save(Game,Path,Format(Scene),Revision);
    }
}
