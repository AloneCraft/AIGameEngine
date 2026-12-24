using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace CharacterGravityProbe;
/// <summary>測定を一つ行い、<c>{"measures":{名前:値}}</c> をファイルに書く。合否は進行役（tools/EngineHarness）が決める。</summary>
internal static class Probe {
    private static readonly Dictionary<string,Func<JsonObject>> Probes=new(){
        ["flat-record"]=Flat.Record,
        ["flat"]=Flat.Compare,
        ["planet"]=Planet.Walk,
        ["course"]=Course.Compare,
        ["landing"]=Landing.Measure,
        ["steps"]=Steps.Measure,
        ["change"]=Change.Turning,
        ["same"]=Change.Same
    };
    private static int Main(string[] Arguments){
        if(Arguments is not [var Name,var Output]||!Probes.TryGetValue(Name,out var Run)){
            Console.Error.WriteLine("使い方: CharacterGravityProbe 測定名 出力ファイル\n測定名: "+string.Join("、",Probes.Keys));
            return 2;
        }
        var Text=new JsonObject{["measures"]=Run()}.ToJsonString(new JsonSerializerOptions{WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        File.WriteAllText(Output,Text+"\n");
        Console.WriteLine(Text);
        return 0;
    }
}
