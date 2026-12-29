namespace 人工人間;

/// <summary>統計の置き場の中の、市と県のフォルダー。統計庫の「市の一式」が書いた「対象の市.csv」があれば、その市を使う。なければ一宮市。</summary>
internal static class 統計の置き場 {
    internal static string 市の表(string 根,string 名)=>Path.Combine(根,対象(根).市,名);

    internal static string 県の表(string 根,string 名)=>Path.Combine(根,対象(根).県,名);

    private static (string 市,string 県)対象(string 根){
        var 所=Path.Combine(根,"対象の市.csv");
        if(!File.Exists(所)){ return ("一宮市","愛知県"); }
        var 欄=File.ReadAllLines(所)[1].Split(',');
        return (欄[0],欄[1]);
    }
}
