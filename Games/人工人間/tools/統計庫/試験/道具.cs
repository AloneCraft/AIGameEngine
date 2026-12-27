namespace 統計庫;

/// <summary>試験のたびに消える、リポジトリの外のフォルダー。</summary>
internal sealed class 仮の所:IDisposable {
    internal readonly string 根=Directory.CreateTempSubdirectory("統計庫").FullName;

    public void Dispose()=>Directory.Delete(this.根,true);
}

internal static class 作り物 {
    internal const string 配偶="国勢調査2020_年齢と配偶関係";
    internal static readonly string 帳簿の所=Path.Combine(AppContext.BaseDirectory,"帳簿");

    internal static IEnumerable<string[]>読む(string 所){
        using var 読=new StreamReader(所);
        while(表.分ける(読) is { } 行){ yield return 行; }
    }

    internal static string 見本(string 名)=>Path.Combine(AppContext.BaseDirectory,"見本",名+".1.csv");

    /// <summary>配偶関係の表。どの内訳も同じ数なので、総数との和が必ず合う。</summary>
    internal static List<string[]>配偶の表(int 数,string 市="23203_一宮市"){
        List<string[]>行=[..読む(見本(配偶)).TakeWhile(static 行=>行.All(static 値=>!値.EndsWith("一宮市",StringComparison.Ordinal)))];
        var 名=行[^3];
        foreach(var (性,人) in new[]{ ("0_総数",2),("1_男",1),("2_女",1) }){
            foreach(var (配,種) in new[]{ ("0_総数",4),("1_未婚",1),("2_有配偶",1),("3_死別",1),("4_離別",1) }){
                var 値=名.Skip(6).Select(一つ=>{
                    if(一つ.StartsWith("00_",StringComparison.Ordinal)){ return $"{18*人*種*数}"; }
                    return $"{人*種*数}";
                });
                行.Add(["b","23_愛知県",市,"0_国籍総数",性,配,..値]);
            }
        }
        return 行;
    }
}
