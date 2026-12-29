using System.Text.Json;
namespace WaterBodyProbe;
/// <summary>測定を 1 つ動かし、測った値をファイルに書く。合否は決めない。</summary>
internal static class Program {
    private static readonly Dictionary<string,Action<SortedDictionary<string,object>>>Probes=new(StringComparer.Ordinal){
        ["float"]=FloatGame.Run,
        ["gates"]=GateGame.Run,
        ["waves"]=WaveGame.Run,
        ["look"]=LookGame.Run,
        ["surface"]=SurfaceRecord.Run,
    };
    private static int Main(string[]Args){
        if(Args is not [var Name,var Output]||!Probes.TryGetValue(Name,out var Probe)){
            Console.Error.WriteLine("使い方: WaterBodyProbe 測定名 出力ファイル\n測定名: "+string.Join("、",Probes.Keys));
            return 2;
        }
        var Measures=new SortedDictionary<string,object>(StringComparer.Ordinal);
        Probe(Measures);
        File.WriteAllText(Output,JsonSerializer.Serialize(Measures));
        return 0;
    }
}
