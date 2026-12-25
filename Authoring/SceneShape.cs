using System.Text;
using System.Text.Json;

namespace AIGameEngine.Authoring;

/// <summary>シーンの物の構成。値だけの変更では変わらない。構成が同じなら、動いているゲームへ値をそのまま渡せる。</summary>
public static class SceneShape {
    /// <summary>物の親子の形と、物ごとの部品の型を並べた文字。シーンとして読めなければ null。</summary>
    /// <param name="Text">中に置いた場面を展開した、シーンの文字。</param>
    public static string? Of(string Text){
        try{
            using var Data=JsonDocument.Parse(Text,new(){MaxDepth=512,CommentHandling=JsonCommentHandling.Skip,AllowTrailingCommas=true});
            var To=new StringBuilder();
            if(Data.RootElement.ValueKind!=JsonValueKind.Object||!Data.RootElement.TryGetProperty("root",out var Root)){return null;}
            Add(Root,To);
            return To.ToString();
        }catch(Exception Error)when(Error is JsonException or InvalidOperationException){return null;}
    }
    private static void Add(JsonElement Node,StringBuilder To){
        To.Append('(');
        if(Node.TryGetProperty("components",out var Parts)){
            // 書いた順は、ゲームの動きに関わらない。
            foreach(var Type in Parts.EnumerateArray().Select(Part=>Part.TryGetProperty("type",out var Name)?Name.GetString():"").Order(StringComparer.Ordinal)){To.Append(Type).Append(';');}
        }
        if(Node.TryGetProperty("children",out var Children)){
            foreach(var Child in Children.EnumerateArray()){Add(Child,To);}
        }
        To.Append(')');
    }
}
