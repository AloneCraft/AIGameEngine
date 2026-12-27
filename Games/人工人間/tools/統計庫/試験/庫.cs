namespace 統計庫;

public class 庫の試験 {
    private static readonly 帳簿 帳=new(作り物.帳簿の所);
    private static readonly 表の形 形=帳.形[作り物.配偶].Single();

    private static 庫 作り物の庫(string 根,int 数=1){
        庫 出=new(根);
        出.入れる(作り物.配偶,1,形.読む(作り物.配偶の表(数),帳.封印));
        出.作る(帳);
        return 出;
    }

    [Fact]public void 入れる(){
        using 仮の所 所=new();
        庫 先=new(所.根);
        Assert.True(先.入れる(作り物.配偶,1,形.読む(作り物.配偶の表(1),帳.封印)));
        {
            //同じ物は、何度入れても変わらない
            Assert.False(先.入れる(作り物.配偶,1,形.読む(作り物.配偶の表(1),帳.封印)));
        }
        {
            //違う物では、上書きしないで止まる
            var 前=Directory.GetFiles(Path.Combine(所.根,"元")).Order().Select(File.ReadAllBytes).ToArray();
            Assert.Throws<InvalidDataException>(()=>先.入れる(作り物.配偶,1,形.読む(作り物.配偶の表(2),帳.封印)));
            Assert.Equal(前,Directory.GetFiles(Path.Combine(所.根,"元")).Order().Select(File.ReadAllBytes).ToArray());
        }
    }

    [Fact]public void 作る(){
        using 仮の所 所=new();
        {
            using var 線=作り物の庫(所.根).開く();
            Assert.Equal(1,庫.数(線,"select 値 from 使う.元の値 where 性='男' and 配偶関係='未婚' and 年齢の下限=20 and 年齢の上限=25"));
            Assert.Equal(144,庫.数(線,"select 値 from 使う.元の値 where 性='総数' and 配偶関係='総数' and 年齢の種類='総数' and 数えた物='人'"));
            //2020年の表は、公表の日より前には出てこない
            Assert.Equal(0,庫.数(線,"select count(*) from 使う.知り得た(date '2021-11-29')"));
            Assert.True(庫.数(線,"select count(*) from 使う.知り得た(date '2021-11-30')")>0);
            Assert.True(庫.数(線,"select count(*) from 使う.始まりの姿(date '2020-10-01') where 後から公表")>0);
            Assert.Equal(0,庫.数(線,"select count(*) from 使う.始まりの姿(date '2020-09-30')"));
        }
        {
            //男女の和が合わない表では止まり、前に作った物が残る
            using 仮の所 別=new();
            var 元=作り物.配偶の表(1);
            元[^1][8]="99";
            庫 先=new(別.根);
            先.入れる(作り物.配偶,1,形.読む(元,帳.封印));
            var 失敗=Assert.Throws<InvalidDataException>(()=>先.作る(帳));
            Assert.Contains("男女の和",失敗.Message);
            Assert.DoesNotContain("99",失敗.Message);
            Assert.Throws<FileNotFoundException>(()=>先.開く());
        }
    }

    [Fact]public void 開く(){
        using 仮の所 所=new();
        var 秘密=Path.Combine(所.根,"取っておく.csv");
        File.WriteAllText(秘密,"a\n1\n");
        using var 線=作り物の庫(Path.Combine(所.根,"庫")).開く();
        //ふだんの入口からは、ほかのファイルを読むこと、つなぐこと、設定を戻すこと、書くことができない
        foreach(var 文 in new[]{ $"select count(*) from read_csv('{秘密}')",$"select count(*) from '{秘密}'",$"attach '{Path.Combine(所.根,"別.duckdb")}' as 別","set enable_external_access=true","reset lock_configuration","create table そろえ.足す(a integer)","delete from そろえ.値",$"copy (select 1) to '{Path.Combine(所.根,"出.csv")}'" }){
            Assert.ThrowsAny<DuckDB.NET.Data.DuckDBException>(()=>庫.実行(線,文));
        }
        //封印の一覧には、値の列がない
        Assert.Equal(0,庫.数(線,"select count(*) from information_schema.columns where table_name='封印の一覧' and column_name like '%値%'"));
        Assert.Equal(0,庫.数(線,"select count(*) from 使う.元の値 v join 帳簿.封印の一覧 f on f.資料=v.資料"));
    }
}

public class 書き出しの試験 {
    [Fact]public void 作る(){
        using 仮の所 所=new();
        帳簿 帳=new(作り物.帳簿の所);
        庫 先=new(所.根);
        var 元=作り物.配偶の表(1);
        元[^1][8]="-";
        先.入れる(作り物.配偶,1,帳.形[作り物.配偶].Single().読む(元,帳.封印));
        using DuckDB.NET.Data.DuckDBConnection 線=new("Data Source=:memory:");
        線.Open();
        庫.実行(線,$"create schema 元;create table 元.値 as from '{所.根}/元/*.値.parquet';create table 元.見出し as from '{所.根}/元/*.見出し.parquet'");
        var 作り方=帳.開く("CSVの形");
        作り方.行.RemoveAll(行=>作り方.値(行,"資料")!=作り物.配偶);
        var (名,文)=書き出し.作る(線,作り方).Single();
        var 行=文.Split('\n');
        Assert.Equal("一宮市/年齢と配偶関係.csv",名);
        Assert.StartsWith("男女,配偶関係,00_総数,01_15～19歳,",行[0]);
        Assert.StartsWith("0_総数,0_総数,144,8,",行[1]);
        //今の CSV と同じく、「-」は 0 と書く
        Assert.StartsWith("2_女,4_離別,18,1,0,",行[15]);
        Assert.Equal(17,行.Length);
    }
}
