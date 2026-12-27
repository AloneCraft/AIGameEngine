namespace 統計庫;

public class 帳簿の試験 {
    [Fact]public void 確かめる(){
        {
            //Git にある帳簿に、直す所はない
            Assert.Empty(new 帳簿(作り物.帳簿の所).確かめる(null));
        }
        using 仮の所 所=new();
        foreach(var 元 in Directory.GetFiles(作り物.帳簿の所)){ File.Copy(元,Path.Combine(所.根,Path.GetFileName(元))); }
        {
            //取らないと決めた表を書き足すと、見つける
            File.AppendAllText(Path.Combine(所.根,"資料.csv"),"国勢調査2025_作り物,国勢調査,題,1,000000000000,0,2025-10-01,2025-10-01,2026-11-30,確かめた,作り物,2026-11-30,市区町村,横,人口,人,数えた値,不詳を含む\n");
            Assert.Contains(new 帳簿(所.根).確かめる(null),static 文=>文.Contains("国勢調査2025_作り物")&&文.Contains("取らない"));
        }
        {
            //1 つの年だけ出典が抜けても、見つける
            var 名=Path.Combine(所.根,"書き出し.csv");
            File.WriteAllLines(名,File.ReadAllLines(名).Where(static 行=>!行.StartsWith("一宮市/年ごとの出生と死亡.csv,人口動態統計2021",StringComparison.Ordinal)));
            Assert.Contains(new 帳簿(所.根).確かめる(null),static 文=>文.Contains("人口動態統計2021_総覧"));
        }
    }
}
