using System.Text.Json;
using AIGameEngine.Studio;

namespace AIGameEngine.Tests.Authoring;

public sealed class JsonCompletionTests{
    private const string Schema="""
        {"properties":{"name":{"type":"string"},"items":{"type":"array","items":{"$ref":"#/definitions/part"}}},
         "definitions":{
           "part":{"properties":{"type":{"enum":["灯","箱"]},"members":{"type":"object"}},
                   "allOf":[{"if":{"properties":{"type":{"const":"灯"}}},"then":{"properties":{"members":{"$ref":"#/definitions/light"}}}}]},
           "light":{"properties":{"on":{"type":"boolean","description":"点灯"},"power":{"type":"number","default":5}}}}}
        """;

    private static JsonCandidates Find(string Marked){
        using var Document=JsonDocument.Parse(Schema);
        var Cursor=Marked.IndexOf('|');
        return JsonCompletion.Find(Marked.Remove(Cursor,1),Cursor,Document.RootElement);
    }
    private static string[]Labels(string Marked)=>Find(Marked).Items.Select(Item=>Item.Label).ToArray();

    [Fact,Trait("Category","Unit")]public void FindCandidates(){
        {
            //まだ書いていない名前だけを出す。後ろに書いた名前も除く
            Assert.Equal(["items"],Labels("{ |\n \"name\": \"a\"}"));
        }
        {
            //書きかけの名前は、引用符ごと置き換える
            var Found=Find("{\"na|");
            Assert.Equal((1,4),(Found.Start,Found.End));
            Assert.Equal("\"name\": ",Found.Items[0].Insert);
        }
        {
            //値の候補。閉じていない場面でもたどれる
            Assert.Equal(["灯","箱"],Labels("{\"items\":[{\"type\":\"|"));
        }
        {
            //後ろに書いた type で、members の中身が決まる
            Assert.Equal(["on","power"],Labels("{\"items\":[{\"members\":{|},\"type\":\"灯\"}]}"));
            Assert.Empty(Labels("{\"items\":[{\"type\":\"箱\",\"members\":{|}}]}"));
        }
        {
            //型と既定値からの候補
            Assert.Equal(["true","false"],Labels("{\"items\":[{\"type\":\"灯\",\"members\":{\"on\":|}}]}"));
            Assert.Equal(["5"],Labels("{\"items\":[{\"type\":\"灯\",\"members\":{\"power\":|}}]}"));
        }
        {
            //JSON でない所では、何も出さない
            Assert.Empty(Labels("|"));
        }
    }
}
