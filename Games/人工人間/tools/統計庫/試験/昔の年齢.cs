using DuckDB.NET.Data;

namespace 統計庫;

public class 昔の年齢の試験 {
    /// <summary>誰もが平均寿命ちょうどで亡くなる世界。人口は動かないので、年齢の割合が手で計算できる。</summary>
    private static DuckDBConnection 作る(){
        DuckDBConnection 線=new("Data Source=:memory:");
        線.Open();
        foreach(var 文 in new[]{
            "create schema 必ず",
            "create macro 必ず.年齢の名(区分) as case 区分 when 0 then '0～14歳' when 1 then '15～64歳' when 2 then '65歳以上' else '総数' end",
            "create macro 必ず.問い(性,年齢) as case when 性='総数' and 年齢='総数' then '総数' when 年齢='総数' then '性' when 性='総数' then '年齢' else '性と年齢' end",
            "create table 元の世界 as select '国連_世界人口推計2024_生命表' 資料,'国'||番 国,(1950+級)::integer 年,'生存延べ年数' 項目,'総数' 性,(歳*5)::integer 年齢の下限,(1e5*greatest(0,least(5,26.25+級*2.5-歳*5)))::varchar 文字 from range(10) a(番),range(24) b(級),range(20) c(歳) union all select '国連_世界人口推計2024_指標','AAA',1950,'平均寿命','総数',null,'60'",
            "create table 必ず.国の人口 as select 国,年::integer 年,5e5 値 from (values('JPN',1920),('AAA',1951)) k(国,終わり),range(1,1951) t(年) where 年<終わり",
            "create table 必ず.国の割合 as select 'AAA' 国,1950 年,'総数' 性,'総数' 年齢,1.0 割合 where false",
            "create table 必ず.支点 as select '00000' 地域コード,1920 年,性,年齢,1000*男女*割合 値 from (values('総数',1.0),('男',0.5),('女',0.5)) s(性,男女),(values('総数',1.0),('0～14歳',0.3),('15～64歳',0.6),('65歳以上',0.1)) a(年齢,割合)",
            "create table 必ず.幅 as select '国の年齢を昔へ' 種類,問い,離れ::integer 離れ,-0.1 下,0.1 上 from (values('性'),('年齢'),('性と年齢')) q(問い),range(1,31) t(離れ)",
            全国の庫.読む("昔の年齢.sql"),
        }){ 庫.実行(線,文); }
        return 線;
    }

    [Fact,Trait("Category","Unit")]public void 年齢の模型(){
        using var 線=作る();
        {
            //平均寿命が 36 年で人口が動かなければ、15 歳未満は 36 分の 15
            Assert.Equal(["0 0.4167","1 0.5833","2 0.0"],庫.文の列(線,"select 区分||' '||round(割合,4) from 必ず.年齢の模型(1700,0) where 国='JPN' order by 1"));
        }
        {
            //平均寿命を 7 年足すと、15 歳未満は 43 分の 15 に減る
            Assert.Equal("0.3488",庫.文の列(線,"select round(割合,4)::varchar from 必ず.年齢の模型(1700,7) where 国='JPN' and 区分=0").Single());
        }
    }

    [Fact,Trait("Category","Unit")]public void 昔の形(){
        using var 線=作る();
        {
            //遠い昔は模型の形になる。1919 年は、1920 年の 0.3 と、寿命 43 年の模型の 43 分の 15 を、0.967 対 0.033 で混ぜた値になる
            Assert.Equal(["1 0.4167","1919 0.3016"],庫.文の列(線,"select 年||' '||round(割合,4) from (select 1 年,* from 必ず.昔の形(1) union all select 1919,* from 必ず.昔の形(1919)) where 国='JPN' and 性='総数' and 年齢='0～14歳' order by 年"));
        }
        {
            //男女と年齢の 12 の組が、いつもそろう
            Assert.Equal("12 1.0",庫.文の列(線,"select count(*)||' '||round(sum(割合) filter(性<>'総数' and 年齢<>'総数'),9) from 必ず.昔の形(1700) where 国='JPN'").Single());
        }
        {
            //基の年からは、この作りを使わない
            Assert.Empty(庫.文の列(線,"select 国 from 必ず.昔の形(1950)"));
        }
    }
}
