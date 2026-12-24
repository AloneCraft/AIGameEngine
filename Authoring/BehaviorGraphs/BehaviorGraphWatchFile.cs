using System.Text.Json;

namespace AIGameEngine.Authoring;

/// <summary>動いているゲームの中の、グラフを持つ物 1 つ。</summary>
/// <param name="Graph">グラフの、名前空間の付いた名前。</param>
/// <param name="Entity">物の番号。</param>
/// <param name="Tick">グラフが動いたティックの数。</param>
/// <param name="Result">始まりのノードの様子。</param>
/// <param name="Running">動いている最中のノードの名前。</param>
public sealed record BehaviorWatched(string Graph,string Entity,long Tick,string Result,IReadOnlyList<string> Running);

/// <summary>ゲームが書く、今動いているノードの記録を読む。</summary>
public static class BehaviorGraphWatchFile {
    /// <summary>記録するファイルを、ゲームに教える環境変数。</summary>
    public const string Variable="CGE_BEHAVIOR_WATCH";
    private const int CurrentVersion=1;

    /// <summary>読む。ファイルが無いか、読めない時は空。ゲームが書き換えている最中のことがある。</summary>
    public static IReadOnlyList<BehaviorWatched> Read(string FilePath){
        try{
            using var From=new FileStream(FilePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            using var Found=JsonDocument.Parse(From);
            if(Found.RootElement.GetProperty("version").GetInt32()!=CurrentVersion){return [];}
            return [..Found.RootElement.GetProperty("graphs").EnumerateArray().Select(static Item=>new BehaviorWatched(Item.GetProperty("graph").GetString()!,Item.GetProperty("entity").GetString()!,
                Item.GetProperty("tick").GetInt64(),Item.GetProperty("result").GetString()!,[..Item.GetProperty("running").EnumerateArray().Select(static Name=>Name.GetString()!)]))];
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException){
            return [];
        }
    }
}
