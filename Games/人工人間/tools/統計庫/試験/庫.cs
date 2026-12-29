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

    [Fact]public void 埋める(){
        using 仮の所 所=new();
        庫 先=new(所.根);
        先.入れる(作り物.配偶,1,形.読む(作り物.配偶の表(1),帳.封印));
        先.入れる(作り物.昔の配偶,1,帳.形[作り物.昔の配偶].Single().読む(作り物.昔の配偶の表(),帳.封印));
        先.作る(帳);
        using var 線=先.開く();
        const string 欄="性='男' and 配偶関係='未婚' and 年齢の下限=15 and 年齢の上限=20 and year(対象の時)=2010";
        {
            //元の値は変わらず、不詳を割り振った値は、名前を指定した時だけ、幅と印を付けて出る
            Assert.Equal(["3"],庫.文の列(線,$"select 値 from 使う.元の値 where {欄}"));
            Assert.Equal(["元の値,3,,","埋めた値,3.75,3,4"],庫.行(線,$"select 印,値,低い側,高い側 from 使う.埋めを含む値 where {欄} and coalesce(版,1)=1 order by 印").Select(static 値=>string.Join(',',値)));
        }
        {
            //2010年の表の公表の日より前には、埋めた値も出ない
            Assert.Equal(0,庫.数(線,"select count(*) from 埋め.値 where 知り得た日<date '2011-10-26'"));
        }
        var (名,文,印)=書き出し.写し直す(線,帳.開く("CSVの形"),1).First(static 一つ=>一つ.名.EndsWith("配偶関係.csv"));
        {
            //2020年の見出しで、総数は元の値、ほかは割り振った値、足した年齢は足した後に割り振った値になる
            Assert.Equal("2010年/一宮市/年齢と配偶関係.csv",名);
            Assert.StartsWith("男女,配偶関係,00_総数,01_15～19歳,",文);
            Assert.StartsWith("1_男,0_総数,90,5,",文.Split('\n')[6]);
            Assert.StartsWith("1_男,1_未婚,67.5,3.75,",文.Split('\n')[7]);
            Assert.StartsWith("1_男,0_総数,元の値,元の値,",印.Split('\n')[6]);
            Assert.StartsWith("1_男,1_未婚,埋めた値,埋めた値,",印.Split('\n')[7]);
            Assert.Equal(文.Split('\n')[7].Split(',').Length,印.Split('\n')[7].Split(',').Length);
        }
        {
            //版 2 では、総数が、男女と細かい年齢に分けた物の和になる
            var 直した=書き出し.写し直す(線,帳.開く("CSVの形"),2).First(static 一つ=>一つ.名.EndsWith("配偶関係.csv")).文.Split('\n');
            var 数=直した.Skip(1).Where(static 行=>行.Length>0).Select(static 行=>行.Split(',')).ToArray();
            Assert.Equal(double.Parse(数[1][2]),double.Parse(数[6][2])+double.Parse(数[11][2]),6);
            Assert.Equal(double.Parse(数[1][2]),数[1][3..].Zip(直した[0].Split(',')[3..]).Where(static 組=>!組.Second.Contains("再掲")).Sum(static 組=>double.Parse(組.First)),6);
        }
        {
            //使う物は、帳簿の「使う版」で決めた版になり、同じ名前は 1 つだけになる
            var 帳の使う版=帳.開く("使う版");
            Assert.Equal("2",帳の使う版.値(帳の使う版.行.Single(行=>帳の使う版.値(行,"CSV")=="2010年/一宮市/"),"版"));
            Assert.Equal(書き出し.写し直す(線,帳.開く("CSVの形"),2).Select(static 一つ=>一つ.名).Order(),書き出し.使う物(線,帳.開く("CSVの形"),帳の使う版).Select(static 一つ=>一つ.名).Order());
            //作り物では版 1 と版 2 が同じ値になるので、欄のない版 3 を混ぜて、名前ごとに版が選ばれることを確かめる
            var 別の版=Path.Combine(所.根,"使う版.csv");
            File.WriteAllText(別の版,"CSV,版,理由\n2010年/一宮市/年齢と配偶関係.csv,1,試験\n2010年/一宮市/人口_年齢各歳.csv,3,試験\n");
            var 使う=書き出し.使う物(線,帳.開く("CSVの形"),new(別の版)).ToArray();
            Assert.Equal(["2010年/一宮市/年齢と配偶関係.csv","2010年/一宮市/人口_年齢各歳.csv"],使う.Select(static 一つ=>一つ.名));
            Assert.Equal(文,使う[0].文);
            Assert.Single(使う[1].文.TrimEnd('\n').Split('\n'));
        }
        {
            //作り物の表には65歳以上の再掲がないが、細かい年齢を足して作る
            var 列=Array.FindIndex(文.Split('\n')[0].Split(','),static 値=>値.StartsWith("R2_"));
            Assert.Equal("40",文.Split('\n')[6].Split(',')[列]);
            Assert.Equal("計算した値",印.Split('\n')[6].Split(',')[列]);
        }
    }

    [Fact]public void 大学院を分ける(){
        using 仮の所 所=new();
        庫 先=new(所.根);
        先.入れる(作り物.昔の学歴,1,帳.形[作り物.昔の学歴].Single().読む(作り物.昔の学歴の表(),帳.封印));
        var 県=帳.形[作り物.県の教育].Single().読む(作り物.県の教育の表(),帳.封印);
        {
            //市部の行は入れない。有業者の行は、総数と分けて入れる
            Assert.Equal(6,県.行の数);
            Assert.Equal(["総数","　有業者"],県.左.Where(static 一つ=>一つ.軸=="就業状態").Select(static 一つ=>一つ.文字).Distinct());
            Assert.Contains(県.上,static 欄=>欄.軸=="教育"&&表の形.整える(欄.文字)=="卒業者:大学院");
            Assert.Contains(県.上,static 欄=>欄.軸=="教育"&&表の形.整える(欄.文字)=="在学者:大学院");
        }
        先.入れる(作り物.県の教育,1,県);
        先.作る(帳);
        using var 線=先.開く();
        string 値(string 性,string 学歴,string 年齢)=>庫.文の列(線,$"select round(値,6) from 埋め.値 where 方法='県の割合で大学院を分ける' and 性='{性}' and 学歴='{学歴}' and {年齢}").Single();
        {
            //男女と年齢ごとの割合で分け、総数は足した物になる
            Assert.Equal(["10","40","20","60","70"],new[]{ 値("男","大学院","年齢の下限=20"),値("男","大学院","年齢の下限=25"),値("女","大学院","年齢の下限=25"),値("総数","大学院","年齢の下限=25"),値("総数","大学院","年齢の種類='総数'") });
            Assert.Equal("530",値("総数","大学","年齢の種類='総数'"));
        }
        {
            //県の表にも、2010 年の表にも知り得た日があり、遅い方を使う。元の値は変わらない
            Assert.Equal(1,庫.数(線,$"select count(distinct 知り得た日) from 埋め.値 where 方法='県の割合で大学院を分ける' and 知り得た日=(select max(知り得た日) from 使う.元の値 where 資料='{作り物.昔の学歴}')"));
            Assert.Equal(0,庫.数(線,$"select count(*) from 使う.元の値 where 資料='{作り物.昔の学歴}' and 学歴 in('大学','大学院')"));
        }
        {
            //学校にいる人の表は、男女と年齢ごとに、全部の人と大学院の人を書く。値のない欄は 0 になる
            var 出=書き出し.在学者の学校(線).ToArray();
            Assert.Equal("2010年/愛知県/在学者の学校_2007.csv",出[0].名);
            Assert.Equal("性,年齢の下限,在学者,大学院\n男,20,50,5\n男,25,0,0\n女,20,0,0\n女,25,0,0\n",出[0].文);
        }
    }

    [Fact]public void 未婚の変化(){
        using 仮の所 所=new();
        庫 先=new(所.根);
        先.入れる(作り物.昔の配偶,1,帳.形[作り物.昔の配偶].Single().読む(作り物.昔の配偶の表(),帳.封印));
        var 前=帳.形[作り物.五年前の配偶].Single().読む(作り物.五年前の配偶の表(),帳.封印);
        {
            //市の全体の行だけを入れ、人口集中地区の行は入れない
            Assert.Equal(3,前.行の数);
            Assert.Equal(["23203**"],前.左.Where(static 一つ=>一つ.軸=="地域コード").Select(static 一つ=>一つ.文字.Trim()).Distinct());
        }
        先.入れる(作り物.五年前の配偶,1,前);
        先.作る(帳);
        using var 線=先.開く();
        {
            //2005年の年齢より5歳上の2010年の数と並べ、不詳の人は入れない
            var (名,文)=書き出し.未婚の変化(線).Single();
            Assert.Equal("2010年/一宮市/未婚の変化_2005-2010.csv",名);
            Assert.Equal("性,後の年齢の下限,前の未婚,前の分かる人,後の未婚,後の分かる人\n男,20,9,10,3,4\n男,25,6,10,3,4\n女,20,5,10,3,4\n女,25,5,10,3,4\n",文);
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
    [Fact]public void 純移動率(){
        static string 五歳ごと(Func<int,double>値)=>string.Join(',',Enumerable.Range(0,19).Select(組=>値(組)));
        // 年齢ごとに同じ数がいて、だれも死なない町。90 歳以上は 11 の欄に分かれている。
        static string 各歳(double 一歳)=>"男女,総数,"+string.Join(',',Enumerable.Range(0,101))+"\n"+string.Concat(((string[])["1_男","2_女"]).Select(性=>$"{性},{一歳*101},{string.Join(',',Enumerable.Repeat(一歳,101))}\n"));
        static string 配偶(double 五歳)=>"男女,配偶関係,総数,"+五歳ごと(static 組=>組)+"\n"+string.Concat(((string[])["1_男","2_女"]).Select(性=>$"{性},0_総数,{五歳*18},{五歳ごと(_=>五歳)}\n"));
        var 生命表="性,年齢,死亡率,平均余命\n"+string.Concat(((string[])["男","女"]).Select(static 性=>string.Concat(Enumerable.Range(0,21).Select(番=>$"{性},{番},0,10\n"))));
        string[][]率(double 前,double 今)=>[..書き出し.純移動率(名=>名 switch{ "人口_年齢各歳"=>各歳(今),"人口_年齢各歳_2015"=>各歳(前),"年齢と配偶関係"=>配偶(今*5),_=>生命表 }).Split('\n',StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(static 行=>行.Split(','))];
        {
            //5 年前と同じ人数なら、15 歳から 84 歳までは出入りがない
            Assert.All(率(10,10).Where(static 行=>int.Parse(行[1]) is >=15 and <85),static 行=>Assert.Equal("0",行[2]));
        }
        {
            //どの年齢も 2 割増えていれば、0.2
            Assert.All(率(10,12).Where(static 行=>int.Parse(行[1]) is >=15 and <85),static 行=>Assert.Equal("0.2",行[2]));
        }
        {
            //5 年前にだれもいなくても、数でない値を書かない
            Assert.All(率(0,10),static 行=>Assert.Equal("0",行[2]));
        }
    }

    [Fact]public void 外れ(){
        {
            //計算の終わりの桁だけの違いは、ごく小さい外れになる
            Assert.InRange(書き出し.外れ("a,b\n1,107.69045613190515\n","a,b\n1,107.69045613190517\n").外れ,0,1e-12);
        }
        {
            Assert.Equal(0.5,書き出し.外れ("a\n2\n","a\n3\n").外れ);
            Assert.Equal(double.PositiveInfinity,書き出し.外れ("a\n2\n","b\n2\n").外れ);
            Assert.Equal(double.PositiveInfinity,書き出し.外れ("a\n2\n","a\n2\n3\n").外れ);
        }
    }
}
